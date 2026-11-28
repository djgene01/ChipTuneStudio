"""ChipTune Studio script runner.

Usage:  python -X utf8 -u chiptune_runner.py <script.py> [args...]

The studio (PythonHost.cs) starts every song script through this bootstrap:

* The bundled embeddable Python runs isolated (python313._pth), so PYTHONPATH is
  ignored.  The runner therefore puts its own folder - the one that contains the
  ``chiptune`` package - at ``sys.path[0]`` so ``import chiptune`` works.
* The script runs as ``__main__`` with ``sys.argv = [script, *args]``.
* stdout/stderr are forced to UTF-8.
* An uncaught exception prints a traceback whose first frame is the user's
  script (runner/runpy frames removed, file shown as "script.py") and exits 1.
  ``SystemExit`` passes through unchanged.

Only the standard library is used here.
"""

import os
import sys

RUNNER_FILE = os.path.abspath(__file__)
LIBRARY_DIR = os.path.dirname(RUNNER_FILE)

EXIT_USAGE = 2
EXIT_ERROR = 1
EXIT_INTERRUPTED = 130


def _force_utf8_stdio():
    for name in ("stdout", "stderr"):
        stream = getattr(sys, name, None)
        try:
            stream.reconfigure(encoding="utf-8", errors="backslashreplace")
        except Exception:
            pass
    try:
        sys.stdin.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass


def _flush():
    for name in ("stdout", "stderr"):
        try:
            getattr(sys, name).flush()
        except Exception:
            pass


def _same_file(a, b):
    try:
        return os.path.normcase(os.path.abspath(a)) == os.path.normcase(os.path.abspath(b))
    except Exception:
        return False


def _is_bootstrap_frame(filename):
    """Frames that belong to this runner or to runpy/importlib plumbing."""
    if not filename:
        return False
    if filename.startswith("<frozen ") or filename == "<string>":
        return filename.startswith("<frozen runpy") or filename.startswith("<frozen importlib")
    if _same_file(filename, RUNNER_FILE):
        return True
    return os.path.basename(filename) in ("runpy.py", "runpy.pyc")


def _iter_chain(te, seen=None):
    """A TracebackException and everything chained to it (cause/context/group members)."""
    seen = set() if seen is None else seen
    if te is None or id(te) in seen:
        return
    seen.add(id(te))
    yield te
    yield from _iter_chain(getattr(te, "__cause__", None), seen)
    yield from _iter_chain(getattr(te, "__context__", None), seen)
    for sub in getattr(te, "exceptions", None) or ():
        yield from _iter_chain(sub, seen)


def format_script_error(exc, script_path, display_name=None):
    """Traceback text for ``exc`` raised while running ``script_path``.

    Leading runner/runpy frames are dropped and the script itself is shown as
    ``display_name`` (default: its file name) so the line numbers are easy to map
    back onto the code that was submitted.
    """
    import traceback

    display_name = display_name or os.path.basename(script_path)
    # lookup_lines=True: source lines are captured now, before file names are rewritten.
    te = traceback.TracebackException.from_exception(exc, lookup_lines=True)

    for part in _iter_chain(te):
        frames = list(part.stack)
        while frames and _is_bootstrap_frame(frames[0].filename):
            frames.pop(0)
        for frame in frames:
            if _same_file(frame.filename, script_path):
                frame.filename = display_name
        part.stack = traceback.StackSummary.from_list(frames)
        # SyntaxError and friends carry the file name on the exception itself.
        if getattr(part, "filename", None) and _same_file(part.filename, script_path):
            part.filename = display_name

    return "".join(te.format())


def main(argv=None):
    argv = list(sys.argv if argv is None else argv)
    _force_utf8_stdio()

    if len(argv) < 2:
        sys.stderr.write("usage: python -X utf8 -u chiptune_runner.py <script.py> [args...]\n")
        return EXIT_USAGE

    script = os.path.abspath(argv[1])
    if not os.path.isfile(script):
        sys.stderr.write("chiptune_runner: script not found: %s\n" % script)
        return EXIT_USAGE

    # The folder holding the 'chiptune' package always comes first.
    sys.path[:] = [p for p in sys.path if not _same_file(p, LIBRARY_DIR)]
    sys.path.insert(0, LIBRARY_DIR)
    sys.argv = [script] + argv[2:]

    import runpy

    try:
        runpy.run_path(script, run_name="__main__")
    except SystemExit:
        _flush()
        raise
    except KeyboardInterrupt:
        _flush()
        sys.stderr.write("Interrupted.\n")
        _flush()
        return EXIT_INTERRUPTED
    except BaseException as exc:  # noqa: BLE001 - report everything the script can raise
        _flush()  # keep whatever the script printed ahead of the traceback
        try:
            text = format_script_error(exc, script)
        except Exception:  # formatting must never hide the real error
            import traceback

            text = "".join(traceback.format_exception(type(exc), exc, exc.__traceback__))
        sys.stderr.write(text)
        _flush()
        return EXIT_ERROR

    _flush()
    return 0


if __name__ == "__main__":
    sys.exit(main())

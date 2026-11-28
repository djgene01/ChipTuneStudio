using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ChipTuneStudio.App.Scripting;

// Runs Python song scripts for the studio. Deliberately free of ChipTuneStudio.Core and WPF
// references: everything goes in and out as strings / JSON text so this file compiles standalone.
//
// Session protocol (see python\chiptune_runner.py and the chiptune package):
//   python.exe -X utf8 -u <python>\chiptune_runner.py <session>\script.py [args]
//   cwd = workspace, env CHIPTUNE_SESSION_DIR / CHIPTUNE_WORKSPACE
//   <session>\script.py, catalog.json, input_song.json (optional) are written by the host,
//   <session>\result.json is written by the script and handed back verbatim.

/// <summary>One script run. Give either <see cref="Code"/> (inline source) or <see cref="ScriptPath"/> (a .py file whose text is copied into the session).</summary>
public sealed record ScriptRequest(
    string? Code,
    string? ScriptPath,
    string? InputSongJson,
    string CatalogJson,
    string WorkspaceDir,
    int TimeoutSeconds = 60,
    IReadOnlyList<string>? Args = null);

/// <summary>Outcome of a run. Script failures are reported here (ExitCode / TimedOut / Stderr), never thrown.</summary>
public sealed record ScriptResult(
    int ExitCode,
    bool TimedOut,
    string Stdout,
    string Stderr,
    string? ResultJson,
    string SessionDir,
    double Seconds,
    string PythonPath)
{
    /// <summary>True when the script ran to completion with exit code 0.</summary>
    public bool Succeeded => !TimedOut && ExitCode == 0;
}

public sealed class PythonHost
{
    /// <summary>Environment variable that points at a python.exe (or a folder containing one) to use instead of the bundled runtime.</summary>
    public const string OverrideEnvVar = "CHIPTUNE_PYTHON";
    /// <summary>Set to any value to stop a runtime on a network drive from being mirrored to %LOCALAPPDATA%\ChipTuneStudio\runtime.</summary>
    public const string NoCacheEnvVar = "CHIPTUNE_PYTHON_NO_CACHE";
    public const string RunnerFileName = "chiptune_runner.py";
    public const int DefaultTimeoutSeconds = 60;
    public const int MaxTimeoutSeconds = 3600;
    /// <summary>Captured stdout / stderr are capped to this many characters each (head and tail are kept).</summary>
    public const int MaxCapturedChars = 200_000;

    const int KeepSessions = 20;
    static readonly TimeSpan SessionMaxAge = TimeSpan.FromDays(1);
    static readonly TimeSpan SessionGrace = TimeSpan.FromMinutes(10);
    static readonly Version MinVersion = new(3, 9);
    static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Full path of the interpreter that runs the scripts. For a runtime found on a network drive this is its local mirror under %LOCALAPPDATA%\ChipTuneStudio\runtime.</summary>
    public string PythonExe { get; }
    /// <summary>Interpreter version, e.g. "3.13.17".</summary>
    public string Version { get; }
    /// <summary>The "python" folder that holds chiptune_runner.py and the chiptune package.</summary>
    public string LibraryDir { get; }
    /// <summary>Full path of chiptune_runner.py.</summary>
    public string RunnerPath => Path.Combine(LibraryDir, RunnerFileName);
    /// <summary>How the interpreter was found: "override", "env", "bundled", "repo", "py-launcher" or "path".</summary>
    public string Source { get; }
    /// <summary>True when the interpreter is the runtime shipped with the app (or the repo copy of it).</summary>
    public bool IsBundled => Source is "bundled" or "repo";
    /// <summary>Root folder for session directories (%LOCALAPPDATA%\ChipTuneStudio\sessions).</summary>
    public string SessionsRoot { get; }

    PythonHost(string pythonExe, string version, string libraryDir, string source)
    {
        PythonExe = pythonExe;
        Version = version;
        LibraryDir = libraryDir;
        Source = source;
        SessionsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChipTuneStudio", "sessions");
    }

    /// <summary>Default workspace for relative export/save paths: Documents\ChipTune Studio.</summary>
    public static string DefaultWorkspaceDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ChipTune Studio");

    // ------------------------------------------------------------------------------------------
    // Locating the interpreter and the library folder
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Finds a usable Python and the "python" library folder. Order: <paramref name="overridePath"/>,
    /// env CHIPTUNE_PYTHON, the bundled runtime (runtime\python.exe inside the library folder: next to the exe, or in
    /// the source checkout the exe was built from), "py -3", python on PATH (the WindowsApps store stub is ignored).
    /// Returns null and a human readable <paramref name="problem"/> when nothing usable was found.
    /// An explicit override / env value that does not work is an error (no silent fallback), and so is a bundled
    /// runtime that is present but does not start: nothing else is tried behind its back.
    /// </summary>
    public static PythonHost? Locate(string appBaseDir, out string? problem, string? overridePath = null)
    {
        problem = null;
        appBaseDir = Path.GetFullPath(string.IsNullOrWhiteSpace(appBaseDir) ? AppContext.BaseDirectory : appBaseDir);

        var libraryDir = FindLibraryDir(appBaseDir);
        if (libraryDir == null)
        {
            problem = $"The ChipTune Python library was not found: expected {Path.Combine(appBaseDir, "python", RunnerFileName)} " +
                      "(or, for a build inside a source checkout, the checkout's 'python' folder).";
            return null;
        }

        // 1 + 2: explicit choices. They must work.
        var explicitChoices = new (string? Path, string Source, string Label)[]
        {
            (overridePath, "override", "The configured Python"),
            (Environment.GetEnvironmentVariable(OverrideEnvVar), "env", $"The Python named by the {OverrideEnvVar} environment variable"),
        };
        foreach (var (path, source, label) in explicitChoices)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            var exe = ResolveExe(path.Trim().Trim('"'));
            if (exe == null) { problem = $"{label} was not found: {path}"; return null; }
            if (!TryProbe(exe, out var version, out var realExe, out var why)) { problem = $"{label} ({exe}) is not usable: {why}"; return null; }
            return new PythonHost(realExe, version, libraryDir, source);
        }

        var notes = new List<string>();

        // 3: bundled next to the exe. 4: repo layout (dev runs from bin\Debug\...).
        var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (exe, source) in BundledCandidates(appBaseDir, libraryDir))
        {
            if (!tried.Add(exe) || !File.Exists(exe)) continue;
            // A runtime on a network share starts very slowly (seconds per run): use a local mirror.
            var local = TryMirrorToLocalDisk(exe);
            if (local != null && TryProbe(local, out var localVersion, out var localExe, out _))
                return new PythonHost(localExe, localVersion, libraryDir, source);
            if (TryProbe(exe, out var version, out var realExe, out var why))
                return new PythonHost(realExe, version, libraryDir, source);
            // The app's own runtime is there but broken (quarantined DLL, damaged install, a probe that timed out).
            // Say so - silently running the scripts with some other python.exe found elsewhere is not an option.
            problem = $"The bundled Python runtime ({exe}) is not usable: {why}. Try again in a moment; if it stays broken, repair the installation " +
                      $"(in a source checkout: tools\\fetch-python.ps1 -Force) or set {OverrideEnvVar} to a python.exe (3.{MinVersion.Minor}+).";
            return null;
        }

        // 5: the py launcher. 6: python on PATH.
        foreach (var (exe, args, source) in SystemCandidates())
        {
            if (!tried.Add(exe + "|" + string.Join(' ', args))) continue;
            if (TryProbe(exe, out var version, out var realExe, out var why, args))
            {
                if (IsStoreStub(realExe)) continue;
                return new PythonHost(realExe, version, libraryDir, source);
            }
            notes.Add($"{exe}: {why}");
        }

        problem = "No Python runtime was found. The bundled runtime is expected at " +
                  Path.Combine(libraryDir, "runtime", "python.exe") +
                  $" (in a source checkout run tools\\fetch-python.ps1), or set {OverrideEnvVar} to a python.exe (3.{MinVersion.Minor}+)." +
                  (notes.Count > 0 ? " Tried: " + string.Join("; ", notes) : "");
        return null;
    }

    /// <summary>Marks the root of a source checkout (the only place a "python" folder in a parent directory is trusted).</summary>
    const string RepoMarkerFile = "ChipTuneStudio.slnx";

    /// <summary>
    /// The "python" folder containing chiptune_runner.py: next to the exe, else the one of the source checkout the exe sits in
    /// (a parent directory that holds ChipTuneStudio.slnx). Arbitrary parents are not searched: for an installed copy those
    /// are C:\Program Files and C:\, and C:\python can be created by any user of the PC.
    /// </summary>
    static string? FindLibraryDir(string appBaseDir)
    {
        var own = Path.Combine(appBaseDir, "python");
        if (File.Exists(Path.Combine(own, RunnerFileName))) return own;
        for (var dir = new DirectoryInfo(appBaseDir).Parent; dir != null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, RepoMarkerFile))) continue;
            var candidate = Path.Combine(dir.FullName, "python");
            return File.Exists(Path.Combine(candidate, RunnerFileName)) ? candidate : null;
        }
        return null;
    }

    /// <summary>The bundled runtime lives in the library folder and nowhere else (no walk through parent directories).</summary>
    static IEnumerable<(string Exe, string Source)> BundledCandidates(string appBaseDir, string libraryDir)
    {
        var nextToExe = string.Equals(
            Path.GetFullPath(libraryDir).TrimEnd('\\', '/'),
            Path.GetFullPath(Path.Combine(appBaseDir, "python")).TrimEnd('\\', '/'),
            StringComparison.OrdinalIgnoreCase);
        yield return (Path.Combine(libraryDir, "runtime", "python.exe"), nextToExe ? "bundled" : "repo");
    }

    static IEnumerable<(string Exe, string[] Args, string Source)> SystemCandidates()
    {
        var pathDirs = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Trim('"'))
            .Where(d => d.Length > 0)
            .ToList();

        var launcherDirs = new List<string>(pathDirs);
        var windir = Environment.GetEnvironmentVariable("WINDIR");
        if (!string.IsNullOrEmpty(windir)) launcherDirs.Add(windir);
        foreach (var dir in launcherDirs)
        {
            var py = SafeCombine(dir, "py.exe");
            if (py != null && File.Exists(py) && !IsStoreStub(py)) { yield return (py, new[] { "-3" }, "py-launcher"); break; }
        }

        foreach (var dir in pathDirs)
            foreach (var name in new[] { "python.exe", "python3.exe" })
            {
                var exe = SafeCombine(dir, name);
                if (exe != null && File.Exists(exe) && !IsStoreStub(exe)) yield return (exe, Array.Empty<string>(), "path");
            }
    }

    /// <summary>
    /// When the bundled runtime sits on a network drive / UNC path (a source checkout on a share),
    /// copies it once to %LOCALAPPDATA%\ChipTuneStudio\runtime\&lt;version&gt;-&lt;stamp&gt; and returns that python.exe.
    /// Returns null when the runtime is already local, when CHIPTUNE_PYTHON_NO_CACHE is set, or on any failure.
    /// </summary>
    static string? TryMirrorToLocalDisk(string exe)
    {
        try
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(NoCacheEnvVar))) return null;
            var full = Path.GetFullPath(exe);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return null;
            bool remote = root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType == DriveType.Network;
            if (!remote) return null;

            var sourceDir = Path.GetDirectoryName(full)!;
            var files = new DirectoryInfo(sourceDir).GetFiles("*", SearchOption.AllDirectories);
            // Stamp: version + total size + newest write time, so a refetched runtime gets a new mirror.
            var version = FileVersionInfo.GetVersionInfo(full).ProductVersion ?? "unknown";
            long size = files.Sum(f => f.Length);
            long newest = files.Max(f => f.LastWriteTimeUtc.Ticks);
            var name = $"{version}-{size:x}-{newest:x}";
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');

            var cacheRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChipTuneStudio", "runtime");
            var target = Path.Combine(cacheRoot, name);
            if (IsCompleteMirror(target)) return UseMirror(target);

            Directory.CreateDirectory(cacheRoot);
            // Several studios can start at once: only one of them mirrors, the others wait and then use its result.
            using var mutex = new Mutex(false, @"Local\ChipTuneStudio.runtime-mirror." + name);
            bool owned = false;
            try
            {
                try { owned = mutex.WaitOne(TimeSpan.FromSeconds(90)); }
                catch (AbandonedMutexException) { owned = true; }
                if (!owned) return null;
                if (IsCompleteMirror(target)) return UseMirror(target);   // published by another instance meanwhile

                // An incomplete leftover (a crashed copy) is moved out of the way; a complete mirror is never deleted here.
                if (Directory.Exists(target) && !TryRemoveDir(target)) return null;
                var temp = target + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
                try
                {
                    foreach (var f in files)
                    {
                        var dest = Path.Combine(temp, Path.GetRelativePath(sourceDir, f.FullName));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        f.CopyTo(dest, overwrite: true);
                    }
                    File.WriteAllText(Path.Combine(temp, ".complete"), full);
                    Directory.Move(temp, target);
                }
                catch
                {
                    try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); } catch { }
                    return IsCompleteMirror(target) ? UseMirror(target) : null;
                }
                var targetExe = UseMirror(target);

                // Drop mirrors of other runtimes that nobody has used for an hour. A mirror another running studio holds
                // (UseMirror keeps a file in it open) cannot be renamed, so it is left alone - and never half deleted.
                foreach (var old in new DirectoryInfo(cacheRoot).GetDirectories())
                    if (!old.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && LastUsedUtc(old) < DateTime.UtcNow.AddHours(-1))
                        TryRemoveDir(old.FullName);
                return targetExe;
            }
            finally { if (owned) mutex.ReleaseMutex(); }
        }
        catch { return null; }
    }

    static bool IsCompleteMirror(string dir) => File.Exists(Path.Combine(dir, ".complete")) && File.Exists(Path.Combine(dir, "python.exe"));

    /// <summary>Files kept open for the life of the process, one per mirror in use: they stop other instances from removing the mirror.</summary>
    static readonly Dictionary<string, FileStream> MirrorsInUse = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Marks a complete mirror as used now, pins it for this process and returns its python.exe.</summary>
    static string UseMirror(string dir)
    {
        try { File.SetLastWriteTimeUtc(Path.Combine(dir, ".complete"), DateTime.UtcNow); } catch { }
        lock (MirrorsInUse)
        {
            if (!MirrorsInUse.ContainsKey(dir))
                try { MirrorsInUse[dir] = new FileStream(Path.Combine(dir, ".inuse"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite); }
                catch { /* read-only profile: the mirror still works, it just is not pinned */ }
        }
        return Path.Combine(dir, "python.exe");
    }

    static DateTime LastUsedUtc(DirectoryInfo dir)
    {
        try
        {
            var marker = new FileInfo(Path.Combine(dir.FullName, ".complete"));
            return marker.Exists ? marker.LastWriteTimeUtc : dir.CreationTimeUtc;
        }
        catch { return DateTime.UtcNow; }
    }

    /// <summary>
    /// Removes a directory all-or-nothing: it is renamed first (which fails as a whole while any file in it is open or
    /// running), and only the renamed copy is deleted. Returns false - with the directory untouched - when it is in use.
    /// </summary>
    static bool TryRemoveDir(string dir)
    {
        string doomed = dir + ".del-" + Guid.NewGuid().ToString("N")[..8];
        try { Directory.Move(dir, doomed); }
        catch { return false; }
        try { Directory.Delete(doomed, recursive: true); } catch { /* swept by a later clean-up */ }
        return true;
    }

    static string? SafeCombine(string dir, string file)
    {
        try { return Path.GetFullPath(Path.Combine(dir, file)); } catch { return null; }
    }

    static string? ResolveExe(string path)
    {
        try
        {
            if (Directory.Exists(path)) path = Path.Combine(path, "python.exe");
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        }
        catch { return null; }
    }

    /// <summary>The Microsoft Store "python.exe" alias: lives under \WindowsApps\, is a 0-byte reparse point and only prints "Python was not found".</summary>
    static bool IsStoreStub(string exe)
    {
        try
        {
            if (exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) return true;
            return new FileInfo(exe).Length == 0;
        }
        catch { return true; }
    }

    /// <summary>Starts the interpreter once to confirm it runs and to read its version and real executable path.</summary>
    static bool TryProbe(string exe, out string version, out string realExe, out string why, string[]? prefixArgs = null)
    {
        version = ""; realExe = exe; why = "";
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                StandardOutputEncoding = Utf8NoBom,
                StandardErrorEncoding = Utf8NoBom,
            };
            foreach (var a in prefixArgs ?? Array.Empty<string>()) psi.ArgumentList.Add(a);
            psi.ArgumentList.Add("-X"); psi.ArgumentList.Add("utf8");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("import sys; print('CHIPTUNE-PROBE'); print('.'.join(map(str, sys.version_info[:3]))); print(sys.executable)");
            ScrubPythonEnvironment(psi);

            using var p = Process.Start(psi);
            if (p == null) { why = "the process could not be started"; return false; }
            try { p.StandardInput.Close(); } catch { }
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(15_000))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                why = "it did not answer within 15 seconds";
                return false;
            }
            if (!Task.WaitAll(new Task[] { stdout, stderr }, 5_000)) { why = "its output could not be read"; return false; }

            var lines = stdout.Result.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            var at = Array.IndexOf(lines, "CHIPTUNE-PROBE");
            if (p.ExitCode != 0 || at < 0 || lines.Length < at + 3)
            {
                var err = stderr.Result.Trim();
                why = $"it exited with code {p.ExitCode}" + (err.Length > 0 ? ": " + Clip(err, 300) : "");
                return false;
            }
            version = lines[at + 1];
            if (!System.Version.TryParse(version, out var parsed) || parsed < MinVersion)
            {
                why = $"Python {version} is too old (need {MinVersion.Major}.{MinVersion.Minor} or newer)";
                return false;
            }
            if (File.Exists(lines[at + 2])) realExe = lines[at + 2];
            return true;
        }
        catch (Exception ex)
        {
            why = ex.Message;
            return false;
        }
    }

    static string Clip(string s, int max) => s.Length <= max ? s : s[..max] + "...";

    /// <summary>Variables that would redirect a system Python somewhere unexpected (the bundled runtime ignores them anyway).</summary>
    static void ScrubPythonEnvironment(ProcessStartInfo psi)
    {
        foreach (var name in new[] { "PYTHONHOME", "PYTHONPATH", "PYTHONSTARTUP", "PYTHONINSPECT", "PYTHONEXECUTABLE" })
            psi.Environment.Remove(name);
    }

    // ------------------------------------------------------------------------------------------
    // Running a script
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Runs one script in a fresh session directory and waits for it (bounded by the timeout).
    /// Throws only for host problems (bad request, python/runner missing, session dir not writable,
    /// cancellation through <paramref name="ct"/>); a failing or hanging script is reported in the result.
    /// </summary>
    public async Task<ScriptResult> RunAsync(ScriptRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);
        ct.ThrowIfCancellationRequested();

        string code;
        if (req.Code != null)
            code = req.Code;
        else if (!string.IsNullOrWhiteSpace(req.ScriptPath))
        {
            var scriptPath = Path.GetFullPath(req.ScriptPath);
            if (!File.Exists(scriptPath)) throw new FileNotFoundException($"Script file not found: {scriptPath}", scriptPath);
            code = await File.ReadAllTextAsync(scriptPath, ct).ConfigureAwait(false);
        }
        else
            throw new ArgumentException("ScriptRequest needs either Code or ScriptPath.", nameof(req));

        if (!File.Exists(PythonExe)) throw new FileNotFoundException($"Python runtime not found: {PythonExe}", PythonExe);
        if (!File.Exists(RunnerPath)) throw new FileNotFoundException($"Script runner not found: {RunnerPath}", RunnerPath);

        var workspace = Path.GetFullPath(string.IsNullOrWhiteSpace(req.WorkspaceDir) ? DefaultWorkspaceDir : req.WorkspaceDir);
        Directory.CreateDirectory(workspace);

        var sessionDir = CreateSessionDir();
        var scriptFile = Path.Combine(sessionDir, "script.py");
        await File.WriteAllTextAsync(scriptFile, code, Utf8NoBom, ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(sessionDir, "catalog.json"), req.CatalogJson ?? "", Utf8NoBom, ct).ConfigureAwait(false);
        if (req.InputSongJson != null)
            await File.WriteAllTextAsync(Path.Combine(sessionDir, "input_song.json"), req.InputSongJson, Utf8NoBom, ct).ConfigureAwait(false);

        var timeoutSeconds = req.TimeoutSeconds <= 0 ? DefaultTimeoutSeconds : Math.Min(req.TimeoutSeconds, MaxTimeoutSeconds);

        var psi = new ProcessStartInfo(PythonExe)
        {
            WorkingDirectory = workspace,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom,
        };
        psi.ArgumentList.Add("-X"); psi.ArgumentList.Add("utf8");
        psi.ArgumentList.Add("-u");
        psi.ArgumentList.Add(RunnerPath);
        psi.ArgumentList.Add(scriptFile);
        foreach (var arg in req.Args ?? Array.Empty<string>()) psi.ArgumentList.Add(arg ?? "");

        ScrubPythonEnvironment(psi);
        psi.Environment["CHIPTUNE_SESSION_DIR"] = sessionDir;
        psi.Environment["CHIPTUNE_WORKSPACE"] = workspace;
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONDONTWRITEBYTECODE"] = "1";   // the install dir may be read-only
        psi.Environment["PYTHONUNBUFFERED"] = "1";

        var clock = Stopwatch.StartNew();
        var timedOut = false;
        int exitCode;
        var stdout = new CappedText(MaxCapturedChars);
        var stderr = new CappedText(MaxCapturedChars);

        using var job = KillOnCloseJob.TryCreate();
        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("The Python process did not start.");
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException($"Could not start Python ({PythonExe}): {ex.Message}", ex);
        }
        job?.Assign(process);

        // Scripts get EOF on stdin instead of blocking on input().
        try { process.StandardInput.Close(); } catch { }

        // Both pipes are drained continuously on their own tasks, so a chatty script can never
        // block on a full pipe and we never block on a pipe a grandchild keeps open.
        var pumpOut = Pump(process.StandardOutput, stdout);
        var pumpErr = Pump(process.StandardError, stderr);
        var pumps = Task.WhenAll(pumpOut, pumpErr);

        using (var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)))
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token))
        {
            try
            {
                await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                timedOut = !ct.IsCancellationRequested;
                KillTree(process, job);
                try
                {
                    using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await process.WaitForExitAsync(grace.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
            }
        }

        // Normal exit with a child still holding the pipes open: give the output a moment, then
        // terminate whatever is left in the job so the readers reach end-of-file.
        if (await Task.WhenAny(pumps, Task.Delay(2000)).ConfigureAwait(false) != pumps)
        {
            KillTree(process, job);
            await Task.WhenAny(pumps, Task.Delay(3000)).ConfigureAwait(false);
        }

        try { exitCode = process.HasExited ? process.ExitCode : -1; } catch { exitCode = -1; }
        clock.Stop();

        if (ct.IsCancellationRequested)
            throw new OperationCanceledException("The script run was cancelled.", ct);

        if (timedOut)
        {
            exitCode = -1;
            stderr.AppendNote($"[chiptune] Script timed out after {timeoutSeconds} s and was terminated.");
        }

        string? resultJson = null;
        var resultFile = Path.Combine(sessionDir, "result.json");
        try
        {
            if (File.Exists(resultFile))
            {
                resultJson = await File.ReadAllTextAsync(resultFile, Encoding.UTF8).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(resultJson)) resultJson = null;
            }
        }
        catch (Exception ex)
        {
            stderr.AppendNote($"[chiptune] result.json could not be read: {ex.Message}");
        }

        return new ScriptResult(exitCode, timedOut, stdout.ToString(), stderr.ToString(), resultJson,
            sessionDir, Math.Round(clock.Elapsed.TotalSeconds, 3), PythonExe);
    }

    static void KillTree(Process process, KillOnCloseJob? job)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
        job?.Terminate();   // also reaches children that outlived / detached from the parent
        try { if (!process.HasExited) process.Kill(); } catch { }
    }

    static async Task Pump(StreamReader reader, CappedText sink)
    {
        var buffer = new char[8192];
        try
        {
            int n;
            while ((n = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
                sink.Append(buffer, n);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            // pipe closed while the process was being killed
        }
    }

    // ------------------------------------------------------------------------------------------
    // Session directories
    // ------------------------------------------------------------------------------------------

    string CreateSessionDir()
    {
        Directory.CreateDirectory(SessionsRoot);
        PruneSessions(SessionsRoot);
        var name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8];
        var dir = Path.Combine(SessionsRoot, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Deletes session folders older than a day and everything beyond the newest 20 (sessions younger than 10 minutes are never touched). Best effort.</summary>
    static void PruneSessions(string root)
    {
        try
        {
            var sessions = new DirectoryInfo(root).GetDirectories()
                .OrderByDescending(d => d.CreationTimeUtc)
                .ToList();
            var cutoff = DateTime.UtcNow - SessionMaxAge;
            for (int i = 0; i < sessions.Count; i++)
            {
                // i counts the sessions that existed before the one about to be created.
                if (i < KeepSessions - 1 && sessions[i].CreationTimeUtc >= cutoff) continue;
                // Very recent sessions may belong to runs that are still in progress.
                if (sessions[i].CreationTimeUtc >= DateTime.UtcNow - SessionGrace) continue;
                try { sessions[i].Delete(recursive: true); } catch { }
            }
        }
        catch { }
    }

    // ------------------------------------------------------------------------------------------
    // Output capture with a size cap (keeps the beginning and the end)
    // ------------------------------------------------------------------------------------------

    sealed class CappedText
    {
        readonly int _headMax, _tailMax;
        readonly StringBuilder _head = new();
        readonly StringBuilder _tail = new();
        readonly List<string> _notes = new();
        long _total;

        public CappedText(int max)
        {
            _tailMax = max / 4;
            _headMax = max - _tailMax;
        }

        public void Append(char[] buffer, int count)
        {
            lock (_head)
            {
                _total += count;
                int offset = 0;
                int room = _headMax - _head.Length;
                if (room > 0)
                {
                    int take = Math.Min(room, count);
                    _head.Append(buffer, 0, take);
                    offset = take;
                }
                if (offset < count)
                {
                    _tail.Append(buffer, offset, count - offset);
                    if (_tail.Length > _tailMax * 2) _tail.Remove(0, _tail.Length - _tailMax);
                }
            }
        }

        public void AppendNote(string note) { lock (_head) _notes.Add(note); }

        public override string ToString()
        {
            lock (_head)
            {
                var sb = new StringBuilder(_head.Length + Math.Min(_tail.Length, _tailMax) + 200);
                sb.Append(_head);
                if (_tail.Length > 0)
                {
                    int keep = Math.Min(_tail.Length, _tailMax);
                    long dropped = _total - _head.Length - keep;
                    if (dropped > 0)
                    {
                        if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
                        sb.Append(CultureInfo.InvariantCulture,
                            $"[chiptune] ... output truncated: {dropped:N0} of {_total:N0} characters omitted ...\n");
                    }
                    sb.Append(_tail, _tail.Length - keep, keep);
                }
                foreach (var note in _notes)
                {
                    if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
                    sb.Append(note).Append('\n');
                }
                // Normalise line endings so the text is stable for JSON / UI consumers.
                return sb.Replace("\r\n", "\n").ToString();
            }
        }
    }

    // ------------------------------------------------------------------------------------------
    // Windows job object: everything the script spawns dies with it (timeout, or when the run ends)
    // ------------------------------------------------------------------------------------------

    sealed class KillOnCloseJob : IDisposable
    {
        IntPtr _handle;

        KillOnCloseJob(IntPtr handle) => _handle = handle;

        public static KillOnCloseJob? TryCreate()
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                var handle = CreateJobObjectW(IntPtr.Zero, null);
                if (handle == IntPtr.Zero) return null;

                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
                var mem = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(info, mem, false);
                    if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, mem, (uint)size))
                    {
                        CloseHandle(handle);
                        return null;
                    }
                }
                finally { Marshal.FreeHGlobal(mem); }
                return new KillOnCloseJob(handle);
            }
            catch { return null; }
        }

        public void Assign(Process process)
        {
            try { if (_handle != IntPtr.Zero) AssignProcessToJobObject(_handle, process.Handle); } catch { }
        }

        public void Terminate()
        {
            try { if (_handle != IntPtr.Zero) TerminateJobObject(_handle, 1); } catch { }
        }

        public void Dispose()
        {
            var h = Interlocked.Exchange(ref _handle, IntPtr.Zero);
            if (h != IntPtr.Zero) { try { CloseHandle(h); } catch { } }
        }

        const int JobObjectExtendedLimitInformation = 9;
        const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string? lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, IntPtr lpInfo, uint cbInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool TerminateJobObject(IntPtr hJob, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CloseHandle(IntPtr hObject);
    }
}

"""Run the chiptune test suite.

    python\\runtime\\python.exe -X utf8 -u python\\chiptune_runner.py python\\tests\\run_tests.py [-v] [name filter]

The embeddable interpreter ignores PYTHONPATH, so this launcher puts the tests folder (and the folder
that contains the chiptune package) on sys.path itself and uses unittest discovery.
"""
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
for p in (HERE, os.path.dirname(HERE)):
    if p not in sys.path:
        sys.path.insert(0, p)


def main(argv):
    verbosity = 2 if "-v" in argv else 1
    filters = [a for a in argv if not a.startswith("-")]
    loader = unittest.TestLoader()
    if filters:
        loader.testNamePatterns = ["*%s*" % f for f in filters]
    suite = loader.discover(HERE, pattern="test_*.py", top_level_dir=HERE)
    result = unittest.TextTestRunner(verbosity=verbosity, stream=sys.stdout).run(suite)
    return 0 if result.wasSuccessful() else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

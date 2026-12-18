import sys
import tempfile
import unittest
from pathlib import Path
from desktop import command, HOME_PAGE, PROFILES


class PreviewTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix="ridge test ")
        self.addCleanup(tmp.cleanup)
        self.base = Path(tmp.name)
        self.binary = Path(sys.executable)

    def test_launch_plan(self):
        dirs = set()
        for name in PROFILES:
            args = command(self.binary, name, self.base)
            self.assertEqual(args[-1], HOME_PAGE.as_uri())
            self.assertTrue(HOME_PAGE.is_file())
            self.assertEqual(len(args), 5)
            self.assertEqual(args[2:4], ["--no-first-run", "--no-default-browser-check"])
            self.assertEqual(args[1], f"--user-data-dir={self.base / 'ridge-preview' / 'profiles' / name}")
            dirs.add(args[1])
        self.assertEqual(len(dirs), 3)

    def test_reject_foreign_profile(self):
        with self.assertRaises(ValueError):
            command(self.binary, "../../Default", self.base)

    def test_reject_missing_browser(self):
        with self.assertRaises(ValueError):
            command(self.base / "missing", "research", self.base)


if __name__ == "__main__":
    unittest.main()

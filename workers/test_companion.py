import sys
import tempfile
import unittest
from pathlib import Path

import companion


class CompanionLauncherTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix="ridge test ")
        self.addCleanup(tmp.cleanup)
        self.base = Path(tmp.name)
        self.binary = Path(sys.executable).resolve()

    def test_launch_plan_is_disposable_and_keeps_the_sandbox(self):
        one, two = companion.create(self.base), companion.create(self.base)
        self.assertNotEqual(one, two)
        args = companion.command(self.binary, one, offline=True)
        self.assertIn(f"--user-data-dir={one.resolve() / 'profile'}", args)
        self.assertIn(f"--load-extension={companion.EXTENSION}", args)
        self.assertIn("--proxy-server=127.0.0.1:9", args)
        for banned in ("--no-sandbox", "--remote-debugging", "--disable-web-security",
                       "--load-and-launch-app", "--allow-file-access"):
            self.assertFalse([a for a in args if a.startswith(banned)], banned)
        self.assertNotIn("--proxy-server=127.0.0.1:9", companion.command(self.binary, one))

    def test_only_its_own_directories_are_reused_or_deleted(self):
        stranger = self.base / "ridge-companion-stranger"
        stranger.mkdir()
        (stranger / "keep").write_text("x")
        for path in (stranger, self.base, self.base / "missing"):
            with self.assertRaises(ValueError):
                companion.cleanup(path)
            with self.assertRaises(ValueError):
                companion.command(self.binary, path)
        self.assertTrue((stranger / "keep").exists())
        renamed = companion.create(self.base).rename(self.base / "other-name")
        with self.assertRaises(ValueError):
            companion.cleanup(renamed)

    def test_cleanup_removes_a_finished_preview_but_not_a_running_one(self):
        directory = companion.create(self.base)
        (directory / "profile").mkdir()
        lock = directory / "profile" / "SingletonLock"
        lock.write_text("")
        with self.assertRaises(ValueError):
            companion.cleanup(directory)
        lock.unlink()
        companion.cleanup(directory)
        self.assertFalse(directory.exists())

    def test_the_first_tab_makes_no_request(self):
        args = companion.command(self.binary, companion.create(self.base))
        self.assertEqual(args[-1], "about:blank")

    def test_missing_browser_is_refused(self):
        with self.assertRaises(ValueError):
            companion.command(self.base / "missing", companion.create(self.base))


if __name__ == "__main__":
    unittest.main()

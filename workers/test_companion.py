import os
import socket
import subprocess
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

    def test_cleanup_removes_a_finished_preview(self):
        directory = companion.create(self.base)
        (directory / "profile").mkdir()
        companion.cleanup(directory)
        self.assertFalse(directory.exists())

    @unittest.skipIf(os.name == "nt", "POSIX lock is a symlink naming host and process")
    def test_cleanup_interrupted_part_way_can_be_finished(self):
        # A browser's child processes can still be writing for a moment after it exits, so a
        # removal may stop part way. The directory must still be recognised as ours afterwards.
        # Here everything inside is removed, then removing the directory itself fails once, as
        # it does when a file appears in it at the last moment.
        directory = companion.create(self.base)
        (directory / "profile" / "Default").mkdir(parents=True)
        (directory / "profile" / "Default" / "state").write_text("x")
        top = str(directory.resolve())
        real, failures = os.rmdir, []
        def rmdir(path, *args, **kwargs):
            if not failures and os.path.abspath(os.fspath(path)) == top:
                failures.append(path)
                raise OSError(39, "Directory not empty")
            return real(path, *args, **kwargs)
        os.rmdir = rmdir
        try:
            with self.assertRaises(OSError):
                companion.cleanup(directory)
        finally:
            os.rmdir = real
        self.assertEqual(len(failures), 1)
        self.assertTrue(directory.exists())
        companion.cleanup(directory)  # must not refuse it as a stranger's directory
        self.assertFalse(directory.exists())

    def test_cleanup_refuses_a_running_preview_but_not_a_crashed_one(self):
        directory = companion.create(self.base)
        (directory / "profile").mkdir()
        lock = directory / "profile" / "SingletonLock"
        for target in (f"{socket.gethostname()}-{os.getpid()}", "elsewhere-1", "unreadable"):
            lock.unlink(missing_ok=True)
            lock.symlink_to(target)
            with self.assertRaises(ValueError, msg=target):
                companion.cleanup(directory)
        finished = subprocess.Popen([sys.executable, "-c", ""])
        finished.wait()
        lock.unlink()
        lock.symlink_to(f"{socket.gethostname()}-{finished.pid}")
        companion.cleanup(directory)
        self.assertFalse(directory.exists())

    def test_refresh_removes_only_the_script_cache_of_a_stopped_preview(self):
        directory = companion.create(self.base)
        default = directory / "profile" / "Default"
        for name in ("Service Worker", "Local Extension Settings"):
            (default / name).mkdir(parents=True)
            (default / name / "file").write_text("x")
        companion.refresh(directory)
        self.assertFalse((default / "Service Worker").exists())
        self.assertTrue((default / "Local Extension Settings" / "file").exists())
        with self.assertRaises(ValueError):
            companion.refresh(self.base)

    def test_the_first_tab_makes_no_request(self):
        args = companion.command(self.binary, companion.create(self.base))
        self.assertEqual(args[-1], "about:blank")

    def test_missing_browser_is_refused(self):
        with self.assertRaises(ValueError):
            companion.command(self.base / "missing", companion.create(self.base))


if __name__ == "__main__":
    unittest.main()

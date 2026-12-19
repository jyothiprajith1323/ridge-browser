"""Cleanup must refuse a preview whose browser is running, and remove it once it has stopped.

Uses the launcher's own command line with a real browser and a disposable directory.

    xvfb-run -a python workers/check_cleanup.py      # no xvfb-run needed on Windows
"""
import argparse
import os
import subprocess
import sys
import time

from playwright.sync_api import sync_playwright

import companion


def wait(what, check, seconds=60):
    end = time.monotonic() + seconds
    while not check():
        assert time.monotonic() < end, f"timed out: {what}"
        time.sleep(0.5)


def refused(directory):
    try:
        companion.cleanup(directory)
    except ValueError:
        return True
    return False


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--chromium")
    args = ap.parse_args()
    chromium = args.chromium
    if not chromium:
        with sync_playwright() as p:
            chromium = p.chromium.executable_path
    directory = companion.create()
    lock = directory / "profile" / ("lockfile" if os.name == "nt" else "SingletonLock")
    browser = subprocess.Popen(companion.command(chromium, directory, offline=True),
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        wait("the profile lock", lambda: os.path.lexists(lock))
        time.sleep(3)
        assert browser.poll() is None, "the browser did not stay running"
        assert refused(directory), "cleanup removed a running preview"
        assert directory.is_dir() and os.path.lexists(lock)
        print("PASS cleanup refuses a running preview")
    finally:
        browser.terminate()
        browser.wait(timeout=30)

    def removed():
        try:
            companion.cleanup(directory)
        except (ValueError, OSError):  # child processes may still be closing their files
            return False
        return True

    wait("cleanup after exit", removed)
    assert not directory.exists()
    print("PASS cleanup removes it once the browser has stopped")
    return 0


if __name__ == "__main__":
    sys.exit(main())

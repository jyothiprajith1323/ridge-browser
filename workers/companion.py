"""Start the Ridge companion preview in a new, disposable Chromium profile.

    python3 workers/companion.py --chromium /path/to/chromium      # new disposable directory
    python3 workers/companion.py --chromium PATH --reuse DIR       # relaunch the same preview
    python3 workers/companion.py --cleanup DIR                     # delete a preview directory

Only directories this program created (they carry a marker file) are reused or deleted. No
debugging port is opened, the sandbox is left on and no existing profile is touched.
Use synthetic data only.
"""
import argparse
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import tempfile

EXTENSION = Path(__file__).resolve().parents[1] / "apps" / "companion"
PREFIX = "ridge-companion-"
MARKER = ".ridge-companion"


def create(base=None):
    directory = Path(tempfile.mkdtemp(prefix=PREFIX, dir=base))
    (directory / MARKER).write_text("Disposable Ridge companion preview.\n")
    return directory


def owned(directory):
    """The directory, only if this program made it."""
    directory = Path(directory)
    redirected = directory.is_symlink() or (
        hasattr(directory, "is_junction") and directory.is_junction()
    )
    marker = directory / MARKER
    if (redirected or not directory.name.startswith(PREFIX)
            or not marker.is_file() or marker.is_symlink()):
        raise ValueError("not a Ridge companion directory, leaving it alone")
    return directory.resolve()


def command(binary, directory, offline=False, extra=()):
    binary = Path(binary)
    if not binary.is_absolute() or not binary.is_file():
        raise ValueError("supply an absolute path to Chromium or Chrome for Testing")
    args = [
        str(binary),
        f"--user-data-dir={owned(directory) / 'profile'}",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-sync",
        "--disable-background-networking",
        f"--load-extension={EXTENSION}",
        f"--disable-extensions-except={EXTENSION}",
    ]
    if offline:
        # A proxy that does not exist: the preview needs no network at all.
        args.append("--proxy-server=127.0.0.1:9")
    # A blank first tab: Chromium's own start page would contact the network, and an extension
    # URL given here is blocked before the extension has loaded. The companion opens its page.
    return args + list(extra) + ["about:blank"]


def running(profile):
    """Whether a browser still holds the profile. A lock left by a crash does not count."""
    if os.name == "nt":
        # Chromium keeps this file open for as long as it runs, so it cannot be removed then.
        try:
            (profile / "lockfile").unlink(missing_ok=True)
        except PermissionError:
            return True
        return False
    lock = profile / "SingletonLock"
    if not os.path.lexists(lock):
        return False
    try:
        host, pid = os.readlink(lock).rsplit("-", 1)
        if host != socket.gethostname():
            return True
        os.kill(int(pid), 0)
    except ProcessLookupError:
        return False
    except (OSError, ValueError):
        return True  # cannot tell, so leave it alone
    return True


def refresh(directory):
    """Make Chromium read the extension's background script again.

    It keeps a cached copy, so after the checkout is updated a reused preview would run the old
    script against the new pages. Only the script cache is removed: notes, links and other
    extension data are stored elsewhere.
    """
    profile = owned(directory) / "profile"
    if not running(profile):
        shutil.rmtree(profile / "Default" / "Service Worker", ignore_errors=True)


def cleanup(directory):
    directory = owned(directory)
    if running(directory / "profile"):
        raise ValueError("the preview browser still seems to be running")
    # The marker goes last, and comes back if the directory cannot be removed: a browser's child
    # processes can still write for a moment after it exits, and a removal that stops part way
    # must leave a directory that a later cleanup still recognises as its own.
    marker = directory / MARKER
    for entry in directory.iterdir():
        if entry.name == MARKER:
            continue
        if entry.is_dir() and not entry.is_symlink():
            shutil.rmtree(entry)
        else:
            entry.unlink()
    text = marker.read_text()
    marker.unlink()
    try:
        directory.rmdir()
    except OSError:
        marker.write_text(text)
        raise


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--chromium", type=Path, help="Chromium or Chrome for Testing executable")
    group = ap.add_mutually_exclusive_group()
    group.add_argument("--reuse", type=Path)
    group.add_argument("--cleanup", type=Path)
    ap.add_argument("--offline", action="store_true", help="block all network traffic")
    args = ap.parse_args(argv)
    try:
        if args.cleanup:
            cleanup(args.cleanup)
            print("Removed.")
            return 0
        if args.chromium is None:
            ap.error("--chromium is required to launch")
        if hasattr(os, "geteuid") and os.geteuid() == 0:
            raise ValueError("refusing to run a browser as root")
        directory = owned(args.reuse) if args.reuse else create()
        refresh(directory)
        line = command(args.chromium.resolve(), directory, args.offline)
    except ValueError as error:
        print(f"companion: {error}", file=sys.stderr)
        return 2
    print("Synthetic developer preview. Do not enter real data.")
    print(f"Preview directory: {directory}")
    print(f"  relaunch: python3 workers/companion.py --chromium PATH --reuse '{directory}'")
    print(f"  delete:   python3 workers/companion.py --cleanup '{directory}'", flush=True)
    return subprocess.call(line)


if __name__ == "__main__":
    sys.exit(main())

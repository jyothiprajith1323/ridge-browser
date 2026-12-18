"""Launch a Chromium preview without a debugger or a connection to daily profiles."""
import argparse
import os
from pathlib import Path
import subprocess
import sys

HOME_PAGE = Path(__file__).resolve().parents[1] / "apps" / "dashboard" / "index.html"
PROFILES = ("development", "research", "testing")


def command(binary, profile, base):
    if profile not in PROFILES:
        raise ValueError("unknown preview profile")
    if not binary.is_absolute() or not binary.is_file():
        raise ValueError("supply an absolute path to an installed Chromium binary")
    # Deliberately do not accept an arbitrary user-data-dir or browser switches.
    root = base / "ridge-preview" / "profiles"
    directory = root / profile
    for path in (root.parent, root, directory):
        if path.is_symlink() or (hasattr(path, "is_junction") and path.is_junction()):
            raise ValueError("refusing redirected profile directory")
        path.mkdir(mode=0o700, parents=True, exist_ok=True)
    return [
        str(binary), f"--user-data-dir={directory}", "--no-first-run",
        "--no-default-browser-check", HOME_PAGE.as_uri()
    ]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--profile", choices=PROFILES, default=PROFILES[0])
    parser.add_argument("--chromium", type=Path, help="Trusted full Chromium executable")
    args = parser.parse_args()
    if not HOME_PAGE.is_file():
        parser.error("keep apps/dashboard next to the workers directory")
    base = Path(os.environ["LOCALAPPDATA"]) if sys.platform == "win32" else Path.home() / ".local/share"
    binary = args.chromium
    if binary is None:
        from playwright.sync_api import sync_playwright
        with sync_playwright() as p:
            binary = Path(p.chromium.executable_path)
    if not binary.is_file():
        parser.error("install the full Chromium runtime or specify --chromium")
    print("Research preview. Use synthetic data only. No automated browser updates.")
    return subprocess.call(command(binary, args.profile, base))


if __name__ == "__main__":
    sys.exit(main())

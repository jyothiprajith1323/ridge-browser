"""Run the Rust tests and fail if an expected case did not run and pass.

A green `cargo test` can hide a test that was compiled out on one platform. This script
compares what actually ran against a checked-in list for the platform and configuration, and
prints per-binary counts so a reviewer can see them in the CI log.

    python scripts/check_expected_tests.py linux [--release] [--features NAME]
    python scripts/check_expected_tests.py windows-review --features windows-review
    python scripts/check_expected_tests.py windows-default
    python scripts/check_expected_tests.py linux-desk [--release] --package ridge-desk
    python scripts/check_expected_tests.py linux --record      # print the observed list

Lists live in tests/expected/NAME.txt as `binary::test_name`, one per line.
"""
import argparse
import collections
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
RUNNING = re.compile(r"^\s*Running (?:unittests (?P<unit>\S+)|(?P<test>tests[\\/]\S+?)\.rs) \((?P<exe>[^)]*)\)")
DOCTEST = re.compile(r"^\s*Doc-tests (?P<crate>\S+)")
CASE = re.compile(r"^test (?P<name>.+?) \.\.\. (?P<result>ok|FAILED|ignored.*)$")


def binary_name(match):
    if match.group("test"):
        return re.split(r"[\\/]", match.group("test"))[-1]
    exe = re.split(r"[\\/]", match.group("exe"))[-1].lower()
    crate = "winpipe" if "ridge_winpipe" in exe or "ridge-winpipe" in exe else "lib"
    return "main" if match.group("unit").endswith("main.rs") else crate


def run_tests(release, features, package):
    # Without --package, Cargo's default members run: the core, not the desktop crate.
    cmd = ["cargo", "test", "--locked", "--offline"]
    if package:
        cmd += ["--package", package]
    if release:
        cmd.append("--release")
    if features:
        cmd += ["--features", features]
    print("+", " ".join(cmd), flush=True)
    done = subprocess.run(cmd, cwd=ROOT, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    sys.stdout.write(done.stdout)
    return done.returncode, done.stdout


def normalize(name):
    """Doc-test names carry a path separator and a line number that differ per platform."""
    return re.sub(r" \(line \d+\)", "", name.replace("\\", "/"))


def parse(output):
    seen = {}
    current = "?"
    for line in output.splitlines():
        if m := RUNNING.match(line):
            current = binary_name(m)
        elif DOCTEST.match(line):
            current = "doc"
        elif m := CASE.match(line.strip()):
            seen[f"{current}::{normalize(m.group('name'))}"] = m.group("result")
    return seen


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("expected")
    ap.add_argument("--release", action="store_true")
    ap.add_argument("--features", default="")
    ap.add_argument("--package", default="")
    ap.add_argument("--record", action="store_true")
    args = ap.parse_args()
    code, output = run_tests(args.release, args.features, args.package)
    seen = parse(output)
    if args.record:
        print("\n".join(sorted(seen)))
        return code
    expected = [
        line.strip()
        for line in (ROOT / "tests" / "expected" / f"{args.expected}.txt").read_text().splitlines()
        if line.strip() and not line.startswith("#")
    ]
    expected = list(dict.fromkeys(expected))  # doc-test names can normalize to the same name
    problems = []
    if code != 0:
        problems.append(f"cargo test exited with {code}")
    for case in expected:
        result = seen.get(case)
        if result is None:
            problems.append(f"MISSING  {case}")
        elif result != "ok":
            problems.append(f"{result.upper():8} {case}")
    for case in sorted(set(seen) - set(expected)):
        problems.append(f"UNLISTED {case} (add it to tests/expected/{args.expected}.txt)")
    counts = collections.Counter(case.split("::")[0] for case in seen if seen[case] == "ok")
    mode = "release" if args.release else "debug"
    print(f"\n== {args.expected} ({mode}): {sum(counts.values())} passed, {len(expected)} expected")
    for name, n in sorted(counts.items()):
        print(f"   {name:20} {n}")
    if problems:
        print("\nFAIL: expected test coverage does not match what ran:")
        print("\n".join("  " + p for p in problems))
        return 1
    print("OK: every expected case ran and passed")
    return 0


if __name__ == "__main__":
    sys.exit(main())

"""Create a disposable, synthetic database for the desktop windows.

    python3 scripts/desk_fixture.py NEW_DIRECTORY [--ridge PATH] [--queued N]

The directory must not exist. It is created private, holds `demo.db`, and is yours to delete.
Every job is synthetic and is made with the ordinary `ridge` commands. The completed jobs come
from the legacy simulation, so their history shows no human review.
"""
import argparse
import pathlib
import subprocess
import sys
import time

ROOT = pathlib.Path(__file__).resolve().parents[1]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("directory", type=pathlib.Path)
    ap.add_argument("--ridge", type=pathlib.Path, default=ROOT / "target" / "release" / "ridge")
    ap.add_argument("--queued", type=int, default=2, help="extra queued jobs, for paging")
    args = ap.parse_args()
    ridge = str(args.ridge.resolve())
    args.directory.mkdir(mode=0o700)
    db = str(args.directory.resolve() / "demo.db")

    def run(*command):
        done = subprocess.run([ridge, *command], capture_output=True, text=True, check=True)
        return done.stdout.strip()

    run("store", db, "init")
    run("job", db, "demo")
    run("job", db, "demo")
    run("job", db, "cancel", run("job", db, "new"))
    # An interrupted job: a worker we start, then stop, whose short lease then lapses.
    job = run("job", db, "new")
    worker = subprocess.Popen(
        [ridge, "job", db, "run", job, "--await-approval", "--lease", "1"],
        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True,
    )
    try:
        worker.stdout.readline()
    finally:
        worker.kill()
        worker.wait()
    time.sleep(1.3)
    run("job", db, "reconcile")
    for _ in range(max(args.queued, 0)):
        run("job", db, "new")
    print(db)


if __name__ == "__main__":
    sys.exit(main())

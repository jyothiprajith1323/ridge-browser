#!/usr/bin/env bash
# Builds the input folder for ridge-live.wsb from one commit, on Linux with the .NET 10 SDK.
#
#   apps/native-shell/scripts/sandbox/prepare-input.sh <commit> <output-folder>
#
# The commit is exported to a temporary folder and published there, so the checkout and its lock
# files are not touched. A self-contained win-x64 publish needs the runtime packs, which the locked
# restore does not list; this publish therefore restores without the lock (recorded in SOURCE.txt).
# Portable PowerShell 7 and the optional WebView2 offline installer are not downloaded here: add
# them by hand from their official pages, as docs/windows-sandbox.md describes.
set -euo pipefail
commit=${1:?commit}; out=${2:?output folder}
[ ! -e "$out" ] || { echo "the output folder must not exist yet" >&2; exit 1; }
repo=$(git rev-parse --show-toplevel)
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
git -C "$repo" archive "$commit" apps/native-shell | tar -x -C "$work"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
mkdir -p "$out/bin"
pairs=(Preflight:src/Ridge.Preflight Shell:src/Ridge.Shell Live:live/Ridge.Shell.Live)
# Older commits, such as a baseline, do not have the measurement program.
if [ -d "$work/apps/native-shell/bench/Ridge.Shell.Bench" ]; then pairs+=(Bench:bench/Ridge.Shell.Bench); fi
for pair in "${pairs[@]}"; do
  dotnet publish "$work/apps/native-shell/${pair#*:}" -c Release -r win-x64 --self-contained \
    -p:RestoreLockedMode=false -m:2 -o "$out/bin/${pair%%:*}" >/dev/null
done
cp -r "$work/apps/native-shell" "$out/native-shell"
run="$work/apps/native-shell/scripts/sandbox/sandbox-run.ps1"
[ ! -f "$run" ] || cp "$run" "$out/"   # older commits, such as a baseline, do not have it
mkdir -p "$out/pwsh" "$out/webview2"
{
  echo "commit $(git -C "$repo" rev-parse "$commit")"
  echo "sdk $(dotnet --version)"
  echo "publish: Release, win-x64, self-contained, restore without lock file"
  # The .exe files are the same native launcher in every build; the code is in the Ridge DLLs.
  (cd "$out/bin" && sha256sum */Ridge.*.dll)
} > "$out/SOURCE.txt"
echo "prepared $out"

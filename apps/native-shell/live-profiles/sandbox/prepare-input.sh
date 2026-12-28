#!/usr/bin/env bash
# Builds the input folder for ridge-profiles.wsb from one commit, on Linux with the .NET 10 SDK.
#
#   apps/native-shell/live-profiles/sandbox/prepare-input.sh <commit> <output-folder>
#
# Works like scripts/sandbox/prepare-input.sh: the commit is exported and published in a temporary
# folder, so the checkout and its lock files are not touched, and nothing is downloaded but the runtime
# packs. Add by hand: the official offline Evergreen installer, into <output-folder>/webview2/.
set -euo pipefail
commit=${1:?commit}; out=${2:?output folder}
[ ! -e "$out" ] || { echo "the output folder must not exist yet" >&2; exit 1; }
repo=$(git rev-parse --show-toplevel)
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
git -C "$repo" archive "$commit" apps/native-shell | tar -x -C "$work"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
cd "$work/apps/native-shell"   # where global.json pins the SDK
out=$(realpath -m -- "$OLDPWD/$out") && [ "${2:0:1}" != / ] || out=$2
mkdir -p "$out/bin" "$out/webview2"
for pair in Preflight:src/Ridge.Preflight Profiles:live-profiles/Ridge.Profiles.Live; do
  dotnet publish "${pair#*:}" -c Release -r win-x64 --self-contained --disable-build-servers \
    -p:RestoreLockedMode=false -m:2 -o "$out/bin/${pair%%:*}" >/dev/null
done
cp live-profiles/sandbox/sandbox-run-profiles.ps1 "$out/"
{
  echo "commit $(git -C "$repo" rev-parse "$commit")"
  echo "sdk $(dotnet --version)"
  echo "publish: Release, win-x64, self-contained, restore without lock file"
  (cd "$out/bin" && sha256sum */Ridge.*.dll)
} > "$out/SOURCE.txt"
echo "prepared $out"

#!/usr/bin/env bash
# Builds the release zips into dist/. Works on Windows (Git Bash), macOS and Linux with the .NET 10 SDK.
#   PCVitals-<v>-win-x64.zip     self-contained single exe, nothing else to install (x64 PCs)
#   PCVitals-<v>-win-arm64.zip   the same for Arm PCs (Snapdragon)
#   PCVitals-<v>-win-x64-small.zip  a ~2 MB exe that needs the .NET 10 Desktop Runtime installed
set -euo pipefail
cd "$(dirname "$0")/.."
version=$(tr -d '[:space:]' < ../VERSION)   # one version for the Mac and Windows apps
dotnet=${DOTNET:-dotnet}
rm -rf dist build/publish
mkdir -p dist

# Locked mode: restore only what packages.lock.json pins (versions and content hashes) and fail on any drift.
# `dotnet publish` has no --locked-mode switch, so its implicit restore gets RestoreLockedMode=true instead.
"$dotnet" restore src/PCVitals/PCVitals.csproj --locked-mode --nologo

zipdir() { # <folder> <zip>: zip on macOS/Linux, 7-Zip on GitHub's Windows runners
  local target="$PWD/$2"
  rm -f "$1"/*.pdb
  if command -v zip >/dev/null; then (cd "$1" && zip -qrX "$target" .)
  else (cd "$1" && 7z a -tzip -bso0 "$target" ./*); fi
}

publish() { # <rid> <self-contained> <name>
  local out="build/publish/$3"
  "$dotnet" publish src/PCVitals/PCVitals.csproj -c Release -r "$1" --self-contained "$2" \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile="$2" \
    -p:DebugType=embedded -p:ContinuousIntegrationBuild=true -p:RestoreLockedMode=true -o "$out" --nologo
  cp README.md ../LICENSE THIRD-PARTY-NOTICES.md "$out/"
  zipdir "$out" "dist/PCVitals-$version-$3.zip"
}

publish win-x64 true win-x64
publish win-arm64 true win-arm64
publish win-x64 false win-x64-small
ls -la dist

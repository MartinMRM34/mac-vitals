#!/usr/bin/env bash
# Rebuilds src/PCVitals/PCVitals.ico from scripts/icon/orb.html with headless Chrome (run on macOS).
set -euo pipefail
cd "$(dirname "$0")/.."
chrome="/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
out=$(mktemp -d)
for s in 16 20 24 32 40 48 64 256; do
  "$chrome" --headless=new --disable-gpu --hide-scrollbars --default-background-color=00000000 \
    --window-size=$s,$s --screenshot="$out/$s.png" "file://$PWD/scripts/icon/orb.html?s=$s" >/dev/null 2>&1
done
python3 - "$out" src/PCVitals/PCVitals.ico <<'PY'
import struct, sys, os
folder, target = sys.argv[1], sys.argv[2]
sizes = [16, 20, 24, 32, 40, 48, 64, 256]
blobs = [open(os.path.join(folder, f"{s}.png"), "rb").read() for s in sizes]
header = struct.pack("<HHH", 0, 1, len(sizes))
offset = 6 + 16 * len(sizes)
entries = b""
for s, b in zip(sizes, blobs):
    entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(b), offset)
    offset += len(b)
open(target, "wb").write(header + entries + b"".join(blobs))
PY
rm -rf "$out"
echo "wrote src/PCVitals/PCVitals.ico"

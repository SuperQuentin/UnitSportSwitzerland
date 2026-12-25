#!/usr/bin/env python3
"""Import settings of the realistic styles' packed materials (#2729): VRAM-compressed with mipmaps, and nothing left for the
editor to detect. A headless import writes Godot's defaults (lossless, no mipmaps), so this runs after the first one."""
import pathlib, sys

WANT = {
    "compress/mode": "2",             # VRAM compressed
    "compress/high_quality": "true",  # BC7: BC1 breaks a normal and a height into blocks
    "compress/normal_map": "2",       # never: _nr carries roughness in blue, _ah a colour
    "mipmaps/generate": "true",
    "process/fix_alpha_border": "false",  # alpha is a height, not a cut-out
    "detect_3d/compress_to": "0",
}

changed = 0
for path in pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else "assets/realistic/materials").glob("*.import"):
    old = path.read_text(encoding="utf8")
    lines = [f"{k}={WANT[k]}" if (k := line.split("=")[0]) in WANT else line for line in old.split("\n")]
    if (new := "\n".join(lines)) != old:
        path.write_text(new, encoding="utf8", newline="\n")
        changed += 1
print(f"{changed} import settings changed")

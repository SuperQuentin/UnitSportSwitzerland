#!/usr/bin/env bash
# Installs what tracking a performance from a video needs (#3000, docs/notes/concert/video-track.md) into the game's user data
# (user://tracker): a Python of its own with MediaPipe, OpenCV, numpy and Pillow, about 1 GB, and the three MediaPipe models (21 MB, ~/.cache/refsheet).
# Run it as the user the server runs as, with the tracker's scripts beside this file, in tools/ or in a release's bin/. Safe to run again.
# Usage: tools/deploy/get-video-tracker.sh [user data dir]   (default: this OS's Godot app_userdata)
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
data=${1:-}
if [ -z "$data" ]; then
  if [ "$(uname)" = Darwin ]; then data="$HOME/Library/Application Support/Godot/app_userdata/UnitSportSwitzerland"
  else data="${XDG_DATA_HOME:-$HOME/.local/share}/godot/app_userdata/UnitSportSwitzerland"; fi
fi
script=
for d in "$here" "$here/.." "$here/bin"; do [ -f "$d/video-track.py" ] && { script="$d/video-track.py"; break; }; done
[ -n "$script" ] || { echo "video tracker: FAIL no video-track.py beside this script" >&2; exit 1; }

py="$data/tracker/bin/python"
[ -x "$py" ] || python3 -m venv "$data/tracker"
if "$py" -c "import mediapipe, cv2, numpy, PIL" 2>/dev/null; then echo "video tracker: OK $data/tracker"
else
  "$py" -m pip install -q --disable-pip-version-check mediapipe opencv-contrib-python numpy pillow
  "$py" -c "import mediapipe, cv2, numpy, PIL"
  echo "video tracker: INSTALLED $data/tracker"
fi
PYTHONDONTWRITEBYTECODE=1 "$py" "$script" --get-models

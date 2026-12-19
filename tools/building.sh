#!/usr/bin/env bash
# One building's custom interior (#2486, docs/notes/tools/custom-interiors.md), on the game's own tiles:
#   tools/building.sh lookup <egid, 0 = the one at the point> <e> <n>    the building as JSON: frame, size, footprint in the layout's frame
#   tools/building.sh check <file>                                       a layout file against the real footprint (custom rules); exit 0 fine, 1 problems, 2 usage
#   tools/building.sh edit <egid> <e> <n>                                the local editor (no login, loopback only); prints the page's URL
#   tools/building.sh door <egid> <e> <n>                                where the street door is, in the layout's frame (the game's, with its streets; needs godot: $GODOT, else PATH)
# Tiles: LAYOUTS_CHUNKS, else terrain_chunks of this checkout or of the main one when it holds .bldg files. Folder written by the editor:
# LAYOUTS_CUSTOM (default assets/custom_interiors). LAYOUTS_PORT for the editor (default 5080). Git Bash on Windows, or Linux.
set -uo pipefail
cd "$(dirname "$0")/.."
usage() { sed -n '2,6p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }
[ $# -ge 1 ] || usage
if [ -z "${LAYOUTS_CHUNKS:-}" ]; then
  main=$(cd "$(git rev-parse --git-common-dir)/.." 2>/dev/null && pwd)
  for d in terrain_chunks "${main:-.}/terrain_chunks"; do
    if [ -d "$d" ] && [ -n "$(find "$d" -maxdepth 1 -name '*.bldg' -print -quit 2>/dev/null)" ]; then LAYOUTS_CHUNKS=$d; break; fi
  done
fi
[ -n "${LAYOUTS_CHUNKS:-}" ] || { echo "building.sh: no building tiles (*.bldg) in terrain_chunks here or in the main checkout: set LAYOUTS_CHUNKS to the tile folder" >&2; exit 2; }
export LAYOUTS_CHUNKS
export LAYOUTS_CUSTOM=${LAYOUTS_CUSTOM:-assets/custom_interiors}
if [ "$1" = door ]; then
  [[ ${2:-} =~ ^[1-9][0-9]*$ ]] || { echo "building.sh: door needs the building's own EGID (lookup prints it), not 0" >&2; exit 2; }
  [ $# -eq 4 ] || usage
  [[ $2 =~ ^[0-9]+$ && $3 =~ ^[0-9]+(\.[0-9]+)?$ && $4 =~ ^[0-9]+(\.[0-9]+)?$ ]] || { echo "building.sh: egid, e and n are plain numbers (LV95, '.' as the decimal mark)" >&2; exit 2; }
  exec "${GODOT:-godot}" --headless --path . -- --houselayoutcheck "door:$2,$3,$4" --chunks "$LAYOUTS_CHUNKS"
fi
mkdir -p test_output
dotnet build tools/LayoutService -v q -nologo >test_output/building-build.log 2>&1 || { cat test_output/building-build.log >&2; echo "building.sh: build failed" >&2; exit 2; }
DLL=tools/LayoutService/bin/Debug/net8.0/LayoutService.dll
cmd=$1; shift
case "$cmd" in
  lookup) [ $# -eq 3 ] || usage; exec dotnet "$DLL" --lookup "$@" ;;
  check) [ $# -eq 1 ] || usage; exec dotnet "$DLL" --check "$@" ;;
  edit)
    [ $# -eq 3 ] || usage
    [[ $1 =~ ^[0-9]+$ && $2 =~ ^[0-9]+(\.[0-9]+)?$ && $3 =~ ^[0-9]+(\.[0-9]+)?$ ]] || { echo "building.sh: egid, e and n are plain numbers (LV95, '.' as the decimal mark)" >&2; exit 2; }
    PORT=${LAYOUTS_PORT:-5080}
    export LAYOUTS_LOCAL=1 LAYOUTS_WEB=tools/deploy/web LAYOUTS_URLS=http://127.0.0.1:$PORT LAYOUTS_DATA=${LAYOUTS_DATA:-test_output/layouts-local}
    echo "Local editor, saving to $LAYOUTS_CUSTOM. Open: http://127.0.0.1:$PORT/houses.html#egid=$1&e=$2&n=$3   (Ctrl+C stops it)"
    exec dotnet "$DLL" ;;
  *) usage ;;
esac

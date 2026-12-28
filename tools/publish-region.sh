#!/usr/bin/env bash
# Publishes a built cube region beside a leaf folder (#2236, Ontario P7c): REGION (a --cube-out folder: .cubl bundles,
# cube_manifest.json, its region files) is copied whole into LEAF_ROOT/regions/NAME, where the game, the server and
# tools/deploy-linux.sh read it beside the leaf folder's own leaves. Notes: docs/notes/tools/region-publish.md.
#
#   tools/publish-region.sh REGION LEAF_ROOT NAME --dry-run              checks and says what it would do
#   tools/publish-region.sh REGION LEAF_ROOT NAME --owner-said-yes       does it
#   tools/publish-region.sh --undo LEAF_ROOT NAME --dry-run|--owner-said-yes   the way back
#   e.g. tools/publish-region.sh E:/UnitSportSwitzerland/scratch/london D:/UnitSportSwitzerland/terrain_chunks_cube london
#
# LEAF_ROOT is the game's leaf folder: the chunk folder's _cube sibling (terrain_chunks_cube), created if absent. Checks
# first, changes nothing on a failure: the manifest, the bundles, no bundle shared with the leaf folder or another region
# (their keys would hide each other's). Then copies into regions/NAME.incoming, compares every file's size and SHA-256,
# and swaps: an earlier regions/NAME is kept as regions/NAME.pre-<stamp> (a name with a dot is never read as a region;
# delete it once the new one is checked). Without --owner-said-yes it changes nothing (#3187): the published map is the owner's own.
# --undo puts the newest NAME.pre-<stamp> back, or none when there was none; what it takes out stays beside it as NAME.undone-<stamp>.
# Neither deletes anything a game could read.
set -euo pipefail
USAGE="usage: tools/publish-region.sh REGION LEAF_ROOT NAME --dry-run|--owner-said-yes   or   --undo LEAF_ROOT NAME --dry-run|--owner-said-yes"
if [ "${1:-}" = --undo ]; then
  ROOT=${2:?$USAGE}; ROOT=${ROOT%/}; NAME=${3:?$USAGE}
  [[ $NAME =~ ^[a-z0-9][a-z0-9_-]*$ ]] || { echo "[publish] FAILED: NAME must be a plain lower-case word: '$NAME'" >&2; exit 1; }
  DEST=$ROOT/regions/$NAME
  [ -d "$DEST" ] || { echo "[publish] FAILED: $NAME is not published in $ROOT/regions" >&2; exit 1; }
  old=$(ls -d "$DEST".pre-* 2>/dev/null | sort | tail -1 || true); aside=$DEST.undone-$(date +%Y%m%d-%H%M%S)
  back="nothing was published before it"; [ -n "$old" ] && back="$(basename "$old") comes back"
  echo "[publish] undo: $DEST goes aside as $(basename "$aside"); $back"
  case ${4:-} in
    --owner-said-yes) ;;
    --dry-run) echo "[publish] dry run: nothing changed"; exit 0 ;;
    *) echo "[publish] nothing changed: the published map is the owner's; run it with --owner-said-yes once they have said so" >&2; exit 3 ;;
  esac
  mv "$DEST" "$aside"
  if [ -n "$old" ]; then mv "$old" "$DEST" || { mv "$aside" "$DEST"; echo "[publish] FAILED: could not put $old back; as before" >&2; exit 1; }; fi
  echo "[publish] undone; the game reads it at its next start, a server once restarted"
  exit 0
fi
REGION=${1:?$USAGE}
ROOT=${2:?$USAGE}
NAME=${3:?$USAGE}
DRY=0 YES=0
case ${4:-} in --dry-run) DRY=1 ;; --owner-said-yes) YES=1 ;; '') ;; *) echo "$USAGE" >&2; exit 2 ;; esac
REGION=${REGION%/}; ROOT=${ROOT%/}
die() { echo "[publish] FAILED: $*" >&2; exit 1; }
human() { awk -v b="$1" 'BEGIN { split("B KB MB GB TB", u); i = 1; while (b >= 1024 && i < 5) { b /= 1024; i++ } printf (i == 1 ? "%d %s" : "%.1f %s"), b, u[i] }'; }

[[ $NAME =~ ^[a-z0-9][a-z0-9_-]*$ ]] || die "NAME must be a plain lower-case word (letters, digits, - and _): '$NAME'"
[ -d "$REGION" ] || die "no region folder $REGION"
[ -f "$REGION/cube_manifest.json" ] || die "no $REGION/cube_manifest.json: not a finished --cube-out region"
shopt -s nullglob
bundles=("$REGION"/*.cubl)
[ ${#bundles[@]} -gt 0 ] || die "no .cubl bundles in $REGION"
[ -d "$REGION/regions" ] && die "$REGION holds regions of its own: publish each separately"
DEST=$ROOT/regions/$NAME

# no bundle in two places: the leaf folder's own and every other region's (the one replaced aside)
clash=()
for b in "${bundles[@]}"; do
  f=$(basename "$b")
  [ -e "$ROOT/$f" ] && clash+=("$f (the leaf folder's own)")
  for other in "$ROOT"/regions/*/; do
    o=$(basename "$other"); [ "$o" = "$NAME" ] && continue; [[ $o == *.* ]] && continue
    [ -e "$other$f" ] && clash+=("$f (region $o)")
  done
done
[ ${#clash[@]} -eq 0 ] || die "bundles already published elsewhere: ${clash[*]}"

# what it holds: its size, the leaves in its manifest, the rules profiles, the region files
total=$(find "$REGION" -maxdepth 1 -type f -printf '%s\n' | awk '{t+=$1} END{printf "%d", t}')
cubl=$(find "$REGION" -maxdepth 1 -type f -name '*.cubl' -printf '%s\n' | awk '{t+=$1} END{printf "%d", t}')
leaves=$(grep -o '"F[0-9]*/L14/[0-9]*_[0-9]*"' "$REGION/cube_manifest.json" | sort -u | wc -l | tr -d ' ')
profiles=$(tr -d '\n\r ' < "$REGION/cube_manifest.json" | grep -o '"profiles":\[[^]]*\]' | head -1 || true)
echo "[publish] $REGION -> $DEST"
echo "[publish]   ${#bundles[@]} bundles, $(human "$cubl"); $leaves leaves in its manifest; ${profiles:-no profiles listed}"
echo "[publish]   region files: $(find "$REGION" -maxdepth 1 -type f ! -name '*.cubl' -printf '%f (%s B) ' )"
echo "[publish]   in all $(human "$total")"
if [ -d "$DEST" ]; then
  old=$(find "$DEST" -maxdepth 1 -type f -printf '%s\n' | awk '{t+=$1} END{printf "%d", t}')
  echo "[publish]   replaces the published $NAME ($(human "$old")), kept beside it as $NAME.pre-<stamp>"
fi
near=$ROOT; while [ ! -d "$near" ]; do near=$(dirname "$near"); done
free=$(($(df -Pk "$near" | awk 'END{print $4}') * 1024))
[ "$free" -gt $((total + 5 * 1024 ** 3)) ] || die "$(human "$free") free on the target's disk: the copy and 5 GB are not"
if [ $DRY = 1 ]; then echo "[publish] dry run: nothing copied"; exit 0; fi
if [ $YES = 0 ]; then echo "[publish] nothing copied: the published map is the owner's; run it with --owner-said-yes once they have said so" >&2; exit 3; fi

mkdir -p "$ROOT/regions"
IN=$ROOT/regions/$NAME.incoming
rm -rf "$IN"; mkdir "$IN"
cp -p "$REGION"/* "$IN"/ 2>/dev/null || true
rm -rf "$IN/regions"
# every file the same as the source: size and SHA-256
bad=0
for f in "$REGION"/*; do
  [ -f "$f" ] || continue
  n=$(basename "$f")
  if [ ! -f "$IN/$n" ] || [ "$(sha256sum < "$f")" != "$(sha256sum < "$IN/$n")" ]; then echo "[publish]   differs: $n" >&2; bad=1; fi
done
[ $bad = 0 ] || { rm -rf "$IN"; die "the copy differs from the source; nothing published"; }
if [ -d "$DEST" ]; then mv "$DEST" "$ROOT/regions/$NAME.pre-$(date +%Y%m%d-%H%M%S)"; fi
mv "$IN" "$DEST"
echo "[publish] published: $DEST ($(human "$total"), every file's SHA-256 checked)"
echo "[publish] the way back: tools/publish-region.sh --undo $ROOT $NAME --owner-said-yes"
echo "[publish] the game reads it at its next start; an earth server too (restart it), and its clients stream the leaves"

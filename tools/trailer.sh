#!/usr/bin/env bash
# The trailer (#706): preview its shots, frame them, or film the whole thing and cut it on its
# song. One game launch per run; the director stages each shot. The films: FILM=story (default,
# docs/trailer/script.md, StoryScript.cs), FILM=showcase (docs/trailer/storyboard.md,
# TrailerScript.cs), FILM=drognens (the music clip, docs/trailer/drognens.md, DrognensScript.cs),
# FILM=fondue ("The Stolen Fondue", docs/trailer/fondue.md, FondueScript.cs, #864),
# FILM=tourist ("The Alien Tourist", docs/trailer/tourist.md, TouristScript.cs, #865) and
# FILM=invasion ("Invasion, Swiss Style", docs/trailer/invasion.md, InvasionScript.cs, #866) and
# FILM=workshop (the explainer studio, docs/trailer/workshop.md, #3123: vertical 1080x1920, no music, its host's voice
# recorded by `voice`, nothing downloaded), FILM=solar (its episode 1, "Solar panels, and you still pay for power?",
# SolarScript.cs; the same studio and voice),
# FILM=london (London, Ontario on its cube leaves, docs/trailer/london.md, LondonScript.cs, #2294: under
# --frame earth on LEAVES, the region folder, with CHUNKS an empty folder beside a cube_global junction;
# defaults: the published region D:/UnitSportSwitzerland/terrain_chunks_cube/regions/london, what players get,
# and E:/UnitSportSwitzerland/ontario/terrain_chunks).
#
# SCRIPT=<file.json> instead of FILM (#3571, docs/notes/trailer/film-scripts.md): an explainer described as data, filmed like
# the Workshop's episodes (the film's name is the script's); a script that does not check prints its problems and fails.
#
#   tools/trailer.sh preview [shots]   play in a window, each shot with its part of the song
#   tools/trailer.sh stills  [shots]   first, middle and last frame of each shot as PNGs (at --fixed-fps 30, as render)
#   tools/trailer.sh render  [shots]   film the shots (1920x1080, 30 fps, frame-exact) and cut them
#                                      on the song, as the film's next version; a few shots are
#                                      filmed again and cut with the last version's others
#   tools/trailer.sh cut               cut the newest version again (after replacing a shot by hand,
#                                      or after new translations)
#   tools/trailer.sh lines             add the film's English lines (captions, bubbles, chat) to its
#                                      translations, docs/trailer/<film>.subtitles.json, and say
#                                      what each language lacks
#   tools/trailer.sh voice             record the film's spoken lines (Supertonic 3, installed by hand:
#                                      tools/trailer-voice.py) into <trailers>/<film>/voice/; renders and
#                                      stills then draw the lips from the recording and the cut carries it
#
# Subtitles (#862): the director writes each filmed shot's English lines and their frames beside
# it (shotNN.cues.json); the cut writes <film>.<lang>.srt into the version folder for English and
# every language of docs/trailer/<film>.subtitles.json ({"id": {"en", "fr", "de", "it", "rm"}};
# a missing translation is English, with a warning) and muxes them into trailer.mp4 and
# trailer_share.mp4 as soft tracks (mov_text, language and title set, none on by default: the
# bubbles are burnt in, in English).
#
# Every render is a version of its own, never written over: <trailers>/<film>/v1, v2, ... each with
# trailer.mp4, trailer_share.mp4 (lighter, to send), its shots/, render.log and version.txt (when,
# which commit, which shots were filmed). <trailers> is the main checkout's test_output/trailer, so
# the films outlive the worktree they were made in. Stills are scratch, in this checkout's
# test_output/trailer/<film>/stills.
#
# shots: all (default), 5, 5-9 or 5,7,12 (shot numbers of the film).
# Env: GODOT (default godot), CHUNKS (terrain; default ./terrain_chunks, else where this checkout's
# or the main checkout's terrain_location.json points, else the main checkout's terrain_chunks; a
# fixture course as fixture:lake), ARGS (more game arguments, e.g. "--at E,N --trailer-allow-generated"),
# GODOT_ARGS (engine arguments, e.g. "--screen 1"), SIZE (default 1920x1080), LOG=1 prints every actor twice a second,
# TRAILERS (where the versions go), VERSION (which one `cut` cuts; default the newest),
# TRACKS=DIR every actor and staged object each frame of each shot to DIR/shotNN.tracks.csv
# (tools/trailer-drift.py compares two such dumps), RENDER (the render settings, below),
# VOICE_PYTHON (the voice engine's python, default ~/.cache/supertonic/venv; SUPERTONIC_MODEL its model),
# PINS=0 a run as before #924 (the user's own user://, the real date, no seeds pinned: a baseline only).
#
# Pinned renders (#924): every run plays in a fresh user:// of its own (test_output/trailer/<film>/profile:
# no settings, placed objects, structures, chunk cache or occasions.json of the player's), with the
# default settings and RENDER's on top; the film's date is the calendar (TrailerDirector.FilmDate),
# every shot's chance from (film, shot) seeds. Only the compiled shader caches are kept from run to
# run (they change no pixel). Each shot writes shotNN.pins.json beside it, and version.txt carries the
# run's pins: commit (+dirty), Godot, GPU, terrain fingerprint, date, occasions, styles, song, settings.
# The film's song (incompetech.com, CC BY 4.0: "Voxel Revolution" for the trailers, "I Got a Stick
# Feat James Gavins" for the clip, "Hep Cats" for the fondue film) is downloaded once into <trailers>/ (not committed). Needs ffmpeg
# on PATH (or bin/).
set -euo pipefail
cd "$(dirname "$0")/.."

mode=${1:-preview}
shots=${2:-all}
GODOT=${GODOT:-godot}
FILM=${FILM:-story}
# the explainer films (#3123, the Workshop): vertical, a silent clock for a song, a set under the ground and no terrain
explainer=
case $FILM in workshop|solar) explainer=1 ;; esac
[ -n "${SCRIPT:-}" ] && explainer=1
[ -n "$explainer" ] && SIZE=${SIZE:-1080x1920}
SIZE=${SIZE:-1920x1080}
main="$(git worktree list --porcelain | sed -n '1s/^worktree //p')"
TRAILERS=${TRAILERS:-$main/test_output/trailer}
# the chunks a terrain_location.json points at ({"chunks": "..."}), empty without one
located() {
  [ -f "$1" ] && sed -n 's/.*"chunks"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' "$1" | head -1
}
# London (#2294): its region's leaves under the Earth frame, the real sun on Toronto's day
film=()
if [ "$FILM" = london ]; then
  LEAVES=${LEAVES:-D:/UnitSportSwitzerland/terrain_chunks_cube/regions/london}
  CHUNKS=${CHUNKS:-E:/UnitSportSwitzerland/ontario/terrain_chunks}
  # a long stage timeout: the first shot builds the region's traffic and trees before its ground is idle
  film=(--frame earth --leaves "$LEAVES" --sun real --weather clear --trailer-stage-timeout 600)
fi
# the set stands under the ground, which must have streamed in (its coarse tiles fill the frame); slow on a loaded machine
[ -n "$explainer" ] && film=(--trailer-stage-timeout 600)
if [ -z "${CHUNKS:-}" ]; then
  if [ -f terrain_chunks/manifest.json ]; then CHUNKS=terrain_chunks
  elif [ -n "$(located terrain_location.json)" ]; then CHUNKS=$(located terrain_location.json)
  elif [ -n "$(located "$main/terrain_location.json")" ]; then CHUNKS=$(located "$main/terrain_location.json")
  else CHUNKS="$main/terrain_chunks"
  fi
fi
case $CHUNKS in
  fixture:*) ;;
  *) [ "$FILM" = london ] || [ -f "$CHUNKS/manifest.json" ] || echo "warning: no manifest.json in $CHUNKS: the director will find no real tiles" >&2 ;;
esac

# a script's film is named by the script, checked by the game before anything is made under that name
script=
scripted=()
if [ -n "${SCRIPT:-}" ]; then
  [ -f "$SCRIPT" ] || { echo "no script $SCRIPT" >&2; exit 2; }
  script=$(cd "$(dirname "$SCRIPT")" && pwd)/$(basename "$SCRIPT")
  command -v cygpath > /dev/null && script=$(cygpath -m "$script")
  scripted=(--trailer-script "$script" --chunks "$CHUNKS")
  checked=$("$GODOT" --headless --path . -- --trailer-script-check "$script" --chunks "$CHUNKS" 2>&1 || true)
  FILM=$(echo "$checked" | sed -n 's/^{"ok":true,"name":"\([a-z0-9-]*\)".*/\1/p' | head -1)
  if [ -z "$FILM" ]; then
    echo "$checked" | grep -E '^\{|\[script\]' >&2 || echo "$checked" | tail -20 >&2
    echo "[script] RESULT: FAILED"
    exit 1
  fi
fi
films=$TRAILERS/$FILM
scratch=test_output/trailer/$FILM
mkdir -p "$films" "$scratch"
case $FILM in
  drognens) title="I Got a Stick Feat James Gavins" ;;
  fondue) title="Hep Cats" ;;
  tourist) title="Mighty Like Us" ;;
  invasion) title="Space 1990" ;;
  workshop|solar) title="Workshop silence" ;;
  *) title="Voxel Revolution" ;;
esac
[ -n "$script" ] && title="Workshop silence"
song=$TRAILERS/$(echo "$title" | tr 'A-Z ' 'a-z_').mp3

[ "$FILM" = london ] && [ ! -f "$LEAVES/cube_manifest.json" ] && echo "warning: no cube_manifest.json in $LEAVES: no London leaves" >&2

# the song only for what plays or cuts it
if [ "$mode" != stills ] && [ "$mode" != lines ] && [ "$mode" != voice ] && [ ! -f "$song" ]; then
  if [ -n "$explainer" ]; then
    ffmpeg -y -loglevel error -f lavfi -i anullsrc=r=44100:cl=stereo -t 600 "$song"
  else
    curl -fsSL -o "$song" "https://incompetech.com/music/royalty-free/mp3-royaltyfree/${title// /%20}.mp3"
  fi
fi

log=()
[ "${LOG:-}" = 1 ] && log=(--trailer-log)
[ -n "${TRACKS:-}" ] && { mkdir -p "$TRACKS"; log+=(--trailer-tracks "$(cd "$TRACKS" && pwd)"); }

# the render profile (#924): a fresh user:// (see the top), RENDER's settings, the commit
PINS=${PINS:-1}
# a pinned run is a test run (test_window.cfg below): the test profile, with a player's settings laid on top wherever
# it thins the picture; walkers too (#2294: the profile has none since #2253, so a street was empty; 120 the player's)
RENDER=${RENDER:---rings 6 --detail high --horizon 150 --fog off --vsync off --render-scale 1 --aa fxaa --walkers 120}
dirty=$(git status --porcelain -- src tools | grep -q . && echo +dirty || true)
pins=(--trailer-commit "$(git rev-parse --short HEAD)$dirty" --trailer-song "$song")
envrun=()
if [ "$PINS" = 1 ]; then
  read -r -a render <<< "$RENDER"
  pins+=(${render[@]+"${render[@]}"})
  profile=$scratch/profile
  caches=$scratch/profile_caches
  rm -rf "$profile"
  mkdir -p "$profile" "$caches"
  profile=$(cd "$profile" && pwd)
  # where Godot puts user:// under that profile: APPDATA on Windows, XDG_DATA_HOME on Linux, HOME on macOS
  behind=
  case "$(uname -s)" in
    Darwin) envrun=(env HOME="$profile"); userdir="$profile/Library/Application Support/Godot/app_userdata/UnitSportSwitzerland" ;;
    MINGW*|MSYS*|CYGWIN*) envrun=(env APPDATA="$(cygpath -w "$profile")"); userdir="$profile/Godot/app_userdata/UnitSportSwitzerland"
      behind=$'window/size/mode.window_behind=1\n' ;; # starts minimized, shown behind the others (#2747, guard.sh)
    *) envrun=(env XDG_DATA_HOME="$profile"); userdir="$profile/godot/app_userdata/UnitSportSwitzerland" ;;
  esac
  mkdir -p "$userdir"
  # project.godot's settings override (#1378, as guard_quiet_godot): the window never takes focus or the pointer, no sound
  printf '[display]\n\nwindow/size/no_focus=true\n%s\n[audio]\n\ndriver/driver="Dummy"\n\n[unitsport]\n\ntest_window=true\n' "$behind" > "$userdir/test_window.cfg"
  for c in shader_cache vulkan; do [ -d "$caches/$c" ] && cp -R "$caches/$c" "$userdir/"; done
else
  pins+=(--trailer-unpinned)
fi
# after a pinned run: its compiled shaders kept for the next one
keep_caches() {
  [ "$PINS" = 1 ] || return 0
  for c in shader_cache vulkan; do
    [ -d "$userdir/$c" ] && { rm -rf "${caches:?}/$c"; cp -R "$userdir/$c" "$caches/"; }
  done
  return 0
}
# ARGS: more game arguments, split on spaces (ARGS="--at 2600000,1200000 --trailer-allow-generated")
extra=()
[ -n "${ARGS:-}" ] && read -r -a extra <<< "$ARGS"
# GODOT_ARGS: engine arguments, before the "--" (GODOT_ARGS="--screen 1")
engine=()
[ -n "${GODOT_ARGS:-}" ] && read -r -a engine <<< "$GODOT_ARGS"
game=(--chunks "$CHUNKS" --title "trailer $mode $shots" --trailer "$shots" --trailer-film "$FILM" --trailer-size "$SIZE" "${pins[@]}" ${film[@]+"${film[@]}"} ${log[@]+"${log[@]}"} ${extra[@]+"${extra[@]}"})
[ -n "$script" ] && game+=(--trailer-script "$script")
# the recorded voice (#3123), when `voice` has made one
[ -f "$films/voice/manifest.json" ] && game+=(--trailer-voice "$(cd "$films/voice" && pwd)")
# TEST_FRAME=earth|flat (#1710, as tools/test.sh passes it): the film in that frame
[ -n "${TEST_FRAME:-}" ] && game+=(--frame "$TEST_FRAME")

# the newest version's number, 0 when there is none yet
newest() {
  local n
  n=$(ls -d "$films"/v[0-9]* 2>/dev/null | sed 's#.*/v##' | sort -n | tail -1 || true)
  echo "${n:-0}"
}

# cuts version folder $1's shots on the song: trailer.mp4, and trailer_share.mp4 to send
cut_film() {
  local out=$1 first start
  ls "$out"/shots/shot*.mp4 > /dev/null
  # the song from where the first shot of the cut starts (the director writes shotNN.start)
  first=$(ls "$out"/shots/shot*.mp4 | head -1)
  start=$(cat "${first%.mp4}.start" 2>/dev/null || echo 0)
  : > "$out/shots/list.txt"
  for f in "$out"/shots/shot*.mp4; do echo "file '$(basename "$f")'" >> "$out/shots/list.txt"; done
  # a film shorter than its song (London's 44 bars, #2294) fades the song out over its last 2.5 s
  local fade=()
  [ "$FILM" = london ] && fade=(-af "afade=t=out:st=83.5:d=2.5")
  # the recorded voice (#3123): each shot's clips (shotNN.voice<k>_<ms>.wav), from the frames of the shots before it
  local voices=() graph="" mix="" n=0 frames=0 v at
  for f in "$out"/shots/shot*.mp4; do
    for v in "${f%.mp4}".voice*.wav; do
      [ -f "$v" ] || continue
      at=${v##*_}
      at=$((frames * 1000 / 30 + ${at%.wav}))
      voices+=(-i "$v")
      graph+="[$((n + 1)):a]pan=stereo|c0=c0|c1=c0,adelay=$at|$at[v$n];"
      mix+="[v$n]"
      n=$((n + 1))
    done
    frames=$((frames + $(ffprobe -v error -select_streams v:0 -show_entries stream=nb_frames -of csv=p=0 "$f" | tr -dc 0-9)))
  done
  local sound=(-ss "$start" -i "$song") gain
  if [ "$n" -gt 0 ]; then
    # the song and the voice mixed, then one plain gain to -16 LUFS for social apps, held back where the true peak
    # would pass -2 dBFS (the AAC encodes add to it: under -1.5 in the film)
    ffmpeg -y -loglevel error "${sound[@]}" "${voices[@]}" -filter_complex \
      "$graph[0:a]${mix}amix=inputs=$((n + 1)):duration=first:normalize=0" -t "$((frames * 1000 / 30))ms" \
      -c:a pcm_f32le "$out/shots/mix.wav"
    gain=$(ffmpeg -hide_banner -nostats -i "$out/shots/mix.wav" -af ebur128=peak=true -f null - 2>&1 |
      awk '/Summary:/ { s = 1 } s && $1 == "I:" { i = $2 } s && $1 == "Peak:" { p = $2 }
        END { g = -16 - i; if (g > -2 - p) g = -2 - p; printf "%.2f %.2f", g, -16 - i }')
    local want=${gain#* } chain
    gain=${gain% *}
    chain="volume=${gain}dB"
    # an episode (#3123) whose peaks would hold it under -16 LUFS: the full gain through a look-ahead limiter at -2.5 dBFS
    # (the AAC encode adds to the peaks), then a second pass for what the limiter took
    if { [ "$FILM" = solar ] || [ -n "$script" ]; } && [ "$want" != "$gain" ]; then
      local limit="alimiter=limit=0.75:attack=5:release=60:level=disabled:latency=1" short
      short=$(ffmpeg -hide_banner -nostats -i "$out/shots/mix.wav" -af "volume=${want}dB,$limit,ebur128" -f null - 2>&1 |
        awk '/Summary:/ { s = 1 } s && $1 == "I:" { printf "%.2f", -16 - $2 }')
      gain=$(awk -v a="$want" -v b="$short" 'BEGIN { printf "%.2f", a + b }')
      chain="volume=${gain}dB,$limit"
    fi
    echo "voice mix: gain $gain dB${chain#volume=*dB}"
    sound=(-i "$out/shots/mix.wav")
    if [ ${#fade[@]} -gt 0 ]; then fade=(-af "$chain,${fade[1]}"); else fade=(-af "$chain"); fi
  fi
  ffmpeg -y -loglevel error -f concat -safe 0 -i "$out/shots/list.txt" "${sound[@]}" \
    -map 0:v -map 1:a -c:v copy ${fade[@]+"${fade[@]}"} -c:a aac -b:a 192k -shortest -movflags +faststart "$out/trailer.mp4"
  subtitle_tracks "$out"
  ffmpeg -y -loglevel error -i "$out/trailer.mp4" -map 0 -c:v libx264 -preset medium -crf 23 -c:a aac -b:a 160k \
    -c:s copy -movflags +faststart "$out/trailer_share.mp4"
  subtitles_off "$out/trailer.mp4"
  subtitles_off "$out/trailer_share.mp4"
  echo "wrote $out/trailer.mp4 and trailer_share.mp4 ($(ls "$out"/shots/shot*.mp4 | wc -l) shots, the song from ${start} s)"
}

# every subtitle track of MP4 $1 off by default: ffmpeg's mp4 muxer enables the first track of
# each kind when none is default (QuickTime then shows it), so the tkhd "enabled" flag is cleared
# on the text tracks by hand (python3; without it, a warning and the first track stays on)
subtitles_off() {
  [ -f "$1" ] || return 0
  python3 - "$1" <<'PY' || echo "warning: could not turn the subtitle tracks off by default in $1" >&2
import struct, sys
path = sys.argv[1]
data = bytearray(open(path, "rb").read())
def atoms(start, end):
    while start + 8 <= end:
        size, kind = struct.unpack(">I4s", data[start:start + 8])
        if size < 8: return
        yield start, size, kind
        start += size
off = 0
for at, size, kind in atoms(0, len(data)):
    if kind != b"moov": continue
    for t, tsize, tkind in atoms(at + 8, at + size):
        if tkind != b"trak": continue
        tkhd = handler = None
        for c, csize, ckind in atoms(t + 8, t + tsize):
            if ckind == b"tkhd": tkhd = c
            if ckind == b"mdia":
                for m, msize, mkind in atoms(c + 8, c + csize):
                    if mkind == b"hdlr": handler = bytes(data[m + 16:m + 20])
        if tkhd is not None and handler in (b"sbtl", b"text", b"subt"):
            data[tkhd + 11] &= 0xFE
            off += 1
open(path, "wb").write(data)
print(f"subtitle tracks off by default: {off}")
PY
}

# the cut's subtitles (#862): <film>.<lang>.srt from the shots' cues and the translations, muxed
# into version folder $1's trailer.mp4 as soft tracks, none on by default
subtitle_tracks() {
  local out=$1 lang iso title n=0
  local inputs=() meta=() log
  rm -f "$out/$FILM".*.srt
  # the RESULT line decides, not Godot's exit code (docs/notes/general/headless-exit-139.md)
  log=$("$GODOT" --headless --path . -- --trailer-subtitles "$out" --trailer-film "$FILM" ${scripted[@]+"${scripted[@]}"} 2>&1 || true)
  echo "$log" | grep '\[subtitles\]' || true
  if ! echo "$log" | grep -q 'RESULT: ok'; then
    echo "no subtitles for this cut" >&2
    return 0
  fi
  for lang in en fr de it rm; do
    [ -f "$out/$FILM.$lang.srt" ] || continue
    case $lang in
      en) iso=eng; title=English ;;
      fr) iso=fra; title="Français" ;;
      de) iso=deu; title=Deutsch ;;
      it) iso=ita; title=Italiano ;;
      rm) iso=roh; title=Rumantsch ;;
    esac
    inputs+=(-i "$out/$FILM.$lang.srt")
    meta+=(-map $((n + 1)):s "-metadata:s:s:$n" "language=$iso" "-metadata:s:s:$n" "title=$title"
      "-metadata:s:s:$n" "handler_name=$title" "-disposition:s:$n" 0)
    n=$((n + 1))
  done
  [ "$n" -gt 0 ] || return 0
  ffmpeg -y -loglevel error -i "$out/trailer.mp4" ${inputs[@]+"${inputs[@]}"} -map 0:v -map 0:a \
    ${meta[@]+"${meta[@]}"} -c:v copy -c:a copy -c:s mov_text -movflags +faststart "$out/trailer.subs.mp4"
  mv "$out/trailer.subs.mp4" "$out/trailer.mp4"
  echo "subtitle tracks: $n ($(cd "$out" && ls "$FILM".*.srt | tr '\n' ' '))"
}

case $mode in
  preview)
    # --fixed-fps as the render: under load the actors keep the film's time, not the wall clock's
    ${envrun[@]+"${envrun[@]}"} "$GODOT" --path . --resolution 1280x720 --fixed-fps 30 ${engine[@]+"${engine[@]}"} -- "${game[@]}"
    keep_caches
    ;;
  stills)
    rm -rf "$scratch/stills"
    # --fixed-fps as the render: a still is the frame at its film time, never one skipped under load
    ${envrun[@]+"${envrun[@]}"} "$GODOT" --path . --resolution 1280x720 --fixed-fps 30 ${engine[@]+"${engine[@]}"} -- "${game[@]}" --trailer-stills "$scratch/stills" 2>&1 | tee "$scratch/stills.log" | grep '\[trailer\]'
    keep_caches
    echo "stills in $scratch/stills"
    ;;
  render)
    last=$(newest)
    out=$films/v$((last + 1))
    mkdir -p "$out/shots"
    filmed=all
    if [ "$shots" != all ]; then
      # a few shots filmed again: the others are the last version's
      if [ "$last" -eq 0 ]; then
        echo "no earlier $FILM version to take the other shots from: render all first" >&2
        rmdir "$out/shots" "$out"
        exit 1
      fi
      cp "$films/v$last"/shots/shot* "$out/shots/"
      filmed="$shots (the others from v$last)"
    fi
    # --fixed-fps: one frame is one 30th of game time, however slowly a frame renders
    ${envrun[@]+"${envrun[@]}"} "$GODOT" --path . --resolution 1280x720 --fixed-fps 30 ${engine[@]+"${engine[@]}"} -- "${game[@]}" --trailer-record "$out/shots" \
      | tee "$out/render.log" | grep '\[trailer\]' || true
    keep_caches
    changed=$(git status --porcelain -- src tools | grep -q . && echo ", with local changes" || true)
    {
      echo "film: $FILM"
      echo "version: v$((last + 1))"
      echo "made: $(date '+%Y-%m-%d %H:%M')"
      echo "commit: $(git rev-parse --short HEAD) on $(git branch --show-current)$changed"
      echo "filmed: $filmed"
      echo "godot binary: $("$GODOT" --version 2>/dev/null | tail -1)"
      echo "profile: $([ "$PINS" = 1 ] && echo "fresh user:// ($RENDER)" || echo "the user's own (PINS=0)")"
      # the run's pins, as the director printed them (shotNN.pins.json has each shot's)
      grep '\[trailer\] pin: ' "$out/render.log" | sed 's/^\[trailer\] pin: /pin /' || true
    } > "$out/version.txt"
    cut_film "$out"
    ;;
  voice)
    log=$("$GODOT" --headless --path . -- --trailer-voice-lines "$scratch/voice_lines.json" --trailer-film "$FILM" ${scripted[@]+"${scripted[@]}"} 2>&1 || true)
    echo "$log" | grep '\[subtitles\]' || true
    echo "$log" | grep -q 'RESULT: ok' || { echo "no spoken lines in the $FILM film" >&2; exit 1; }
    python=${VOICE_PYTHON:-$HOME/.cache/supertonic/venv/Scripts/python.exe}
    [ -x "$python" ] || python=${VOICE_PYTHON:-$HOME/.cache/supertonic/venv/bin/python}
    [ -x "$python" ] || { echo "no voice engine at $python: install Supertonic 3 or set VOICE_PYTHON" >&2; exit 1; }
    "$python" tools/trailer-voice.py "$scratch/voice_lines.json" "$films/voice"
    ;;
  lines)
    "$GODOT" --headless --path . -- --trailer-lines --trailer-film "$FILM" ${scripted[@]+"${scripted[@]}"} 2>&1 | grep '\[subtitles\]' || true
    ;;
  cut)
    version=${VERSION:-$(newest)}
    [ -d "$films/v$version" ] || { echo "no $FILM version v$version in $films" >&2; exit 1; }
    cut_film "$films/v$version"
    ;;
  *)
    echo "usage: [FILM=story|showcase|drognens|fondue|tourist|invasion|bubbles|ufo|workshop|solar] tools/trailer.sh preview|stills|render [shots] | cut | lines | voice (or SCRIPT=<file.json> instead of FILM)" >&2
    exit 2
    ;;
esac

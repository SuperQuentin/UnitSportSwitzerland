#!/usr/bin/env bash
# shadercheck.sh: does every shader of shaders/ compile, in both renderers (#3367)? The engine only prints an error and
# draws the thing without its material, so nothing else fails on it. A project of the shaders and their global parameters
# alone, no game: about 20 s a renderer, a small window behind the others (the headless renderer compiles nothing).
#   tools/shadercheck.sh [forward_plus|mobile]    RESULT PASS/FAIL; logs in test_output/shadercheck/
set -u
cd "$(dirname "$0")/.." || exit 2
export GUARD_SMALL=1 GUARD_SMALL_MB=${GUARD_SMALL_MB:-1500} GUARD_WHAT="${GUARD_WHAT:-every shader compiled in both renderers (~1 min)}"
. tools/lib/guard.sh
if [ -z "${GODOT:-}" ] && _guard_windows; then
  for g in "$(cygpath -u "${LOCALAPPDATA:-}" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
           /c/ProgramData/chocolatey/lib/godot-mono/tools/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe; do
    [ -f "$g" ] && { GODOT=$g; break; }
  done
fi
GODOT=${GODOT:-godot}
if ! _guard_windows && [ "$(uname)" != Darwin ] && [ -z "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]; then
  echo "[shadercheck] no display, so no renderer to compile with"; echo "RESULT SKIPPED shadercheck"; exit 0
fi
O=test_output/shadercheck; P=$O/project; rm -rf "$P"; mkdir -p "$P"
cp -r shaders "$P/"; rm -f "$P"/shaders/*.uid
{ printf 'config_version=5\n\n[application]\n\nconfig/name="shadercheck"\n\n[display]\n\nwindow/size/viewport_width=320\nwindow/size/viewport_height=200\nwindow/size/no_focus=true\n\n'
  # the global shader parameters, as the game's project has them (a texture's file is not there: its name is enough)
  tr -d '\r' < project.godot | awk '/^\[/ { on = $0 == "[shader_globals]" } on' | sed 's#"value": "res://[^"]*"#"value": ""#'; } > "$P/project.godot"
cat > "$P/check.gd" <<'G'
extends SceneTree
# every shader on a material of its own: the renderer compiles it there
var kept := []
func _initialize() -> void:
	for f in DirAccess.get_files_at("res://shaders"):
		if not f.ends_with(".gdshader"): continue
		print("[shader] ", f)
		var m := ShaderMaterial.new()
		m.shader = load("res://shaders/" + f)
		if m.shader == null: print("SHADER ERROR: not loaded")
		kept.append(m)
	# the renderer's own compiler works on other threads: some frames for what it says
	for i in 20: await process_frame
	print("[done] ", kept.size())
	quit()
G
guard_test_userdata "$O/userdata" || exit 2
guard_lock 1500 120 || exit 1
trap guard_unlock EXIT
bad=0
for r in ${1:-forward_plus mobile}; do
  guard_run 110 "$O/$r.log" "$GODOT" --rendering-method "$r" --resolution 320x200 --audio-driver Dummy --path "$(cygpath -m "$PWD/$P" 2>/dev/null || echo "$PWD/$P")" --script check.gd
  n=$(grep -c '^\[shader\]' "$O/$r.log"); errors=$(grep -ac 'SHADER ERROR\|hader compilation failed' "$O/$r.log")
  grep -aq '^\[done\]' "$O/$r.log" || { echo "[shadercheck] $r: did not get to the end after $n shaders ($O/$r.log)"; bad=1; }
  # the shader before an error line is the one it is about
  awk '/^\[shader\]/ { s = $2 } /SHADER ERROR/ { print "[shadercheck] '"$r"': " s ": " $0 }' "$O/$r.log"
  [ "$errors" = 0 ] || bad=1
  echo "[shadercheck] $r: $n shaders, $errors error lines"
done
[ $bad = 0 ] && echo "RESULT PASS shadercheck" || echo "RESULT FAIL shadercheck"
exit $bad

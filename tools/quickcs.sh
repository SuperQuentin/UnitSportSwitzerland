#!/usr/bin/env bash
# Compiles only the given C# files against the last built game: one small compiler run of seconds, no turn in the build queue.
# Run it before queueing a game build, which may wait for hours only to stop on a typo.
#   tools/quickcs.sh [-b <worktree with a built game>] src/World/Ropeways/*.cs     (this worktree's own build by default)
# Give every file that changed since that build, and all the parts of a partial class of which one changed. It is a first
# look, not a build: errors that only come from looking at files alone are counted, not shown (internal members, CS0122),
# or need a look: CS0117 on an internal member, and CS1503 between a type and itself in the built game.
B=$PWD; [ "${1:-}" = -b ] && { B=$2; shift 2; }
[ $# -gt 0 ] && [ -f "$B/.godot/mono/temp/bin/Debug/UnitSportSwitzerland.dll" ] || { echo "usage: tools/quickcs.sh [-b <built worktree>] file.cs..." >&2; exit 2; }
SDK=$(dotnet --list-sdks | grep '^9\.' | tail -1 | sed -E 's/^([^ ]+) \[(.*)\]/\2\\\1/'); SDK=$(cygpath -m "$SDK")
REF=$(ls -d "$(cygpath -m "$PROGRAMFILES")"/dotnet/packs/Microsoft.NETCore.App.Ref/8.*/ref/net8.0 | tail -1)
BIN=$(cygpath -m "$B/.godot/mono/temp/bin/Debug")
GEN=$(ls "$(cygpath -m "$USERPROFILE")"/.nuget/packages/godot.sourcegenerators/4.7*/analyzers/dotnet/cs/Godot.SourceGenerators.dll | tail -1)
R=$(mktemp); O=$(cygpath -m "$(mktemp -u)").dll
{ echo "-nologo -target:library -nullable:enable -unsafe -langversion:latest -define:TOOLS,DEBUG,TRAILER,GODOT -nowarn:CS0436,CS8632 -warn:0 -out:\"$O\""
  echo "-additionalfile:project.godot"; [ -n "$GEN" ] && echo "-analyzer:\"$GEN\""
  CFG=$(ls "$B"/.godot/mono/temp/obj/Debug/*.GeneratedMSBuildEditorConfig.editorconfig 2>/dev/null | head -1); [ -n "$CFG" ] && echo "-analyzerconfig:\"$(cygpath -m "$CFG")\""
  U=$(ls "$B"/.godot/mono/temp/obj/Debug/*.GlobalUsings.g.cs 2>/dev/null | head -1); [ -n "$U" ] && echo "\"$(cygpath -m "$U")\""
  for d in "$REF"/*.dll "$BIN"/*.dll; do case $d in "$BIN"/System.*|"$BIN"/Microsoft.Win32*) [ -e "$REF/${d##*/}" ] && continue ;; esac; echo "-r:\"$d\""; done
  for f in "$@"; do echo "\"$f\""; done; } > "$R"
dotnet "$SDK/Roslyn/bincore/csc.dll" "@$(cygpath -m "$R")" 2>&1 | tr -d '\r' > "$R.out"
echo "[quickcs] $(grep ' error \|^error ' "$R.out" | grep -vc CS0122) errors to look at, $(grep -c CS0122 "$R.out") internal members not seen"
grep ' error \|^error ' "$R.out" | grep -v CS0122 | sort -u | cut -c1-260 | head -25
n=$(grep " error \|^error " "$R.out" | grep -vcE "CS0122")
rm -f "$R" "$R.out" "$O"
[ "$n" = 0 ]

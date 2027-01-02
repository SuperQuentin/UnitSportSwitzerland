#!/usr/bin/env bash
# Build one region of Switzerland with a chosen terrain engine, into a folder of its own (#3565): docs/notes/tools/terrain-engines.md.
#   tools/terrain.sh plan|build --town Sion --radius 1 --engine classic|realistic     tools/terrain.sh engines|list|clean NAME|help
# The arguments are passed on as they are; nothing here evaluates them. ENGINE_DLL= a built TerrainEngine.dll skips the build.
set -euo pipefail
ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
DLL=${ENGINE_DLL:-$ROOT/tools/TerrainEngine/bin/Release/net8.0/TerrainEngine.dll}
cd "$ROOT"
if [ -z "${ENGINE_DLL:-}" ]; then bash tools/build.sh tools/TerrainEngine -c Release -v q -nologo >&2; fi
exec dotnet "$DLL" "$@"

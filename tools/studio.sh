#!/usr/bin/env bash
# The film studio (#3571, docs/trailer/studio.md): a window with the studio panel and an MCP server on
# 127.0.0.1 through which an AI on this PC writes short explainer films; filming needs your click there.
#
#   tools/studio.sh [port]        default port 7802 (the unitsport-studio entry of .mcp.json)
#
# Env: GODOT (default godot), CHUNKS (terrain, found as tools/trailer.sh finds it), LEAVES (the Earth's cube
# leaves, for outdoor scenes; default the chunk folder's _cube twin), TRAILERS (where the films go; default the
# main checkout's test_output/trailer). Build first: dotnet build UnitSportSwitzerland.csproj
set -euo pipefail
cd "$(dirname "$0")/.."
. tools/lib/chunks.sh
export GODOT=${GODOT:-godot}
main="$(git worktree list --porcelain | sed -n '1s/^worktree //p')"
TRAILERS=${TRAILERS:-$main/test_output/trailer}
CHUNKS=${CHUNKS:-$(default_chunks "$main")}
game=(--studio "${1:-7802}" --studio-films "$TRAILERS" --chunks "$CHUNKS" --title "film studio")
[ -n "${LEAVES:-}" ] && game+=(--leaves "$LEAVES")
exec "$GODOT" --path . -- "${game[@]}"

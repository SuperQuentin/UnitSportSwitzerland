#!/usr/bin/env bash
# #2061: the static page with RoadGen as WebAssembly, ready to serve as plain files (no backend):
#   tools/traffic-web/build.sh OUT_DIR        the interpreted build (IL interpreter, quick to build)
#   AOT=1 tools/traffic-web/build.sh OUT_DIR  compiled to WebAssembly ahead of time (several minutes, faster to run)
#   PAGE_ONLY=1 ...                           the page alone, over a wasm build already in OUT_DIR
# OUT_DIR must be outside the project folder (a build under it once broke the game's debug trails): e.g. E:/.../traffic-web.
# Needs the .NET 9 SDK with the wasm-tools workload (`dotnet workload install wasm-tools`) and Node 23.6+ (type stripping).
# Serve OUT_DIR/site with any static server, e.g. `python -m http.server -d OUT_DIR/site 8765`, and open http://localhost:8765/.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:?usage: build.sh OUT_DIR}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
case "$out/" in "$(cd "$here/../.." && pwd)/"*) echo "OUT_DIR must be outside the project folder" >&2; exit 1 ;; esac
site="$out/site"
mkdir -p "$site/js"
if [ "${PAGE_ONLY:-0}" != "1" ]; then
  flags=()
  [ "${AOT:-0}" = "1" ] && flags+=(-p:AOT=1)
  dotnet publish "$here/../RoadGenWasm/RoadGenWasm.csproj" -c Release "${flags[@]}" \
    -p:UseArtifactsOutput=true "-p:ArtifactsPath=$out/artifacts" -o "$out/publish"
  rm -rf "$site/_framework"
  cp -r "$out/publish/wwwroot/_framework" "$site/_framework"
fi
node "$here/strip.mjs" "$here/src" "$site/js"
cp "$here/index.html" "$site/index.html"
cp "$here/editor.html" "$site/editor.html"
# the design the page builds by default (#2069's example: the test region as a design document)
cp "$here/../RoadGen/Design/examples/signal-test-region.json" "$site/design.json"
echo "site: $site"

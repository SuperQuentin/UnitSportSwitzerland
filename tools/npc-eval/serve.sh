#!/usr/bin/env bash
# Start llama-server (KRAFTON fork, image from tools/npc-eval/docker) on http://localhost:8080/v1.
# Usage: tools/npc-eval/serve.sh <dir with the .gguf> [gguf file] [gpu|cpu] [parallel slots]
# Stop:  docker rm -f npc-eval-llama
set -euo pipefail
DIR=${1:?dir holding the gguf}; FILE=${2:-raon-1-nano-Q4_K_M.gguf}; MODE=${3:-gpu}; SLOTS=${4:-9}
GPU=(--gpus all); NGL=99
# cpu: the CUDA build still needs libcuda, so keep --gpus but hide every device from llama.cpp
if [ "$MODE" = cpu ]; then GPU=(--gpus all -e CUDA_VISIBLE_DEVICES=); NGL=0; fi
docker rm -f npc-eval-llama >/dev/null 2>&1 || true
MSYS_NO_PATHCONV=1 docker run -d --name npc-eval-llama "${GPU[@]}" -p 8080:8080 -v "$DIR:/models:ro" unitsport/raon-llama \
  -m "/models/$FILE" --alias raon-1-nano -ngl "$NGL" --ctx-size $((4096 * SLOTS)) --parallel "$SLOTS" --jinja
for _ in $(seq 1 120); do
  if curl -sf http://localhost:8080/health >/dev/null; then echo "ready ($MODE, $SLOTS slots)"; exit 0; fi
  sleep 1
done
echo "not ready after 120 s"; docker logs --tail 40 npc-eval-llama; exit 1

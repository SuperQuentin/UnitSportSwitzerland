# llama-server from KRAFTON's llama.cpp fork, which adds the raon1nano architecture
# (upstream llama.cpp and LM Studio cannot load Raon-1 nano yet). Built for Turing (sm_75) and newer.
# Build:  docker build -t unitsport/raon-llama tools/npc-eval/docker
# Run:    tools/npc-eval/serve.sh <dir holding the .gguf>
FROM nvidia/cuda:12.6.3-devel-ubuntu22.04
ARG LLAMA_REPO=https://github.com/krafton-ai/llama.cpp
# raon-1-nano branch, pinned (Dec 15 2026)
ARG LLAMA_COMMIT=b6626358828007d0140d42399705b73bb7a6444b
ARG CUDA_ARCHS="75;86;89"
RUN apt-get update && apt-get install -y --no-install-recommends git cmake build-essential ca-certificates libgomp1 curl \
 && rm -rf /var/lib/apt/lists/*
RUN git init /src && cd /src && git remote add origin "$LLAMA_REPO" \
 && git fetch --depth 1 origin "$LLAMA_COMMIT" && git checkout FETCH_HEAD
RUN cmake -S /src -B /src/build -DGGML_CUDA=ON -DCMAKE_CUDA_ARCHITECTURES="$CUDA_ARCHS" -DLLAMA_CURL=OFF -DLLAMA_BUILD_UI=OFF -DLLAMA_USE_PREBUILT_UI=OFF \
      -DCMAKE_BUILD_TYPE=Release -DCMAKE_EXE_LINKER_FLAGS=-Wl,--allow-shlib-undefined \
 && cmake --build /src/build --target llama-server -j"$(nproc)"
ENV LD_LIBRARY_PATH=/src/build/bin:$LD_LIBRARY_PATH
EXPOSE 8080
ENTRYPOINT ["/src/build/bin/llama-server", "--host", "0.0.0.0", "--port", "8080"]

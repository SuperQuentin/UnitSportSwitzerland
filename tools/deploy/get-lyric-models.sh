#!/usr/bin/env bash
# Downloads what lyric mood analysis needs (#2552) into the game's user data (user://models/lyrics/):
# the whisper.cpp executable and its small model (MIT), and the MiniLM sentence embedder (Apache-2.0).
# Never shipped. Every file is checked against a pinned sha256; an archive is unpacked only after that.
# Usage: tools/deploy/get-lyric-models.sh [--mpnet] [--emotions] [user data dir]   (default: this OS's Godot app_userdata)
# --mpnet adds the larger embedder (1.1 GB), used with --lyrictable --lyricmodel mpnet.
# --emotions adds the emotion classifier (0.6 GB, Apache-2.0), used with --lyrictable --lyricmodel emotions|compare.
set -euo pipefail

mpnet=0 emotions=0 data=
for a in "$@"; do
  case $a in --mpnet) mpnet=1 ;; --emotions) emotions=1 ;; *) data=$a ;; esac
done
if [ -z "$data" ]; then
  if [ -n "${APPDATA:-}" ]; then data="$APPDATA/Godot/app_userdata/UnitSportSwitzerland"
  elif [ "$(uname)" = Darwin ]; then data="$HOME/Library/Application Support/Godot/app_userdata/UnitSportSwitzerland"
  else data="${XDG_DATA_HOME:-$HOME/.local/share}/godot/app_userdata/UnitSportSwitzerland"
  fi
fi
root="$data/models/lyrics"

sum() { if command -v sha256sum >/dev/null; then sha256sum "$1" | cut -d' ' -f1 | tr -d '\\'; else shasum -a 256 "$1" | cut -d' ' -f1; fi; }

# fetch <url> <destination> <sha256>
fetch() {
  local dest=$2
  if [ -f "$dest" ] && [ "$(sum "$dest")" = "$3" ]; then echo "lyric models: OK $dest"; return 0; fi
  mkdir -p "$(dirname "$dest")"
  curl -fsSL --retry 3 -o "$dest.part" "$1"
  local got; got=$(sum "$dest.part")
  if [ "$got" != "$3" ]; then rm -f "$dest.part"; echo "lyric models: FAIL hash $got, expected $3 ($1)" >&2; exit 1; fi
  mv -f "$dest.part" "$dest"
  echo "lyric models: INSTALLED $dest"
}

release=https://github.com/ggml-org/whisper.cpp/releases/download/b5907
exe=
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*) archive=whisper-bin-x64.zip exe=whisper-cli.exe
    sha=ecca07b277d943e9b9f4712856a144b857271a6b333104e511e1988e80db582b ;;
  Linux) archive=whisper-bin-ubuntu-x64.tar.gz exe=whisper-cli
    sha=a6199027fe5b4239c84171d2bca4c0ff44ec86a515494d5a39b237b212d429bd
    [ "$(uname -m)" = x86_64 ] || exe= ;;
esac
if [ -n "$exe" ]; then
  fetch "$release/$archive" "$root/dl/$archive" "$sha"
  if [ ! -f "$root/whisper/$exe" ] || [ "$(cat "$root/whisper/.archive" 2>/dev/null)" != "$sha" ]; then
    tmp=$(mktemp -d)
    trap 'rm -rf "$tmp"' EXIT
    case $archive in
      # Git Bash may lack unzip; Windows' own tar reads zips
      *.zip) if command -v unzip >/dev/null; then unzip -q "$root/dl/$archive" -d "$tmp"
             else "${SYSTEMROOT:-C:/Windows}/System32/tar.exe" -xf "$root/dl/$archive" -C "$tmp"; fi ;;
      *) tar -xzf "$root/dl/$archive" -C "$tmp" ;;
    esac
    found=$(find "$tmp" -name "$exe" -type f | head -n 1)
    [ -n "$found" ] || { echo "lyric models: FAIL no $exe in $archive" >&2; exit 1; }
    mkdir -p "$root/whisper"
    cp -a "$(dirname "$found")/." "$root/whisper/"
    chmod +x "$root/whisper/$exe"
    echo "$sha" > "$root/whisper/.archive"
    echo "lyric models: INSTALLED $root/whisper/$exe"
  else
    echo "lyric models: OK $root/whisper/$exe"
  fi
else
  echo "lyric models: no whisper.cpp build for this machine; put whisper-cli on PATH" >&2
fi

hf=https://huggingface.co
fetch "$hf/ggerganov/whisper.cpp/resolve/main/ggml-small.bin" "$root/whisper/ggml-small.bin" \
  1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b
tokenizer=2c3387be76557bd40970cec13153b3bbf80407865484b209e655e5e4729076b8
minilm=$hf/sentence-transformers/paraphrase-multilingual-MiniLM-L12-v2/resolve/main
fetch "$minilm/onnx/model.onnx" "$root/minilm/model.onnx" 10f7a088420252b26caf819236ca2c9d2987afd0fc06fec7553b542a5655a05a
fetch "$minilm/tokenizer.json" "$root/minilm/tokenizer.json" $tokenizer
if [ $mpnet = 1 ]; then
  base=$hf/sentence-transformers/paraphrase-multilingual-mpnet-base-v2/resolve/main
  fetch "$base/onnx/model.onnx" "$root/mpnet/model.onnx" 253e00bb467fcdcac714a7b2443330c28ffbecb6d1f791c92caaf2af468bfbaa
  fetch "$base/tokenizer.json" "$root/mpnet/tokenizer.json" $tokenizer
fi
if [ $emotions = 1 ]; then
  # Horizon-Labs/multilingual-emotions-small (Apache-2.0; mmBERT-small base, MIT), pinned to one revision
  base=$hf/Horizon-Labs/multilingual-emotions-small/resolve/15d0dcbd7a1bf94af6449a98215e479926e97cdd
  fetch "$base/onnx/model.onnx" "$root/emotions/model.onnx" 1acefdb8a54c1052b4f1ce4c762958f302d57e58864c93f767a61785756be9ec
  fetch "$base/tokenizer.json" "$root/emotions/tokenizer.json" 4379fe7f4a7af10b1ac15ffc8ae90f446f92082393699e9dd54b8c3b5ec0abad
fi

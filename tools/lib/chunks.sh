# The terrain folder when CHUNKS names none (sourced by tools/trailer.sh and tools/studio.sh, from the checkout's root):
# default_chunks <main checkout> prints ./terrain_chunks, else where this checkout's or the main checkout's
# terrain_location.json points, else the main checkout's terrain_chunks.

# the chunks a terrain_location.json points at ({"chunks": "..."}), empty without one
located() {
  [ -f "$1" ] && sed -n 's/.*"chunks"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' "$1" | head -1
}
default_chunks() {
  if [ -f terrain_chunks/manifest.json ]; then echo terrain_chunks
  elif [ -n "$(located terrain_location.json)" ]; then located terrain_location.json
  elif [ -n "$(located "$1/terrain_location.json")" ]; then located "$1/terrain_location.json"
  else echo "$1/terrain_chunks"
  fi
}

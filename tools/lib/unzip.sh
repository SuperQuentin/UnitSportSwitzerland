# Sourced by the release scripts (#2880): `unzip` for a Windows machine without it, as Git Bash ships none. Windows'
# own tar.exe (bsdtar) reads zips. Only the forms those scripts use; `unzip` itself when there is one.
#   unzip -l <zip> | unzip -qo <zip> -d <dir> | unzip -qjo <zip> <pattern of one file> -d <dir>
if ! command -v unzip > /dev/null; then
  BSDTAR=$(cygpath -u "${SYSTEMROOT:-}" 2> /dev/null || true)/System32/tar.exe
  "$BSDTAR" --version 2> /dev/null | grep bsdtar > /dev/null \
    || { echo "unzip is needed (or Windows 10+ with its own tar.exe)" >&2; exit 1; }
  unzip() {
    local name
    case $1 in
      -l) "$BSDTAR" -tf "$2" | tr -d '\r' ;;
      -qo) mkdir -p "$4" && "$BSDTAR" -xf "$2" -C "$4" ;;
      -qjo) # -j: the file alone, without its folders
        name=$5/${3##*/}; mkdir -p "$5"
        "$BSDTAR" -xOf "$2" "$3" > "$name" && [ -s "$name" ] || { rm -f "$name"; return 1; } ;;
      *) echo "tools/lib/unzip.sh: unzip $1 is not one of its forms" >&2; return 2 ;;
    esac
  }
fi

#!/usr/bin/env bash
# tools/test.sh only runs .sh scripts (checkmap.txt)
exec python "$(dirname "$0")/selftest.py"

#!/usr/bin/env bash
# #2597: every concert screen effect drawn and measured (needs a window: nothing is drawn headless). About a minute.
# Pictures: test_output/2597/screens/. Env: GODOT as tools/probe.sh.
cd "$(dirname "$0")/.."
exec tools/probe.sh -- --world flat --screenfxcheck

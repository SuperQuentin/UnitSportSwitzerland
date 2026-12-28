#!/usr/bin/env bash
# The coots' dance over loopback (#3290, src/Birds/BirdNetProbe --birdcoots): a dedicated server on the lake
# fixture with a raft of coots (--cootraft) and two headless clients. A looks at the raft; both must see the same
# dance, B also after leaving and coming back mid-dance, and A's shot ends it for both.
# GODOT=<exe> [PORT=] [WINDOWED=1] tools/cootnetcheck.sh
COOTS=1 exec "$(dirname "$0")/birdnetcheck.sh" "$@"

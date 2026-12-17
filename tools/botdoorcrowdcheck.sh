#!/usr/bin/env bash
# A crowd of bots at one street door of the town fixture, and a player who has to get in and out among them (#2342): a
# dedicated server runs twelve, a client's own player passes their remote copies (src/Bots/BotIndoorProbe, BotDoorCrowd).
# Offline, with thirty: --botindoorsolo --botdoorcrowd (quick tier, tools/lib/checkmap.txt).
#   GODOT=<exe> tools/botdoorcrowdcheck.sh
CROWD=${CROWD:-12} exec "$(dirname "$0")/botindoorcheck.sh"

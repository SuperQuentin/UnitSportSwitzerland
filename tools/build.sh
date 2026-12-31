#!/usr/bin/env bash
# Builds take turns on this machine, whichever session or worktree starts them (#2611): one compiler of the game
# needs 4-5 GB, and several at once filled the RAM. Use it wherever you would type `dotnet build`:
#   tools/build.sh                         dotnet build UnitSportSwitzerland.csproj
#   tools/build.sh tools/RoadGen -c Release   dotnet build with these arguments
#   tools/build.sh -- cmd...               any other command that compiles (dotnet publish ...)
#   tools/build.sh status                  who builds, and who waits
# The game's builds take one slot; what does not compile the game (a tool, the unit tests, a probe
# of yours anywhere) goes to a lane of its own, two at a time (#2700); seen from the project, nothing to ask for.
# It waits for its turn, then for free RAM (6 GB, 4.8 GB for a small one), so give it time: run it in the background.
# A dotnet test given here builds in this queue and runs in the unit tests' own (tools/unit.sh, #3379).
# Build before taking a heavy-run slot (guard_lock), never under it: tools/test.sh then finds the build done.
# Exit: the command's own code; 75 when its turn or the RAM never came and nothing was started.
. "$(dirname "${BASH_SOURCE[0]}")/lib/guard.sh"
case ${1:-} in
  status) exec bash "$(dirname "${BASH_SOURCE[0]}")/lib/guard.sh" builds ;;
  --) shift ;;
  '') set -- dotnet build UnitSportSwitzerland.csproj ;;
  *) set -- dotnet build "$@" ;;
esac
[ $# -gt 0 ] || { echo "usage: tools/build.sh [dotnet build arguments | -- command... | status]" >&2; exit 2; }
guard_build "$@"

#!/usr/bin/env bash
# Builds take turns on this machine, whichever session or worktree starts them (#2611): one compiler of the game
# needs 4-5 GB, and several at once filled the RAM. Use it wherever you would type `dotnet build`:
#   tools/build.sh                         dotnet build UnitSportSwitzerland.csproj
#   tools/build.sh tools/RoadGen -c Release   dotnet build with these arguments
#   tools/build.sh -- cmd...               any other command that compiles (dotnet publish ...)
#   tools/build.sh status                  who builds, and who waits
# It waits for its turn, then for BUILD_NEED_MB (6144) of free RAM, so give it time: run it in the background.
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

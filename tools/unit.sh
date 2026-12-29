#!/usr/bin/env bash
# The unit tests in their turn: last, at low priority, one run at a time on this machine (#3379). Wherever you would type
# `dotnet test`; run it in the background and go on with other work:
#   tools/unit.sh                              tests/UnitSportSwitzerland.Tests, built first in the builds' queue
#   tools/unit.sh --filter Lanes               with these dotnet test arguments (--no-build: the build is done)
#   tools/unit.sh tests/MapCore.Tests          another test project
#   tools/unit.sh --now "<what waits>" ...     nothing else is left to do but wait for them: normal priority, before the others
#   tools/unit.sh now "<what waits>"           the same for the ones of this checkout that already wait or run
#   tools/unit.sh status                       who runs, and who waits
# In a script: guard_run <seconds> <log> dotnet test --no-build ... goes to the same queue; TESTS_NOW="<what waits>" is --now.
# Exit: dotnet's own code; 75 when nothing was started.
. "$(dirname "${BASH_SOURCE[0]}")/lib/guard.sh"
case ${1:-} in
  status) exec bash "$(dirname "${BASH_SOURCE[0]}")/lib/guard.sh" tests ;;
  now) guard_tests_now "${2:-}"; exit $? ;;
  --now) [ -n "${2:-}" ] && [[ $2 != -* ]] || { echo "usage: tools/unit.sh --now \"<what waits for them>\" [dotnet test arguments]" >&2; exit 2; }
    export TESTS_NOW=$2; shift 2 ;;
esac
named=; skip=
for a; do   # a project among the arguments? else the game's tests
  if [ -n "$skip" ]; then skip=; continue; fi
  case $a in --) break ;; --filter|-l|--logger|-c|--configuration|-s|--settings|-v|--verbosity|-p|--property|-f|--framework|-r|--runtime|--results-directory|--collect|-e|--environment|-d|--diag|--blame-hang-timeout) skip=1 ;; -*) ;; *) named=1 ;; esac
done
[ -n "$named" ] || set -- tests/UnitSportSwitzerland.Tests "$@"
guard_unit dotnet test "$@"

# Resource guard for heavy test runs (docs/notes/general/testing.md). Source it, then:
#   guard_wait_ram <GB> [max_wait_s]   wait until that much RAM is free (fails after max_wait_s); a need
#                                      over guard_ram_cap_mb waits for the cap instead (#1761)
#   guard_ram_cap_mb                   the most RAM this machine can ever free for a run: total less the
#                                      floor and GUARD_RAM_RESERVE_MB (the OS, the desktop and the editors, total/4,
#                                      at least 3 GB; 32 GB: about 22 GB)
#   guard_lock [max_wait_s] [max_hold_s]  ("" waits GUARD_WAIT, 12 h) take a slot of the machine-wide heavy-run lock (GUARD_SLOTS of them,
#                                      #1008), queueing when all are held; sets GUARD_SLOT (0..);
#                                      max_hold_s (default 3600) is how long you may keep it. First come,
#                                      first served (#2280): see "Queue" below. A slot a parent process
#                                      holds counts as held: the call returns at once and owns nothing
#   guard_unlock                       release it (put it in your EXIT trap)
#   GUARD_SMALL=1 <script>             declares its hold a small job: at most 3 GB, all its processes together, and
#                                      10 min; stopped over either. It may take the small-job slot too: see "Small jobs"
#   guard_shared_compiler              true or false: whether a build may use the shared compiler server
#                                      While a person plays a video game (#2611) guard_lock and guard_run first
#                                      wait for the gaming guard's room (docs/notes/general/gaming-guard.md)
#   guard_build cmd...                 run cmd (a function too, such as guard_run) in its turn among this machine's builds
#                                      (#2611). Two lanes (#2700): the game's, one at a time with BUILD_NEED_MB (6144)
#                                      free; and small ones, a dotnet command on a project that does not compile the game, two at
#                                      a time with BUILD_SMALL_MB (2300) for each of them and 2.5 GB free. BUILD_LANE=game|small says it instead.
#                                      Locks and queues of their own, apart from the heavy-run slots; from a command line:
#                                      tools/build.sh. 75 when its turn or the RAM never came, else cmd's code.
#                                      Build BEFORE guard_lock: a build under a heavy slot keeps it from everyone (it
#                                      goes to the front of its lane for that reason, and says so)
#   guard_status                       who holds the lock, since when, last heartbeat, then the queue in order
#                                      (also `bash tools/lib/guard.sh status`)
# Queue (#2280): a waiter drops a ticket, $GUARD_QUEUE_DIR/<20-digit ns time>-<pid> (its info; its mtime is the
# waiter's heartbeat, touched on every 2 s poll), and takes a free slot only when fewer live tickets are older
# than its own than there are free slots. A ticket whose PID is gone, or whose PID is alive but whose mtime is
# older than GUARD_TICKET_STALE s (300: a poll on a paging machine can take a minute; 45 dropped live waiters and
# reshuffled the queue, #2390), is removed by the next waiter that looks; an mtime not read (a failed fork) is
# never stale. A holder that releases and calls guard_lock again gets a new ticket,
# behind everyone already waiting. Waiters still running the code from before (sourced before the change) leave
# no ticket and race for a free slot as they always did; nothing they leave needs handling.
# A lock is taken over as stale, without waiting, when its owner's PID is gone, when its heartbeat
# (touched every GUARD_BEAT s by a helper that dies with the owner) is older than GUARD_STALE s,
# or when it has been held longer than the owner's max_hold_s + 120 s.
#   guard_run <timeout_s> <log> cmd... run cmd with its output in log; kill its process tree,
#                                      and only that, if it overruns (124) or if free RAM falls under
#                                      GUARD_MIN_FREE_MB, or if cmd's own memory passes GUARD_MAX_MB
#                                      (137). Otherwise returns cmd's exit code. Holding a slot, its first
#                                      run of the hold waits up to GUARD_NEED_WAIT (600) s for GUARD_NEED_MB
#                                      (5500) free before it starts, the slot kept; else 75, nothing started
#   guard_test_userdata <dir>          the Godots started after it get a fresh, quiet user:// in <dir> (#1378):
#                                      APPDATA / XDG_DATA_HOME exported; on macOS prefix the Godot run with
#                                      ${GUARD_GODOT_ENV[@]+"${GUARD_GODOT_ENV[@]}"} (HOME, never exported)
#   guard_quiet_godot <root>           writes test_window.cfg in the user:// that <root> gives as APPDATA /
#                                      XDG_DATA_HOME / HOME: project.godot's settings override, read before
#                                      the window exists, so a test window never takes focus and is silent
#   guard_docker_up                    Docker answers within 15 s; else false, the reason in GUARD_DOCKER_WHY
#   guard_watch <pid> [min_free_mb]    background RAM watchdog for a process you started yourself
#                                      (not through guard_run): kills that PID's tree, and only it,
#                                      when free RAM falls under the floor. Prints the watchdog's PID.
#                                      `guard_watch $$` is safe: the script's children go, then the
#                                      script gets a TERM (exit 143, traps run), never a silent exit 0.
# RAM watchdog: free RAM is read every GUARD_MEM_EVERY (2) s from /proc/meminfo (Git Bash maps it
# to Windows' free physical memory, ~30 ms); under GUARD_MIN_FREE_MB (1500) for GUARD_FLOOR_GRACE (20) s, or
# GUARD_FLOOR_HARD (500) MB under it at once, the run is killed
# before Windows or WSL run out of memory and take everything else down with them.
# Memory cap: every GUARD_MAX_EVERY (10) s guard_run sums its run's memory (macOS: the footprint, compressed
# and swapped pages too; Linux: resident) and kills it over GUARD_MAX_MB (10240). On macOS free pages hide a
# leak: compression and swap kept them above the floor while a leaking client reached 128 GB (#837).
# Works in Git Bash on Windows, on Linux and on macOS (vm_stat). Never kills by name: only the PIDs it started.

# One guard.sh for every worktree (#2700). The rules hold only when everyone runs the same ones, and a fix reached a
# session only when its branch merged main (14 versions on Dec 23 2026). So a checkout whose guard.sh is a version main
# once had, sources origin/main's instead: kept in <git common dir>/unitsport-guard/<blob>.sh, new with the next fetch.
# Its own file is used when the branch changed it, when it is main's already, without git or origin/main, or with
# GUARD_OWN=1 (the self-tests). A run keeps its copy: its children get it in GUARD_COPY. Hence: never take a function or
# a variable away from guard.sh that a script of an older checkout uses.
_guard_copy_into() {
  _guard_copy=
  [ "${GUARD_OWN:-0}" = 1 ] && return 0
  local dir=${BASH_SOURCE[0]%/*} key store= main= own= known= tmp
  [ "$dir" = "${BASH_SOURCE[0]}" ] && dir=.
  case $dir in /* | [A-Za-z]:*) key=$dir ;; *) key=$PWD/$dir ;; esac
  if [ -n "${GUARD_COPY:-}" ] && [ "${GUARD_COPY%%|*}" = "$key" ] && [ -s "${GUARD_COPY#*|}" ]; then _guard_copy=${GUARD_COPY#*|}; return 0; fi
  { read -r store; read -r main; } < <(git -C "$dir" rev-parse --path-format=absolute --git-common-dir origin/main:tools/lib/guard.sh 2>/dev/null) || true   # (a caller's set -e)
  case $main in '' | *[!0-9a-f]*) return 0 ;; esac
  read -r own < <(git -C "$dir" hash-object guard.sh 2>/dev/null) || true
  [ -n "$own" ] && [ "$own" != "$main" ] || return 0
  store=$store/unitsport-guard tmp=$main.$$.tmp
  if [ ! -s "$store/$main.sh" ] || [ ! -s "$store/$main.known" ]; then   # each written whole, then named
    mkdir -p "$store" 2>/dev/null || return 0
    git -C "$dir" log --format= --raw --no-abbrev origin/main -- ':(top)tools/lib/guard.sh' 2>/dev/null | cut -d' ' -f4 > "$store/k.$tmp" &&
      mv -f "$store/k.$tmp" "$store/$main.known"
    git -C "$dir" cat-file blob "$main" > "$store/s.$tmp" 2>/dev/null && mv -f "$store/s.$tmp" "$store/$main.sh"
    rm -f "$store/k.$tmp" "$store/s.$tmp"
  fi
  [ -s "$store/$main.sh" ] && [ -s "$store/$main.known" ] || return 0
  read -r -d '' known < "$store/$main.known" || true
  [[ $known == *"$own"* ]] || return 0
  _guard_copy=$store/$main.sh
  export GUARD_COPY="$key|$_guard_copy"
  return 0
}
if [ "${_guard_is_copy:-0}" != 1 ]; then
  _guard_copy_into
  if [ -n "$_guard_copy" ]; then
    [ "${BASH_SOURCE[0]}" = "$0" ] && GUARD_OWN=1 exec bash "$_guard_copy" "$@"
    _guard_is_copy=1
    . "$_guard_copy"
    unset _guard_is_copy
    return 0
  fi
fi

# This file reaches every checkout by itself, tools/test.sh only with a merge of main. One from before #2798 starts some
# 5,000 processes to choose its checks, minutes on a loaded PC and most of the virus scanner's work: its user is told.
_guard_old_test_sh() { # <script>: it is a tools/test.sh from before #2798
  [ "${1##*/}" = test.sh ] && [ -f "$1" ] && grep -q checkmap.txt "$1" && ! grep -q '^select_checks()' "$1"
}
if [ "${TEST_RUN:-}" = "" ] && _guard_old_test_sh "$0"; then
  echo "[guard] this checkout's tools/test.sh is old and takes minutes to choose its checks (#2798). Before the next run: git fetch && git checkout origin/main -- tools/test.sh (or merge main)" >&2
fi

GUARD_LOCK_DIR=${GUARD_LOCK_DIR:-${TMPDIR:-${TEMP:-/tmp}}/unitsport-heavy.lock}
# Slots (#1008): the heavy lock is GUARD_SLOTS directories, $GUARD_LOCK_DIR (slot 0) then $GUARD_LOCK_DIR.1,
# .2 ...; guard_lock takes any free one and sets GUARD_SLOT. Default: one per 14 GB of RAM, 1 to 4 (32 GB: 2).
# GUARD_SLOTS=1 is the old single lock, and a script from before #1008 only ever waits for slot 0.
# (One per 10 GB gave 3 on 32 GB: real-terrain two-client checks ran it to the RAM floor 6 times in one
# full run, #1407; tried again Dec 15 2026 with #2305's wait for GUARD_NEED_MB before launch, and city-scale
# shot runs of 6-7 GB still died at the floor within hours, as their RAM grows after launch. Stay at 14.)
_guard_lock_base=${_guard_lock_base:-$GUARD_LOCK_DIR}
_guard_heavy_base=$GUARD_LOCK_DIR   # the heavy runs' own lock: guard_build points the rest at a build lane's
_guard_total_gb() {
  if [ -r /proc/meminfo ]; then awk '/^MemTotal:/ { print int($2 / 1048576) }' /proc/meminfo
  elif [ "$(uname)" = Darwin ]; then echo $(( $(sysctl -n hw.memsize 2>/dev/null || echo 8589934592) / 1073741824 ))
  else echo 8; fi
}
_guard_total_mb() {
  if [ -r /proc/meminfo ]; then awk '/^MemTotal:/ { print int($2 / 1024) }' /proc/meminfo
  else echo $(( $(_guard_total_gb) * 1024 )); fi
}
if [ -z "${GUARD_SLOTS:-}" ]; then
  GUARD_SLOTS=$(( $(_guard_total_gb) / 14 ))
  [ "$GUARD_SLOTS" -lt 1 ] && GUARD_SLOTS=1
  [ "$GUARD_SLOTS" -gt 4 ] && GUARD_SLOTS=4
fi
GUARD_SLOT=${GUARD_SLOT:-0}
# Small jobs: one more slot, $GUARD_LOCK_DIR.small, for holds declared with GUARD_SMALL=1 (a 3 min import, a light
# check), which else wait behind 60-80 min runs. Slot number 4 whatever GUARD_SLOTS is, so its ports (GUARD_SLOT *
# 1000) are nobody's. The two tries at a third slot for everyone failed as runs grew to 6-7 GB after launch, so the
# declaration is held to: over GUARD_SMALL_MB (all processes of the hold together) or GUARD_SMALL_S from its first run
# its programs are killed and guard_run returns 137 or 124, in a normal slot too. Env may lower the two, not raise
# them. It starts with GUARD_SMALL_MB + GUARD_SMALL_FLOOR_MB free and is killed under that floor, above the others'
# 1500, so it goes before a long run does. No small slot while a person plays, under 24 GB of RAM, with GUARD_SLOTS
# over 4, or while a file $GUARD_LOCK_DIR.nosmall exists (the machine's off switch). Code from before does not know it.
# A second one, number 5 ($GUARD_LOCK_DIR.small2), when the first is taken and the RAM is there for both at their limit
# (_guard_small2_ok): on Dec 24 2026 39 runs waited for the slots, many of 3-10 min, with 11 GB free.
# GUARD_SMALL_SLOTS=1 keeps to the first.
GUARD_SMALL_SLOT=4
GUARD_SMALL_SLOTS=${GUARD_SMALL_SLOTS:-2}
_guard_small_max_mb=3072 _guard_small_max_s=600
GUARD_SMALL_FLOOR_MB=${GUARD_SMALL_FLOOR_MB:-2500}
GUARD_SMALL_EVERY=${GUARD_SMALL_EVERY:-10}
# slot $1's directory into GUARD_LOCK_DIR
_guard_slot_dir_into() {
  if [ "$1" = 0 ]; then GUARD_LOCK_DIR=$_guard_lock_base
  elif [ "$1" = "$GUARD_SMALL_SLOT" ] && [ "$GUARD_SLOTS" -le 4 ]; then GUARD_LOCK_DIR=$_guard_lock_base.small
  elif [ "$1" = $(( GUARD_SMALL_SLOT + 1 )) ] && [ "$GUARD_SLOTS" -le 4 ]; then GUARD_LOCK_DIR=$_guard_lock_base.small2
  else GUARD_LOCK_DIR=$_guard_lock_base.$1; fi
}
# every slot's number, the small jobs' too, into _guard_slots
_guard_all_slots_into() {
  local i; _guard_slots=
  for (( i = 0; i < GUARD_SLOTS; i++ )); do _guard_slots="$_guard_slots $i"; done
  [ "$GUARD_SLOTS" -le 4 ] && _guard_slots="$_guard_slots $GUARD_SMALL_SLOT $(( GUARD_SMALL_SLOT + 1 ))"
  return 0
}
_guard_slot_dir() { ( _guard_slot_dir_into "$1"; echo "$GUARD_LOCK_DIR" ) }

# What a poll asks, asked without starting a process (Dec 23 2026): on Git Bash every fork is a whole new bash.exe that
# the virus scanner reads, and 14 waiters at ~17 a poll were half of the ~100 process starts a second that left the
# builds no CPU. A waiter's poll now starts one, its sleep. What only a file's age can tell (a hung owner, a reused
# PID) is asked once per a fraction of the time that makes it stale; a PID gone or a slot released is seen every poll.
_guard_now=0
_guard_now_into() { printf -v _guard_now '%(%s)T' -1 2>/dev/null || _guard_now=$(date +%s); }   # bash 3.2 (macOS) has no %()T
_guard_seen=' '
# $1 was found live less than its time ago (_guard_now set just before) / is live for $2 s more
_guard_seen_live() {
  [[ $_guard_seen == *" $1="* ]] || return 1
  local v=${_guard_seen##*" $1="}
  [ "$_guard_now" -lt "${v%% *}" ]
}
_guard_see() { [ "${#_guard_seen}" -gt 4000 ] && _guard_seen=' '; _guard_seen="$_guard_seen$1=$(( _guard_now + $2 )) "; }

# slot $GUARD_LOCK_DIR is held by a live owner
_guard_slot_held() {
  [ -d "$GUARD_LOCK_DIR" ] || return 1
  local pid=
  { read -r pid < "$GUARD_LOCK_DIR/pid"; } 2>/dev/null
  _guard_now_into
  [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null && _guard_seen_live "$GUARD_LOCK_DIR:$pid" && return 0
  _guard_stale_into
  [ -z "$_guard_stale" ] || return 1
  # a heartbeat of B cannot be stale before B + GUARD_STALE: no need to look at its age until then
  [ -n "$pid" ] && _guard_see "$GUARD_LOCK_DIR:$pid" $(( _guard_beat_at > 0 ? _guard_beat_at + GUARD_STALE - _guard_now : GUARD_STALE / 4 ))
  return 0
}

# why ticket $1 is stale into _guard_why, empty for a live one
_guard_ticket_why_into() {
  local name=${1##*/}
  _guard_why=
  kill -0 "${name##*-}" 2>/dev/null && _guard_seen_live "$name" && return 0
  _guard_ticket_stale_into "$1" "$_guard_now"
  [ -n "$_guard_why" ] || _guard_see "$name" $(( _guard_m > 0 ? _guard_m + GUARD_TICKET_STALE - _guard_now : GUARD_TICKET_STALE / 5 ))
}
# the waiters' tickets (#2280): $TEMP/unitsport-heavy.queue beside $TEMP/unitsport-heavy.lock
GUARD_QUEUE_DIR=${GUARD_QUEUE_DIR:-${_guard_lock_base%.lock}.queue}
# the most an auto lock may hold (#2280): 2700 s, the agreed slot per stage; GUARD_AUTO_HOLD only lowers it
GUARD_AUTO_HOLD_CAP=2700
GUARD_POLL=${GUARD_POLL:-10}
GUARD_BEAT=${GUARD_BEAT:-10}
GUARD_STALE=${GUARD_STALE:-45}
GUARD_TICKET_STALE=${GUARD_TICKET_STALE:-300}
GUARD_WAIT=${GUARD_WAIT:-43200}   # the longest wait in a queue, s: one whose process died is taken out anyway, a live one keeps its place
GUARD_MIN_FREE_MB=${GUARD_MIN_FREE_MB:-1500}
GUARD_QUEUED_MB=${GUARD_QUEUED_MB:-1000}   # a run that only waits in a queue is killed at the floor only above this
GUARD_MEM_EVERY=${GUARD_MEM_EVERY:-2}
# One reading under the floor stopped a run that had queued for hours (#3458): 397 stops in the three days to Dec 29 2026, 43 % within
# 100 MB of the floor and 75 % within 250, while the free RAM swings by up to 2 GB in 5 s. So it has to stay low, or fall well under it.
GUARD_FLOOR_GRACE=${GUARD_FLOOR_GRACE:-20} GUARD_FLOOR_HARD=${GUARD_FLOOR_HARD:-500}
_guard_low_at= _guard_low_mb=
# whether $1 MB free under the floor $2 stops the caller's run now, for watchdogs that ask every few s; a dip it got through into $4 (a log)
_guard_low() { # <MB free> <floor> <s it may last> [log]
  if [ "$1" -ge "$2" ]; then
    [ -n "$_guard_low_at" ] && [ -n "${4:-}" ] && echo "[guard] under the floor of $2 MB for $(( SECONDS - _guard_low_at )) s, $_guard_low_mb MB at the lowest: the run went on" >> "$4"
    _guard_low_at=; return 1
  fi
  [ -n "$_guard_low_at" ] || _guard_low_at=$SECONDS _guard_low_mb=$1
  [ "$1" -lt "$_guard_low_mb" ] && _guard_low_mb=$1
  [ "$1" -lt $(( $2 - GUARD_FLOOR_HARD )) ] || [ $(( SECONDS - _guard_low_at )) -ge "$3" ]
}
GUARD_MAX_MB=${GUARD_MAX_MB:-10240}
GUARD_MAX_EVERY=${GUARD_MAX_EVERY:-10}
_guard_have_lock=0
_guard_beat_pid=

_guard_windows() { [ -n "${WINDIR:-}" ] || [ -n "${windir:-}" ]; }

# A test's Godot window (#1378): project.godot points application/config/project_settings_override at
# user://test_window.cfg, which only a test's own user:// holds. no_focus: the window is made without
# taking focus and never takes it later; the Dummy driver still mixes (as headless), nothing is heard;
# unitsport/test_window: the game never captures the pointer (MouseCapture.TestWindow), whatever the probe.
# On Windows the window also starts minimized, or it stands in front of the person's while Godot starts;
# Core/BackgroundWindow then shows it behind the others (#2747). Only a project with the window_behind
# feature (project.godot) reads that line: elsewhere nothing would show the window again.
GUARD_WINDOW_BEHIND=
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) GUARD_WINDOW_BEHIND=$'window/size/mode.window_behind=1\n' ;; esac
guard_quiet_godot() {
  local ud
  case "$(uname -s)" in
    Darwin) ud="$1/Library/Application Support/Godot/app_userdata/UnitSportSwitzerland" ;;
    MINGW*|MSYS*|CYGWIN*) ud="$1/Godot/app_userdata/UnitSportSwitzerland" ;;
    *) ud="$1/godot/app_userdata/UnitSportSwitzerland" ;;
  esac
  mkdir -p "$ud"
  printf '[display]\n\nwindow/size/no_focus=true\n%s\n[audio]\n\ndriver/driver="Dummy"\n\n[unitsport]\n\ntest_window=true\n' "$GUARD_WINDOW_BEHIND" > "$ud/test_window.cfg"
}

# Docker answering within 15 s (#1407): with Docker Desktop's engine down `docker info` hangs instead of
# failing, and a Nakama check waited out its 10 min timeout. False with the reason in GUARD_DOCKER_WHY.
GUARD_DOCKER_WHY=
guard_docker_up() {
  command -v docker > /dev/null || { GUARD_DOCKER_WHY="no docker on PATH"; return 1; }
  local t=()
  command -v timeout > /dev/null && t=(timeout 15)
  "${t[@]+"${t[@]}"}" docker info > /dev/null 2>&1 && return 0
  local code=$?
  if [ "$code" = 124 ]; then GUARD_DOCKER_WHY="Docker did not answer in 15 s: restart Docker Desktop"
  else GUARD_DOCKER_WHY="no Docker engine: start Docker Desktop"; fi
  return 1
}

GUARD_GODOT_ENV=()
guard_test_userdata() {
  local d
  mkdir -p "$1" && d=$(cd "$1" && pwd) || return 1
  find "$d" -mindepth 1 -delete
  if _guard_windows; then export APPDATA="$(cygpath -w "$d")"
  elif [ "$(uname)" = Darwin ]; then GUARD_GODOT_ENV=(env HOME="$d")
  else export XDG_DATA_HOME="$d"; fi
  guard_quiet_godot "$d"
}

# free RAM in whole MB into GUARD_FREE, starting no process where /proc/meminfo is there (#1409): the
# watchdogs poll it every 2 s each, and $(guard_free_mb) cost a subshell and an awk every time; a full
# run's dozen watchdogs then started ~30 processes a second, and Git Bash ran out ("fork: retry")
_guard_free_into() {
  if [ -r /proc/meminfo ]; then
    local key kb avail= free=
    while read -r key kb _; do
      case $key in
        MemAvailable:) avail=$kb ;;
        MemFree:) free=$kb ;;
      esac
    done < /proc/meminfo
    GUARD_FREE=$(( ${avail:-${free:-0}} / 1024 ))
  else
    GUARD_FREE=$(guard_free_mb)
  fi
}

# free RAM in whole MB
guard_free_mb() {
  # Git Bash and Linux both have /proc/meminfo (Git Bash: MemFree = Windows' free physical memory)
  if [ -r /proc/meminfo ]; then
    awk '/^MemAvailable:/ { a = $2 } /^MemFree:/ { f = $2 } END { print int((a ? a : f) / 1024) }' /proc/meminfo
  elif [ "$(uname)" = Darwin ]; then
    # macOS: free, inactive and purgeable pages are what can be had without swapping
    vm_stat | awk '/page size of/ { size = $8 } /^Pages (free|inactive|purgeable):/ { gsub(/\./, "", $NF); pages += $NF }
      END { print int(pages * size / 1048576) }'
  else
    local kb
    kb=$(powershell -NoProfile -c "(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory" | tr -dc '0-9')
    echo $(( kb / 1024 ))
  fi
}

# the most RAM a run can ever have free here (#1761): the OS, the desktop and the watchdog's floor never are.
# A 32 GB machine never had the 27 GB one bloated peak asked for, and its check waited 1800 s twice for nothing.
guard_ram_cap_mb() {
  local total r; total=$(_guard_total_mb)
  r=${GUARD_RAM_RESERVE_MB:-$(( total / 4 ))}; [ -z "${GUARD_RAM_RESERVE_MB:-}" ] && [ "$r" -lt 3072 ] && r=3072
  echo $(( total - GUARD_MIN_FREE_MB - r ))
}

guard_wait_ram() {
  local need_mb=$(( $1 * 1024 )) max=${2:-1800} waited=0 free cap
  cap=$(guard_ram_cap_mb)
  if [ "$need_mb" -gt "$cap" ] && [ "$cap" -gt 0 ]; then
    echo "[guard] need $1 GB, over the ${cap} MB this machine can free: waiting for ${cap} MB" >&2
    need_mb=$cap
  fi
  while :; do
    _guard_free_into; free=$GUARD_FREE
    [ "$free" -ge "$need_mb" ] && return 0
    if [ "$waited" -ge "$max" ]; then
      echo "[guard] only ${free} MB free after ${waited}s, need ${need_mb} MB: giving up" >&2
      return 1
    fi
    [ "$waited" -eq 0 ] && echo "[guard] ${free} MB free, waiting for ${need_mb} MB" >&2
    sleep "$GUARD_POLL"; waited=$(( waited + GUARD_POLL ))
  done
}

# the lock's owner into _guard_pid, empty when there is none; read, not cat: a program costs ~0.1 s on a busy Windows
_guard_pid=
_guard_lock_pid_into() { _guard_pid=; { read -r _guard_pid < "$GUARD_LOCK_DIR/pid"; } 2>/dev/null; return 0; }
_guard_lock_pid() { _guard_lock_pid_into; [ -n "$_guard_pid" ] && echo "$_guard_pid"; }
# the fields of a lock's info file or of a ticket ($1) into _guard_f_queued, _started, _max_hold, _what, _small
_guard_fields_into() {
  local line
  _guard_f_queued= _guard_f_started= _guard_f_max_hold= _guard_f_what= _guard_f_small=
  while IFS= read -r line || [ -n "$line" ]; do
    case $line in
      queued=*) _guard_f_queued=${line#*=} ;;
      started=*) _guard_f_started=${line#*=} ;;
      max_hold=*) _guard_f_max_hold=${line#*=} ;;
      what=*) _guard_f_what=${line#*=} ;;
      small=*) _guard_f_small=${line#*=} ;;
    esac
  done 2>/dev/null < "$1"
  return 0
}
_guard_field() { [ -f "$GUARD_LOCK_DIR/info" ] || return 0; _guard_fields_into "$GUARD_LOCK_DIR/info"; local n=_guard_f_$1; echo "${!n}"; }
# GNU, then BSD (macOS). Only a plain number counts: on GNU, `stat -f` is "file system status" and prints a
# summary block, which broke the callers' arithmetic when `stat -c` failed on a file that had just been removed.
_guard_mtime() {
  local t
  t=$(stat -c %Y "$1" 2>/dev/null) || t=$(stat -f %m "$1" 2>/dev/null) || t=
  case "$t" in ''|*[!0-9]*) echo 0 ;; *) echo "$t" ;; esac
}

# the mtimes of many files with one stat: _guard_mtimes_into <file>..., then _guard_mtime_of_into <file> puts one into
# _guard_m, 0 for a file not read
_guard_mtimes=
_guard_mtimes_into() {
  _guard_mtimes=
  [ $# -gt 0 ] || return 0
  _guard_mtimes=$(stat -c '%Y %n' "$@" 2>/dev/null)
  [ -n "$_guard_mtimes" ] || _guard_mtimes=$(stat -f '%m %N' "$@" 2>/dev/null)
  _guard_mtimes=$'\n'$_guard_mtimes$'\n'
}
_guard_mtime_of_into() {
  _guard_m=${_guard_mtimes%%" $1"$'\n'*}
  [ "$_guard_m" = "$_guard_mtimes" ] && _guard_m=0
  _guard_m=${_guard_m##*$'\n'}
  case $_guard_m in ''|*[!0-9]*) _guard_m=0 ;; esac
}

# (`ram` inside the slot: what #2305's first version left there; a holder on the code from before it could not
# rmdir past it, and the slot stood with no owner for 38 min. Cleared here; nothing is written there any more)
_guard_drop_lock() {
  rm -f "$GUARD_LOCK_DIR/pid" "$GUARD_LOCK_DIR/info" "$GUARD_LOCK_DIR/beat" "$GUARD_LOCK_DIR/ram"
  rmdir "$GUARD_LOCK_DIR" 2>/dev/null
}

# why the current lock is stale into _guard_stale, empty if it is live, and its heartbeat's time into _guard_beat_at
# (0: not read). One stat; the listing calls it in a $(...), as it replaces the files' mtimes read before
_guard_stale_reason() { _guard_stale_into; [ -z "$_guard_stale" ] || echo "$_guard_stale"; }
_guard_stale_into() {
  local pid now beat started hold
  _guard_stale= _guard_beat_at=0
  _guard_lock_pid_into; pid=$_guard_pid
  _guard_now_into; now=$_guard_now
  if [ -z "$pid" ]; then
    # the pid file is written right after mkdir; 60 s, not less: a hand-written lock loop or a busy
    # machine can be slow to write it, and taking a live lock over runs two heavy jobs at once
    _guard_mtimes_into "$GUARD_LOCK_DIR"; _guard_mtime_of_into "$GUARD_LOCK_DIR"
    [ $(( now - _guard_m )) -ge 60 ] && _guard_stale="no owner recorded for 60 s"
    return 0
  fi
  if ! kill -0 "$pid" 2>/dev/null; then _guard_stale="owner PID $pid is gone"; return 0; fi
  _guard_mtimes_into "$GUARD_LOCK_DIR/beat"; _guard_mtime_of_into "$GUARD_LOCK_DIR/beat"; beat=$_guard_m
  # an old-style lock without a heartbeat file is judged on the PID alone; an mtime of 0 is one not read (the
  # beat made between the stat and the -e by a new holder): unknown, never "no heartbeat" (#2369)
  if [ "$beat" -gt 0 ] && [ -e "$GUARD_LOCK_DIR/beat" ] && [ $(( now - beat )) -gt "$GUARD_STALE" ]; then
    _guard_stale="no heartbeat for $(( now - beat ))s (owner PID $pid reused or hung)"; return 0
  fi
  _guard_beat_at=$beat
  _guard_fields_into "$GUARD_LOCK_DIR/info"; started=$_guard_f_started; hold=$_guard_f_max_hold
  if [ -n "$started" ] && [ -n "$hold" ] && [ $(( now - started )) -gt $(( hold + 120 )) ]; then
    _guard_stale="held $(( now - started ))s, over its max of ${hold}s"
  fi
  return 0
}

# One stat for every file of the listing and nothing else started (Dec 24 2026): it took nine processes a ticket, so with
# 35 runs queued each new waiter started ~300 and was a minute at it, and the machine ~100 a second in all.
guard_status() {
  local keep=$GUARD_LOCK_DIR s now held=0 why
  _guard_now_into; now=$_guard_now
  _guard_mtimes_into "$_guard_lock_base"/beat "$_guard_lock_base".[0-9]*/beat "$GUARD_QUEUE_DIR"/*
  for (( s = 0; s < GUARD_SLOTS; s++ )); do
    _guard_slot_dir_into "$s"
    [ -d "$GUARD_LOCK_DIR" ] || continue
    held=$(( held + 1 ))
    _guard_lock_pid_into; _guard_fields_into "$GUARD_LOCK_DIR/info"; _guard_mtime_of_into "$GUARD_LOCK_DIR/beat"
    echo "[guard] slot $s/$GUARD_SLOTS held by PID $_guard_pid ($_guard_f_what) for $(( now - ${_guard_f_started:-$now} ))s," \
      "heartbeat $(( now - _guard_m ))s ago"
    why=$(_guard_stale_reason); [ -n "$why" ] && echo "[guard] STALE: $why"
  done
  for s in small small2; do
    GUARD_LOCK_DIR=$_guard_lock_base.$s
    [ -d "$GUARD_LOCK_DIR" ] || continue
    _guard_lock_pid_into; _guard_fields_into "$GUARD_LOCK_DIR/info"
    echo "[guard] small-job slot held by PID $_guard_pid ($_guard_f_what) for $(( now - ${_guard_f_started:-$now} ))s"
    why=$(_guard_stale_reason); [ -n "$why" ] && echo "[guard] STALE: $why"
  done
  GUARD_LOCK_DIR=$keep
  [ "$held" = 0 ] && echo "[guard] lock free ($GUARD_SLOTS slots)"
  _guard_queue_status "$now"
  return 0
}

# the queue in ticket order, oldest first; a dead or stale ticket is shown as such (the next waiter removes it).
# The tickets' mtimes are those guard_status read; the rule is _guard_ticket_stale's
_guard_queue_status() {
  local now=$1 f name pid n=0 note sorted=()
  for f in "$GUARD_QUEUE_DIR"/*; do
    [ -f "$f" ] || continue
    _guard_turn_into "$f"; pid=${#sorted[@]}   # put in by turn; the glob is by age, so equal ones stay so
    while [ "$pid" -gt 0 ] && [ "${sorted[pid-1]%%:*}" -gt "$_guard_turn" ]; do sorted[pid]=${sorted[pid-1]}; pid=$(( pid - 1 )); done
    sorted[pid]=$_guard_turn:$f
  done
  for f in ${sorted[@]+"${sorted[@]}"}; do
    f=${f#*:}
    n=$(( n + 1 )); name=${f##*/}; pid=${name##*-}
    _guard_fields_into "$f"
    note=; [ "$_guard_f_small" = 1 ] && _guard_f_what="$_guard_f_what, small"
    if ! kill -0 "$pid" 2>/dev/null; then note=" (STALE: its PID is gone)"
    else
      _guard_mtime_of_into "$f"
      [ "$_guard_m" -gt 0 ] && [ $(( now - _guard_m )) -gt "$GUARD_TICKET_STALE" ] &&
        note=" (STALE: no poll for $(( now - _guard_m ))s, over ${GUARD_TICKET_STALE}s)"
    fi
    echo "[guard] queue $n: PID $pid ($_guard_f_what), waiting $(( now - ${_guard_f_queued:-$now} ))s$note"
  done
  [ "$n" = 0 ] && echo "[guard] queue empty"
  return 0
}

# the parent of PID $1 into _guard_ppid_of: Git Bash's /proc/<pid>/ppid, Linux's /proc/<pid>/stat, else ps
_guard_ppid_into() {
  local s=
  _guard_ppid_of=
  if [ -r "/proc/$1/ppid" ]; then read -r _guard_ppid_of < "/proc/$1/ppid" 2>/dev/null
  elif [ -r "/proc/$1/stat" ]; then
    read -r s < "/proc/$1/stat" 2>/dev/null
    s=${s##*) }; _guard_ppid_of=${s#* }; _guard_ppid_of=${_guard_ppid_of%% *}
  else _guard_ppid_of=$(ps -o ppid= -p "$1" 2>/dev/null | tr -dc '0-9'); fi
  case $_guard_ppid_of in ''|*[!0-9]*) _guard_ppid_of=0 ;; esac
}

# Re-entrance (#2280): true, with GUARD_SLOT and GUARD_LOCK_DIR on that slot, when a live slot is owned by this
# process or one of its ancestors: a script holding the lock that runs tools/refshots.sh or tools/test.sh (which
# lock by themselves) waited on itself before, 53 slot minutes on Dec 13 2026. The walk follows the parent chain
# as this shell sees it; a native Windows process between the two (python, PowerShell) ends the chain there.
_guard_held_above() {
  local p=${BASHPID:-$(exec sh -c 'echo $PPID')} chain=" " n=0 s pid keep=$GUARD_LOCK_DIR
  while [ "${p:-0}" -gt 1 ] && [ "$n" -lt 64 ]; do
    chain="$chain$p "; _guard_ppid_into "$p"; p=$_guard_ppid_of; n=$(( n + 1 ))
  done
  _guard_all_slots_into
  for s in $_guard_slots; do
    _guard_slot_dir_into "$s"
    _guard_lock_pid_into; pid=$_guard_pid
    if [ -n "$pid" ] && [[ $chain == *" $pid "* ]] && [ -z "$(_guard_stale_reason)" ]; then GUARD_SLOT=$s; return 0; fi
  done
  GUARD_LOCK_DIR=$keep
  return 1
}

# a new ticket for this waiter, at the back of the queue: _guard_ticket. $1 what, $2 max_hold
# GUARD_KEEP_PLACE=<pid>: at the place of that PID's ticket instead, for a run stopped and started again to load a
# newer guard.sh. Ends that ticket; only for one's own run, and only while the ticket is still there (stop the old
# run after the new one queues, or start the new one before a waiter clears the dead ticket)
_guard_ticket=
_guard_ticket_new() {
  local ns me=${BASHPID:-$(exec sh -c 'echo $PPID')}
  ns=$(date +%s%N 2>/dev/null)
  case $ns in ''|*[!0-9]*) ns=$(date +%s)000000000 ;; esac   # macOS's date has no %N
  [ "${_guard_front:-0}" = 1 ] && ns=$(( ns / 10 ))   # ahead of every ordinary ticket, in order among themselves (#2700)
  if [ -n "${GUARD_KEEP_PLACE:-}" ]; then
    local old; old=$(ls "$GUARD_QUEUE_DIR" 2>/dev/null | grep -E "^[0-9]{20}-$GUARD_KEEP_PLACE\$" | head -1)
    if [ -n "$old" ]; then ns=$(( 10#${old%-*} )); rm -f "$GUARD_QUEUE_DIR/$old"; echo "[guard] queue: at the place of PID $GUARD_KEEP_PLACE" >&2
    else echo "[guard] queue: PID $GUARD_KEEP_PLACE has no ticket, starting at the back" >&2; fi
    unset GUARD_KEEP_PLACE
  fi
  mkdir -p "$GUARD_QUEUE_DIR" 2>/dev/null
  _guard_ticket=$GUARD_QUEUE_DIR/$(printf '%020d' "$ns")-$me
  local due= turn=
  [ "${GUARD_SMALL:-0}" = 1 ] && { _guard_small_says_into "$1"; due=$(( ns / 1000000000 + 6 * _guard_says )); }
  if [ "$_guard_lock_base" = "$_guard_heavy_base" ] || [ -n "${_guard_what:-}" ]; then   # the heavy runs, the unit tests
    if [ -n "$due" ]; then turn=$_guard_says; else _guard_says_into "$1"; turn=${_guard_says:-1200}; fi
    [ "$turn" -le 3600 ] || turn=3600
    turn=$(( ns / 1000000000 + 2 * turn ))
  fi
  printf 'pid=%s\nqueued=%s\nmax_hold=%s\nwhat=%s\n%s%ssmall=%s\n' "$me" "$(date +%s)" "$2" "$1" "${turn:+turn=$turn
}" "${due:+due=$due
}" "${GUARD_SMALL:-0}" > "$_guard_ticket"
}

_guard_ticket_drop() { [ -n "$_guard_ticket" ] && rm -f "$_guard_ticket"; _guard_ticket=; }

# one poll of the queue: touches our ticket (re-made at the back if a waiter judged it stale and removed it),
# removes dead and stale ones, and is true when our turn has come: fewer live tickets ahead than free slots.
# $1 what, $2 max_hold (for a re-made ticket)
# why a queue ticket ($1, at time $2) is stale, or nothing: its PID gone, or alive with no poll for over
# GUARD_TICKET_STALE s. An mtime of 0 is one not read (stat failed to fork under load): unknown, kept (#2390)
# (into _guard_why, and the ticket's mtime into _guard_m)
_guard_ticket_stale() { _guard_ticket_stale_into "$@"; [ -z "$_guard_why" ] || echo "$_guard_why"; }
_guard_ticket_stale_into() {
  local name=${1##*/}
  _guard_why= _guard_m=0
  kill -0 "${name##*-}" 2>/dev/null || { _guard_why="its PID is gone"; return 0; }
  _guard_mtimes_into "$1"; _guard_mtime_of_into "$1"
  [ "$_guard_m" -gt 0 ] && [ $(( $2 - _guard_m )) -gt "$GUARD_TICKET_STALE" ] && _guard_why="no poll for $(( $2 - _guard_m ))s, over ${GUARD_TICKET_STALE}s"
  return 0
}

# It stops at the first GUARD_SLOTS live tickets ahead: they are enough to say no. Judging every ticket cost three
# processes each, so 12 waiters started 40 a second between them, and the machine's builds got no CPU (Dec 23 2026).
# _guard_nap is the time to the next poll: for who is next 2 s, and 5 s after 20 polls (the runs ahead last minutes);
# up to GUARD_QUEUE_NAP (30) further back.
# The order (short first, Dec 28 2026) is the ticket's `turn`: when it queued plus twice the time it says it takes ("~25 min"),
# 60 min counted at most, 20 when it says nothing. Over 36 h the runs of 5 min had waited as long as those of 45 (37 and
# 38 min in the middle). A long run is passed by what queues within 2 h of it, never for ever. The build lanes have no
# `turn`, nor has a waiter on a guard.sh from before: these count as 60 min, so they are never before an older ticket of
# any kind, which is all their own rule (by age) waits for: the two rules cannot wait for each other.
_guard_turns=' '
_guard_turn_into() { # <ticket file>: its turn into _guard_turn
  local name=${1##*/} line old=
  if [[ $_guard_turns == *" $name="* ]]; then _guard_turn=${_guard_turns##*" $name="}; _guard_turn=${_guard_turn%% *}; return 0; fi
  _guard_turn=
  while IFS= read -r line; do case $line in turn=*) _guard_turn=${line#turn=} ;; small=*) old=1 ;; esac; done 2>/dev/null < "$1"
  case $_guard_turn in ''|*[!0-9]*) line=${name%%-*}; _guard_turn=$(( 10#$line / 1000000000 + 7200 )) ;; *) old=1 ;; esac
  [ -n "$old" ] || return 0   # not written to its end yet: read again next time
  [ "${#_guard_turns}" -gt 8000 ] && _guard_turns=' '
  _guard_turns="$_guard_turns$name=$_guard_turn "
}
_guard_next_polls=0
_guard_my_turn() {
  local f name ahead=0 place=0 free=0 s keep=$GUARD_LOCK_DIR mine=${_guard_ticket##*/} my_turn
  _guard_nap=2
  _guard_now_into
  # touch -c: a run that takes our place (GUARD_KEEP_PLACE) can remove the ticket just before the touch, which must not
  # make it again, empty, at the place given up; a new one at the back then
  if [ -f "$_guard_ticket" ] && ! _guard_seen_live "touched $mine"; then
    touch -c "$_guard_ticket" 2>/dev/null; _guard_see "touched $mine" $(( GUARD_TICKET_STALE / 10 ))
  fi
  if [ ! -f "$_guard_ticket" ]; then _guard_ticket_new "$1" "$2"; mine=${_guard_ticket##*/}; fi
  _guard_turn_into "$_guard_ticket"; my_turn=$_guard_turn
  for f in "$GUARD_QUEUE_DIR"/*; do
    [ -f "$f" ] || continue
    name=${f##*/}
    [ "$name" = "$mine" ] && continue
    _guard_turn_into "$f"
    [ "$_guard_turn" -lt "$my_turn" ] || { [ "$_guard_turn" = "$my_turn" ] && [[ $name < $mine ]]; } || continue
    place=$(( place + 1 ))
    [ "$ahead" -ge "$GUARD_SLOTS" ] && continue
    _guard_ticket_why_into "$f"
    if [ -n "$_guard_why" ]; then
      echo "[guard] queue: removing the ticket of PID ${name##*-} ($_guard_why)" >&2
      rm -f "$f"; continue
    fi
    ahead=$(( ahead + 1 ))
  done
  if [ "$ahead" -ge "$GUARD_SLOTS" ]; then
    _guard_nap=$(( 2 * (place - GUARD_SLOTS + 2) ))
    [ "$_guard_nap" -gt "${GUARD_QUEUE_NAP:-30}" ] && _guard_nap=${GUARD_QUEUE_NAP:-30}
    return 1
  fi
  _guard_next_polls=$(( _guard_next_polls + 1 ))
  [ "$_guard_next_polls" -gt 20 ] && _guard_nap=5
  for (( s = 0; s < GUARD_SLOTS; s++ )); do
    _guard_slot_dir_into "$s"
    _guard_slot_held || free=$(( free + 1 ))
  done
  GUARD_LOCK_DIR=$keep
  [ "$ahead" -lt "$free" ]
}

# takes slot dir $GUARD_LOCK_DIR if it is free, or stale (then taken over); true on success
_guard_take_slot() {
  _guard_slot_held && return 1
  mkdir "$GUARD_LOCK_DIR" 2>/dev/null && return 0
  local why pid
  why=$(_guard_stale_reason)
  [ -n "$why" ] || return 1
  pid=$(_guard_lock_pid)
  # two waiters can both judge it stale; re-reading the pid first makes the race tiny, not zero
  if [ "$(_guard_lock_pid)" = "$pid" ]; then
    echo "[guard] removing stale lock (slot $s): $why" >&2
    _guard_drop_lock
  fi
  mkdir "$GUARD_LOCK_DIR" 2>/dev/null
}

# the small-job slot may be used by this hold, now
_guard_small_ok() {
  [ "${GUARD_SMALL:-0}" = 1 ] && [ "$GUARD_SLOTS" -le 4 ] && [ ! -e "$_guard_lock_base.nosmall" ] || return 1
  [ "${_guard_gb:=$(_guard_total_gb)}" -ge "${GUARD_SMALL_MIN_GB:-24}" ] || return 1
  guard_game_into; [ -z "$GUARD_GAME" ]
}

# told once to a run that starts to wait undeclared: most of the short ones on Dec 24 2026 did not know
_guard_small_hint() {
  [ "${GUARD_SMALL:-0}" != 1 ] && [ "$GUARD_SLOTS" -le 4 ] && [ "$_guard_lock_base" = "${_guard_heavy_base:-}" ] || return 0
  echo "[guard] at most $_guard_small_max_mb MB and $(( _guard_small_max_s / 60 )) min in all? GUARD_SMALL=1 uses the small-job slots, past the long runs"
}

# the second small slot may be used, now: free RAM for this job at its limit, for the other small one still to grow to
# its own, and for the floor. All of the other's limit counts, though it holds part of it already: the margin for the
# long runs, which grow after their launch.
_guard_small2_ok() {
  [ "$GUARD_SMALL_SLOTS" -ge 2 ] 2>/dev/null || return 1
  _guard_free_into
  [ "${GUARD_FREE:-0}" -ge $(( 2 * _guard_small_max_mb + GUARD_SMALL_FLOOR_MB )) ]
}

# Whose turn it is among the small jobs (#2823): the lowest `due`, the time it queued plus six times how long it says it
# takes, so a 40 s bench passes the 8 min checks that came up to three quarters of an hour before it, and no job waits
# for ever. A waiter with a guard.sh from before has no `due` and goes by age alone: it is let through once it is the
# oldest small job of all, and passed until then. Never the two rules against each other, each waiting for the other.
_guard_small_turn() {
  local f name line small due my_due= mine=${_guard_ticket##*/} oldest=
  _guard_now_into
  while IFS= read -r line; do case $line in due=*) my_due=${line#due=} ;; esac; done 2>/dev/null < "$_guard_ticket"
  for f in "$GUARD_QUEUE_DIR"/*; do   # by age
    name=${f##*/} small=0 due=
    [ "$name" = "$mine" ] && { [ -n "$my_due" ] || return 0; oldest=1; continue; }
    while IFS= read -r line; do
      case $line in small=1) small=1 ;; due=*) due=${line#due=} ;; esac
    done 2>/dev/null < "$f"
    [ "$small" = 1 ] || continue
    if [ -n "$my_due" ] && [ -n "$oldest" ]; then   # does it go before us? if not, no look at its process
      [ -n "$due" ] || continue
      [ "$due" -lt "$my_due" ] || { [ "$due" = "$my_due" ] && [[ $name < $mine ]]; } || continue
    fi
    _guard_ticket_why_into "$f"; [ -z "$_guard_why" ] || continue
    [ -n "$my_due" ] && [ -n "$due" ] || return 1   # by age: it is older than us, or the oldest of all
    oldest=1
    [ "$due" -lt "$my_due" ] || { [ "$due" = "$my_due" ] && [[ $name < $mine ]]; } || continue
    return 1
  done
  return 0
}

# how long a job says it takes, in seconds, into _guard_says: the "~40 s", "~3 min", "~6-12 min", "~2 h" of what it is.
# Nothing when it says nothing, or the time of a part only ("~4 min a place"), which would let a long one pass as short.
_guard_says_into() { # <what>
  local rest
  _guard_says=
  [[ $1 =~ ~\ ?([0-9]+)(\.[0-9]+)?(-([0-9]+))?\ ?(s|min|h)(ecs?|econds?|s|utes?|ours?|rs?)?([^a-zA-Z]|$) ]] || return 0
  rest=${1#*"${BASH_REMATCH[0]}"}
  case "${BASH_REMATCH[7]}$rest" in ' a '*|' each'*|' per '*|/*) return 0 ;; esac
  _guard_says=$(( 10#${BASH_REMATCH[4]:-${BASH_REMATCH[1]}} ))
  case ${BASH_REMATCH[5]} in min) _guard_says=$(( _guard_says * 60 )) ;; h) _guard_says=$(( _guard_says * 3600 )) ;; esac
}
# the same for a small job: GUARD_SMALL_S first; 300 when it says nothing
_guard_small_says_into() { # <what>
  _guard_says=${GUARD_SMALL_S:-}
  [ -n "$_guard_says" ] || _guard_says_into "$1"
  case $_guard_says in ''|*[!0-9]*) _guard_says=300 ;; esac
  _guard_says=$(( 10#$_guard_says ))
  [ "$_guard_says" -le "$_guard_small_max_s" ] || _guard_says=$_guard_small_max_s
}

# one try for a slot, true with it in GUARD_LOCK_DIR and the caller's s: a small job's own first, which leaves the
# normal ones to the long runs; then, in the queue's turn, the first free one, slot 0 first (a lone run keeps
# today's lock and ports). $1 what, $2 max_hold
_guard_try_slots() {
  local small=0
  if _guard_small_ok; then
    small=10
    if _guard_small_turn; then
      small=4
      s=$GUARD_SMALL_SLOT; _guard_slot_dir_into "$s"
      _guard_take_slot && return 0
      s=$(( GUARD_SMALL_SLOT + 1 )); _guard_slot_dir_into "$s"
      _guard_small2_ok && _guard_take_slot && return 0
      GUARD_LOCK_DIR=$_guard_lock_base
    fi
  fi
  if _guard_my_turn "$1" "$2"; then
    for (( s = 0; s < GUARD_SLOTS; s++ )); do
      _guard_slot_dir_into "$s"
      _guard_take_slot && return 0
    done
  fi
  # the first small job looks at its slot more often than its place among all would have it
  [ "$small" -gt 0 ] && [ "$_guard_nap" -gt "$small" ] && _guard_nap=$small
  GUARD_LOCK_DIR=$_guard_lock_base
  return 1
}

# its limits into _guard_small_mb and _guard_small_s: the env may lower them, never raise them
_guard_small_limits_into() {
  _guard_small_mb=${GUARD_SMALL_MB:-$_guard_small_max_mb} _guard_small_s=${GUARD_SMALL_S:-$_guard_small_max_s}
  [ "$_guard_small_mb" -le "$_guard_small_max_mb" ] 2>/dev/null || _guard_small_mb=$_guard_small_max_mb
  [ "$_guard_small_s" -le "$_guard_small_max_s" ] 2>/dev/null || _guard_small_s=$_guard_small_max_s
}

# a small job's hold: what its declaration allows, plus the wait for RAM and a minute to end
_guard_small_hold() { echo $(( _guard_small_max_s + ${GUARD_NEED_WAIT:-600} + 60 )); }

# starts the watcher of a small hold just taken (its info written), nothing for another; $1 the owner's PID
_guard_small_pid=
_guard_small_start() {
  [ "${GUARD_SMALL:-0}" = 1 ] || return 0
  rm -f "$GUARD_LOCK_DIR.over" "$GUARD_LOCK_DIR.from"   # the last hold's; here, not in the watcher: the first run writes .from
  _guard_small_watch "$1" > /dev/null 2>&1 &
  _guard_small_pid=$!
}

# Watches a small job (started with its hold, dies with its owner): every GUARD_SMALL_EVERY s the memory of all its
# processes and the time since its first run started; over either, writes why to <slot dir>.over and kills what
# the owner runs, all but its shells, again each round, so nothing goes on. $1 the owner's PID
_guard_small_watch() {
  local owner=$1 dir=$GUARD_LOCK_DIR over=$GUARD_LOCK_DIR.over from=$GUARD_LOCK_DIR.from hold mb s used t0 p name why=
  hold="$owner $(_guard_field started)"
  _guard_small_limits_into; mb=$_guard_small_mb s=$_guard_small_s
  while kill -0 "$owner" 2>/dev/null && [ "$(cat "$dir/pid" 2>/dev/null)" = "$owner" ]; do
    if [ -z "$why" ] && [ -s "$from" ]; then
      t0=$(cat "$from"); used=$(_guard_hold_mb "$owner")
      if [ "${used:-0}" -gt "$mb" ]; then why="137 it uses $used MB, a small job may use $mb"
      elif [ $(( $(date +%s) - ${t0:-0} )) -gt "$s" ]; then why="124 it ran over ${s}s, all a small job may take"; fi
      [ -n "$why" ] && { printf '%s\n%s\n' "$hold" "$why" > "$over"; }
    fi
    if [ -n "$why" ]; then
      for p in $(_guard_tree "$owner"); do
        [ "$p" = "$owner" ] && continue
        _guard_name_into "$p"
        name=${name##*/}
        case ${name%.exe} in ''|bash|sh|sleep|ps|awk|cat|taskkill|powershell) ;; *) _guard_kill_tree "$p" ;; esac
      done
      sleep 1
    else sleep "$GUARD_SMALL_EVERY"; fi
  done
}

# the memory of a hold in whole MB: every process under its owner. On Windows the shells' children, then theirs as
# Windows sees them (the real Godot under its _console.exe); a child is younger than its parent, or the PID is reused.
# With a second argument the shared compiler server too: a game build's memory is there, under nobody (#3433)
_guard_hold_mb() { # <pid> [compiler]
  local p w=
  _guard_windows || { p=$(_guard_mem_mb "$1"); [ -n "${2:-}" ] && w=$(_guard_compiler_mb); echo $(( ${p:-0} + ${w:-0} )); return; }
  w=$(_guard_holds_windows "$1${2:+:compiler}"); w=${w##* }; echo "${w:-0}"
}
# every process with its parent, start and memory in one call to Windows, then the sum under each group of
# "<name>=<pid>,<pid>;...": 0.1 s of CPU, where a PowerShell and the WMI service took over 1 s, every 3 s on a busy PC (#3537).
# Offsets: SYSTEM_PROCESS_INFORMATION, 64 bit; a compiler server is told by its command line, as below.
_guard_holds_py='import ctypes as C,sys
n=C.windll.ntdll;k=C.windll.kernel32;z=C.c_ulong(1<<20)
while 1:
 b=C.create_string_buffer(z.value);r=n.NtQuerySystemInformation(5,b,len(b),C.byref(z))&0xffffffff
 if r!=0xC0000004:break
 z.value+=1<<17
if r:sys.exit(1)
u=lambda o,s=8:int.from_bytes(b[o:o+s],"little");P={};K={};o=0
while 1:
 i=u(o+80);w=u(o+64);c=C.string_at(w,u(o+56,2)).decode("utf-16le","replace").lower() if w else ""
 P[i]=(u(o+32),u(o+144),c);K.setdefault(u(o+88),[]).append(i);d=u(o,4)
 if not d:break
 o+=d
def line(i):
 h=k.OpenProcess(0x1000,0,i);t=C.create_string_buffer(65536)
 if not h:return ""
 r=n.NtQueryInformationProcess(C.c_void_p(h),60,t,len(t),None);k.CloseHandle(C.c_void_p(h))
 return "" if r else t.raw[16:16+int.from_bytes(t[0:2],"little")].decode("utf-16le","replace")
for g in sys.argv[1].split(";"):
 a,_,w=g.partition("=");q=[int(x) for x in w.split(",") if x];s=set();m=0
 if q and a.endswith(":compiler"):q+=[i for i,p in P.items() if p[2]=="vbcscompiler.exe" or p[2]=="dotnet.exe" and "VBCSCompiler" in line(i)]
 while q:
  i=q.pop()
  if i in s or i not in P:continue
  s.add(i);m+=P[i][1];q+=[c for c in K.get(i,()) if P[c][0]>=P[i][0]]
 print(a,round(m/1048576))'
# several at once, a line "<what was asked> <MB>" each: one look and one ps for all (#3521: one each took 3.5-6.4 s for four)
_guard_holds_windows() { # <pid or pid:compiler>...
  local wins groups
  # each hold's processes as Windows numbers them, from one ps: a line may start with its state (S, I, O)
  groups=$(ps -al 2>/dev/null | awk -v asked="$*" 'NR > 1 { sub(/^[A-Z]/, ""); kids[$2] = kids[$2] " " $1; win[$1] = $4 }
    END { n = split(asked, r, " "); for (g = 1; g <= n; g++) { q = r[g]; sub(/:.*/, "", q); s = ""
      while (q != "") { m = split(q, a, " "); q = ""; for (i = 1; i <= m; i++) { if (a[i] in win) s = s "," win[a[i]]; q = q kids[a[i]] } }
      printf "%s%s=%s", (g > 1 ? ";" : ""), r[g], substr(s, 2) } }')
  # GUARD_HOLDS_PS=1, no Python, or one that says nothing (the Store's stand-in): PowerShell
  if [ -z "${GUARD_HOLDS_PS:-}" ]; then
    wins=$(python -I -S -c "$_guard_holds_py" "$groups" 2>/dev/null | tr -d '\r')
    [ -n "$wins" ] && { echo "$wins"; return 0; }
  fi
  powershell -NoProfile -NonInteractive -c "\$all = Get-CimInstance Win32_Process -Property ProcessId,ParentProcessId,WorkingSetSize,CreationDate
    \$by = @{}; \$kids = @{}; foreach (\$p in \$all) { \$by[[int]\$p.ProcessId] = \$p; \$k = [int]\$p.ParentProcessId; if (-not \$kids[\$k]) { \$kids[\$k] = @() }; \$kids[\$k] += \$p }
    foreach (\$g in '$groups'.Split(';')) { \$name, \$wins = \$g.Split('='); \$seen = @{}; \$sum = 0; \$q = New-Object Collections.Queue
      foreach (\$i in \$wins.Split(',')) { if (\$i) { \$q.Enqueue([int]\$i) } }
      if (\$q.Count -and \$name -like '*:compiler') { foreach (\$p in Get-CimInstance Win32_Process -Filter \"(Name='dotnet.exe' or Name='VBCSCompiler.exe') and CommandLine like '%VBCSCompiler%'\") { \$q.Enqueue([int]\$p.ProcessId) } }
      while (\$q.Count) { \$i = \$q.Dequeue(); \$p = \$by[\$i]; if (\$seen[\$i] -or -not \$p) { continue }; \$seen[\$i] = 1; \$sum += \$p.WorkingSetSize
        foreach (\$c in \$kids[\$i]) { if (\$c -and \$c.CreationDate -ge \$p.CreationDate) { \$q.Enqueue([int]\$c.ProcessId) } } }
      \"\$name \$([int](\$sum / 1MB))\" }" 2>/dev/null | tr -d '\r'
}
# the same, shared between all who wait for GUARD_USED_S (5) s, into GUARD_HOLDS: a line each, a newline before the first
GUARD_USED_S=${GUARD_USED_S:-5}
_guard_holds_into() { # <pid or pid:compiler>...
  local f=$_guard_heavy_base.used at= r
  GUARD_HOLDS=
  if [ "$GUARD_USED_S" -gt 0 ] && { read -r at < "$f"; } 2>/dev/null && [ $(( $(date +%s) - ${at:-0} )) -lt "$GUARD_USED_S" ] 2>/dev/null; then
    GUARD_HOLDS=$'\n'$(sed 1d "$f" 2>/dev/null)$'\n'
    for r; do [[ $GUARD_HOLDS == *$'\n'"$r "* ]] || { GUARD_HOLDS=; break; }; done
    [ -n "$GUARD_HOLDS" ] && return 0
  fi
  at=$(date +%s)
  if _guard_windows && [ -z "${GUARD_HOLDS_EACH:-}" ]; then GUARD_HOLDS=$(_guard_holds_windows "$@")
  else for r; do GUARD_HOLDS="$GUARD_HOLDS$r $(if [ "${r%:*}" = "$r" ]; then _guard_hold_mb "$r"; else _guard_hold_mb "${r%:*}" compiler; fi)"$'\n'; done; fi
  [ -n "$GUARD_HOLDS" ] || return 0
  [ "$GUARD_USED_S" -gt 0 ] && { printf '%s\n%s\n' "$at" "$GUARD_HOLDS" > "$f.${BASHPID:-$$}" && mv -f "$f.${BASHPID:-$$}" "$f"; } 2>/dev/null
  GUARD_HOLDS=$'\n'$GUARD_HOLDS$'\n'
}

# this process's hold is a small job's (its own or a parent's): true, with its slot dir in _guard_small_dir
_guard_in_small() {
  [ "$_guard_have_lock" = 1 ] || [ -n "${GUARD_LOCK_HELD:-}" ] || return 1
  _guard_small_dir=$(_guard_slot_dir "${GUARD_SLOT:-0}")
  grep -q '^small=1' "$_guard_small_dir/info" 2>/dev/null
}

# the code and reason this small hold was stopped with, into _guard_over (empty: it was not)
_guard_small_over_into() {
  local hold; _guard_over=
  hold="$(cat "$_guard_small_dir/pid" 2>/dev/null) $(sed -n 's/^started=//p' "$_guard_small_dir/info" 2>/dev/null)"
  [ -s "$_guard_small_dir.over" ] && [ "$(head -1 "$_guard_small_dir.over")" = "$hold" ] && _guard_over=$(sed -n 2p "$_guard_small_dir.over")
}

# this shell's PID, a subshell's too: BASHPID, or on bash 3.2 (macOS, no BASHPID) the parent of a
# child it starts. Call it as a plain command, never in $(...): that would be another subshell.
_guard_self_pid() { if [ -n "${BASHPID:-}" ]; then echo "$BASHPID"; else sh -c 'echo $PPID'; fi; }
_guard_my_pid=

# A job that only waits (its turn, RAM, the end of a video game) says so to every guard_run above it (#3416): with 15 builds
# waiting, a build's guard_run killed it at the RAM floor while it queued, which freed nothing and lost its place, three times
# in a morning. GUARD_QUEUE_MARKS holds those runs' marks, one per line; the waiter's file is <mark>.q.<its PID>, so one that
# died says nothing. _guard_keep_queued=1: between two waits of one job it still counts as waiting.
_guard_keep_queued=
_guard_queue_marks() { # on|off
  [ -n "${GUARD_QUEUE_MARKS:-}" ] || return 0
  local m me=${BASHPID:-}
  [ -n "$me" ] || me=$(exec sh -c 'echo $PPID')
  while IFS= read -r m; do
    [ -n "$m" ] || continue
    if [ "$1" = on ]; then : > "$m.q.$me"; else rm -f "$m.q.$me"; fi
  done 2>/dev/null <<< "$GUARD_QUEUE_MARKS"
  return 0
}
_guard_queued() { _guard_queue_marks on; }
_guard_unqueued() { [ -n "$_guard_keep_queued" ] || _guard_queue_marks off; }
# true when something under the run with this mark waits
_guard_is_queued() {
  local f
  for f in "$1".q.*; do [ -e "$f" ] && kill -0 "${f##*.}" 2>/dev/null && return 0; done
  return 1
}

# Gaming guard (#2611, docs/notes/general/gaming-guard.md): the Windows service that shrinks the project's use of the
# machine while a person plays writes what it allows to $GUARD_GAME_DIR/state. guard_game_into sets GUARD_GAME (the
# game, empty for none, or when the service has been silent for 60 s), GUARD_GAME_ROOM, GUARD_GAME_LEVEL, GUARD_GAME_OWNER.
GUARD_GAME_DIR=${GAMING_GUARD_DIR:-${USERPROFILE:-$HOME}/.unitsport-gaming-guard}
guard_game_into() {
  GUARD_GAME= GUARD_GAME_ROOM=1 GUARD_GAME_LEVEL= GUARD_GAME_OWNER=
  [ -r "$GUARD_GAME_DIR/state" ] || return 0
  local k v beat=0
  while IFS='=' read -r k v; do
    case $k in beat) beat=$v ;; game) GUARD_GAME=$v ;; room) GUARD_GAME_ROOM=$v ;; level) GUARD_GAME_LEVEL=$v ;; owner) GUARD_GAME_OWNER=$v ;; esac
  done 2>/dev/null < "$GUARD_GAME_DIR/state"
  [ -n "$GUARD_GAME" ] && { _guard_now_into; [ $(( _guard_now - ${beat:-0} )) -gt 60 ] && GUARD_GAME=; }
  return 0
}
# Whether a build may use the shared compiler server (VBCSCompiler): prints true or false, also in GUARD_SHARED, the
# reason in GUARD_SHARED_WHY. The caller's UseSharedCompilation wins; never while a game runs; else only with
# GUARD_SHARED_COMPILER_MB free (10240: the server's 6 GB, a check and the floor), less what a running server holds now
# (any `dotnet build` by hand starts one), 3072 at least.
_guard_compiler_mb() { # the MB the shared compiler server holds now, nothing when none runs
  if _guard_windows; then
    powershell -NoProfile -c "\$s = @(Get-CimInstance Win32_Process -Filter \"Name='dotnet.exe' or Name='VBCSCompiler.exe'\" | Where-Object CommandLine -like '*VBCSCompiler*')
      if (\$s.Count) { [int]((\$s | Measure-Object PrivatePageCount -Sum).Sum / 1MB) }" 2>/dev/null | tr -dc '0-9'
  else ps -eo rss=,args= 2>/dev/null | awk '/VBCSCompiler/ && !/awk/ { n += $1; f = 1 } END { if (f) printf "%d", n / 1024 }'; fi
}
guard_shared_compiler() {
  local need=${GUARD_SHARED_COMPILER_MB:-10240} server= mb=
  GUARD_SHARED=false
  guard_game_into
  if [ -n "${UseSharedCompilation:-}" ]; then
    GUARD_SHARED=$UseSharedCompilation GUARD_SHARED_WHY="UseSharedCompilation is set"
  elif [ -n "$GUARD_GAME" ]; then
    GUARD_SHARED_WHY="a game is running"
  else
    _guard_free_into
    # what a running server holds is taken already, no more than that: an idle one is down to 300 MB and grows back (#3282)
    [ "$GUARD_FREE" -lt "$need" ] && mb=$(_guard_compiler_mb)
    if [ -n "$mb" ]; then need=$(( need - mb )) server=", its server holds $mb"; [ "$need" -lt 3072 ] && need=3072; fi
    [ "$GUARD_FREE" -ge "$need" ] && GUARD_SHARED=true
    GUARD_SHARED_WHY="$GUARD_FREE MB free, $need needed$server"
  fi
  echo "$GUARD_SHARED"
}
# this checkout as the service names it: c:/users/.../unitsportswitzerland-123
_guard_checkout_into() {
  _guard_checkout=$(pwd -W 2>/dev/null || pwd)
  while [ ! -f "$_guard_checkout/project.godot" ] && [[ $_guard_checkout == */*/* ]]; do _guard_checkout=${_guard_checkout%/*}; done
  _guard_checkout=$(printf %s "$_guard_checkout" | tr '[:upper:]' '[:lower:]')
}
# _guard_game_wait lock|godot|tool|build: wait while a game runs and the service has no room for this (one worktree at a
# time; a tool waits only when RAM is short, a build of the game always). A Godot also claims its launch, so two waiters never start into the same
# room. False after GUARD_GAME_WAIT (3600) s.
_guard_game_wait() {
  guard_game_into
  [ -n "$GUARD_GAME" ] || return 0
  _guard_queued
  local rc=0; _guard_game_wait_for "$1" || rc=$?
  _guard_unqueued
  return $rc
}
_guard_game_wait_for() {
  local waited=0 max=${GUARD_GAME_WAIT:-3600} ok
  _guard_checkout_into
  while [ -n "$GUARD_GAME" ]; do
    ok=0
    case $1 in
      tool) [ "$GUARD_GAME_LEVEL" = game ] && ok=1 ;;
      build) ;;   # a build of the game needs 5 GB of the 6 the whole project has then, and its compiler died of it (#2764)
      *) [ -z "$GUARD_GAME_OWNER" ] || [ "$GUARD_GAME_OWNER" = "$_guard_checkout" ] && [ "$GUARD_GAME_ROOM" = 1 ] && ok=1
         [ $ok = 1 ] && [ "$1" = godot ] && { mkdir "$GUARD_GAME_DIR/claim" 2>/dev/null || ok=0; } ;;
    esac
    [ $ok = 1 ] && return 0
    if [ "$waited" -ge "$max" ]; then
      echo "[guard] a person is playing $GUARD_GAME: still no room after ${waited}s, not started. Do work that starts nothing heavy, or run 'bash tools/gaming-guard/wait.sh' in the background: it ends when the game is over" >&2
      return 1
    fi
    [ $(( waited % 300 )) -eq 0 ] && echo "[guard] a person is playing $GUARD_GAME: waiting for room (${GUARD_GAME_OWNER:-no run} going, level $GUARD_GAME_LEVEL)" >&2
    sleep 2; waited=$(( waited + 2 ))
    guard_game_into
  done
  return 0
}
# true when the service stopped a Godot of this checkout since $1 (epoch s)
_guard_game_stopped() {
  [ -n "$1" ] && [ -r "$GUARD_GAME_DIR/killed" ] || return 1
  local t root why
  _guard_checkout_into
  while IFS='|' read -r t root why; do
    [ "${t:-0}" -ge "$1" ] && [ "$root" = "$_guard_checkout" ] && { _guard_game_why=$why; return 0; }
  done < <(tail -n 200 "$GUARD_GAME_DIR/killed" 2>/dev/null)
  return 1
}

guard_lock() {
  local max=${1:-$GUARD_WAIT} hold=${2:-3600} waited=0 told=0 s what=${GUARD_WHAT:-$0 $*}
  if _guard_held_above; then
    export GUARD_SLOT GUARD_LOCK_HELD=${GUARD_LOCK_HELD:-nested}
    echo "[guard] heavy-run slot $GUARD_SLOT is held by PID $(_guard_lock_pid), a parent of this one: running under it" >&2
    return 0
  fi
  _guard_game_wait lock || return 1   # before the queue: a waiter for a game must not block the others behind it
  [ "${GUARD_SMALL:-0}" = 1 ] && hold=$(_guard_small_hold)
  _guard_ticket_new "$what" "$hold"
  _guard_queued
  while :; do
    _guard_try_slots "$what" "$hold" && break
    if [ -n "${_guard_moves:-}" ]; then   # a small build in the game's lane while a person plays: is the game over?
      GUARD_GAME_DIR=$_guard_moves guard_game_into
      [ -n "$GUARD_GAME" ] || { _guard_ticket_drop; _guard_unqueued; return 76; }
    fi
    [ -n "${_guard_leave:-}" ] && [ -e "$_guard_leave" ] && { _guard_ticket_drop; _guard_unqueued; return 76; }   # guard_tests_now
    if [ "$waited" -ge "$max" ]; then
      echo "[guard] all $GUARD_SLOTS heavy-run slots still held after ${waited}s: $(guard_status | head -1)" >&2
      _guard_ticket_drop; _guard_unqueued
      return 1
    fi
    [ "$waited" -ge "$told" ] && { guard_status >&2; [ "$told" = 0 ] && _guard_small_hint >&2; told=$(( waited + 600 )); }
    sleep "$_guard_nap"; waited=$(( waited + _guard_nap ))
  done
  _guard_ticket_drop; _guard_unqueued
  GUARD_SLOT=$s
  export GUARD_SLOT
  _guard_self_pid > "$GUARD_LOCK_DIR/pid"
  _guard_my_pid=$(_guard_lock_pid)
  printf 'started=%s
max_hold=%s
what=%s
small=%s
' "$(date +%s)" "$hold" "${GUARD_WHAT:-$0 $*}" "${GUARD_SMALL:-0}" > "$GUARD_LOCK_DIR/info"
  touch "$GUARD_LOCK_DIR/beat"
  # heartbeat: dies with its owner, so a dead or PID-reused owner goes stale in GUARD_STALE s. A slot taken
  # over (held past max_hold + 120 s) is no longer this owner's: the beat stops touching the new holder's
  # file and kills the Godots the owner still runs, which would otherwise go on outside any slot (#2280)
  local owner=$_guard_my_pid
  ( while kill -0 "$owner" 2>/dev/null && [ -d "$GUARD_LOCK_DIR" ]; do
      _guard_lock_pid_into
      if [ "$_guard_pid" != "$owner" ]; then _guard_kill_godots "$owner" "lost the slot (held past its max)"; break; fi
      { echo > "$GUARD_LOCK_DIR/beat"; } 2>/dev/null; sleep "$GUARD_BEAT"   # written, not touched: no process
    done ) &
  _guard_beat_pid=$!
  _guard_have_lock=1
  _guard_small_start "$owner"
}

guard_unlock() {
  [ "$_guard_have_lock" = 1 ] || return 0
  [ -n "$_guard_beat_pid" ] && kill "$_guard_beat_pid" 2>/dev/null
  _guard_beat_pid=
  [ -n "$_guard_small_pid" ] && kill "$_guard_small_pid" 2>/dev/null
  _guard_small_pid=
  # a Godot this holder started and left running would go on outside the slot (#2280)
  _guard_kill_godots "$_guard_my_pid" "released the slot"
  [ "$(_guard_lock_pid)" = "$_guard_my_pid" ] && _guard_drop_lock
  _guard_have_lock=0
}

# _guard_kill_godots <owner> <why>: kill every Godot under a slot's owner (Git Bash / Linux tree, each with
# its own process tree), never the owner or anything else (#2280)
_guard_kill_godots() {
  local owner=$1 p name
  [ -n "$owner" ] || return 0
  for p in $(_guard_tree "$owner"); do
    [ "$p" = "$owner" ] && continue
    _guard_name_into "$p"
    [[ "${name##*/}" == *[Gg][Oo][Dd][Oo][Tt]* ]] || continue
    echo "[guard] PID $owner $2: killing its Godot, PID $p, and its children" >&2
    _guard_kill_tree "$p"
  done
}

# a PID and all its descendants as Git Bash / Linux sees them (ps -ef pid/ppid), the PID first
_guard_tree() { # <pid> [ps -ef's own output]
  local walk='NR > 1 { kids[$3] = kids[$3] " " $2 }
    END { q = root; while (q != "") { n = split(q, a, " "); q = ""; for (i = 1; i <= n; i++) { print a[i]; q = q kids[a[i]] } } }'
  if [ -n "${2:-}" ]; then awk -v root="$1" "$walk" <<< "$2"; else ps -ef 2>/dev/null | awk -v root="$1" "$walk"; fi
}
# a process's program, into the variable name, empty for one that is gone. Read, not cat: three programs for each helper that had
# ended by then took 0.2 s apiece at the end of every build (#3521)
_guard_name_into() { # <pid>
  name=; { read -r name < "/proc/$1/exename" || [ -n "$name" ] || read -r name < "/proc/$1/comm" || :; } 2>/dev/null
  [ -n "$name" ] || [ -d /proc/self ] || name=$(ps -o comm= -p "$1" 2>/dev/null)
  return 0
}

# one run's memory in whole MB, its whole tree: macOS's footprint (top's MEM: compressed and swapped pages
# too), Linux's resident size; 0 on Windows (not measured there)
_guard_mem_mb() {
  _guard_windows && { echo 0; return; }
  local p m total=0
  for p in $(_guard_tree "$1"); do
    if [ "$(uname)" = Darwin ]; then
      m=$(top -l 1 -pid "$p" -stats mem 2>/dev/null | tail -1 | tr -d ' +-' | awk '/G$/ { print int($0 * 1024); next } /M$/ { print int($0); next } { print 0 }')
    else
      m=$(( $(ps -o rss= -p "$p" 2>/dev/null | tr -dc '0-9' || echo 0) / 1024 ))
    fi
    total=$(( total + ${m:-0} ))
  done
  echo "$total"
}

# kill one PID we started, with everything it started
_guard_kill_tree() {
  local pid=$1 p
  if _guard_windows; then
    # taskkill /T follows Windows parentage only: a process Git Bash forked is not the Windows child
    # of its bash, so walk the Git Bash tree too; /T then takes each one's native children (the
    # real Godot under its _console.exe wrapper). Every Windows PID is read before anything dies, and the
    # tree dies leaves first, its root last: once a parent is killed its children's /proc entries can go
    # (#2280)
    local tree w wins=
    tree=$(_guard_tree "$pid")
    for p in $tree; do w=$(cat "/proc/$p/winpid" 2>/dev/null) && wins="$w $wins"; done
    for w in $wins; do taskkill //F //T //PID "$w" > /dev/null 2>&1; done
    for p in $tree; do kill -KILL "$p" 2>/dev/null; done
  else
    # the tree first: once its root is dead, its children belong to init and cannot be found (macOS
    # has no setsid, so there is no process group to kill instead)
    local tree; tree=$(_guard_tree "$pid")
    kill -TERM -- "-$pid" 2>/dev/null || kill -TERM $tree 2>/dev/null
    sleep 2
    kill -KILL -- "-$pid" 2>/dev/null || kill -KILL "$pid" 2>/dev/null
    for p in $tree $(_guard_tree "$pid"); do kill -KILL "$p" 2>/dev/null; done
  fi
}

# guard_nap <seconds>: the polls' sleep (#992). A FIFO read instead of the fork crashed Git Bash ("fifo_reader:
# fatal error - Can't add a client handler"), so it is plain sleep; guard_run no longer polls at all.
guard_nap() { sleep "$1"; }

# Auto lock (Dec 12 2026): a guard_run that starts a Godot takes a heavy-run slot for its script when nobody
# above it holds one. Scripts that sourced guard.sh and called guard_run without guard_lock (earthcheck.sh,
# shot queues, hand-written probes) ran beside the locked checks, and on a 16 GB machine shared by ~10
# sessions one two-client check was killed at the RAM floor 14 times in a row. The slot is owned by the
# script's own PID ($$), so the sibling runs a two-client script starts in the background share it instead of
# waiting on each other; it is released when that script exits (its heartbeat stops, the next taker finds the
# owner gone). Skipped when the lock is held already (guard_lock in this shell, GUARD_LOCK_HELD from a caller
# such as tools/test.sh) or with GUARD_AUTO_LOCK=0 (tools/test.sh admits its own jobs by RAM). Only a run
# whose command names a Godot binary takes it: builds, dotnet test and tool exes do not.
GUARD_AUTO_LOCK=${GUARD_AUTO_LOCK:-1}
_guard_auto_lock() {
  _guard_queued
  local rc=0; _guard_auto_lock_take "$@" || rc=$?
  _guard_unqueued
  return $rc
}
_guard_auto_lock_take() {
  [ "$GUARD_AUTO_LOCK" = 1 ] && [ "$_guard_have_lock" != 1 ] && [ -z "${GUARD_LOCK_HELD:-}" ] || return 0
  local a godot=0 owner=$$ pid s waited=0 told=0 max=${GUARD_AUTO_LOCK_WAIT:-$GUARD_WAIT} owner_beat quick=0 hold what=${GUARD_WHAT:-auto: $0}
  for a; do [[ "${a##*/}" == *[Gg][Oo][Dd][Oo][Tt]* ]] && { godot=1; break; }; done
  [ "$godot" = 1 ] || return 0
  # a parent holds a slot (#2280): run under it
  if _guard_held_above; then export GUARD_SLOT GUARD_LOCK_HELD=nested; return 0; fi
  # held for 2700 s at most (#2280): a job asking 10800 kept the one slot of a shared machine for hours
  hold=${GUARD_AUTO_HOLD:-$GUARD_AUTO_HOLD_CAP}
  case $hold in ''|*[!0-9]*) hold=$GUARD_AUTO_HOLD_CAP ;; esac
  [ "$hold" -gt "$GUARD_AUTO_HOLD_CAP" ] && hold=$GUARD_AUTO_HOLD_CAP
  [ "${GUARD_SMALL:-0}" = 1 ] && hold=$(_guard_small_hold)
  _guard_ticket_new "$what" "$hold"
  while :; do
    # a sibling run of this same script took it already (the pid file is written just after mkdir)
    _guard_all_slots_into
    for s in $_guard_slots; do
      _guard_slot_dir_into "$s"; pid=
      { read -r pid < "$GUARD_LOCK_DIR/pid"; } 2>/dev/null
      [ "$pid" = "$owner" ] && { _guard_ticket_drop; GUARD_SLOT=$s; export GUARD_SLOT GUARD_LOCK_HELD=auto; return 0; }
    done
    if _guard_try_slots "$what" "$hold"; then
      echo "$owner" > "$GUARD_LOCK_DIR/pid"
      _guard_ticket_drop
      printf 'started=%s\nmax_hold=%s\nwhat=%s\nsmall=%s\n' "$(date +%s)" "$hold" "$what" "${GUARD_SMALL:-0}" > "$GUARD_LOCK_DIR/info"
      touch "$GUARD_LOCK_DIR/beat"
      owner_beat=$GUARD_LOCK_DIR
      ( while kill -0 "$owner" 2>/dev/null && [ -d "$owner_beat" ]; do { echo > "$owner_beat/beat"; } 2>/dev/null; sleep "$GUARD_BEAT"; done ) > /dev/null 2>&1 &
      _guard_small_start "$owner"
      GUARD_SLOT=$s
      export GUARD_SLOT GUARD_LOCK_HELD=auto
      echo "[guard] auto lock: heavy-run slot $s/$GUARD_SLOTS taken for $0 (PID $owner) after ${waited}s" >&2
      return 0
    fi
    # a sibling may have just made the slot and not yet written its pid: look again shortly before queueing
    if [ "${quick:-0}" -lt 5 ]; then quick=$(( ${quick:-0} + 1 )); sleep 0.2; continue; fi
    if [ "$waited" -ge "$max" ]; then
      echo "[guard] auto lock: all $GUARD_SLOTS heavy-run slots still held after ${waited}s: $(guard_status | head -1)" >&2
      _guard_ticket_drop
      return 1
    fi
    [ "$waited" -ge "$told" ] && { told=$(( waited + 600 )); echo "[guard] auto lock: waiting for a heavy-run slot for $0"; guard_status; } >&2
    sleep "$_guard_nap"; waited=$(( waited + _guard_nap ))
  done
}

# A run that waited 85 min for the slot, then died at startup on the RAM floor, lost it all (#2280): the
# first run of a hold waits for its need with the slot kept (the heartbeat goes on, nobody jumps in), and
# gives up with a message, never half-way. A two-client script's clients do not wait: they start beside a server
# already using what was waited for. But a later launch with nothing of the hold running does (#3446): what the one before it
# gave back is gone by then, 5 of 9 stops at the floor one afternoon. Then it starts anyway, after GUARD_LATER_WAIT s, or
# GUARD_LATER_MAX in all its hold (`<slot>.later`): never worse than unchecked. The hold is the slot's pid and started time, written to `<slot>.ram`
# beside the lock dir, never in it (code from before #2305 drops a slot with `rmdir`, which a file it does not
# know about defeats), and a marker another hold left is just not this hold's. Without a slot (test.sh admits
# its jobs by RAM itself) or with GUARD_NEED_MB=0 there is no wait.
# What a job said it needs and does not use yet (#3282). Up to seven run side by side in three lanes, and each looked only
# at the RAM free as it started: two within minutes counted the same, and runs that had queued for hours were killed at the
# floor (186 times by 10:45 on Dec 28 2026). `<slot>.need` holds "pid started asked MB let-in"; it counts for GUARD_GROW_S
# from when the job asked, then from when it was let in: later its use shows in the free RAM, or it never needs it. Only
# who asked earlier counts, so no two wait for each other, and a job's own parent never does.
# The game's build goes first (#3420): its one slot stood idle more than half of its time, 22 builds behind it, since who had
# waited for RAM longer took what the build before it had just given back. It counts for whoever asked in the last
# GUARD_GROW_S (then for them as before, so they are held up 5 min at most), and counts itself only those let in.
# A small build is held up BUILD_SMALL_HOLD_S (60) by a game's build that waits: there nearly always is one, and it runs 82 s itself (#3500)
# What one let in has not taken yet counts less by the second, none of it after 300 s: gone in GUARD_GROW_FADE_S (150), though a quarter of
# what it said until then (0: whole; #3506). Counted whole, 4.1 GB stood reserved and unused (median of an hour on Dec 30 2026, 38 long runs and
# builds), and something waited for memory with over 6.2 GB free two thirds of the time. A job takes most of its RAM in 90 s; a long run
# then still takes 7 % of what it said in the median, 42 % at the 90th percentile.
GUARD_GROW_FADE_S=${GUARD_GROW_FADE_S:-150}
GUARD_GROW_S=${GUARD_GROW_S:-300}
_guard_promise() { # <slot dir> <pid started> <asked> <MB> <let in: a time, or 0>
  printf '%s %s %s %s\n' "$2" "$3" "$4" "$5" > "$1.need" 2>/dev/null
}
_guard_growth_into() { # <my slot dir> <when I asked> [how long a game's build that waits holds me up], the MB into GUARD_GROWTH
  local b=${BUILD_LOCK_DIR:-${TMPDIR:-${TEMP:-/tmp}}/unitsport-build.lock} t=${TESTS_LOCK_DIR:-${TMPDIR:-${TEMP:-/tmp}}/unitsport-tests.lock} f dir pid started asked mb in cur p n=0 chain= left keys= list=
  GUARD_GROWTH=0
  [ "$GUARD_GROW_S" -gt 0 ] 2>/dev/null || return 0
  for f in "$_guard_heavy_base".need "$_guard_heavy_base".*.need "$b".need "${b%.lock}-small.lock".need "${b%.lock}-small.lock".*.need "$t".need "${t%.lock}-short.lock".need "${t%.lock}-now.lock".need; do
    dir=${f%.need}
    [ -s "$f" ] && [ "$dir" != "$1" ] || continue
    read -r pid started asked mb in < "$f" 2>/dev/null
    [ -n "${in:-}" ] || continue
    _guard_now_into
    # (its claim lasts as long as it waits: one waited 625 s, and after 300 the others took what came free)
    if [ "$dir" = "$b" ] && [ "$in" = 0 ]; then [ $(( _guard_now - $2 )) -lt "${3:-$GUARD_GROW_S}" ] || continue
    elif [ $(( _guard_now - (in > asked ? in : asked) )) -ge "$GUARD_GROW_S" ]; then continue
    elif [ "$1" = "$b" ]; then [ "$in" -gt 0 ] || continue
    elif [ "$dir" = "$b" ] && [ $(( _guard_now - $2 )) -lt "$GUARD_GROW_S" ]; then :
    else [ "$asked" -lt "$2" ] || { [ "$asked" = "$2" ] && [[ $dir < $1 ]]; } || continue; fi
    cur=; { read -r cur < "$dir/pid"; } 2>/dev/null
    [ "$cur" = "$pid" ] && kill -0 "$pid" 2>/dev/null || continue
    _guard_fields_into "$dir/info"; [ "$_guard_f_started" = "$started" ] || continue
    if [ -z "$chain" ]; then
      p=${BASHPID:-$$} chain=" "
      while [ "${p:-0}" -gt 1 ] && [ "$n" -lt 64 ]; do chain="$chain$p "; _guard_ppid_into "$p"; p=$_guard_ppid_of; n=$(( n + 1 )); done
    fi
    [[ $chain == *" $pid "* ]] && continue
    # (the game's compiler is a server beside its build: 200 MB of its 5000 counted as used, the rest twice, #3433)
    [ "$in" -gt 0 ] || { GUARD_GROWTH=$(( GUARD_GROWTH + mb )); continue; }
    [ "$dir" = "$b" ] && pid=$pid:compiler
    keys="$keys $pid" list="$list$pid $in $mb"$'\n'
  done
  [ -n "$keys" ] || return 0
  _guard_holds_into $keys
  while read -r pid in mb; do
    [ -n "$pid" ] || continue
    cur=0; [[ $GUARD_HOLDS == *$'\n'"$pid "* ]] && { cur=${GUARD_HOLDS#*$'\n'"$pid "}; cur=${cur%%$'\n'*}; }
    left=$mb; [ "$GUARD_GROW_FADE_S" -gt 0 ] && left=$(( mb * (GUARD_GROW_FADE_S - (_guard_now - in)) / GUARD_GROW_FADE_S ))
    [ "$left" -lt $(( mb / 4 )) ] && left=$(( mb / 4 ))
    mb=$(( mb - ${cur:-0} )); [ "$mb" -gt "$left" ] && mb=$left
    [ "$mb" -gt 0 ] && GUARD_GROWTH=$(( GUARD_GROWTH + mb ))
  done <<< "$list"
  return 0
}

GUARD_LATER_WAIT=${GUARD_LATER_WAIT:-300} GUARD_LATER_MAX=${GUARD_LATER_MAX:-600}
# true when a program of this hold runs beside this launch: anything under its owner but shells, text tools and what this one
# runs in, seen twice, 1 s apart (the heartbeat's own date and touch are gone by then; on a busy PC they are not: nothing of Git Bash's own counts)
_guard_hold_runs() { # <the hold's pid>
  local p=${BASHPID:-$$} n=0 chain=" " name seen=
  while [ "${p:-0}" -gt 1 ] && [ "$n" -lt 64 ]; do chain="$chain$p "; _guard_ppid_into "$p"; p=$_guard_ppid_of; n=$(( n + 1 )); done
  for p in $(_guard_tree "$1"); do
    [[ $chain == *" $p "* ]] && continue
    _guard_name_into "$p"
    [[ $name == /usr/bin/* || $name == /bin/* || $name == /mingw* ]] && continue
    name=${name##*/}
    case ${name%.exe} in ''|bash|sh|sleep|ps|awk|gawk|cat|tee|grep|sed|tail|head|tr|cut|date|touch|powershell) ;; *) seen="$seen $p" ;; esac
  done
  [ -n "$seen" ] || return 1
  sleep 1
  for p in $seen; do kill -0 "$p" 2>/dev/null && return 0; done
  return 1
}
_guard_need_wait() {
  _guard_queued
  local rc=0; _guard_need_wait_for "$1" || rc=$?
  _guard_unqueued
  return $rc
}
# (5500: of 17 runs that said nothing, 11 peaked at 4.3-5.9 GB, #3511)
_guard_need_wait_for() {
  local log=$1 need=${GUARD_NEED_MB:-5500} max=${GUARD_NEED_WAIT:-600} dir hold waited=0 cap small=0 asked mb nap later=0 spent=0 was=
  _guard_in_small && { small=1; _guard_small_limits_into; need=$(( _guard_small_mb + GUARD_SMALL_FLOOR_MB )); }
  [ "$need" -gt 0 ] 2>/dev/null || return 0
  [ "$_guard_have_lock" = 1 ] || [ -n "${GUARD_LOCK_HELD:-}" ] || return 0
  dir=$(_guard_slot_dir "${GUARD_SLOT:-0}")
  hold="$(cat "$dir/pid" 2>/dev/null) $(sed -n 's/^started=//p' "$dir/info" 2>/dev/null)"
  [ "$hold" != " " ] || return 0
  if [ "$(cat "$dir.ram" 2>/dev/null)" = "$hold" ]; then
    [ "$small" = 1 ] && return 0   # (its time already counts)
    _guard_hold_runs "${hold%% *}" && return 0
    later=1; { read -r spent was < "$dir.later"; } 2>/dev/null
    [ "$was" = "$hold" ] || spent=0
    [ "$max" -gt "$GUARD_LATER_WAIT" ] && max=$GUARD_LATER_WAIT
    [ "$max" -gt $(( GUARD_LATER_MAX - spent )) ] && max=$(( GUARD_LATER_MAX - spent ))
  fi
  cap=$(guard_ram_cap_mb)
  [ "$cap" -gt 0 ] && [ "$need" -gt "$cap" ] && need=$cap
  mb=$need; [ "$small" = 1 ] && mb=$_guard_small_mb
  _guard_now_into; asked=$_guard_now
  _guard_promise "$dir" "$hold" "$asked" "$mb" 0
  while :; do
    _guard_free_into; GUARD_GROWTH=0 nap=$GUARD_POLL
    # (what the others still take is asked of every process on the machine: only when the rest is there, then twice as often)
    [ "$GUARD_FREE" -ge "$need" ] && { _guard_growth_into "$dir" "$asked"; [ "$GUARD_GROWTH" -gt 0 ] && nap=$(( (GUARD_POLL + 1) / 2 )); }
    if [ $(( GUARD_FREE - GUARD_GROWTH )) -ge "$need" ] || { [ "$later" = 1 ] && [ "$waited" -ge "$max" ]; }; then
      [ "$later" = 1 ] && [ "$waited" -gt 0 ] && { { echo "$(( spent + waited )) $hold" > "$dir.later"; } 2>/dev/null
        echo "[guard] a later launch of this slot starts after ${waited}s, ${GUARD_FREE} MB free, ${GUARD_GROWTH} of it for jobs that just started (it asked for ${need})" | tee -a "$log" >&2; }
      echo "$hold" > "$dir.ram" 2>/dev/null
      _guard_now_into; _guard_promise "$dir" "$hold" "$asked" "$mb" "$_guard_now"
      [ "$small" = 1 ] && date +%s > "$dir.from"   # a small job's time counts from here, not from the wait
      return 0
    fi
    if [ "$waited" -ge "$max" ]; then
      echo "[guard] holding slot ${GUARD_SLOT:-0}: only ${GUARD_FREE} MB free after ${waited}s, ${GUARD_GROWTH} of it for jobs that just started, the run needs ${need} MB (GUARD_NEED_MB): not started" | tee -a "$log" >&2
      return 1
    fi
    [ "$waited" -eq 0 ] && echo "[guard] holding slot ${GUARD_SLOT:-0}: ${GUARD_FREE} MB free, ${GUARD_GROWTH} of it for jobs that just started, waiting up to ${max}s for ${need} MB before starting" | tee -a "$log" >&2
    sleep "$nap"; waited=$(( waited + nap ))
  done
}

# A Godot asset import, `... --path <dir> --import`, in a worktree without all its imported assets (#2819): copied from
# the other worktrees by tools/lib/import_seed.py (main's, where this checkout has none). True when that made the cache
# whole, so no Godot has to scan the project for minutes. A whole one before it: Godot runs, for new scripts' .uid files.
_guard_import_copied() { # <the run's arguments>
  local a dir=. path=0 import=0 py said seed
  for a; do
    [ "$path" = 1 ] && { dir=$a path=0; continue; }
    case $a in --path) path=1 ;; --import) import=1 ;; --) break ;; esac
  done
  [ "$import" = 1 ] || return 1
  for py in python3 python ''; do [ -n "$py" ] && "$py" -c '' 2>/dev/null && break; done
  [ -n "$py" ] || return 1
  seed=${BASH_SOURCE[0]%/*}/import_seed.py
  # the one beside this guard.sh, else main's, as guard.sh itself is: a worktree's own may lack a fix (#2907)
  if [ -f "$seed" ]; then said=$("$py" "$seed" "$dir" 2>&1)
  else said=$(set -o pipefail; git -C "$dir" show origin/main:tools/lib/import_seed.py 2>/dev/null | "$py" - "$dir" 2>&1); fi || { echo "$said"; return 1; }
  [[ $said == *copied* ]] || return 1
  echo "$said"
}

# What guard_run starts, into _guard_run_kind (#2853): "game", a Godot that measures neither frame time nor allocations, gets
# $GUARD_GEN0 (hex) to allocate before .NET collects its young objects: every few MB cost an Earth launch 99 s of standing
# still, 51 with this, for 7 % less CPU and a lower peak; and it conserves memory as an export does ($GUARD_GAME_CONSERVE, #3518:
# a headless check peaks at 2.0 GB instead of 2.5, for 3 % more CPU). "tests", a dotnet test, runs on $GUARD_TEST_CORES processors: the unit
# suite keeps 3 busy on average, but with a thread a processor it held 2.6 GB and left the queued games a tenth of what it got.
# Last and at low priority unless somebody waits for them (guard_tests, #3379). They collect their garbage closer
# ($GUARD_TEST_CONSERVE, #3463): the whole suite peaks at 2.1 GB instead of 3.6, for 8 % more CPU.
GUARD_GEN0=${GUARD_GEN0:-10000000} GUARD_GAME_CONSERVE=${GUARD_GAME_CONSERVE:-7} GUARD_TEST_CORES=${GUARD_TEST_CORES:-4} GUARD_TEST_CONSERVE=${GUARD_TEST_CONSERVE:-7}
_guard_run_kind_into() {
  local a
  _guard_run_kind=
  TESTS_QUEUE=1 _guard_is_tests "$@" && { _guard_run_kind=tests; return 0; }
  for a; do
    case $a in
      --perf*|--bench*|--allocs|--memtrace) _guard_run_kind=; return 0 ;;
      *) [[ ${a##*[/\\]} == [Gg][Oo][Dd][Oo][Tt]* ]] && _guard_run_kind=game ;;
    esac
  done
}

guard_run() {
  [ -z "${GUARD_IN_TESTS:-}" ] && _guard_is_tests "${@:3}" && { guard_tests guard_run "$@"; return $?; }
  local timeout_s=$1 log=$2 pid wd code why a kind=tool since=
  shift 2
  if _guard_import_copied "$@"; then
    mkdir -p "$(dirname "$log")"; echo "[guard] the import cache was copied from other worktrees, Godot not started" | tee "$log"
    return 0
  fi
  if [ -d "$GUARD_GAME_DIR" ]; then
    for a; do [[ "${a##*/}" == *[Gg][Oo][Dd][Oo][Tt]* ]] && { kind=godot; break; }; done
    _guard_game_wait $kind || return 75
    since=$(date +%s)
  fi
  _guard_auto_lock "$@" || return 1
  mkdir -p "$(dirname "$log")"
  : > "$log"
  _guard_need_wait "$log" || return 75
  local floor=$GUARD_MIN_FREE_MB small=0 _guard_small_dir _guard_over=
  if _guard_in_small; then
    small=1; [ "$floor" -lt "$GUARD_SMALL_FLOOR_MB" ] && floor=$GUARD_SMALL_FLOOR_MB
    _guard_small_over_into
    [ -n "$_guard_over" ] && { echo "[guard] not started, this small job was stopped: ${_guard_over#* }" | tee -a "$log" >&2; return "${_guard_over%% *}"; }
  fi
  # a headless check is over before .NET's profiling pays for itself: 7-13 % less CPU without (#2813)
  for a; do [ "$a" = --headless ] && { local -x DOTNET_TieredPGO=${DOTNET_TieredPGO:-0}; break; }; done
  _guard_run_kind_into "$@"
  # (a picture run ends as early as a headless one: up to a quarter of its CPU is .NET compiling, 74 000 methods)
  if [ "$_guard_run_kind" = game ]; then local -x DOTNET_GCgen0size=${DOTNET_GCgen0size:-$GUARD_GEN0} DOTNET_TieredPGO=${DOTNET_TieredPGO:-0} DOTNET_GCConserveMemory=${DOTNET_GCConserveMemory:-$GUARD_GAME_CONSERVE}
  elif [ "$_guard_run_kind" = tests ]; then
    local -x DOTNET_GCConserveMemory=${DOTNET_GCConserveMemory:-$GUARD_TEST_CONSERVE} VSTEST_TESTHOST_SHUTDOWN_TIMEOUT=${VSTEST_TESTHOST_SHUTDOWN_TIMEOUT:-30000}
    [ "${NUMBER_OF_PROCESSORS:-$(nproc 2>/dev/null || echo 1)}" -gt "$GUARD_TEST_CORES" ] && local -x DOTNET_PROCESSOR_COUNT=${DOTNET_PROCESSOR_COUNT:-$GUARD_TEST_CORES}
    # behind everything else it takes about three times as long, which is no reason to stop it
    [ -n "${GUARD_TESTS_LOW:-}" ] && { timeout_s=$(( 3 * timeout_s )); set -- nice -n 10 "$@"; }
  fi
  why="${TMPDIR:-${TEMP:-/tmp}}/guard_run.$$.${BASHPID:-$$}.$RANDOM"
  rm -f "$why"
  local -x GUARD_QUEUE_MARKS="$why"${GUARD_QUEUE_MARKS:+$'\n'$GUARD_QUEUE_MARKS}
  # its own process group on Linux, so the timeout can take its children down with it
  if command -v setsid > /dev/null && ! _guard_windows; then
    setsid "$@" >> "$log" 2>&1 < /dev/null &
  else
    "$@" >> "$log" 2>&1 < /dev/null &
  fi
  pid=$!
  # the watchdog ticks every GUARD_MEM_EVERY s, and at the timeout, beside the run and writes its exit code before it kills it; the run's end
  # is seen at once by the wait below, not on a poll (#992)
  (
    elapsed=0 next_max=$GUARD_MAX_EVERY queued= look=0 _guard_low_at=
    # (two long runs do not go together: what the first gives back may be enough for the second)
    grace=$(( GUARD_FLOOR_GRACE > 0 ? GUARD_FLOOR_GRACE + 8 * (GUARD_SLOT % 4) : 0 ))
    while kill -0 "$pid" 2>/dev/null; do
      # what only waits is left alone, and its time stands still (#3416)
      if _guard_is_queued "$why"; then
        [ -n "$queued" ] || { queued=1; echo "[guard] waiting for its turn: the timeout stands still meanwhile" >> "$log"; }
      elif [ -n "$queued" ]; then queued=; fi
      if [ "$elapsed" -ge "$timeout_s" ]; then
        echo "[guard] timeout after ${timeout_s}s, killing PID $pid and its children" >> "$log"
        echo 124 > "$why"; _guard_kill_tree "$pid"; exit 0
      fi
      _guard_free_into; free=$GUARD_FREE
      # (unless it holds real memory beside its wait: looked at once a minute, that asks Windows for every process)
      if [ "$free" -lt "$floor" ] && [ -n "$queued" ]; then
        if [ "$SECONDS" -lt "$look" ]; then free=$floor
        else
          used=$(_guard_hold_mb "$pid"); look=$(( SECONDS + 60 ))
          [ "${used:-0}" -le "$GUARD_QUEUED_MB" ] && free=$floor
        fi
      fi
      if _guard_low "$free" "$floor" "$grace" "$log"; then
        echo "[guard] only ${free} MB free (floor ${floor} MB): killing PID $pid and its children" | tee -a "$log" >&2
        echo 137 > "$why"; _guard_kill_tree "$pid"; exit 0
      fi
      if [ "$elapsed" -ge "$next_max" ]; then
        next_max=$(( elapsed + GUARD_MAX_EVERY ))
        used=$(_guard_mem_mb "$pid")
        if [ "${used:-0}" -gt "$GUARD_MAX_MB" ]; then
          echo "[guard] PID $pid uses ${used} MB (cap GUARD_MAX_MB ${GUARD_MAX_MB} MB): killing it and its children" | tee -a "$log" >&2
          echo 137 > "$why"; _guard_kill_tree "$pid"; exit 0
        fi
      fi
      tick=$GUARD_MEM_EVERY
      [ $(( elapsed + tick )) -gt "$timeout_s" ] && [ "$timeout_s" -gt "$elapsed" ] && tick=$(( timeout_s - elapsed ))
      sleep "$tick"; [ -n "$queued" ] || elapsed=$(( elapsed + tick ))
    done
  ) &
  wd=$!
  wait "$pid"; code=$?
  # a watchdog that wrote its code is killing the tree: the root's death ends the wait above while the rest
  # still runs, so let it finish (killing it there left a Godot behind `env ... | tee` running 1h40 past
  # its timeout, #2280); else it is still polling and goes
  if [ -s "$why" ]; then wait "$wd" 2>/dev/null; else kill "$wd" 2>/dev/null; wait "$wd" 2>/dev/null; fi
  [ -s "$why" ] && code=$(cat "$why")
  if [ "$small" = 1 ]; then
    _guard_small_over_into
    [ -n "$_guard_over" ] && { code=${_guard_over%% *}; echo "[guard] this small job was stopped: ${_guard_over#* }" | tee -a "$log" >&2; }
  fi
  if [ "$code" != 0 ] && [ "$code" != 137 ] && _guard_game_stopped "$since"; then
    # not a verdict on the check: test.sh runs a RAM-floor stop again, alone, at the end
    echo "[guard] stopped by the gaming guard, as at the RAM floor: $_guard_game_why" | tee -a "$log" >&2
    code=137
  fi
  rm -f "$why" "$why".q.*
  _guard_note_peak "$log"
  return "$code"
}

# One compiler at a time (#2611). Sessions that each waited for 6 GB free saw the same free memory within minutes and
# started together; a compiler of the game only reaches 4-5 GB after a while, so eight of them left 0.6 GB (Dec 23
# 2026). The build slot is the heavy lock's code on a lock of its own with one slot: queue, heartbeat and stale rules
# are the same. RAM is waited for with the slot kept. cmd runs with the caller's own guard variables, so a guard_run
# in it still knows the caller's heavy slot. Never take a heavy slot inside cmd: a check holding one may wait here.
# Two lanes since #2700: 7 of 10 waiting builds were the unit tests or a tool, which never compile the game, behind
# builds of the game that held the one slot for 20 min. Code from before knows the game's lane only, and goes there.
_guard_build_env() { # game|small
  local base=${BUILD_LOCK_DIR:-${TMPDIR:-${TEMP:-/tmp}}/unitsport-build.lock}
  GUARD_SLOTS=1
  [ "${1:-game}" = small ] && base=${base%.lock}-small.lock GUARD_SLOTS=${BUILD_SMALL_SLOTS:-2}
  GUARD_LOCK_DIR=$base _guard_lock_base=$base GUARD_QUEUE_DIR=${base%.lock}.queue GUARD_SLOT=0 GUARD_SMALL=0
}
# the project a dotnet command compiles into _guard_project, what stands before the command (guard_run 2400 a.log) left
# out; false when that is not plain (a solution, two projects, another command)
_guard_build_project_into() {
  _guard_project=
  local a skip=0 at=
  while [ $# -gt 0 ]; do a=${1//\\//}; case ${a##*/} in dotnet|dotnet.exe) break ;; esac; shift; done
  case ${2:-} in build|publish|test|pack|restore) ;; *) return 1 ;; esac
  shift 2
  for a; do
    if [ "$skip" = 1 ]; then skip=0; continue; fi
    case $a in
      -c|--configuration|-o|--output|-f|--framework|-r|--runtime|-v|--verbosity|--version-suffix|-a|--arch|--os|--artifacts-path|-l|--logger|--filter) skip=1 ;;
      @*|-p|--property|-getProperty*) return 1 ;;
      -*|/[a-z]*:*) ;;
      *) [ -z "$at" ] || return 1; at=${a//\\//} ;;
    esac
  done
  at=${at:-.}
  if [ -d "$at" ]; then
    set -- "$at"/*.csproj "$at"/*.sln "$at"/*.slnx
    for a; do [ -e "$a" ] && { [ -z "$_guard_project" ] || return 1; _guard_project=$a; }; done
  else _guard_project=$at; fi
  [[ $_guard_project == *.csproj ]] && [ -f "$_guard_project" ]
}

# nothing the command compiles is the game: not its project or its whole src, in the project or in any it references.
# Its unit tests are no such thing: they link the files they test and peak at 2.2 GB. What cannot be read for sure (a property in a path, an import, a wildcard) counts as the game
_guard_build_is_small() {
  _guard_build_project_into "$@" || return 1
  local todo=("$_guard_project") seen=' ' f dir up text ref n=0
  while [ "${#todo[@]}" -gt "$n" ]; do
    f=${todo[n]}; n=$(( n + 1 )); [ "$n" -le 40 ] || return 1
    dir=$(cd "$(dirname "$f")" 2>/dev/null && pwd) || return 1
    f=$dir/${f##*/}
    [[ $seen == *" $f|"* ]] && continue
    seen="$seen $f|"
    [ -f "$f" ] || return 1
    case ${f##*/} in UnitSportSwitzerland.Tests.csproj) continue ;; [Uu]nit[Ss]port[Ss]witzerland*) return 1 ;; esac
    # a project compiles every .cs under its own folder: the game's root, its src or a part of it is the game
    up=$dir; while [ -n "$up" ]; do
      [ -e "$up/project.godot" ] && case ${dir#"$up"}/ in /|/src/*) return 1 ;; esac
      [[ $up == */* ]] || break
      up=${up%/*}
    done
    text=$(tr '\n' ' ' < "$f" | sed 's/<!--[^>]*-->//g; s/</\n</g')
    # an ahead-of-time compiler takes GBs whatever the size of the source
    printf '%s\n' "$text" | grep -qiE '^<(Import |[a-z]*AOT[a-z]*( [^>]*)?>true)' && return 1
    printf '%s\n' "$text" | grep -iE '^<Compile ' | grep -qiE 'src[\\/]+\*\*|\.\.[\\/]+\*\*|\$\(' && return 1
    while IFS= read -r ref; do
      [ -n "$ref" ] || continue
      ref=${ref//\\//}
      case $ref in *'$('*|*'*'*|*';'*) return 1 ;; esac
      [[ $ref == /* || $ref == ?:* ]] || ref=$dir/$ref
      todo+=("$ref")
    done < <(printf '%s\n' "$text" | sed -nE "s/^<ProjectReference [^>]*Include *= *[\"']([^\"']*)[\"'].*/\1/Ip")
    # one we could not read the path of
    [ "$(printf '%s\n' "$text" | grep -ciE '^<ProjectReference ')" = "$(printf '%s\n' "$text" | grep -ciE "^<ProjectReference [^>]*Include *= *[\"'][^\"']+[\"']")" ] || return 1
  done
  return 0
}

# the lane of a build command into _guard_lane, read from the project itself wherever it lies: a probe in a scratch
# folder is small, a project under tools/ that takes in the game is not. The game's lane as well under 24 GB of RAM and
# while a person plays, where two compilers side by side are too many: _guard_moves then names the folder that says so,
# and the wait for the game's lane ends with the video game, for the small lane (#2770). _guard_big: a build of the game
_guard_build_lane_into() {
  local small=0
  _guard_lane=game _guard_moves= _guard_big=1
  case ${BUILD_LANE:-} in
    game) return 0 ;;
    small) small=1 ;;
    *) _guard_build_is_small "$@" && small=1 ;;
  esac
  [ $small = 1 ] && _guard_big=0
  [ $small = 1 ] && [ "$(_guard_total_gb)" -ge "${BUILD_SMALL_MIN_GB:-24}" ] || return 0
  guard_game_into
  if [ -z "$GUARD_GAME" ]; then _guard_lane=small; else _guard_moves=$GUARD_GAME_DIR; fi
  return 0
}
# what a small build takes, into _guard_small_build: 2300 MB for the unit tests' (1.7-2.4 GB in 13 builds on Dec 30 2026), 1300 for a tool or
# the game's libraries (0.4-1.2 GB in 9, #3506)
_guard_small_build_mb_into() { # <the build's command>
  local at tool=${BUILD_TOOL_MB:-1300}
  _guard_small_build=${BUILD_SMALL_MB:-2300}
  [ "$tool" -lt "$_guard_small_build" ] || return 0
  [ "$1" = _guard_build_libs ] && { _guard_small_build=$tool; return 0; }
  _guard_build_project_into "$@" || return 0
  at=$_guard_project; [[ $at == /* || $at == ?:* ]] || at=$PWD/$at
  [[ $at == */tools/* ]] && _guard_small_build=$tool
  return 0
}
# a build uses $BUILD_CORES (6) processors at most (#2787): the C# compiler took 10 of 16 while a test run got a quarter of one.
# The game compiles as fast with 6 (121-139 s against 116-179 s) for 20 % less CPU, part of it by the tiered PGO left out
_guard_build_cores() {
  local n=${NUMBER_OF_PROCESSORS:-$(nproc 2>/dev/null || echo 1)} max=${BUILD_CORES:-6}
  export DOTNET_TieredPGO=${DOTNET_TieredPGO:-0}
  [ "$max" -gt 0 ] && [ "$n" -gt "$max" ] && [ -z "${DOTNET_PROCESSOR_COUNT:-}" ] && export DOTNET_PROCESSOR_COUNT=$max   # decimal, though most DOTNET_ numbers are hex
  return 0
}
# a small build leaves the code analysers out (#2809): xUnit's and .NET's took 40 % of the unit tests' build, 211 s of CPU
# against 121. RunAnalyzers=true runs them (MSBuild reads the variables). The game keeps Godot's, which report real errors, and
# leaves out .NET's own (the CA rules, #2862): 519 s of CPU against 610
_guard_build_analysers() {
  if [ "$_guard_lane" = small ]; then export RunAnalyzers=${RunAnalyzers:-false}
  elif [ "${RunAnalyzers:-}" != true ]; then export EnableNETAnalyzers=${EnableNETAnalyzers:-false}; fi
  return 0
}
# A build of the game gives way when RAM runs short (#2865). It had no floor, so it filled the RAM (5-6.5 GB) and the runs beside
# it were stopped at theirs, after hours in the queue; a build is redone in 3 min. Under $BUILD_FLOOR_MB free (a sixteenth
# of the RAM, 2 GB of 32: over the long runs' 1.5, and what a build that started with its 6 GB free leaves by itself, as it
# takes 4; at 2.7 one build was stopped twice in a row) it is stopped, waits for its RAM again with its turn kept,
# and starts over; twice at most, then it runs to its end. Only a plain dotnet build: any other command may not be run twice
# The compiler server holds up to 5.5 GB for most of a minute after a build of the game, with nobody watching it any more. With
# less free than the next build needs, it goes at once; with more it stays, the next build is up to 50 s faster on it (#3282)
_guard_compiler_goes() { # <the build's command>
  [ "$_guard_have_lock" = 1 ] && [ "${UseSharedCompilation:-true}" != false ] && [[ "$*" != *UseSharedCompilation=false* ]] || return 0
  _guard_free_into
  [ "$GUARD_FREE" -lt "${BUILD_NEED_MB:-6144}" ] && [ -n "$(_guard_compiler_mb)" ] || return 0
  echo "[guard] $GUARD_FREE MB free after this build: the compiler server goes, its memory with it" >&2
  timeout 60 dotnet build-server shutdown --vbcscompiler > /dev/null 2>&1
  return 0
}
_guard_build_restarts() {
  [ "$_guard_lane" = game ] && [ "$_guard_have_lock" = 1 ] || return 1
  [ "$1" = guard_run ] && shift 3
  [ "${1##*/}" = timeout ] && [[ ${2:-} == [0-9]* ]] && shift 2
  [ "${1##*/} ${2:-}" = "dotnet build" ]
}
# A build of the game with nothing to compile (#3422): 12 s and under 1 GB, which on Dec 29 2026 stood 292 s in the one slot for
# the 6 GB of a compile. Nothing it is made of is newer than what it made; a directory is, when a file went. Up to 90 s on a cold
# hard disk: 30 s at most, and only while there is not enough RAM anyway. Wrong, it gives way as any other, and waits for all of it then.
_guard_build_is_done() {
  [ "$1" = guard_run ] && shift 3
  [ "${1##*/}" = timeout ] && [[ ${2:-} == [0-9]* ]] && shift 2
  [ "${1##*/} ${2:-}" = "dotnet build" ] || return 1
  shift 2
  local a dll=.godot/mono/temp/obj/Debug/UnitSportSwitzerland.dll in=()
  for a; do
    case $a in
      UnitSportSwitzerland.csproj|./UnitSportSwitzerland.csproj|-v|q|quiet|m|minimal|--verbosity|-v:*|-nologo|--nologo|-nodeReuse:*|-p:UseSharedCompilation=*) ;;
      *) return 1 ;;
    esac
  done
  [ -s "$dll" ] && [ -s "${dll/obj/bin}" ] || return 1
  for a in src addons tools/MapCore tools/TerrainFormat tools/RideLink ./*.csproj ./*.props ./*.targets ./*.cs global.json; do [ -e "$a" ] && in+=("$a"); done
  a=$(timeout 30 find "${in[@]}" \( -name obj -o -name bin \) -prune -o \( -type d -o -name '*.cs' -o -name '*.csproj' -o -name '*.props' -o -name '*.targets' \
    -o -name '*.gz' -o -name '*.tsv' -o -name '*.json' \) -newer "$dll" -print -quit 2>/dev/null) || return 1
  [ -z "$a" ]
}
_guard_build_watched() { # <marker: made when it gave way> cmd...
  local mark=$1 floor=${BUILD_FLOOR_MB:-$(( $(_guard_total_mb) / 16 ))} pid wd code
  shift
  : > "$mark.start"
  "$@" <&0 &
  pid=$!
  trap '_guard_kill_tree "$pid"; exit 143' INT TERM
  (
    trap - INT TERM; _guard_low_at=
    while kill -0 "$pid" 2>/dev/null; do
      _guard_free_into
      if _guard_low "$GUARD_FREE" "$floor" $(( GUARD_FLOOR_GRACE / 2 )); then   # before the runs beside it go
        echo "[guard] only $GUARD_FREE MB free: this build gives way to the runs (BUILD_FLOOR_MB $floor) and starts over when there is room" >&2
        : > "$mark"; _guard_kill_tree "$pid"; exit 0
      fi
      sleep "$GUARD_MEM_EVERY"
    done
  ) &
  wd=$!
  wait "$pid" 2>/dev/null; code=$?
  trap - INT TERM
  [ -e "$mark" ] || kill "$wd" 2>/dev/null
  wait "$wd" 2>/dev/null
  [ -e "$mark" ] || { rm -f "$mark.start"; return "$code"; }
  # the compiler server keeps what it had read for most of a minute: it goes too, once what others compile on it is done
  [ "${UseSharedCompilation:-true}" = false ] || timeout 60 dotnet build-server shutdown --vbcscompiler > /dev/null 2>&1
  # what it was writing may be cut short, and new enough for the next build to take it as done
  find .godot/mono/temp/obj tools/*/obj -name '*.dll' -newer "$mark.start" -delete 2>/dev/null
  rm -f "$mark.start"
  return 137
}
# What a build of the game does with its wait in the queue (#2896), so that its turn is mostly the game's own compile: it reads the
# sources (a new file's first read goes through the virus scanner, ~30 ms each), and compiles the libraries the game refers to in
# the small lane when they are out of date. $1.turn: our turn has come; $1.libs: the libraries' build has begun. Each side makes
# its own file before it looks for the other's, so they never compile the same project at once.
_guard_build_warm() { # <mark>
  local lib=tools/MapCore/bin/Debug/net8.0/MapCore.dll new
  find src tools -name obj -prune -o -name '*.cs' -print0 2>/dev/null | xargs -0 cat > /dev/null 2>&1
  [ -e "$1.turn" ] && return 0
  new=$(find tools/TerrainFormat tools/RoadGen tools/TerrainPreprocessor tools/MapCore tools/RideLink/src \( -name obj -o -name bin \) -prune -o \
    \( -name '*.cs' -o -name '*.csproj' \) -newer "$lib" -print 2>/dev/null | head -1)
  [ -e "$lib" ] && [ -z "$new" ] && return 0
  BUILD_LANE=small BUILD_WHAT="libraries of $PWD, while its game build waits (~1 min)" guard_build _guard_build_libs "$1" "${RunAnalyzers:-}" > /dev/null 2>&1
}
_guard_build_libs() { # <mark> <the caller's RunAnalyzers>, in the small lane but set up as the game's build: any other setting of
  # the analysers and its turn would compile them all again
  local p
  : > "$1.libs"
  if [ -n "$2" ]; then export RunAnalyzers=$2; else unset RunAnalyzers; fi
  _guard_lane=game _guard_build_analysers
  for p in tools/MapCore/MapCore.csproj tools/RideLink/src/RideLink.Simulation/RideLink.Simulation.csproj; do
    [ -e "$1.turn" ] && return 0
    dotnet build "$p" -v q -nologo
  done
}
# our turn: a library being compiled is waited for, anything else of the preparation is dropped
_guard_build_warm_end() { # <mark> <its pid>
  : > "$1.turn"
  [ -e "$1.libs" ] || _guard_kill_tree "$2"
  wait "$2" 2>/dev/null
  rm -f "$1.turn" "$1.libs"
}
# The disks (#3189): a build says when its drive is nearly full, and with `tools/disk.py auto on` the first one in half a day
# starts the clean of finished worktrees, beside it and at low priority. Its log: ~/.unitsport-disk/clean.log
_guard_disk() {
  local state=${DISK_STATE:-$HOME/.unitsport-disk} low=${GUARD_DISK_GB:-15} free tool=${BASH_SOURCE[0]%/*}/../disk.py py common
  free=$(df -Pk . 2>/dev/null | awk 'NR == 2 { print int($4 / 1048576) }')
  [ "${free:-$low}" -lt "$low" ] && echo "[guard] only $free GB free on this drive: python tools/disk.py lists what can go" >&2
  [ -e "$state/auto" ] || return 0
  # the main checkout's, which no clean removes; this guard.sh may be the copy of main's that an older worktree borrows
  common=$(git rev-parse --path-format=absolute --git-common-dir 2>/dev/null) && [ -f "$common/../tools/disk.py" ] && tool=$common/../tools/disk.py
  [ -f "$tool" ] || return 0
  [ -n "$(find "$state/started" -mmin "-${DISK_EVERY_MIN:-720}" 2>/dev/null)" ] && return 0
  rm -f "$state/started"; ( set -C; : > "$state/started" ) 2>/dev/null || return 0   # one of the builds that start now
  for py in python3 python ''; do [ -n "$py" ] && "$py" -c 'import psutil' 2>/dev/null && break; done
  [ -n "$py" ] || return 0
  ( trap - EXIT INT TERM; DISK_LOW=1 nohup "$py" -u "$tool" clean > "$state/clean.log" 2>&1 < /dev/null & )
  echo "[guard] the clean of finished worktrees has started beside this build ($state/clean.log)" >&2
}

# The unit tests go last (#3379, Dec 28 2026): a test program that is already built took no turn, so three at once had half
# of the 16 processors at normal priority, before builds and games that had queued for an hour. A queue of their own, one run
# at a time, at below-normal priority on $GUARD_TEST_CORES processors; they keep neither a build slot nor a
# heavy one. A run somebody waits for with nothing else left to do says why (TESTS_NOW, tools/unit.sh --now "<why>"): a
# lane of its own, normal priority. So does a run under a heavy slot, which stands idle meanwhile, and one that has
# waited TESTS_WAIT (2 h). guard_run and guard_build send a dotnet test here by themselves. TESTS_QUEUE=0: a long job that
# only uses dotnet test as its host (the NPC conversation rounds), in no queue.
# Some of the tests, 5 min at most, have a slot of their own beside the whole suites (#3480): they take 32 s (median of a day),
# a whole suite 14 min, and the first of eight had waited 73 min behind two of those.
_guard_tests_env() { # last|short|now
  local base=${TESTS_LOCK_DIR:-${TMPDIR:-${TEMP:-/tmp}}/unitsport-tests.lock}
  [ "$1" = last ] || base=${base%.lock}-$1.lock
  GUARD_SLOTS=1 GUARD_LOCK_DIR=$base _guard_lock_base=$base GUARD_QUEUE_DIR=${base%.lock}.queue GUARD_SLOT=0 GUARD_SMALL=0
}
# whether this is a dotnet test, after a guard_run <s> <log> or a timeout <s>: what stands before it into _guard_pre
_guard_is_tests() {
  _guard_pre=()
  [ "${TESTS_QUEUE:-1}" = 0 ] && return 1
  [ "${1:-}" = guard_run ] && { _guard_pre=("${@:1:3}"); shift 3; }
  [ "${1##*/}" = timeout ] && [[ ${2:-} == [0-9]* ]] && { _guard_pre+=("$1" "$2"); shift 2; }
  [ "${1##*/}" = dotnet ] || [ "${1##*/}" = dotnet.exe ] && [ "${2:-}" = test ]
}
# what the queue shows, with the time it is ordered by (_guard_says_into): some of the tests ~3 min, all ~15; and its lane
_guard_tests_what_into() {
  local a time=15
  for a; do case $a in --filter=*|--filter) time=3 ;; Speed!=Slow) time=15 ;; esac; done
  a="$PWD: ${TESTS_WHAT:-$*}"; a=${a//$'\n'/ }
  _guard_says_into "$a"; [ -n "$_guard_says" ] || a="$a (~$time min)"
  _guard_what=$a _guard_tests_lane=last
  [ "$time" = 3 ] && [ "${_guard_says:-180}" -le 300 ] && _guard_tests_lane=short
}
guard_tests() ( # [--now <why>] cmd...
  now=${TESTS_NOW:-}
  [ "$1" = --now ] && { now=$2; shift 2; }
  [ -n "${GUARD_IN_TESTS:-}" ] && { ( trap - EXIT INT TERM; "$@" ); exit $?; }
  _guard_game_wait tool || exit 75
  if [ -z "$now" ] && { [ -n "${GUARD_LOCK_HELD:-}" ] || [ "$_guard_have_lock" = 1 ] || ( _guard_held_above ); }; then now="the heavy-run slot above it is idle meanwhile"; fi
  slot=${GUARD_SLOT:-0} held=${GUARD_LOCK_HELD:-} have=$_guard_have_lock slots=$GUARD_SLOTS dir=$GUARD_LOCK_DIR
  base=$_guard_lock_base queue=$GUARD_QUEUE_DIR game=$GUARD_GAME_DIR small=${GUARD_SMALL:-0} code=0 waited=0 low=1 _guard_leave=
  _guard_tests_what_into "$@"; what=$_guard_what lane=$_guard_tests_lane
  _guard_keep_queued=1; _guard_queued   # until its command starts
  GUARD_GAME_DIR=/nonexistent _guard_have_lock=0
  trap 'rm -f "$_guard_leave"; guard_unlock' EXIT
  trap 'exit 143' INT TERM
  if [ -z "$now" ]; then
    _guard_tests_env $lane
    mkdir -p "$_guard_lock_base.now" 2>/dev/null
    _guard_leave=$_guard_lock_base.now/${BASHPID:-$(exec sh -c 'echo $PPID')}; rm -f "$_guard_leave"
    GUARD_WHAT=$what; guard_lock "${TESTS_WAIT:-7200}" 7200 || code=$?
    if [ "$code" = 76 ]; then now=$(cat "$_guard_leave" 2>/dev/null); now=${now:-asked for}
    elif [ "$code" != 0 ]; then now="waited ${TESTS_WAIT:-7200} s for its turn"; fi
  fi
  if [ -n "$now" ]; then
    rm -f "$_guard_leave"; _guard_leave=
    echo "[guard] these tests go before the others: $now" >&2
    low=; _guard_tests_env now; GUARD_WHAT="$what, waited for: ${now//$'\n'/ }"
    code=0; guard_lock "" 7200 || code=$?
    [ "$code" = 0 ] || exit 75
  fi
  # free RAM as a build waits for it, less what others were promised; after GUARD_NEED_WAIT s it starts all the same (#2865)
  need=${GUARD_TEST_NEED_MB:-2800} grow=${TESTS_GROW_MB:-2000} cap=$(guard_ram_cap_mb) max=${GUARD_NEED_WAIT:-600}
  [ $lane = short ] && need=${GUARD_TEST_NEED_MB:-2500} grow=${TESTS_GROW_MB:-1200}
  [ -n "$low" ] && max=$(( 3 * max ))
  [ "$cap" -gt 0 ] && [ "$need" -gt "$cap" ] && need=$cap
  _guard_now_into; asked=$_guard_now
  while _guard_free_into; GUARD_GROWTH=0
    [ "$GUARD_FREE" -ge "$need" ] && _guard_growth_into "$GUARD_LOCK_DIR" "$asked"
    [ "$need" -gt 0 ] && [ $(( GUARD_FREE - GUARD_GROWTH )) -lt "$need" ] && [ "$waited" -lt "$max" ]; do
    [ -n "$low" ] && [ -e "$_guard_leave" ] && low= max=$(( waited + max / 3 ))   # asked for while it waits here
    [ "$waited" -eq 0 ] && echo "[guard] ${GUARD_FREE} MB free, ${GUARD_GROWTH} of it for jobs that just started: the tests wait up to ${max}s for ${need} MB" >&2
    sleep "$GUARD_POLL"; waited=$(( waited + GUARD_POLL ))
  done
  [ -n "$low" ] && [ -e "$_guard_leave" ] && low=
  _guard_keep_queued=; _guard_unqueued
  _guard_lock_pid_into; _guard_now_into
  _guard_promise "$GUARD_LOCK_DIR" "$_guard_pid $(_guard_field started)" "$asked" "$grow" "$_guard_now"
  (
    trap - EXIT INT TERM
    GUARD_SLOT=$slot GUARD_SLOTS=$slots GUARD_LOCK_DIR=$dir _guard_lock_base=$base GUARD_QUEUE_DIR=$queue GUARD_SMALL=$small
    GUARD_GAME_DIR=$game _guard_have_lock=$have GUARD_WHAT=
    if [ -n "$held" ]; then export GUARD_LOCK_HELD=$held; else unset GUARD_LOCK_HELD; fi
    export GUARD_IN_TESTS=1 GUARD_TESTS_LOW=$low
    [ "$1" = guard_run ] && { "$@"; exit $?; }
    _guard_tests_cores
    if [ -n "$low" ]; then nice -n 10 "$@"; else "$@"; fi
  )
)
# The test host gets 30 s to end by itself: `dotnet test` kills it 0.1 s after the last test, in the middle of deleting its test
# regions (150 MB each, 2.4 GB in 3 h on Dec 29 2026)
_guard_tests_cores() {
  export VSTEST_TESTHOST_SHUTDOWN_TIMEOUT=${VSTEST_TESTHOST_SHUTDOWN_TIMEOUT:-30000}
  export DOTNET_GCConserveMemory=${DOTNET_GCConserveMemory:-$GUARD_TEST_CONSERVE}
  [ "${NUMBER_OF_PROCESSORS:-$(nproc 2>/dev/null || echo 1)}" -gt "$GUARD_TEST_CORES" ] && export DOTNET_PROCESSOR_COUNT=${DOTNET_PROCESSOR_COUNT:-$GUARD_TEST_CORES}
  return 0
}
# [guard_run <s> <log>] dotnet test ...: its build in the builds' turn, then the tests in theirs
guard_unit() {
  _guard_is_tests "$@" || { echo "[guard] guard_unit: not a dotnet test: $*" >&2; return 2; }
  local pre=(${_guard_pre[@]+"${_guard_pre[@]}"}) build=() a skip= built= rc=0
  shift "$(( ${#pre[@]} + 2 ))"
  for a; do
    if [ -n "$skip" ]; then [ "$skip" = both ] && build+=("$a"); skip=; continue; fi
    case $a in
      --) break ;;
      --no-build|*.dll) built=1 ;;
      -c|--configuration|-f|--framework|-r|--runtime|-a|--arch|--os|-p|--property) build+=("$a"); skip=both ;;
      --filter|-l|--logger|-s|--settings|-v|--verbosity|--results-directory|--collect|-d|--diag|-e|--environment|--test-adapter-path|--blame-hang-timeout) skip=1 ;;
      --filter=*|--logger[=:]*|-l:*|--settings=*|--results-directory=*|--collect[=:]*|--blame*|--nologo|-nologo|-t|--list-tests|-v:*|--verbosity[=:]*) ;;
      *) build+=("$a") ;;
    esac
  done
  if [ -z "$built" ]; then
    guard_build ${pre[@]+"${pre[@]}"} dotnet build ${build[@]+"${build[@]}"} -v q -nologo || { rc=$?; echo "[guard] the tests did not build (exit $rc): not run" >&2; return "$rc"; }
    set -- --no-build "$@"
  fi
  guard_tests ${pre[@]+"${pre[@]}"} dotnet test "$@"
}
# this checkout's tests are waited for from now on: the waiting ones leave the queue for the lane of their own, those
# that run go on at normal priority
guard_tests_now() ( # <why>
  why=${1:-nothing else left to do} n=0
  for lane in short last; do
    _guard_tests_env $lane
    for f in "$GUARD_QUEUE_DIR"/*; do
      [ -f "$f" ] || continue
      _guard_fields_into "$f"
      [[ $_guard_f_what == "$PWD: "* ]] || continue
      mkdir -p "$_guard_lock_base.now" && printf '%s\n' "$why" > "$_guard_lock_base.now/${f##*-}"
      n=$(( n + 1 )); echo "[guard] goes before the others at its next look, within 30 s: $_guard_f_what"
    done
    _guard_lock_pid_into
    if [ -n "$_guard_pid" ] && [[ $(_guard_field what) == "$PWD: "* ]] && [ -z "$(_guard_stale_reason)" ]; then
      # one that still waits for RAM reads the file; one that starts just now is looked at twice
      mkdir -p "$_guard_lock_base.now" && printf '%s\n' "$why" > "$_guard_lock_base.now/$_guard_pid"
      _guard_tests_raise "$_guard_pid"; sleep 5; _guard_tests_raise "$_guard_pid"; n=$(( n + 1 )); echo "[guard] running, now at normal priority: $(_guard_field what)"
    fi
  done
  [ "$n" -gt 0 ] || { echo "[guard] no unit tests of $PWD wait or run at low priority (tools/unit.sh status)"; exit 1; }
)
_guard_tests_status() {
  _guard_tests_env now; echo "[guard] == the unit tests somebody waits for"; guard_status
  _guard_tests_env short; echo "[guard] == the others, some of the tests, at low priority"; guard_status
  _guard_tests_env last; echo "[guard] == the others, whole suites, at low priority"; guard_status
}
_guard_tests_raise() { # <the hold's PID>: what it runs back to normal priority; only Windows lets one's own go up again
  local p w wins=
  _guard_windows || return 0
  for p in $(_guard_tree "$1"); do w=; read -r w < "/proc/$p/winpid"; [ -n "$w" ] && wins="$wins,$w"; done 2>/dev/null
  [ -n "$wins" ] || return 0
  powershell -NoProfile -NonInteractive -c "\$all = Get-CimInstance Win32_Process -Property ProcessId,ParentProcessId,CreationDate
    \$by = @{}; \$kids = @{}; foreach (\$p in \$all) { \$by[[int]\$p.ProcessId] = \$p; \$k = [int]\$p.ParentProcessId; if (-not \$kids[\$k]) { \$kids[\$k] = @() }; \$kids[\$k] += \$p }
    \$seen = @{}; \$q = New-Object Collections.Queue; foreach (\$i in ${wins#,}) { \$q.Enqueue([int]\$i) }
    while (\$q.Count) { \$i = \$q.Dequeue(); \$p = \$by[\$i]; if (\$seen[\$i] -or -not \$p) { continue }; \$seen[\$i] = 1
      try { \$o = Get-Process -Id \$i -ErrorAction Stop; if (\$o.PriorityClass -eq 'BelowNormal') { \$o.PriorityClass = 'Normal' } } catch {}
      foreach (\$c in \$kids[\$i]) { if (\$c -and \$c.CreationDate -ge \$p.CreationDate) { \$q.Enqueue([int]\$c.ProcessId) } } }" > /dev/null 2>&1
}

guard_build() (
  # a dotnet test keeps no build slot while its tests run (20 min seen, #3379): its build here, then the tests' own queue
  _guard_is_tests "$@" && { guard_unit "$@"; exit $?; }
  # a compiler on its own takes its turn whoever plays, but starts only when the gaming guard is not short of RAM
  _guard_build_lane_into "$@"
  kind=tool; [ "$_guard_big" = 1 ] && kind=build   # that one waits for the end of the video game (#2764)
  _guard_game_wait $kind || exit 75
  [ -n "$_guard_moves" ] && _guard_build_lane_into "$@"
  _guard_disk
  other=game; [ "$_guard_lane" = game ] && other=small
  # a build inside one of the other lane goes on under it: waiting for a turn here, it could wait on itself
  ( _guard_build_env "$other"; _guard_held_above ) && { ( trap - EXIT INT TERM; "$@" ); exit $?; }
  _guard_keep_queued=1; _guard_queued   # until its command starts
  # its caller holds a heavy slot, which stands idle until this build is done (47 min on Dec 23 2026): next in line
  _guard_front=0
  if [ -n "${GUARD_LOCK_HELD:-}" ] || [ "$_guard_have_lock" = 1 ] || ( _guard_held_above ); then
    _guard_front=1
    echo "[guard] this build runs under a heavy-run slot, idle meanwhile: it goes to the front of the build queue. Build before guard_lock instead (tools/build.sh)" >&2
  fi
  slot=${GUARD_SLOT:-0} held=${GUARD_LOCK_HELD:-} have=$_guard_have_lock slots=$GUARD_SLOTS dir=$GUARD_LOCK_DIR
  base=$_guard_lock_base queue=$GUARD_QUEUE_DIR game=$GUARD_GAME_DIR small=${GUARD_SMALL:-0} need=${BUILD_NEED_MB:-6144} waited=0
  _guard_build_env "$_guard_lane"
  GUARD_GAME_DIR=/nonexistent _guard_have_lock=0 GUARD_WHAT=${BUILD_WHAT:-$PWD: $*}
  trap guard_unlock EXIT
  trap 'exit 143' INT TERM
  warm=
  if [ "$_guard_lane" = game ] && [ "${BUILD_WARM:-1}" = 1 ] && [ -f UnitSportSwitzerland.csproj ] && { [ -d "$GUARD_LOCK_DIR" ] || [ -n "$(ls "$GUARD_QUEUE_DIR" 2>/dev/null)" ]; }; then
    mark=${TMPDIR:-${TEMP:-/tmp}}/guard_warm.$$.$BASHPID
    ( trap - EXIT INT TERM; GUARD_GAME_DIR=$game GUARD_SLOTS=$slots GUARD_LOCK_DIR=$dir _guard_lock_base=$base GUARD_QUEUE_DIR=$queue
      _guard_build_warm "$mark" ) < /dev/null &
    warm=$!
    trap '_guard_kill_tree "$warm"; rm -f "$mark.turn" "$mark.libs"; exit 143' INT TERM
  fi
  code=0; guard_lock "${BUILD_WAIT:-}" 7200 || code=$?
  [ -n "$warm" ] && { _guard_build_warm_end "$mark" "$warm"; trap 'exit 143' INT TERM; }
  if [ "$code" = 76 ]; then
    echo "[guard] the video game is over: this build goes on in the small lane" >&2
    _guard_lane=small _guard_moves=
    _guard_build_env small
    code=0; guard_lock "${BUILD_WAIT:-}" 7200 || code=$?
  fi
  _guard_moves=
  [ "$code" = 0 ] || exit 75
  if [ $kind = build ] && [ "$_guard_have_lock" = 1 ] && ( GUARD_GAME_DIR=$game; guard_game_into; [ -n "$GUARD_GAME" ] ); then
    echo "[guard] a video game started while this build waited: it gives its turn up until the game is over" >&2
    guard_unlock
    GUARD_SLOT=$slot GUARD_SLOTS=$slots GUARD_LOCK_DIR=$dir _guard_lock_base=$base GUARD_QUEUE_DIR=$queue GUARD_SMALL=$small
    GUARD_GAME_DIR=$game _guard_have_lock=$have _guard_front=0
    if [ -n "$held" ]; then export GUARD_LOCK_HELD=$held; else unset GUARD_LOCK_HELD; fi
    trap - EXIT INT TERM
    guard_build "$@"; exit $?
  fi
  cap=$(guard_ram_cap_mb); [ "$cap" -gt 0 ] && [ "$need" -gt "$cap" ] && need=$cap
  mark=${TMPDIR:-${TEMP:-/tmp}}/guard_build.$$.$BASHPID gave=0 all=$need looked=
  while :; do
  _guard_keep_queued=1; _guard_queued   # again, after it gave way
  rm -f "$mark"; need=$all
  # A small build: what it takes, and 2.5 GB stays for the others. What its neighbour still takes
  # is in the promises, as for any job: with a whole build counted for each held slot, one already compiling counted twice, and
  # two that waited both waited for 7.1 GB, 622 s once (#3493)
  [ "$_guard_lane" = small ] && { _guard_small_build_mb_into "$@"; need=$(( _guard_small_build + ${BUILD_SMALL_FLOOR_MB:-2500} )); }
  [ "$cap" -gt 0 ] && [ "$need" -gt "$cap" ] && need=$cap
  if [ "$_guard_have_lock" = 1 ]; then
    mb=${BUILD_GROW_MB:-5000} yield=; [ "$_guard_lane" = small ] && mb=$_guard_small_build yield=${BUILD_SMALL_HOLD_S:-60}
    _guard_lock_pid_into; hold="$_guard_pid $(_guard_field started)"
    _guard_now_into; asked=$_guard_now; _guard_promise "$GUARD_LOCK_DIR" "$hold" "$asked" "$mb" 0
  fi
  while [ "$_guard_have_lock" = 1 ]; do   # a build inside a build has the turn already
    _guard_free_into; GUARD_GROWTH=0 nap=$GUARD_POLL
    [ "$GUARD_FREE" -ge "$need" ] && { _guard_growth_into "$GUARD_LOCK_DIR" "$asked" $yield; [ "$GUARD_GROWTH" -gt 0 ] && nap=$(( (GUARD_POLL + 1) / 2 )); }
    if [ $(( GUARD_FREE - GUARD_GROWTH )) -ge "$need" ]; then
      _guard_now_into; _guard_promise "$GUARD_LOCK_DIR" "$hold" "$asked" "$mb" "$_guard_now"; break
    fi
    if [ "$_guard_lane" = game ] && [ -z "$looked" ]; then
      looked=1
      if [ "$need" -gt "${BUILD_DONE_MB:-3000}" ] && _guard_build_is_done "$@"; then
        need=${BUILD_DONE_MB:-3000} mb=1000; _guard_promise "$GUARD_LOCK_DIR" "$hold" "$asked" "$mb" 0
        echo "[guard] nothing to compile: this build needs $need MB free, not $all" >&2
        continue
      fi
    fi
    if [ "$waited" -ge "${BUILD_RAM_WAIT:-3600}" ]; then
      echo "[guard] build not started: only ${GUARD_FREE} MB free after ${waited}s, it needs ${need} MB ($_guard_lane lane)" >&2
      exit 75
    fi
    [ $(( waited % 300 )) -eq 0 ] && echo "[guard] our turn to build: ${GUARD_FREE} MB free, ${GUARD_GROWTH} of it for jobs that just started, waiting for ${need} MB" >&2
    sleep "$nap"; waited=$(( waited + nap ))
  done
  watched=
  [ "$gave" -lt "${BUILD_GIVE_WAY:-2}" ] && _guard_build_restarts "$@" && watched=1
  _guard_keep_queued=; _guard_unqueued
  (
    trap - EXIT INT TERM
    GUARD_SLOT=$slot GUARD_SLOTS=$slots GUARD_LOCK_DIR=$dir _guard_lock_base=$base GUARD_QUEUE_DIR=$queue GUARD_SMALL=$small
    GUARD_GAME_DIR=$game _guard_have_lock=$have _guard_front=0
    if [ -n "$held" ]; then export GUARD_LOCK_HELD=$held; else unset GUARD_LOCK_HELD; fi
    _guard_build_cores
    _guard_build_analysers
    # a small build leaves no compiler server or MSBuild node behind (they stay for minutes), unless the caller asks
    [ "$_guard_lane" = small ] && export UseSharedCompilation=${UseSharedCompilation:-false} MSBUILDDISABLENODEREUSE=${MSBUILDDISABLENODEREUSE:-1}
    if [ -n "$watched" ]; then _guard_build_watched "$mark" "$@"; else "$@"; fi
  )
  code=$?
  if [ ! -e "$mark" ]; then
    [ "$_guard_lane" = game ] && _guard_compiler_goes "$@"
    [ "$code" != 0 ] && ( GUARD_GAME_DIR=$game; guard_game_into; [ -n "$GUARD_GAME" ] ) &&
      echo "[guard] a video game runs, with little memory left for builds: without an 'error CS' or a failed test above, it died of that (0x800705AF and exit -1073741819 are signs of it), not of the code. Build again: it waits for the end of the game (#2764)" >&2
    exit "$code"
  fi
  rm -f "$mark"; gave=$(( gave + 1 )) waited=0
  done
)

# GUARD_PEAK_FILE (#1702): every guard_run appends the peak its Godot printed as it quit ("[mem] peak N MB",
# GameSettings.PrintTestPeakMemory), one line in MB. tools/test.sh sets it per check, so a two-client script's
# server and clients add up there: their sum, an upper bound of the check's peak, admits its next run.
_guard_note_peak() {
  # a script's own log may hold its Godots' lines too: test.sh sets _guard_no_peak (not exported) around it
  [ -n "${GUARD_PEAK_FILE:-}" ] && [ -f "$1" ] && [ "${_guard_no_peak:-0}" != 1 ] || return 0
  local line mb=
  while read -r line; do mb=${line#*peak }; mb=${mb%% *}; done < <(grep -a '^\[mem\] peak [0-9]* MB' "$1" 2>/dev/null)
  [ -n "$mb" ] && echo "$mb" >> "$GUARD_PEAK_FILE"
  return 0
}

# guard_peak_sum <file>: the MB the file's lines add up to, 0 when there are none
guard_peak_sum() {
  local s=0 l
  [ -f "$1" ] && while read -r l; do [ -n "$l" ] && s=$(( s + l )); done < "$1"
  echo "$s"
}

guard_watch() {
  local target=$1 floor=${2:-$GUARD_MIN_FREE_MB}
  (
    local me c
    me=$(exec sh -c 'echo $PPID') _guard_low_at=   # this watchdog's own PID (no BASHPID in bash 3.2)
    while kill -0 "$target" 2>/dev/null; do
      _guard_free_into; free=$GUARD_FREE
      if _guard_low "$free" "$floor" "$GUARD_FLOOR_GRACE"; then
        echo "[guard] only ${free} MB free (floor ${floor} MB): killing PID $target and its children" >&2
        # a TERM, then its children, never this watchdog (target may be the script that started it, $$):
        # a script dies 143 with its traps run, not killed outright with exit 0 and no RESULT line. Bash
        # holds a trapped TERM until its foreground child ends, so the TERM goes first (else the script
        # would run on past a killed child to its own verdict), and again each second for a child started
        # since; killed outright only as a last resort
        for _ in 1 2 3 4 5 6 7 8 9 10; do
          kill -TERM "$target" 2>/dev/null
          for c in $(ps -ef 2>/dev/null | awk -v p="$target" -v me="$me" 'NR > 1 && $3 == p && $2 != me { print $2 }'); do
            _guard_kill_tree "$c"
          done
          sleep 1
          kill -0 "$target" 2>/dev/null || exit 0
        done
        _guard_kill_tree "$target"
        exit 0
      fi
      sleep "$GUARD_MEM_EVERY"
    done
  ) > /dev/null &   # never hold the caller's $(...) pipe open, or `w=$(guard_watch ...)` hangs
  echo $!
}

# TEST_FRAME=earth|flat (#1683): the frame a net check's Godots play in. guard_frame_args sets FRAME_ARGS
# (--frame <frame>, empty when unset) for each server and client; guard_frame_check <name> <logs...> prints a
# FAILED RESULT line and returns 1 for every log that does not state that frame ("[frame] <frame>", printed by
# ServerWorld and ClientWorld on every run; "[frame] none" by a process with no world, the swarm), so a silent fallback to the other frame never reads as a pass
guard_frame_args() { FRAME_ARGS=(); [ -n "${TEST_FRAME:-}" ] && FRAME_ARGS=(--frame "$TEST_FRAME"); return 0; }
guard_frame_check() {
  [ -z "${TEST_FRAME:-}" ] && return 0
  local name=$1 log said bad=0
  shift
  for log; do
    [ -f "$log" ] || continue
    grep -aq "\[frame\] $TEST_FRAME" "$log" && continue
    grep -aq "\[frame\] none" "$log" && continue   # a process with no world (the swarm) says so
    said=$(grep -a '\[frame\]' "$log" | head -1 | tr -d '\r')
    echo "[$name] RESULT: FAILED ($log is not in frame $TEST_FRAME: ${said:-no [frame] line})"
    bad=1
  done
  return $bad
}

# run, not sourced: `bash tools/lib/guard.sh status` prints the holders and the queue (#2280)
if [ "${BASH_SOURCE[0]}" = "$0" ]; then
  case ${1:-status} in
    status) guard_status ;;
    builds) for _guard_lane in game small; do echo "[guard] == the $_guard_lane builds"; _guard_build_env "$_guard_lane"; guard_status; done; _guard_tests_status ;;
    tests) _guard_tests_status ;;
    *) echo "usage: bash tools/lib/guard.sh status|builds|tests" >&2; exit 2 ;;
  esac
fi

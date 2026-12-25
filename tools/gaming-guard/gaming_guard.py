"""Gaming guard (#2611): shrinks what this project uses of the machine while a person plays a video game.

A small Windows background service, outside every worktree's scripts, so it works whatever started a process.
Usage, rules and limits: docs/notes/general/gaming-guard.md

    python tools/gaming-guard/gaming_guard.py status | on [min] | off [min] | auto | stop | install | uninstall | run [--dry-run]
"""
import ctypes as C
import ctypes.wintypes as W
import json
import os
import re
import subprocess
import sys
import time

import psutil

HOME = os.environ.get("GAMING_GUARD_DIR") or os.path.join(os.path.expanduser("~"), ".unitsport-gaming-guard")
TASK = "UnitSport gaming guard"
# the self-test's sandbox: only this folder's processes exist, its games/ is the one library, free RAM is read from a file
ONLY, FAKE_FREE = os.environ.get("GAMING_GUARD_ONLY"), os.environ.get("GAMING_GUARD_FREE")
GB = 1024

DEFAULTS = {
    "max_instances": 3,       # Godots at once while a game runs, all of one worktree (a server and two clients)
    "work_cap_mb": 6 * GB,    # memory all project processes together may commit while a game runs (kernel enforced)
    "tight_mb": 5 * GB,       # free under this while a game runs: nothing new, instances stopped one by one
    "critical_mb": 3 * GB,    # free under this: every instance stopped, tools paused
    "last_resort_mb": 1536,   # still under this once tools are paused: they are stopped too, largest first
    "relax_mb": 2 * GB,       # tight ends this far above tight_mb...
    "relax_s": 30,            # ...for this long
    "emergency_mb": 1000,     # no game: under this for 3 s, the largest instance is stopped
    "game_min_mb": 150,       # a library process smaller than this is a launcher or a helper
    "game_gone_s": 45,        # the game must be gone this long (a launcher restarting it is not an end)
    "settle_s": 3,            # between two one-by-one stops, so the freed memory shows
    "window_grace_s": 8,      # an extra windowed Godot gets this long to become the one the person uses
    "tool_min_mb": 300,       # smaller tools are left running
    "work_roots": [],         # more folders whose processes are the project's
    "game_roots": [],         # more game folders
    "game_exes": [],          # more games, by exe name
    "not_games": [],          # exe names never taken for a game
}

NOT_GAMES = {"deluge.exe", "crosvm.exe", "java.exe", "steam.exe", "steamwebhelper.exe", "wallpaper32.exe", "wallpaper64.exe"}
NOT_GAME_RE = re.compile(r"launcher|webhelper|crash|anticheat|easyanti|battleye|beservice|cef|ubisoftconnect|^upc|"
                         r"riotclient|eadesktop|eabackground|galaxy|setup|install|unins|battle\.net|^agent\.exe|redist|"
                         r"overlay|updater|oculus|vrserver|vrmonitor|vrcompositor|vrdashboard|vrwebhelper|service", re.I)
NOT_GAME_DIRS = ("\\steamapps\\common\\steamvr\\", "\\steamapps\\common\\steamworks shared\\",
                 "\\steamapps\\common\\wallpaper_engine\\", "\\oculus\\support\\")
GAME_DIR_RE = re.compile(r"^(xboxgames|games|gog games|oculusgames|origin games|epicgames|epic games|riot games|ea games|"
                         r"emulators|games?library.*)$", re.I)
TOOLS = {"dotnet.exe", "testhost.exe", "msbuild.exe", "ffmpeg.exe", "java.exe", "python.exe", "pythonw.exe", "blender.exe"}


# --- the decision, pure so the tests cover it ----------------------------------------------------------------------

class Proc:
    """One thing the guard can act on: a Godot (kind godot), a tool (tool) or a compiler cache (cache)."""
    def __init__(self, pid, kind, root="", start=0.0, mb=0, protected=False, headless=True, suspended=False, name=""):
        self.pid, self.kind, self.root, self.start, self.mb = pid, kind, root, start, mb
        self.protected, self.headless, self.suspended, self.name = protected, headless, suspended, name


class Decision:
    def __init__(self):
        self.level, self.kill, self.suspend, self.owner, self.room, self.running = "idle", [], [], "", True, 0


class Policy:
    """Levels: idle (no game), game, tight, critical. Keeps only what hysteresis needs between two ticks."""
    def __init__(self, cfg):
        self.cfg, self.tight, self.roomy_since, self.last_kill, self.low_since = cfg, False, None, -1e9, None

    def decide(self, now, game, free_mb, procs):
        c, d = self.cfg, Decision()
        godots = sorted((p for p in procs if p.kind == "godot" and not p.protected), key=lambda p: (p.start, p.pid))
        d.running = len(godots)
        d.owner = godots[0].root if godots else ""
        settled = now - self.last_kill >= c["settle_s"]
        if not game:
            self.tight, self.roomy_since = False, None
            if free_mb >= c["emergency_mb"]:
                self.low_since = None
            else:
                self.low_since = now if self.low_since is None else self.low_since
                if now - self.low_since >= 3 and settled and godots:
                    d.level = "emergency"
                    self._kill(d, now, max(godots, key=lambda p: p.mb), f"{free_mb} MB free, no game running")
            return d

        self.low_since = None
        if free_mb < c["tight_mb"]:
            self.tight, self.roomy_since = True, None
        elif self.tight and free_mb >= c["tight_mb"] + c["relax_mb"]:
            self.roomy_since = now if self.roomy_since is None else self.roomy_since
            if now - self.roomy_since >= c["relax_s"]:
                self.tight, self.roomy_since = False, None
        else:
            self.roomy_since = None

        d.level = "tight" if self.tight else "game"
        # one worktree at a time, the one that has run longest; the newest of it go when there are too many
        mine = [p for p in godots if p.root == d.owner]
        for p in [p for p in godots if p.root != d.owner] + mine[c["max_instances"]:]:
            if p.headless or now - p.start >= c["window_grace_s"]:
                self._kill(d, now, p, "a game is running: one worktree at a time, "
                                      f"{c['max_instances']} instances at most")
        left = [p for p in godots if p not in [k for k, _ in d.kill]]

        if free_mb < c["critical_mb"]:
            d.level = "critical"
            for p in left:
                self._kill(d, now, p, f"a game is running and only {free_mb} MB are free")
            tools = [p for p in procs if p.kind == "tool" and not p.protected and p.mb >= c["tool_min_mb"]]
            d.suspend = [p for p in tools if not p.suspended]
            if free_mb < c["last_resort_mb"] and not d.suspend and not left and tools and settled:
                self._kill(d, now, max(tools, key=lambda p: p.mb), f"a game is running and only {free_mb} MB are free")
        elif free_mb < c["tight_mb"] and settled and left and not d.kill:
            self._kill(d, now, max(left, key=lambda p: p.mb), f"a game is running and only {free_mb} MB are free")
        if free_mb < c["tight_mb"]:
            for p in procs:
                if p.kind == "cache" and p.mb >= c["tool_min_mb"]:
                    self._kill(d, now, p, "a compiler cache, restarted by the next build")
        d.running = len(left)
        d.room = not self.tight and len(left) < c["max_instances"]
        return d

    def _kill(self, d, now, p, why):
        d.kill.append((p, why))
        self.last_kill = now


def split_cap(cap_mb, used):
    """Each run's own limit so that all together never pass the cap: what it uses now and an equal share of the rest."""
    if not used:
        return []
    share = max(0, cap_mb - sum(used)) // len(used)
    return [max(64, u + share) for u in used]


# --- Windows -------------------------------------------------------------------------------------------------------

k32 = C.WinDLL("kernel32", use_last_error=True)
u32 = C.WinDLL("user32", use_last_error=True)
k32.CreateJobObjectW.restype = k32.OpenProcess.restype = k32.CreateMutexW.restype = W.HANDLE
k32.GetCurrentProcess.restype = W.HANDLE
k32.AssignProcessToJobObject.argtypes = [W.HANDLE, W.HANDLE]
k32.SetInformationJobObject.argtypes = [W.HANDLE, C.c_int, C.c_void_p, W.DWORD]
k32.CloseHandle.argtypes = [W.HANDLE]
k32.K32EmptyWorkingSet.argtypes = [W.HANDLE]
k32.SetProcessWorkingSetSizeEx.argtypes = [W.HANDLE, C.c_size_t, C.c_size_t, W.DWORD]
u32.GetForegroundWindow.restype = W.HWND
u32.GetWindowThreadProcessId.argtypes = [W.HWND, C.POINTER(W.DWORD)]


class _Basic(C.Structure):
    _fields_ = [("pt", C.c_int64), ("jt", C.c_int64), ("flags", W.DWORD), ("mn", C.c_size_t), ("mx", C.c_size_t),
                ("ap", W.DWORD), ("af", C.c_size_t), ("pc", W.DWORD), ("sc", W.DWORD)]


class _Ext(C.Structure):
    _fields_ = [("basic", _Basic), ("io", C.c_uint64 * 6), ("pm", C.c_size_t), ("jm", C.c_size_t),
                ("pp", C.c_size_t), ("pj", C.c_size_t)]


class _MemStatus(C.Structure):
    _fields_ = [("len", W.DWORD), ("load", W.DWORD), ("total", C.c_uint64), ("avail", C.c_uint64),
                ("commit_limit", C.c_uint64), ("commit_avail", C.c_uint64), ("tv", C.c_uint64), ("av", C.c_uint64),
                ("ev", C.c_uint64)]


class Job:
    """A memory limit on a process that already runs, and on all it starts later. Lifted with limit(None)."""
    def __init__(self):
        self.h, self.mb = k32.CreateJobObjectW(None, None), None

    def add(self, pid):
        h = k32.OpenProcess(0x0101, False, pid)   # PROCESS_SET_QUOTA | PROCESS_TERMINATE
        if not h:
            return False
        ok = k32.AssignProcessToJobObject(self.h, h)
        k32.CloseHandle(h)
        return bool(ok)

    def limit(self, mb):
        if mb == self.mb:
            return
        e = _Ext()
        if mb:
            e.basic.flags, e.jm = 0x200, mb << 20   # JOB_OBJECT_LIMIT_JOB_MEMORY
        if k32.SetInformationJobObject(self.h, 9, C.byref(e), C.sizeof(e)):
            self.mb = mb

    def close(self):
        self.limit(None)
        k32.CloseHandle(self.h)


def free_mb():
    """What can still be had: free RAM, or what is left of RAM and page file together when that is less."""
    if FAKE_FREE:
        with open(FAKE_FREE) as f:
            return int(f.read() or 99999)
    m = _MemStatus()
    m.len = C.sizeof(m)
    k32.GlobalMemoryStatusEx(C.byref(m))
    return min(m.avail, m.commit_avail) >> 20


def foreground_pid():
    pid = W.DWORD()
    u32.GetWindowThreadProcessId(u32.GetForegroundWindow(), C.byref(pid))
    return pid.value


def trim(pid):
    h = k32.OpenProcess(0x0500, False, pid)   # PROCESS_SET_QUOTA | PROCESS_QUERY_INFORMATION
    if h:
        k32.K32EmptyWorkingSet(h)
        k32.CloseHandle(h)


def norm(path):
    return os.path.normpath(path).lower() if path else ""


def drives():
    mask = k32.GetLogicalDrives()
    return [f"{chr(65 + i)}:\\" for i in range(26) if mask >> i & 1 and k32.GetDriveTypeW(f"{chr(65 + i)}:\\") == 3]


def work_roots(cfg):
    """The folders holding checkouts, worktrees and data, as lower-case prefixes (`...\\unitsport` takes every worktree)."""
    if ONLY:
        return (norm(ONLY),)
    here = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    roots = [os.path.join(os.path.dirname(here), "UnitSport"), here]
    roots += [d + "UnitSportSwitzerland" for d in drives()]
    return tuple({norm(r) for r in roots + cfg["work_roots"]})


def game_sources(cfg):
    """(folders holding games, exe paths Windows recorded as games)"""
    if ONLY:
        return (norm(ONLY) + "\\games\\",), set()
    import winreg
    roots, exes = list(cfg["game_roots"]), set()
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\Valve\Steam") as k:
            vdf = os.path.join(winreg.QueryValueEx(k, "SteamPath")[0], "steamapps", "libraryfolders.vdf")
        with open(vdf, encoding="utf-8", errors="replace") as f:
            roots += [os.path.join(p.replace("\\\\", "\\"), "steamapps", "common") for p in re.findall(r'"path"\s+"([^"]+)"', f.read())]
    except OSError:
        pass
    manifests = os.path.join(os.environ.get("ProgramData", r"C:\ProgramData"), r"Epic\EpicGamesLauncher\Data\Manifests")
    for d in drives():
        try:
            roots += [e.path for e in os.scandir(d) if GAME_DIR_RE.match(e.name) and e.is_dir()]
        except OSError:
            pass
    try:
        for name in os.listdir(manifests):
            if name.endswith(".item"):
                with open(os.path.join(manifests, name), encoding="utf-8") as f:
                    roots.append(json.load(f).get("InstallLocation") or "")
    except (OSError, ValueError):
        pass
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"System\GameConfigStore\Children") as k:
            for i in range(winreg.QueryInfoKey(k)[0]):
                try:
                    with winreg.OpenKey(k, winreg.EnumKey(k, i)) as c:
                        exes.add(norm(winreg.QueryValueEx(c, "MatchedExeFullPath")[0]))
                except OSError:
                    pass
    except OSError:
        pass
    return tuple({norm(r) + "\\" for r in roots if r}), exes


def steam_app():
    """Steam's own word for "a game runs": set before its window exists. 0 for none."""
    if ONLY:
        return 0
    import winreg
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\Valve\Steam") as k:
            return winreg.QueryValueEx(k, "RunningAppID")[0]
    except OSError:
        return 0


def worktree_of(path):
    """The Godot project folder a path is in, normalised, or its own path when there is none."""
    p = path
    for _ in range(12):
        if os.path.isfile(os.path.join(p, "project.godot")):
            return norm(p)
        up = os.path.dirname(p)
        if up == p:
            break
        p = up
    return norm(path)


def is_batch(name, cmd, kind):
    """Project work nobody plays, times or queues for, so it runs behind the rest, level with the test Godots: a map tool
    (RoadGen, TerrainPreprocessor), a script, a Godot import. Never a build: three at most run at once (tools/build.sh) and
    two dozen may wait for the one that compiles the game. Put behind too, it got no CPU on a full machine: 30 min for one
    compile, 23 waiting (Dec 24 2026, #2751). Nor a test host (its tests time things), nor any other Godot: a person may play it."""
    if kind == "godot":
        return "--import" in cmd
    return kind == "tool" and name not in ("testhost.exe", "dotnet.exe")


def session_of(proc):
    """The Claude session a process was started by, as "PID:start" of the nearest claude.exe above it; "" for none."""
    try:
        for p in proc.parents():
            if p.name().lower() in ("claude.exe", "claude"):
                return f"{p.pid}:{int(p.create_time())}"
    except (psutil.Error, OSError):
        pass
    return ""


# --- the service ---------------------------------------------------------------------------------------------------

class Seen:
    """What is known of a live process, worked out once when it appears."""
    def __init__(self, proc):
        self.p, self.kind, self.root, self.game = proc, None, "", None
        self.start, self.name, self.exe, self.headless = proc.create_time(), "", "", True
        self.parent, self.job = 0, None
        self.front_s = 0.0
        self.suspended = False
        self.nice = None
        self.session = ""
        self.batch = False   # runs behind the person's programs and the builds


class Guard:
    def __init__(self, cfg, dry=False):
        self.cfg, self.dry, self.policy = cfg, dry, Policy(cfg)
        self.roots, (self.game_roots, self.game_exes) = work_roots(cfg), game_sources(cfg)
        self.not_games = NOT_GAMES | {n.lower() for n in cfg["not_games"]}
        self.extra_games = {n.lower() for n in cfg["game_exes"]}
        self.seen, self.last_game, self.game, self.level = {}, -1e9, "", None
        self.sources_at = self.wrote_at = time.monotonic()
        self.wrote = None
        self.me = os.getpid()

    # -- what runs
    def classify(self, s):
        name = s.name = s.p.name().lower()
        godot = name.startswith("godot") and not name.startswith("godot-ai")
        try:
            s.exe = norm(s.p.exe())
        except (psutil.Error, OSError):
            return
        ours = s.exe.startswith(self.roots) and not (ONLY and s.exe.startswith(self.game_roots))
        if not ours and name not in self.not_games:
            if name in self.extra_games or (s.exe.startswith(self.game_roots) and not NOT_GAME_RE.search(name)
                                            and not any(d in s.exe for d in NOT_GAME_DIRS)):
                s.game = "library"
            elif s.exe in self.game_exes and not godot and not NOT_GAME_RE.search(name):
                s.game = "recorded"   # Windows' list holds a few non-games: counts once it had the foreground
        if ONLY and not ours or s.game:
            return
        if name == "vbcscompiler.exe":
            s.kind = "cache"
            return
        if not (godot or ours or name in TOOLS) or s.p.pid == self.me:
            return
        try:
            cmd, cwd = s.p.cmdline(), s.p.cwd()
        except (psutil.Error, OSError):
            cmd, cwd = [], ""
        text = " ".join(cmd).lower().replace("/", "\\")
        if "vbcscompiler" in text:
            s.kind = "cache"
        elif godot or (ours and "unitsport" in name):
            path = cwd
            if "--path" in cmd[:-1]:
                path = os.path.join(cwd, cmd[cmd.index("--path") + 1])
            if not (ours or norm(path).startswith(self.roots)):
                return
            s.kind, s.root, s.headless, s.parent = "godot", worktree_of(path), "--headless" in cmd, s.p.ppid()
            if "--editor" in cmd or "-e" in cmd:
                s.kind = "editor"   # a person's: never touched
        elif "gaming_guard.py" in text or "godot-ai" in text or "godot_ai" in text:
            return   # this service, and the editor's MCP server
        elif ours or norm(cwd).startswith(self.roots) or any(r in text for r in self.roots):
            s.kind = "tool"
        s.batch = is_batch(name, cmd, s.kind)

    def scan(self, dt):
        pids = set(psutil.pids())
        for pid in [p for p in self.seen if p not in pids]:
            self.forget(pid)
        for pid in pids:
            s = self.seen.get(pid)
            if s is None:
                try:
                    s = self.seen[pid] = Seen(psutil.Process(pid))
                    self.classify(s)
                    if s.kind in ("godot", "tool"):
                        s.session = session_of(s.p)   # now: the shell in between may be gone later
                    if s.batch:
                        self.behind(s)
                    if not self.game:
                        self.unidle(s)
                except (psutil.Error, OSError):
                    self.seen.setdefault(pid, None)
        front = self.seen.get(foreground_pid())
        if front:
            front.front_s += dt

    def behind(self, s):
        """Game or not, batch work runs behind the person's own programs and the builds, level with the Godot runs. What it starts inherits it."""
        if not self.dry and read_override() != "off" and s.p.nice() in (
                psutil.NORMAL_PRIORITY_CLASS, psutil.ABOVE_NORMAL_PRIORITY_CLASS, psutil.HIGH_PRIORITY_CLASS):
            s.p.nice(psutil.BELOW_NORMAL_PRIORITY_CLASS)

    def own_nice(self, s):
        """The priority a process has without the game's cap. Idle is never its own: a capped process started it, and it was born with
        that (#2769). Noted as its own, it kept a compile idle for 25 min after a game, 26 builds waiting behind it."""
        nice = s.p.nice()
        if nice != psutil.IDLE_PRIORITY_CLASS:
            return nice
        try:
            parent = self.seen.get(s.p.ppid())
            if parent and parent.start <= s.start:
                nice = parent.p.nice() if parent.nice is None else parent.nice
                if nice == psutil.BELOW_NORMAL_PRIORITY_CLASS:   # the one other priority Windows hands down
                    return nice
        except (psutil.Error, OSError):
            pass
        return psutil.BELOW_NORMAL_PRIORITY_CLASS if s.batch else psutil.NORMAL_PRIORITY_CLASS

    def unidle(self, s):
        """No game: a project process still idle was started by a capped one and never capped itself (a compiler cache, a late child)."""
        if s.kind in ("godot", "tool", "cache") and not self.dry and s.p.nice() == psutil.IDLE_PRIORITY_CLASS:
            s.p.nice(self.own_nice(s))

    def forget(self, pid):
        s = self.seen.pop(pid)
        if s and s.job:
            s.job.close()

    def mem(self, s):
        try:
            return s.p.memory_info().private >> 20
        except (psutil.Error, OSError):
            return 0

    def find_game(self, now):
        override = read_override()
        if override == "on":
            return "asked for by hand"
        if override == "off":
            return ""
        front = foreground_pid()
        found = ""
        steam = False
        for pid, s in self.seen.items():
            if not s:
                continue
            steam = steam or s.name == "steam.exe"
            if s.game == "library" and (pid == front or self.mem(s) >= self.cfg["game_min_mb"]) or s.game == "recorded" and s.front_s > 0:
                found = s.name
        if not found and steam and steam_app() not in (0, 250820):   # 250820: SteamVR
            found = f"Steam app {steam_app()}"
        if found:
            self.last_game = now
            return found
        return self.game if self.game and now - self.last_game < self.cfg["game_gone_s"] else ""

    # -- one second of it
    def tick(self, now, dt):
        if now - self.sources_at > 600:
            self.sources_at = now
            self.game_roots, self.game_exes = game_sources(self.cfg)
        self.scan(dt)
        was, self.game = self.game, self.find_game(now)
        if self.game and not was:
            log(f"game started: {self.game}, {free_mb()} MB free")
        work = {}
        front = foreground_pid()
        for pid, s in self.seen.items():
            if s and s.kind in ("godot", "tool", "cache"):
                # the _console.exe wrapper and the Godot under it are one instance: the wrapper stands for both
                wrapped = s.kind == "godot" and self._parent_godot(s)
                work[pid] = (s, wrapped)
        groups = {pid: [pid] for pid, (_, w) in work.items() if not w}
        for pid, (_, w) in work.items():
            if w:
                groups.setdefault(w, [w]).append(pid)
        procs = []
        for pid, members in groups.items():
            s = work[pid][0]
            held = any(m == front or self.seen[m].front_s >= 10 for m in members)
            procs.append(Proc(pid, s.kind, s.root, s.start - self._epoch(now), sum(self.mem(self.seen[m]) for m in members),
                              s.kind == "godot" and held, s.headless, s.suspended, s.name))
        free = free_mb()
        d = self.policy.decide(now, bool(self.game), free, procs)
        for p, why in d.kill:
            self.stop(p, groups[p.pid], why, free)
        for p in d.suspend:
            self.pause(p, free)
        if self.game:
            gone = {p.pid for p, _ in d.kill}
            self.cap([p for p in procs if p.pid not in gone], groups)
        elif was:
            self.release()
            log(f"game over ({was}): limits lifted, {free} MB free")
        self.publish(now, d, free, len(procs))

    def _epoch(self, now):
        return time.time() - now

    def _parent_godot(self, s):
        parent = self.seen.get(s.parent)
        return parent.p.pid if parent and parent.kind == "godot" and parent.start <= s.start else None

    # -- acts, each on PIDs it has just identified, never on a name
    def stop(self, p, members, why, free):
        log(f"{'would stop' if self.dry else 'stopping'} {p.name} {p.pid} ({p.mb} MB, {p.root or 'no worktree'}): {why} [{free} MB free]")
        if self.dry:
            return
        with open(os.path.join(HOME, "killed"), "a", encoding="utf-8", newline="\n") as f:
            f.write(f"{int(time.time())}|{p.root.replace(chr(92), '/')}|{why}\n")
        self.note_stop(p, why)
        for pid in reversed(members):
            s = self.seen.get(pid)
            try:
                if s and s.p.is_running():   # psutil compares the creation time: a reused PID is not it
                    if s.suspended:
                        s.p.resume()
                    s.p.kill()
            except (psutil.Error, OSError) as e:
                log(f"  {pid}: {e}")

    def note_stop(self, p, why):
        """For claude_hook.py: whose run it was. The last 200, oldest first."""
        try:
            with open(os.path.join(HOME, "stops"), encoding="utf-8") as f:
                old = f.readlines()[-199:]
        except OSError:
            old = []
        write("stops", "".join(old) + json.dumps({"t": time.time(), "session": self.seen[p.pid].session, "name": p.name,
                                                  "root": p.root.replace("\\", "/"), "why": why}) + "\n")

    def pause(self, p, free):
        s = self.seen[p.pid]
        log(f"{'would pause' if self.dry else 'pausing'} {p.name} {p.pid} ({p.mb} MB) until the game ends [{free} MB free]")
        s.suspended = True
        if self.dry:
            return
        try:
            s.p.suspend()
            trim(p.pid)
        except (psutil.Error, OSError) as e:
            log(f"  {p.pid}: {e}")
        self.save_paused()

    def save_paused(self):
        write("paused.json", json.dumps([[pid, s.start] for pid, s in self.seen.items() if s and s.suspended]))

    def cap(self, procs, groups):
        if self.dry:
            return
        capped = [p for p in procs if p.kind != "cache" and not p.protected]
        for p in procs:
            if p.protected and self.seen[p.pid].job:   # a person took it over: no limit any more
                for m in groups[p.pid]:
                    self.loosen(self.seen[m])
        for p, mb in zip(capped, split_cap(self.cfg["work_cap_mb"], [p.mb for p in capped])):
            s = self.seen[p.pid]
            if s.job is None:
                s.job = Job()
                for m in groups[p.pid]:
                    if not s.job.add(m):
                        log(f"  no memory limit on {self.seen[m].name} {m} (error {C.get_last_error()})")
                    try:
                        self.seen[m].nice = self.own_nice(self.seen[m])
                        self.seen[m].p.nice(psutil.IDLE_PRIORITY_CLASS)
                    except (psutil.Error, OSError):
                        pass
            s.job.limit(mb)

    def loosen(self, s):
        if s.job:
            s.job.close()
            s.job = None
        try:
            if s.nice is not None:
                s.p.nice(s.nice)
            if s.suspended and not self.dry:
                s.p.resume()
                log(f"resumed {s.name} {s.p.pid}")
        except (psutil.Error, OSError) as e:
            log(f"  {s.name} {s.p.pid}: {e}")
        s.nice, s.suspended = None, False

    def release(self):
        for s in self.seen.values():
            if s and (s.job or s.suspended or s.nice is not None):
                self.loosen(s)
        for s in sorted((s for s in self.seen.values() if s), key=lambda s: s.start):   # parents first
            try:
                self.unidle(s)
            except (psutil.Error, OSError):
                pass
        self.save_paused()

    # -- what guard.sh reads: one key=value a line, `beat` so a dead service is never obeyed
    def publish(self, now, d, free, n):
        claim = os.path.join(HOME, "claim")
        room = d.room
        try:
            age = time.time() - os.path.getmtime(claim)
            newest = max((s.start for s in self.seen.values() if s and s.kind == "godot"), default=0)
            if age > 20 or newest > os.path.getmtime(claim):
                os.rmdir(claim)   # the launch it was for has shown up, or never will
            else:
                room = False
        except OSError:
            pass
        if d.level != self.level:
            log(f"{self.level or 'start'} -> {d.level}: {free} MB free, {n} project processes")
            self.level = d.level
        body = (f"game={self.game}\nlevel={d.level}\nowner={d.owner.replace(chr(92), '/')}\n"
                f"room={int(room or not self.game)}\nrunning={d.running}\n")
        if body == self.wrote and now - self.wrote_at < 5:
            return
        self.wrote, self.wrote_at = body, now
        write("state", f"beat={int(time.time())}\nfree={free}\n{body}")


# --- files, command line -------------------------------------------------------------------------------------------

def log(text):
    line = f"{time.strftime('%Y-%m-%d %H:%M:%S')} {text}"
    if sys.stdout:
        print(line, flush=True)
    path = os.path.join(HOME, "guard.log")
    try:
        if os.path.exists(path) and os.path.getsize(path) > 2_000_000:
            os.replace(path, path + ".1")
        with open(path, "a", encoding="utf-8") as f:
            f.write(line + "\n")
    except OSError:
        pass


def write(name, text):
    path = os.path.join(HOME, name)
    try:
        with open(path + ".tmp", "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        os.replace(path + ".tmp", path)
    except OSError:
        pass   # a reader has it open: the next tick writes again


def read_override():
    try:
        with open(os.path.join(HOME, "override"), encoding="utf-8") as f:
            what, until = f.read().split()
        return what if float(until) > time.time() else ""
    except (OSError, ValueError):
        return ""


def load_config():
    cfg = dict(DEFAULTS)
    try:
        with open(os.path.join(HOME, "config.json"), encoding="utf-8") as f:
            cfg.update({k: v for k, v in json.load(f).items() if k in DEFAULTS})
    except FileNotFoundError:
        pass
    except (OSError, ValueError) as e:
        log(f"config.json not read ({e}): defaults")
    return cfg


def resume_leftovers():
    """A service that died left its paused tools paused."""
    try:
        with open(os.path.join(HOME, "paused.json"), encoding="utf-8") as f:
            for pid, start in json.load(f):
                try:
                    p = psutil.Process(pid)
                    if abs(p.create_time() - start) < 1:
                        p.resume()
                        log(f"resumed {pid}, left paused by an earlier run")
                except psutil.Error:
                    pass
    except (OSError, ValueError):
        pass
    write("paused.json", "[]")


def run(dry):
    name = "Local\\unitsport-gaming-guard-" + re.sub(r"\W", "_", norm(HOME))
    mutex = k32.CreateMutexW(None, False, name)
    if not mutex or C.get_last_error() == 183:   # ERROR_ALREADY_EXISTS
        print("already running")
        return 0
    # it must still act when Windows is paging everything out: first in line for the CPU, its own pages kept in RAM
    psutil.Process().nice(psutil.HIGH_PRIORITY_CLASS)
    kept = k32.SetProcessWorkingSetSizeEx(k32.GetCurrentProcess(), 48 << 20, 256 << 20, 1)
    resume_leftovers()
    guard = Guard(load_config(), dry)
    log(f"started, PID {os.getpid()}{' (dry run)' if dry else ''}, {len(guard.game_roots)} game folders, "
        f"{len(guard.game_exes)} known games, pages {'kept' if kept else 'not kept'} in RAM")
    last, stop = time.monotonic(), os.path.join(HOME, "stop")
    try:
        while not os.path.exists(stop):
            now = time.monotonic()
            try:
                guard.tick(now, min(now - last, 5))
            except Exception as e:   # one bad process must not end the service
                log(f"tick failed: {type(e).__name__}: {e}")
            last = now
            time.sleep(1)
    finally:
        guard.release()   # a limit outlives the service that set it
        write("state", "")
        if os.path.exists(stop):
            os.remove(stop)
            log("stopped")
    return 0


def status():
    try:
        with open(os.path.join(HOME, "state"), encoding="utf-8") as f:
            state = dict(line.rstrip("\n").split("=", 1) for line in f if "=" in line)
    except OSError:
        state = {}
    age = time.time() - float(state.get("beat", 0))
    if age > 60:
        print("NOT RUNNING")
    else:
        print(f"running: {state['level']}" + (f", game: {state['game']}" if state["game"] else ", no game")
              + f", {state['free']} MB free, {state['running']} project Godot(s)")
    if read_override():
        print(f"override: {read_override()}")
    try:
        with open(os.path.join(HOME, "guard.log"), encoding="utf-8") as f:
            print("".join(f.readlines()[-12:]), end="")
    except OSError:
        pass
    return 0 if age <= 60 else 1


def install():
    """A task started every 5 minutes, ignored while the service runs: it comes back after a logon or a crash, and
    needs no admin rights (a logon trigger does)."""
    pythonw = os.path.join(os.path.dirname(sys.executable), "pythonw.exe")
    ps = f"""
$ErrorActionPreference = 'Stop'
$a = New-ScheduledTaskAction -Execute '{pythonw}' -Argument '"{os.path.abspath(__file__)}" run'
$t = New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5)
$s = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable `
  -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) -Priority 4
Register-ScheduledTask -TaskName '{TASK}' -Action $a -Trigger $t -Settings $s -Force | Out-Null
Start-ScheduledTask -TaskName '{TASK}'
"""
    code = subprocess.run(["powershell", "-NoProfile", "-Command", ps]).returncode
    print("installed and started" if code == 0 else "NOT installed")
    return code


def uninstall():
    ps = f"Unregister-ScheduledTask -TaskName '{TASK}' -Confirm:$false"
    code = subprocess.run(["powershell", "-NoProfile", "-Command", ps]).returncode
    write("stop", "")   # the service lifts its limits and ends by itself
    return code


def main(args):
    os.makedirs(HOME, exist_ok=True)
    what = args[0] if args else "status"
    if what == "run":
        return run("--dry-run" in args)
    if what in ("on", "off"):
        minutes = float(args[1]) if len(args) > 1 else 240
        write("override", f"{what} {time.time() + minutes * 60}")
        print(f"gaming mode {what} for {minutes:.0f} min ('auto' ends it)")
        return 0
    if what == "auto":
        write("override", "auto 0")
        return 0
    if what == "stop":
        write("stop", "")
        return 0
    if what in ("status", "install", "uninstall"):
        return globals()[what]()
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

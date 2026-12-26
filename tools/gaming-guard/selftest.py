"""Self-test of the gaming guard (#2611), ~1 min: the rules alone, then a real service in a sandbox.

The sandbox service sees only the processes started here (GAMING_GUARD_ONLY) and a made-up free RAM figure
(GAMING_GUARD_FREE), so it never touches another session's runs or the installed service.
Usage: python tools/gaming-guard/selftest.py   -> prints RESULT: ok / RESULT: FAILED
"""
import glob
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time

import psutil

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.dont_write_bytecode = True
from claude_hook import launch  # noqa: E402
from gaming_guard import DEFAULTS, Policy, Proc, is_batch, split_cap  # noqa: E402

fails = 0
BASH = next((b for b in (r"C:\Program Files\Git\bin\bash.exe", shutil.which("bash")) if b and os.path.exists(b)), "bash")


def check(name, ok, more=""):
    global fails
    fails += not ok
    print(f"{'ok  ' if ok else 'FAIL'} {name}{'' if ok else '  ' + str(more)}", flush=True)


def killed(d):
    return sorted(p.pid for p, _ in d.kill)


def rules():
    def godots(*spec):
        return [Proc(pid, "godot", root, start, mb, **kw) for pid, root, start, mb, kw in spec]

    two_trees = godots((1, "a", 0, 900, {}), (2, "b", 5, 900, {}), (3, "a", 6, 900, {}))
    check("no game: nothing is touched", not killed(Policy(DEFAULTS).decide(100, False, 9000, two_trees)))
    d = Policy(DEFAULTS).decide(100, True, 20000, two_trees)
    check("game: only the worktree going longest stays", killed(d) == [2] and d.owner == "a" and d.room, killed(d))
    many = godots(*[(i, "a", i, 400, {}) for i in range(1, 6)])
    d = Policy(DEFAULTS).decide(100, True, 20000, many)
    check("game: the newest over the maximum go, no room left", killed(d) == [4, 5] and not d.room, killed(d))
    mine = godots((1, "a", 0, 900, {}), (2, "b", 5, 9000, {"protected": True}))
    check("a Godot the person uses stays, even with no RAM left",
          killed(Policy(DEFAULTS).decide(100, True, 100, mine)) == [1])
    fresh = godots((1, "a", 0, 900, {}), (2, "b", 95, 900, {"headless": False}))
    p = Policy(DEFAULTS)
    check("a new window gets time to be the person's", not killed(p.decide(100, True, 20000, fresh))
          and killed(p.decide(104, True, 20000, fresh)) == [2])

    p, trio = Policy(DEFAULTS), godots((1, "a", 0, 500, {}), (2, "a", 1, 2000, {}), (3, "a", 2, 900, {}))
    d = p.decide(100, True, 4500, trio)
    check("tight: the largest goes, no room", killed(d) == [2] and not d.room and d.level == "tight")
    check("tight: the next one only once the memory has settled",
          not killed(p.decide(101, True, 4500, trio[::2])) and killed(p.decide(104, True, 4500, trio[::2])) == [3])
    check("tight holds until there is room for long enough",
          p.decide(110, True, 7500, []).level == p.decide(130, True, 7500, []).level == "tight"
          and p.decide(141, True, 7500, []).level == "game")

    tools = [Proc(10, "tool", mb=3000), Proc(11, "tool", mb=50), Proc(12, "cache", mb=2000)]
    p = Policy(DEFAULTS)
    d = p.decide(100, True, 2500, trio + tools)
    check("critical: every instance and the compiler cache stopped, big tools paused",
          killed(d) == [1, 2, 3, 12] and [t.pid for t in d.suspend] == [10], killed(d))
    tools[0].suspended = True
    check("paused tools stay paused while some RAM is left", not killed(p.decide(110, True, 2500, tools[:2])))
    check("last resort: a paused tool is stopped", killed(p.decide(120, True, 1000, tools[:2])) == [10])

    p = Policy(DEFAULTS)
    first = p.decide(100, False, 500, trio)
    check("no game, almost no RAM: the largest goes after 3 s", not killed(first) and killed(p.decide(104, False, 500, trio)) == [2])
    check("the cap is shared and never passed", split_cap(6000, [1000, 2000]) == [2500, 3500] and split_cap(6000, []) == []
          and split_cap(1000, [900, 900]) == [900, 900])


def builds():
    for name, cmd, kind, batch in (("roadgen.exe", ["RoadGen.exe", "--rewrite"], "tool", True), ("python.exe", ["python", "a.py"], "tool", True),
                                   ("godot.exe", ["godot", "--headless", "--import"], "godot", True),
                                   ("godot.exe", ["godot", "--headless", "--", "--server"], "godot", False), ("godot.exe", ["godot"], "godot", False),
                                   ("godot.exe", ["godot", "-e"], "editor", False), ("testhost.exe", ["testhost.exe"], "tool", False),
                                   ("dotnet.exe", ["dotnet", "test"], "tool", False),
                                   ("dotnet.exe", ["dotnet", "build"], "tool", False), ("dotnet.exe", ["dotnet", "exec", "csc.dll"], "tool", False),
                                   ("vbcscompiler.exe", [], "cache", False), ("firefox.exe", ["firefox"], None, False)):
        check(f"batch work {batch}: {' '.join(cmd)}", is_batch(name, cmd, kind) == batch)


def hook_reads():
    """what claude_hook.py takes for a launch, and what only talks about one"""
    repo = os.path.dirname(os.path.dirname(HERE))
    heavy = [
        ("godot", '"C:/x y/Godot_v4.7.2-stable_mono_win64_console.exe" --headless --path . -- --server'),
        ("godot", 'cd src && timeout -k 5 60 $GODOT --path . > log 2>&1 &'),
        ("godot", 'APPDATA=/e/x "${GODOT}" --headless'),
        ("godot", "tools/test.sh quick"),
        ("godot", "nice -n 10 timeout 60 bash tools/busnetcheck.sh"),
        ("godot", "for i in 1 2; do bash tools/busnetcheck.sh; done"),
        ("godot", "git pull\nbash -c 'cd . && tools/test.sh net'"),
        ("build", "dotnet build UnitSportSwitzerland.csproj | tail -3"),
    ]
    light = ["grep -rn 'godot --headless' docs", "git commit -m 'run $GODOT; tools/test.sh quick'", "tools/test.sh stop",
             "cat tools/test.sh", "cat > a.sh <<'E'\n$GODOT --path .\nE\nls", "godot-ai attach", "$GODOT --version", "dotnet --version",
             "echo unbalanced \"", "ls | grep godot", "python tools/gaming-guard/gaming_guard.py status"]
    for kind, c in heavy:
        try:
            got = launch(c, repo)
        except ValueError as e:
            got = e
        check(f"hook: a launch: {c[:60]!r}", got and got[0] == kind, got)
    for c in light:
        try:
            got = launch(c, repo)
        except ValueError:
            got = None   # as in the hook: unreadable goes through
        check(f"hook: not a launch: {c[:60]!r}", got is None, got)
    for c in ['& "C:\\x y\\Godot_v4_console.exe" --path .', "$p = Start-Process -FilePath godot.exe -ArgumentList '--path .' -PassThru",
              "$env:APPDATA = 'E:\\x'; & $godot --headless"]:
        got = launch(c, repo, True)
        check(f"hook: a PowerShell launch: {c[:60]!r}", got and got[0] == "godot", got)
    got = launch("cd /e/wt/a && $GODOT --path ../b", repo)
    check("hook: the folder a launch is for", os.path.normpath(got[1]) == os.path.normpath("e:/wt/b"), got)


FAKE = r"""
import os, subprocess, sys, time
grow, held = sys.argv[2], [bytearray(int(sys.argv[1]) << 20)]
while True:
    if grow != "-" and os.path.exists(grow):
        n = 0
        try:
            for n in range(1, 31): held.append(bytearray(50 << 20))
        except MemoryError: pass
        open(grow + ".out", "w").write(str(n * 50)); grow = "-"
    for f in sys.argv[3:]:   # name.spawn: once it is there, start the program it names, as a build starts its compiler
        if f.endswith(".spawn") and os.path.exists(f) and not os.path.exists(f + ".pid"):
            p = subprocess.Popen([open(f).read(), sys.argv[0], "20", "-"])
            open(f + ".tmp", "w").write(str(p.pid)); os.rename(f + ".tmp", f + ".pid")
    time.sleep(.1)
"""


class Sandbox:
    def __init__(self):
        self.dir = os.path.realpath(tempfile.mkdtemp(prefix="gaming-guard-selftest-"))
        self.home, self.procs = os.path.join(self.dir, "home"), []
        for sub in ("home", "games", "wt1", "wt2", "bin"):
            os.makedirs(os.path.join(self.dir, sub))
        for wt in ("wt1", "wt2"):
            open(os.path.join(self.dir, wt, "project.godot"), "w").close()
        base = os.path.dirname(sys.executable)
        for d in ("games", "bin"):   # a renamed python is the fake game, the fake Godot and the fake tool
            for f in glob.glob(os.path.join(base, "*.dll")):
                shutil.copy(f, os.path.join(self.dir, d))
        self.game_exe, self.godot, self.tool = (shutil.copy(sys.executable, os.path.join(self.dir, *p)) for p in
                                                (("games", "FakeGame.exe"), ("bin", "godot_fake.exe"), ("bin", "terraintool.exe")))
        self.dotnet = shutil.copy(sys.executable, os.path.join(self.dir, "bin", "dotnet.exe"))
        self.cache = shutil.copy(sys.executable, os.path.join(self.dir, "bin", "VBCSCompiler.exe"))
        self.script = os.path.join(self.dir, "fake.py")
        with open(self.script, "w") as f:
            f.write(FAKE)
        self.env = dict(os.environ, GAMING_GUARD_DIR=self.home, GAMING_GUARD_ONLY=self.dir, PYTHONHOME=base,
                        GAMING_GUARD_FREE=os.path.join(self.dir, "free"), GUARD_NEED_MB="0", GUARD_SLOTS="2",
                        GUARD_LOCK_DIR=os.path.join(self.dir, "heavy.lock").replace("\\", "/"))
        for k in ("GUARD_LOCK_HELD", "GUARD_SLOT", "GUARD_AUTO_LOCK", "GUARD_QUEUE_DIR"):
            self.env.pop(k, None)
        self.free(20000)
        with open(os.path.join(self.home, "config.json"), "w") as f:
            json.dump({"work_cap_mb": 1000, "game_gone_s": 2, "settle_s": 1, "relax_s": 2}, f)

    def free(self, mb):
        with open(os.path.join(self.dir, "free"), "w") as f:
            f.write(str(mb))

    def start(self, exe, mb, wt=".", grow="-", extra=("--headless",)):
        p = psutil.Popen([exe, self.script, str(mb), grow, *extra], cwd=os.path.join(self.dir, wt), env=self.env)
        self.procs.append(p)
        return p

    def spawned(self, name, exe):
        """the process a running fake starts when told to"""
        f = os.path.join(self.dir, name)
        with open(f + ".tmp", "w") as out:
            out.write(exe)
        os.rename(f + ".tmp", f)
        until(lambda: os.path.exists(f + ".pid"))
        with open(f + ".pid") as pid:
            self.procs.append(psutil.Process(int(pid.read())))
        return self.procs[-1]

    def state(self):
        try:
            with open(os.path.join(self.home, "state")) as f:
                return dict(line.rstrip("\n").split("=", 1) for line in f if "=" in line)
        except OSError:
            return {}

    def hook(self, wt, command):
        """the reason claude_hook.py refuses the command with, "" when it goes through"""
        call = {"tool_name": "Bash", "tool_input": {"command": command}, "cwd": os.path.join(self.dir, wt)}
        out = subprocess.run([sys.executable, os.path.join(HERE, "claude_hook.py")], input=json.dumps(call), env=self.env,
                             capture_output=True, text=True)
        check("the hook itself never fails", out.returncode == 0 and not out.stderr, out)
        return json.loads(out.stdout)["hookSpecificOutput"]["permissionDecisionReason"] if out.stdout else ""

    def after(self, wt, session="s1"):
        """what claude_hook.py says once a command has run"""
        call = {"hook_event_name": "PostToolUse", "session_id": session, "tool_name": "Bash", "tool_input": {"command": "ls"},
                "cwd": os.path.join(self.dir, wt)}
        out = subprocess.run([sys.executable, os.path.join(HERE, "claude_hook.py")], input=json.dumps(call), env=self.env,
                             capture_output=True, text=True)
        check("the hook itself never fails", out.returncode == 0 and not out.stderr, out)
        return json.loads(out.stdout)["hookSpecificOutput"]["additionalContext"] if out.stdout else ""

    def bash(self, wt, code, **env):
        guard = os.path.join(os.path.dirname(HERE), "lib", "guard.sh").replace("\\", "/")
        return subprocess.Popen([BASH, "-c", f". '{guard}'; {code}"], cwd=os.path.join(self.dir, wt),
                                env=dict(self.env, **env), stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)


def until(cond, s=150):   # ends with the event; long, as the guard puts this script behind the builds: over a minute on a full CPU
    end = time.time() + s
    while time.time() < end:
        try:
            if cond():
                return True
        except (psutil.Error, OSError):
            pass
        time.sleep(0.2)
    return False


def live():
    box = Sandbox()
    service = subprocess.Popen([sys.executable, os.path.join(HERE, "gaming_guard.py"), "run"], env=dict(os.environ, **{
        k: box.env[k] for k in ("GAMING_GUARD_DIR", "GAMING_GUARD_ONLY", "GAMING_GUARD_FREE")}), stdout=subprocess.DEVNULL)
    box.procs.append(psutil.Process(service.pid))
    try:
        check("the service writes its state", until(lambda: box.state().get("level") == "idle"), box.state())
        grow = os.path.join(box.dir, "grow")
        a = box.start(box.godot, 50, "wt1", grow)
        time.sleep(0.5)
        b, tool = box.start(box.godot, 50, "wt2"), box.start(box.tool, 350)
        build = box.start(box.dotnet, 20, "wt1", extra=("csc.dll", os.path.join(box.dir, "csc.spawn"), os.path.join(box.dir, "cache.spawn")))
        time.sleep(3)
        check("no game: a map tool goes behind", until(lambda: tool.nice() == psutil.BELOW_NORMAL_PRIORITY_CLASS), tool.nice())
        check("no game: a Godot keeps its priority", a.nice() == psutil.Process().nice(), a.nice())
        check("no game: a build keeps its priority", build.nice() == psutil.Process().nice(), build.nice())
        check("no game: everything runs", a.is_running() and b.is_running() and tool.is_running())
        check("hook: no game, nothing refused", not box.hook("wt2", "$GODOT --path ."))

        game = box.start(box.game_exe, 200, extra=())
        check("the game is seen, the second worktree's Godot stopped", until(lambda: b.poll() is not None)
              and box.state().get("game") == "fakegame.exe", box.state())
        check("the first one goes on, at idle priority", a.poll() is None and until(lambda: a.nice() == psutil.IDLE_PRIORITY_CLASS)
              and until(lambda: build.nice() == psutil.IDLE_PRIORITY_CLASS))
        child = box.spawned("csc.spawn", box.dotnet)
        check("what a build starts during the game is born idle", child.nice() == psutil.IDLE_PRIORITY_CLASS, child.nice())
        time.sleep(1.5)
        open(grow, "w").close()
        until(lambda: os.path.getsize(grow + ".out") > 0)
        with open(grow + ".out") as f:
            got = int(f.read())
        check(f"the kernel refuses memory over the cap (got {got} MB of 1500, cap 1000 MB)", got < 900 and tool.poll() is None)

        said = box.hook("wt2", "$GODOT --path .")
        check("hook: a game, another worktree's launch refused, saying why", "playing" in said and "wt1" in said, said)
        check("hook: the same worktree's goes through, and so do builds",
              not box.hook("wt1", "$GODOT --path .") and not box.hook("wt2", "dotnet build"))
        said = box.after("wt2")
        check("hook: a stopped run is told, with the check loop", "wt2" in said and "no crash" in said and "wait.sh" in said, said)
        check("hook: told once", not box.after("wt2"))
        # the command the refusal gives, as a session would run it
        loop = re.search(r'bash "([^"]+wait\.sh)"', said)
        check("hook: the refusal gives the check loop, and lets it start",
              loop and os.path.exists(loop[1]) and not box.hook("wt2", loop[0]), said)
        loop = subprocess.Popen([BASH, loop[1]], env=dict(box.env, GAMING_GUARD_POLL="1", GAMING_GUARD_RECHECK="1"),
                                stdout=subprocess.PIPE, text=True)
        g = box.godot.replace("\\", "/")
        run = f"guard_run 400 log.txt '{g}' '{box.script}' 20 - --headless; echo code $?"
        no = box.bash("wt2", run, GUARD_GAME_WAIT="3")
        yes = box.bash("wt1", run)
        out = no.communicate(timeout=150)[0]
        check("guard.sh: another worktree waits, then gives up saying why", "code 75" in out and "is playing" in out, out)
        check("guard.sh: the same worktree still starts", until(lambda: box.state().get("running") == "2"), box.state())

        box.free(4000)
        check("tight: the instances go one by one, no room", until(lambda: a.poll() is not None and box.state()["running"] == "0")
              and box.state()["room"] == "0" and tool.status() != "stopped", box.state())
        check("hook: RAM short, launches and builds refused everywhere",
              box.hook("wt1", "$GODOT --path .") and box.hook("wt2", "dotnet build") and not box.hook("wt1", "git status"))
        out = yes.communicate(timeout=150)[0]
        check("guard.sh: a stopped run is a 137, not a failure", "code 137" in out and "gaming guard" in out, out)
        box.free(2000)
        check("critical: the tool is paused, not stopped", until(lambda: tool.status() == "stopped"), tool.status())

        check("the check loop goes on while the game does", loop.poll() is None, loop.poll())
        box.free(20000)
        check("room again: back to the game's limits", until(lambda: box.state()["level"] == "game"), box.state())
        cache = box.spawned("cache.spawn", box.cache)
        check("so is a compiler cache", cache.nice() == psutil.IDLE_PRIORITY_CLASS, cache.nice())
        time.sleep(1.5)
        game.kill()
        check("game over: the tool goes on", until(lambda: tool.status() == "running" and box.state()["level"] == "idle"), box.state())
        check("game over: the check loop ends, saying to start again", until(lambda: loop.poll() == 0)
              and "start again" in loop.stdout.read(), loop.poll())
        said = box.after("wt1", "s2")
        check("hook: told after the game, run it again", "game is over" in said and "wait.sh" not in said, said)
        with open(os.path.join(box.home, "stops"), "w", encoding="utf-8") as f:
            f.write(json.dumps({"t": time.time(), "session": "1:1", "name": "g", "root": os.path.join(box.dir, "wt1"), "why": "w"}))
        check("hook: another session's stopped run is not told", not box.after("wt1", "s3"))
        check("game over: the tool is back behind, no further", tool.nice() == psutil.BELOW_NORMAL_PRIORITY_CLASS, tool.nice())
        check("game over: the build's priority is back", build.nice() == psutil.Process().nice(), build.nice())
        check("game over: so is that of what the build started", child.nice() == psutil.Process().nice(), child.nice())
        check("game over: and the compiler cache's", cache.nice() == psutil.Process().nice(), cache.nice())
        c = box.start(box.godot, 50, "wt2")
        time.sleep(2)
        check("game over: any worktree starts again", c.poll() is None)

        open(os.path.join(box.home, "stop"), "w").close()
        check("asked to stop, it ends", until(lambda: service.poll() is not None))
    finally:
        with open(os.path.join(box.home, "guard.log"), encoding="utf-8") as f:
            log = f.read()
        check("no error in its log", "tick failed" not in log and "no memory limit" not in log, log)
        for p in box.procs:   # only the PIDs started here
            try:
                p.kill()
                p.wait(5)
            except psutil.Error:
                pass
        time.sleep(0.5)
        shutil.rmtree(box.dir, ignore_errors=True)


rules()
builds()
hook_reads()
if sys.platform == "win32":
    live()
print("RESULT: " + ("ok" if not fails else "FAILED"))
sys.exit(bool(fails))

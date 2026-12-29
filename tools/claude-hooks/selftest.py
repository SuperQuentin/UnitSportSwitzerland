"""Self-test of no_blind_wait.py and tools/wait-for.sh (#2682). Run: python tools/claude-hooks/selftest.py"""
import json
import os
import shutil
import subprocess
import sys
import tempfile
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))

REFUSED = [
    "sleep 178",
    "end=$((SECONDS+174)); until [ $SECONDS -gt $end ]; do sleep 5; done; tail log",
    "while [ $SECONDS -lt $((SECONDS+90)) ]; do sleep 5; done",
    "while (( SECONDS < end )); do\n  sleep 5\ndone",
    "sleep 3m; cat log",
    "cd x && timeout 600 sleep 300",
    "until [ -f x ]; do sleep 60; done",
    "bash -c 'sleep 45'",
    "python -c 'import time; time.sleep(120)'",
    "cd x && dotnet test --no-build tests/UnitSportSwitzerland.Tests --filter A 2>&1 | tail -5",
    "timeout 900 dotnet test",
    "DOTNET_X=1 dotnet.exe test tests/MapCore.Tests",
]
ALLOWED = [
    "sleep 5; tail log",
    "until [ -f x ]; do sleep 5; done",
    "until [ -f x ] || [ $SECONDS -gt $end ]; do sleep 5; done",
    "until [ $SECONDS -gt $end ] || grep -q RESULT log; do sleep 5; done",
    "while [ $SECONDS -lt $end ]; do grep -q RESULT log && break; sleep 5; done",
    'git commit -m "sleep 100"',
    "git commit -m \"$(cat <<'EOF'\nfix: no more\nsleep 100\nEOF\n)\"",
    "grep -rn 'sleep 100' tools",
    "echo sleep 100",
    "bash tools/unit.sh --filter A",
    "bash tools/build.sh -- dotnet test tests/UnitSportSwitzerland.Tests",
    "guard_run 600 a.log dotnet test --no-build",
    "grep -rn 'dotnet test' docs",
    "dotnet test --list-tests",
    "A_ONLY=x TESTS_QUEUE=0 dotnet test --no-build",
]
POWERSHELL = [("Start-Sleep 120", True), ("Start-Sleep -Seconds 60; Get-Content log", True), ("start-sleep -s 45", True),
              ("foreach ($i in 1..3) { Start-Sleep -Milliseconds 40000 }", True),
              ("Start-Sleep -Milliseconds 500", False), ("git commit -m 'Start-Sleep 100'", False),
              ("dotnet test --no-build", True), ("bash tools/unit.sh", False)]
LEAKS = [   # in the background too
    "until [ -f x ]; do read -t 5 < <(tail -f /dev/null); done",
    "for i in $(seq 1 110); do grep -q x log && break; read -t 5 < <(tail -f /dev/null) ; done; cat log",
    "while :; do read -t 15 < <(tail -f /dev/null) || true; done",
    "tail -f /dev/null &",
    "bash -c 'tail -F /dev/null'",
]
NO_LEAKS = [
    "tail --pid=$$ -f /dev/null",
    "timeout 10 tail -f /dev/null",
    "tail -n 5 log 2>/dev/null",
    "tail -f log > /dev/null",
    "git grep -n 'tail -f /dev/null'",
    'git commit -m "no more tail -f /dev/null"',
]

failed = []


def check(name, ok):
    if not ok:
        failed.append(name)
        print(f"FAIL {name!r}")


def refused(command, tool="Bash", **extra):
    call = json.dumps({"tool_name": tool, "tool_input": {"command": command, **extra}})
    out = subprocess.run([sys.executable, os.path.join(HERE, "no_blind_wait.py")], input=call, capture_output=True,
                         text=True, timeout=10)
    return out.returncode == 0 and '"deny"' in out.stdout


cases = [(c, "Bash", {}, True) for c in REFUSED] + [(c, "Bash", {}, False) for c in ALLOWED]
cases += [(c, "PowerShell", {}, want) for c, want in POWERSHELL]
cases += [("sleep 178", "Bash", {"run_in_background": True}, False), ("dotnet test", "Bash", {"run_in_background": True}, True), (None, "Bash", {}, False)]
cases += [(c, "Bash", {"run_in_background": b}, True) for c in LEAKS for b in (False, True)]
cases += [(c, "Bash", {}, False) for c in NO_LEAKS]
with ThreadPoolExecutor(8) as pool:
    for (c, *_), ok in zip(cases, pool.map(lambda k: refused(k[0], k[1], **k[2]) == k[3], cases)):
        check(c, ok)

# not System32's WSL bash, which Windows finds first
git = shutil.which("git")
bash = os.path.join(os.path.dirname(os.path.dirname(git)), "bin", "bash.exe") if os.name == "nt" and git else ""
bash = bash if os.path.isfile(bash) else shutil.which("bash")


def shell(script, *args):
    return subprocess.run([bash, "-c", script, "wait", *args], cwd=ROOT, capture_output=True, text=True, timeout=30)


with tempfile.TemporaryDirectory() as tmp:
    log = os.path.join(tmp, "a.log").replace("\\", "/")
    r = shell('(sleep 0.3; echo "[x] RESULT: ok" > "$1") & bash tools/wait-for.sh -t 20 "$1"', log)
    check("wait-for 0", r.returncode == 0 and r.stdout.strip() == "[x] RESULT: ok")
    with open(log, "w") as f:
        f.write("[test] x: PASS (1s)\n")
    r = shell('sleep 0.3 & bash tools/wait-for.sh -t 20 -p $! "$1"', log)
    check("wait-for 3", r.returncode == 3 and "x: PASS" in r.stdout)
    r = shell('bash tools/wait-for.sh -t 1 "$1"', log)
    check("wait-for 124", r.returncode == 124 and "x: PASS" in r.stdout)
    # a check the guard killed has ended; in a test.sh log the check runs again, so only its own last line is the end
    killed = "[guard] only 1058 MB free (floor 1500 MB): killing PID 1342 and its children\n"
    for before, code in (("", 0), ("[test] shared C# compiler false\n", 124)):
        with open(log, "w", encoding="utf-8") as f:
            f.write(before + killed)
        r = shell('bash tools/wait-for.sh -t 1 "$1"', log)
        check(f"wait-for killed {code}", r.returncode == code)

print(f"[claudehooks] RESULT: {'FAILED (' + str(len(failed)) + ')' if failed else 'ok'}")
sys.exit(1 if failed else 0)

"""Claude Code PreToolUse hook (#2682), registered in .claude/settings.json: refuses a foreground command that waits a
fixed time (a long sleep, a loop that only watches the clock), which goes on after the run it waits for has ended.
In the background too, a bare `dotnet test`, which would run beside everything on all processors (#3379): tools/unit.sh;
and a `tail -f /dev/null` that nothing ends, as in `read -t 5 < <(tail -f /dev/null)`: one more process left per pass (#3442).
Any error lets the call through. Selftest: selftest.py. See docs/notes/general/agent-waits.md
"""
import json
import os
import re
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "gaming-guard"))

LONG = 30   # seconds
UNITS = {"": 1, "s": 1, "m": 60, "h": 3600, "d": 86400}
REASON = ("Not run: it waits a fixed time ({what}), which goes on after what it waits for has ended. Instead: run the "
          "command itself in the foreground with a timeout up to 600000 ms; or start it with run_in_background and, if "
          "other work remains, go on (its end notifies you); or `bash tools/wait-for.sh <log>` to wait for the run's end "
          "(give that call the 600000 ms timeout too), called again if it returns 124. Never sleep a fixed time.")


TESTS = ("Not run: a bare `dotnet test` takes no turn and uses every processor. Instead, in the background: "
         "`bash tools/unit.sh [the same arguments]` (no unit.sh in this worktree: `bash tools/build.sh -- dotnet test [...]`). It "
         "builds, then runs the tests last in the queue at low priority: go on with other work meanwhile. Only with nothing else "
         "left to do: `bash tools/unit.sh --now \"<what waits for them>\" [...]`, or for ones already queued `bash tools/unit.sh now "
         "\"<why>\"`.")

LEAK = ("Not run: nothing ends that `tail -f /dev/null`. `read -t 5 < <(tail -f /dev/null)` leaves one more process behind on "
        "every pass, for days. Instead: `bash tools/wait-for.sh <log> [regex]` to wait for a run's end, or `sleep 5` in a loop "
        "that waits for an event; to hold something open, `tail --pid=<pid> -f /dev/null`, which ends with that process.")


def seconds(args):
    """What `sleep` or `Start-Sleep` with these words waits; 0 for what cannot be read, like $n"""
    total, scale = 0.0, 1.0
    for a in args:
        if a.startswith("-"):
            scale = 0.001 if re.match(r"^-(ms$|mi)", a, re.I) else 1.0
            continue
        m = re.match(r"^(\d+(?:\.\d+)?|\.\d+)([smhd]?)\}?$", a)
        if m:
            total += float(m[1]) * UNITS[m[2]] * scale
    return total


def scan(command, powershell, depth=0):
    """What the command waits blindly on, or None"""
    from claude_hook import POWERSHELLS, SHELLS, segments, strip
    if not powershell:
        command = re.sub(r"\$\(\([^()]*\)\)", "$n", command)
    lines = list(segments(command, powershell))
    for n, raw in enumerate(lines):
        if not powershell and clock_loop(lines, n, strip):
            return "a loop that only watches the clock"
        words = strip(raw, powershell)
        if not words:
            continue
        name = re.split(r"[\\/]", words[0].lstrip("{"))[-1].lower().removesuffix(".exe")
        rest = words[1:]
        if name in ("sleep", "start-sleep") and seconds(rest) >= LONG:
            return f"{name} {' '.join(rest)}".rstrip(" }")
        if re.match(r"^(py|python[\d.]*)$", name) and "-c" in rest[:-1]:
            code = rest[rest.index("-c") + 1]
            if any(float(s) >= LONG for s in re.findall(r"\btime\.sleep\(\s*(\d+(?:\.\d+)?)", code)):
                return "time.sleep in python -c"
        if depth < 3 and name + ".exe" in SHELLS | POWERSHELLS:
            flag = next((i for i, w in enumerate(rest) if re.match(r"^-(\w*c|command)$", w, re.I)), None)
            if flag is not None:
                ps = name + ".exe" in POWERSHELLS
                found = scan(" ".join(rest[flag + 1:] if ps else rest[flag + 1:flag + 2]), ps, depth + 1)
                if found:
                    return found
    return None


def bare_tests(command, powershell):
    """Whether the command itself starts a `dotnet test` of the project, with no script of the queue before it"""
    from claude_hook import segments, strip
    for raw in segments(command, powershell):
        if "TESTS_QUEUE=0" in raw:   # a long job that only uses dotnet test as its host
            continue
        words = strip(raw, powershell)
        if words[:1] in (["&"], ["{"]):
            words = words[1:]
        name = re.split(r"[\\/]", words[0])[-1].lower().removesuffix(".exe") if words else ""
        if name == "dotnet" and words[1:2] == ["test"] and not {"--list-tests", "-t", "--help", "-h"} & set(words):
            return True
    return False


def leaking_tail(command, powershell, depth=0):
    """Whether the command starts a `tail -f /dev/null` that neither --pid nor timeout ends"""
    from claude_hook import SHELLS, segments, strip
    if powershell:
        return False
    for raw in segments(command, powershell):
        names = [re.split(r"[\\/]", w)[-1].lower().removesuffix(".exe") for w in raw]
        words = strip(raw, powershell)
        name = re.split(r"[\\/]", words[0].lstrip("{<"))[-1].lower().removesuffix(".exe") if words else ""
        files = [w for before, w in zip(words, words[1:]) if before[-1:] not in ("<", ">")]
        if name == "tail" and "/dev/null" in files and any(re.match(r"^(-\w*[fF]\w*|--follow.*)$", w) for w in words):
            if "timeout" not in names and not any(w.startswith("--pid") for w in words):
                return True
        if depth < 3 and name + ".exe" in SHELLS:
            flag = next((i for i, w in enumerate(words) if re.match(r"^-\w*c$", w)), None)
            if flag is not None and leaking_tail(" ".join(words[flag + 1:flag + 2]), False, depth + 1):
                return True
    return False


def deny(reason):
    print(json.dumps({"hookSpecificOutput": {"hookEventName": "PreToolUse", "permissionDecision": "deny",
                                             "permissionDecisionReason": reason}}))


def clock_loop(lines, n, strip):
    """Whether lines[n] opens `while`/`until` on $SECONDS alone, with a sleep and no way out in its body"""
    raw = lines[n]
    at = next((i for i, w in enumerate(raw) if w not in ("do", "then", "else", "{", "!")), None)
    if at is None or raw[at] not in ("while", "until"):
        return False
    cond = raw[at + 1:]
    if not cond:   # while (( ... )): the parentheses split it off
        n += 1
        cond = lines[n] if n < len(lines) else []
    # another condition by || or && leaves something else than `do` right after this one
    if not any("SECONDS" in w for w in cond) or {"-a", "-o"} & set(cond):
        return False
    body = lines[n + 1:]
    if not body or body[0][:1] != ["do"]:
        return False
    depth, sleeps = 0, False
    for words in [body[0][1:]] + body[1:]:
        if words[:1] == ["done"]:
            if not depth:
                return sleeps
            depth -= 1
            continue
        depth += bool({"for", "while", "until"} & set(words[:2]))
        head = strip(words, False)[:1]
        if head and head[0] in ("break", "return", "exit"):
            return False
        sleeps |= head == ["sleep"]
    return False


def main():
    try:
        call = json.loads(sys.stdin.buffer.read().decode("utf-8", "replace"))
        given = call.get("tool_input") or {}
        if bare_tests(given.get("command") or "", call.get("tool_name") == "PowerShell"):
            deny(TESTS)
            return 0
        if leaking_tail(given.get("command") or "", call.get("tool_name") == "PowerShell"):
            deny(LEAK)
            return 0
        if given.get("run_in_background") is True:
            return 0
        what = scan(given.get("command") or "", call.get("tool_name") == "PowerShell")
        if what:
            deny(REASON.format(what=what))
    except Exception:   # a broken hook must never stop a session's work
        pass
    return 0


if __name__ == "__main__":
    sys.exit(main())

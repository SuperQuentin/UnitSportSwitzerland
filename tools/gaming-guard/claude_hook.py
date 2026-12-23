"""Claude Code hook (#2611): refuses a heavy launch the gaming guard would stop, and tells a session about a run it stopped.

PreToolUse: reads the tool call on stdin and prints a "deny" when a person is playing and the guard has no room for it: a Godot or
a script that starts one, or a build while RAM is short. Everything else, and any error here, goes through: the service
still holds the limits. PostToolUse, PostToolUseFailure: says once that a run of this session was stopped, not crashed. Installed in ~/.claude/settings.json, see docs/notes/general/gaming-guard.md
"""
import json
import os
import re
import shlex
import sys
import time

HOME = os.environ.get("GAMING_GUARD_DIR") or os.path.join(os.path.expanduser("~"), ".unitsport-gaming-guard")
SKIP = {"do", "then", "else", "if", "elif", "while", "until", "time", "!", "{", "}", "(", ")", "exec", "command", "nohup", "env",
        "setsid", "winpty", "start", "try"}
SHELLS = {"bash", "sh", "bash.exe", "sh.exe"}
POWERSHELLS = {"powershell", "powershell.exe", "pwsh", "pwsh.exe"}
BUILDS = {"build", "test", "run", "publish", "msbuild"}


def state():
    out = {}
    with open(os.path.join(HOME, "state"), encoding="utf-8") as f:
        for line in f:
            k, _, v = line.rstrip("\n").partition("=")
            out[k] = v
    return out if out.get("game") and time.time() - float(out.get("beat", 0)) <= 60 else {}


def segments(command, powershell):
    """The simple commands of a line, each as its words. What only quotes a command (grep, a commit message, a heredoc's
    text) keeps it inside one word or outside the first one, so it never looks like a launch."""
    if powershell:
        command = re.sub(r"@(['\"])\r?\n.*?\r?\n\1@", "''", command, flags=re.S)
    else:
        command = re.sub(r"<<-?\s*(['\"]?)(\w+)\1([^\n]*)\n.*?\n\s*\2(?=\n|$)", r"\3", command, flags=re.S)
        command = command.replace("\\\n", " ")
    lex = shlex.shlex(command.replace("\r", ""), posix=True, punctuation_chars=";&|()\n")
    lex.whitespace, lex.whitespace_split, lex.commenters = " \t", True, ""
    if powershell:
        lex.escape = "`"
    words = []
    for t in list(lex) + [";"]:
        if t and not t.strip(";&|()\n"):
            if words:
                yield words
            words = []
        else:
            words.append(t)


def strip(words, powershell):
    """Without what stands before the command itself: assignments, `timeout 60`, `env`, loop words."""
    i = 0
    while i < len(words):
        w = words[i]
        if w in SKIP or re.match(r"^\w+\+?=", w):
            i += 1
        elif powershell and w.startswith("$") and i + 1 < len(words) and words[i + 1] == "=":
            i += 2
        elif w in ("timeout", "nice"):
            i += 1
            while i < len(words) and words[i].startswith("-"):
                i += 2 if words[i] in ("-k", "-s", "-n") else 1
            i += w == "timeout"
        else:
            break
    return words[i:]


def native(path):
    m = re.match(r"^/([a-zA-Z])(/.*)?$", path)
    return f"{m[1]}:{m[2] or '/'}" if m else os.path.expanduser(path)


def is_godot(word):
    if re.match(r"^\$\{?(env:)?\w*godot\w*\}?$", word, re.I):
        return True
    name = re.split(r"[\\/]", word)[-1].lower()
    return bool(re.match(r"^godot([_.].*)?$", name)) and not name.startswith("godot_ai")


def launch(command, cwd, powershell=False, depth=0):
    """(kind, folder) of the first heavy thing the command starts: kind godot or build; None for none"""
    for words in segments(command, powershell):
        words = strip(words, powershell)
        if not words:
            continue
        head, rest = words[0], words[1:]
        name = re.split(r"[\\/]", head)[-1].lower()
        if name in ("cd", "pushd", "set-location"):
            to = [w for w in rest if not w.startswith("-")]
            if to and "$" not in to[0]:
                cwd = os.path.join(cwd, native(to[0]))
            continue
        if name in ("start-process", "saps"):
            hit = [w for w in rest if is_godot(w.split(",")[0])]
            if not hit:
                continue
            head, rest = hit[0], rest
        if (name in SHELLS or name in POWERSHELLS) and depth < 3:
            flag = next((i for i, w in enumerate(rest) if re.match(r"^-(\w*c|command)$", w, re.I)), None)
            if flag is not None:
                found = launch(" ".join(rest[flag + 1:flag + 2] if name in SHELLS else rest[flag + 1:]), cwd,
                               name in POWERSHELLS, depth + 1)
                if found:
                    return found
                continue
            script = [i for i, w in enumerate(rest) if not w.startswith("-")]
            if not script:
                continue
            head, rest = rest[script[0]], rest[script[0] + 1:]
        if is_godot(head):
            if {"--editor", "-e", "--version", "--help"} & set(rest):
                continue
            if "--path" in rest[:-1] and "$" not in rest[rest.index("--path") + 1]:
                cwd = os.path.join(cwd, native(rest[rest.index("--path") + 1]))
            return "godot", cwd
        if head.endswith(".sh"):
            path = os.path.join(cwd, native(head))
            if os.path.basename(path) == "test.sh" and rest[:1] in (["stop"], ["lock"]):
                continue
            try:
                with open(path, encoding="utf-8", errors="replace") as f:
                    if re.search(r"\$\{?GODOT|guard_run|twoclient\.sh", f.read()):
                        return "godot", cwd
            except OSError:
                pass
        if name in ("dotnet", "dotnet.exe") and rest and rest[0] in BUILDS:
            return "build", cwd
    return None


def verdict(call):
    """The reason to refuse this tool call, or None"""
    st = state()
    if not st:
        return None
    command = (call.get("tool_input") or {}).get("command") or ""
    found = launch(command, call.get("cwd") or os.getcwd(), call.get("tool_name") == "PowerShell")
    if not found:
        return None
    kind, folder = found
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    sys.dont_write_bytecode = True
    import gaming_guard as g
    folder = os.path.normpath(folder)
    if not g.norm(folder).startswith(g.work_roots(g.load_config())):
        return None   # another project's
    mine, owner = g.worktree_of(folder).replace("\\", "/"), st.get("owner", "")
    if kind == "build":
        if st["level"] == "game":
            return None
        why = f"only {st.get('free')} MB of RAM are free, and builds wait for more"
    elif owner and owner != mine:
        why = f"{owner} has the one place for runs"
    elif st.get("room") != "1":
        why = f"there is no room for another run ({st.get('free')} MB free, {st.get('running')} going)"
    else:
        return None
    return (f"The user is playing a video game ({st['game']}) and {why}. The gaming guard would stop this run, so it was not "
            "started. " + after_the_game("run what was refused"))


def after_the_game(then):
    wait = os.path.join(os.path.dirname(os.path.abspath(__file__)), "wait.sh").replace("\\", "/")
    return ("Restarting it after the game is up to you: unless this session already has one going, start this check loop "
            f"now as a background command (Bash, run_in_background: true): bash \"{wait}\" . It looks once a minute and ends when "
            f"the game is over, which wakes you; then {then}. Until then go on with work that starts nothing heavy "
            "(reading, editing, docs, review), and when only this is left, end your turn saying what still has to be run. Do not "
            "retry the launch itself, look for another way to start it, or turn the guard off.")


def stopped(call):
    """What to tell a session about its own runs the service stopped since it was last told, or None"""
    stops, told = os.path.join(HOME, "stops"), os.path.join(HOME, "told", re.sub(r"\W", "_", call.get("session_id") or "none"))
    try:
        with open(told, encoding="utf-8") as f:
            since = float(f.read())
    except (OSError, ValueError):
        since = 0
    with open(stops, encoding="utf-8") as f:
        new = [s for s in map(json.loads, f) if s["t"] > since]
    if not new:
        return None
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    sys.dont_write_bytecode = True
    import gaming_guard as g
    me = g.session_of(g.psutil.Process())
    cwd = call.get("cwd") or os.getcwd()
    try:
        ran = launch((call.get("tool_input") or {}).get("command") or "", cwd, call.get("tool_name") == "PowerShell")
    except ValueError:
        ran = None
    here = {g.worktree_of(os.path.normpath(d)).replace("\\", "/") for d in (cwd, ran[1] if ran else cwd)}
    # a run whose starter was gone when the service first saw it is told to who works in its worktree
    mine = [s for s in new if (s["session"] == me if s["session"] else s["root"] in here and time.time() - s["t"] < 3600)]
    os.makedirs(os.path.dirname(told), exist_ok=True)
    with open(told, "w", encoding="utf-8") as f:
        f.write(repr(new[-1]["t"]))
    if not mine:
        return None
    runs = "; ".join(f"{s['name']} in {s['root'] or 'no worktree'} at {time.strftime('%H:%M:%S', time.localtime(s['t']))} ({s['why']})"
                     for s in mine[-5:])
    game = state().get("game")
    return (f"The gaming guard stopped {len(mine)} run(s) started here, because the user is playing a video game: {runs}. "
            "That was no crash and no failed check: do not look for a bug in it. A test script that says it runs a stopped check "
            "again does so itself. " + (after_the_game("run it again") if game else "The game is over now: run it again."))


def main():
    try:
        call = json.loads(sys.stdin.buffer.read().decode("utf-8", "replace"))
        event = call.get("hook_event_name") or "PreToolUse"
        if event != "PreToolUse":
            said = stopped(call)
            if said:
                print(json.dumps({"hookSpecificOutput": {"hookEventName": event, "additionalContext": said}}))
            return 0
        why = verdict(call)
        if why:
            print(json.dumps({"hookSpecificOutput": {"hookEventName": "PreToolUse", "permissionDecision": "deny",
                                                     "permissionDecisionReason": why}}))
    except Exception:   # a broken hook must never stop a session's work
        pass
    return 0


if __name__ == "__main__":
    sys.exit(main())

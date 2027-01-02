#!/usr/bin/env python3
"""Fast review of tests/TO-TEST-BY-HUMAN.md in a local web page (#3572). Run it through tools/human-review.sh;
docs/notes/general/human-test-list.md says how. Standard library only.

    human_review.py [serve|apply|report|list] [--list FILE] [--state DIR] [--port N] [--no-browser]
"""
import argparse
import datetime
import hashlib
import json
import os
import re
import shlex
import subprocess
import sys
import threading
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
VERDICTS = ("pass", "fail", "obsolete", "later")
PORT = 8767

FAILED_RE = re.compile(r" — FAILED (\d{4}-\d{2}-\d{2}): (.*)$")
LINK_RE = re.compile(r"\[([^\]]*)\]\((https?://[^)\s]+)\)")
SPAN_RE = re.compile(r"`([^`]+)`")

SETUPS = {
    "vr": re.compile(r"\b(VR|XR|headsets?|Quest)\b"),
    # a launch pad or a landing pad is not a gamepad
    "pad": re.compile(r"(?<!launch )(?<!landing )(?<!brake )(?<!mouse )\b([Gg]amepads?|[Pp]ads?|[Dd]-pad)\b"),
    # the game has its own phone: only words that mean a real one
    "phone": re.compile(r"\b(Android|APK|touch ?screen|([Aa]|[Rr]eal|[Aa]ndroid) phone(?!-))\b|\bmobile data\b"),
    "second player": re.compile(
        r"\b([Tt]wo (\w+ )?(players|people|clients|PCs|windows|copies)|[Ss]econd (\w+ )?(player|client|copy|person|PC)|"
        r"[Aa]nother (player|client|person)|[Bb]oth (players|clients|screens)|friends?|[Mm]ultiplayer|two-client)\b"),
}

# flags of the build tools, not of the game
TOOL_FLAGS = {"--cube-profiles", "--cube-roads", "--cube-osm", "--cube-network", "--rail-stations", "--osm-overlay",
              "--rewrite", "--setup", "--news", "--get-models"}
# alone in a code span, these only name the flag: no launch without a value
NEEDS_VALUE = {"--at", "--chunks", "--data", "--frame", "--connect", "--transit-dir", "--date", "--time", "--origin",
               "--leaves", "--cache", "--admin-password", "--style", "--seat", "--concert", "--world", "--goto",
               "--globe", "--bodies", "--enter", "--gpx", "--port", "--systems", "--tp", "--sun", "--festival", "--airports",
               "--key"}


# ---------------------------------------------------------------- launch flags

def split_flags(text):
    lex = shlex.shlex(text, posix=True)
    lex.whitespace_split = True
    lex.commenters = ""
    lex.escape = ""          # Windows paths keep their backslashes
    return list(lex)


def flag_dict(tokens):
    """['--at', 'x', '--mobile'] -> {'--at': ('x',), '--mobile': ()}"""
    flags, key = {}, None
    for t in tokens:
        if t.startswith("--") and len(t) > 2:
            key = t
            flags[key] = ()
        elif key:
            flags[key] += (t,)
    return flags


def join_flags(flags):
    out = []
    for k, vals in flags.items():
        out.append(k)
        for v in vals:
            out.append('"%s"' % v if (" " in v or not v) else v)
    return " ".join(out)


def span_flags(span):
    """The game flags of a code span, or None when it is not a launch."""
    if " -- " in span:
        span = span.split(" -- ", 1)[1]
    if not span.startswith("--"):
        return None
    try:
        flags = flag_dict(split_flags(span))
    except ValueError:
        return None
    if not flags or TOOL_FLAGS & flags.keys():
        return None
    if any(k in NEEDS_VALUE and not v for k, v in flags.items()):
        return None
    return flags


def options_of(text):
    """The flag sets a text asks for: spans add up, a span that contradicts them is an alternative."""
    options = []
    for span in SPAN_RE.findall(text):
        flags = span_flags(span)
        if flags is None:
            continue
        if not options:
            options.append(dict(flags))
        elif all(any(k in o and o[k] != v for k, v in flags.items()) for o in options):
            options.append({**options[0], **flags})
        else:
            for o in options:
                if not any(k in o and o[k] != v for k, v in flags.items()):
                    o.update(flags)
    return options


def launches_of(context, point):
    base = options_of(context) or [{}]
    own = options_of(point) or [{}]
    out = []
    for o in own:
        for b in base:
            flags = {**b, **o}
            # an automatic check named beside the real launch ("or after `--xcheck`") is not what a person starts
            s = join_flags({k: v for k, v in flags.items() if not k.endswith("check")} or flags)
            if s and s not in out:
                out.append(s)
    return out[:6]


def placeholder(value):
    return "<" in value or "..." in value


def merge_flags(launch, always):
    """The launch's flags win over the 'always add' ones, except where the launch only holds a placeholder."""
    flags = flag_dict(split_flags(always))
    for k, v in flag_dict(split_flags(launch)).items():
        if k in flags and any(placeholder(x) for x in v):
            continue
        flags[k] = v
    return flags


# ---------------------------------------------------------------- the list

def split_do_expect(text):
    """At the first arrow outside brackets and code spans (menu paths often sit in brackets)."""
    depth, code = 0, False
    for i, c in enumerate(text):
        if c == "`":
            code = not code
        elif code:
            continue
        elif c == "(":
            depth += 1
        elif c == ")":
            depth = max(0, depth - 1)
        elif depth == 0 and (c == "→" or text.startswith("-> ", i)):
            return text[:i].rstrip(), text[i + (1 if c == "→" else 2):].lstrip()
    return text, ""


def repo_url():
    try:
        url = subprocess.run(["git", "remote", "get-url", "origin"], cwd=ROOT, capture_output=True,
                             text=True, timeout=10).stdout.strip()
    except (OSError, subprocess.SubprocessError):
        return ""
    m = re.search(r"github\.com[:/]([^/]+)/(.+?)(\.git)?/?$", url)
    return "https://github.com/%s/%s" % (m.group(1), m.group(2)) if m else ""


def links_of(texts, repo):
    links = {}
    for text in texts:
        for label, url in LINK_RE.findall(text):
            links.setdefault(url, label)
        if repo:
            for n in re.findall(r"(?<![\w\[&/])#(\d+)\b", LINK_RE.sub("", text)):
                if not any(l == "#" + n for l in links.values()):
                    links.setdefault("%s/issues/%s" % (repo, n), "#" + n)
    return [{"label": l, "url": u} for u, l in links.items()]


def plain(text):
    return LINK_RE.sub(r"\1", text)


def title_of(heading):
    """The heading without its issue and PR numbers in brackets (the page shows them as links)."""
    def clean(m):
        rest = re.sub(r"(?:\b(?:PRs?|issues?)\s*)?#\d+[\s,;]*", "", m.group(1)).strip(" ,;")
        return "(%s)" % rest if rest else ""
    return re.sub(r"\s{2,}", " ", re.sub(r"\(([^()]*)\)", clean, plain(heading))).strip()


def parse(text, repo=""):
    """(lines, sections). Lines keep their '\\r', so '\\n'.join(lines) is the file again."""
    lines = text.split("\n")
    sections, sec, seen = [], None, {}
    i = 0
    while i < len(lines):
        line = lines[i].rstrip("\r")
        if line.startswith("## "):
            sec = {"start": i, "heading": line[3:].strip(), "intro": [], "groups": [], "points": [],
                   "bullets": []}
            sections.append(sec)
        elif sec is None or not line.strip():
            pass
        elif line.startswith("- [ ] "):
            rows = [i]
            while i + 1 < len(lines) and lines[i + 1].startswith((" ", "\t")) and lines[i + 1].strip():
                i += 1
                rows.append(i)
            full = " ".join([line[6:].strip()] + [lines[r].strip() for r in rows[1:]])
            failed = FAILED_RE.search(full)
            body = FAILED_RE.sub("", full).strip()
            key = hashlib.sha1((sec["heading"] + "\n" + body).encode()).hexdigest()[:12]
            seen[key] = seen.get(key, 0) + 1
            if seen[key] > 1:
                key += "-%d" % seen[key]
            group = sec["groups"][-1] if sec["groups"] else None
            point = {"id": key, "rows": rows, "text": body, "group": group,
                     "failed": {"date": failed.group(1), "note": failed.group(2)} if failed else None}
            if group:
                group["points"].append(point)
            sec["points"].append(point)
        elif line.startswith(("- ", " ", "\t")):
            sec["bullets"].append(i)
            if sec["groups"]:
                sec["groups"][-1]["bullets"] = True
        elif not sec["points"]:
            sec["intro"].append(i)
        else:
            group = sec["groups"][-1] if sec["groups"] else None
            if group is None or group["points"] or group["bullets"]:
                group = {"rows": [], "points": [], "bullets": False}
                sec["groups"].append(group)
            group["rows"].append(i)
        i += 1
    for n, sec in enumerate(sections):
        sec["end"] = sections[n + 1]["start"] if n + 1 < len(sections) else len(lines) - (lines[-1] == "")
        sec["n"] = n
        intro = " ".join(lines[r].strip() for r in sec["intro"])
        for p in sec["points"]:
            sub = " ".join(lines[r].strip() for r in p["group"]["rows"]) if p["group"] else ""
            context = (intro + "\n" + sub).strip()
            do, expect = split_do_expect(p["text"])
            p.update(section=n, heading=sec["heading"], title=title_of(sec["heading"]),
                     intro=plain(intro), sub=plain(sub), do=plain(do), expect=plain(expect),
                     links=links_of([sec["heading"], context, p["text"]], repo),
                     setups=[k for k, rx in SETUPS.items() if rx.search(p["text"] + "\n" + context)],
                     launches=launches_of(context, p["text"]))
    return lines, sections


def points_of(sections):
    return [p for s in sections for p in s["points"]]


def apply_verdicts(text, verdicts):
    """The new text, plus (removed points, failed points, removed headings)."""
    lines, sections = parse(text)
    drop, removed, failed, headings = set(), [], [], 0
    for sec in sections:
        gone = set()
        for p in sec["points"]:
            v = verdicts.get(p["id"])
            if not v:
                continue
            if v["verdict"] in ("pass", "obsolete"):
                gone.add(p["id"])
                drop.update(p["rows"])
                removed.append(p)
            elif v["verdict"] == "fail":
                row = p["rows"][-1]
                cr = "\r" if lines[row].endswith("\r") else ""
                new = "%s — FAILED %s: %s%s" % (FAILED_RE.sub("", lines[row].rstrip("\r")).rstrip(),
                                                v["when"][:10], " ".join(v["note"].split()), cr)
                if new != lines[row]:
                    lines[row] = new
                    failed.append(p)
        if not gone:
            continue
        if len(gone) == len(sec["points"]) and not sec["bullets"]:
            drop.update(range(sec["start"], sec["end"]))
            headings += 1
            continue
        for g in sec["groups"]:
            if g["points"] and not g["bullets"] and all(p["id"] in gone for p in g["points"]):
                drop.update(g["rows"])

    # no doubled blank lines where something went, none left at the end
    last = len(lines) - (lines[-1] == "")

    def blank(i):
        return 0 <= i < last and not lines[i].strip()

    for start in sorted(i for i in drop if i - 1 not in drop):
        end = start
        while end + 1 in drop:
            end += 1
        before = start - 1
        while before in drop:
            before -= 1
        if blank(before):
            if end + 1 >= last:
                while blank(before):
                    drop.add(before)
                    before -= 1
            elif blank(end + 1):
                drop.add(end + 1)
    return "\n".join(l for i, l in enumerate(lines) if i not in drop), (removed, failed, headings)


# ---------------------------------------------------------------- state on disk

def read_text(path):
    return Path(path).read_bytes().decode("utf-8")


def write_atomic(path, text):
    path = Path(path)
    tmp = path.with_name(path.name + ".tmp")
    tmp.write_bytes(text.encode("utf-8"))
    os.replace(tmp, path)


def now():
    return datetime.datetime.now().astimezone().isoformat(timespec="seconds")


def git_user():
    try:
        return subprocess.run(["git", "config", "user.name"], cwd=ROOT, capture_output=True, text=True,
                              timeout=10).stdout.strip()
    except (OSError, subprocess.SubprocessError):
        return ""


class Review:
    """The list and the verdicts. Both are read from disk on every call (pulls and `apply` may change them);
    the list is parsed again only when its file has changed."""

    def __init__(self, list_path, state_dir):
        self.list = Path(list_path)
        self.dir = Path(state_dir)
        self.dir.mkdir(parents=True, exist_ok=True)
        self.repo = repo_url()
        self.who = git_user()
        self.lock = threading.RLock()
        self.undo_stack = []
        self._parsed = (None, [])

    def _load(self, name, default):
        f = self.dir / name
        return json.loads(read_text(f)) if f.exists() else default

    def _save(self, name, data):
        write_atomic(self.dir / name, json.dumps(data, indent=1, ensure_ascii=False))

    def verdicts(self):
        return self._load("verdicts.json", {})

    def always(self, value=None):
        if value is not None:
            split_flags(value)     # refuse an unbalanced quote before keeping it
            self._save("settings.json", {"always": value})
        return self._load("settings.json", {}).get("always", "")

    def points(self):
        st = self.list.stat()
        key = (st.st_mtime_ns, st.st_size)
        if self._parsed[0] != key:
            self._parsed = (key, points_of(parse(read_text(self.list), self.repo)[1]))
        return self._parsed[1]

    def data(self):
        keep = ("id", "section", "title", "heading", "links", "intro", "sub", "do", "expect", "setups",
                "launches", "failed")
        with self.lock:
            return {"points": [{k: p[k] for k in keep} for p in self.points()], "verdicts": self.verdicts(),
                    "always": self.always(), "repo": self.repo, "today": now()[:10]}

    def set_verdict(self, ids, verdict, note=""):
        """verdict None clears. Returns {id: record or None}. One call is one undo step."""
        note = " ".join(str(note).split())
        if verdict is not None and verdict not in VERDICTS:
            raise ValueError("unknown verdict")
        if verdict == "fail" and not note:
            raise ValueError("a fail needs a note")
        with self.lock:
            known = {p["id"]: p for p in self.points()}
            missing = [i for i in ids if i not in known]
            if missing or not ids:
                raise ValueError("not in the list any more, reload the page")
            data = self.verdicts()
            self.undo_stack.append({i: data.get(i) for i in ids})
            for i in ids:
                if verdict is None:
                    data.pop(i, None)
                else:
                    data[i] = {"verdict": verdict, "note": note, "who": self.who, "when": now(),
                               "heading": known[i]["heading"], "point": known[i]["text"]}
            self._save("verdicts.json", data)
            self.report()
            return {i: data.get(i) for i in ids}

    def undo(self):
        with self.lock:
            if not self.undo_stack:
                return {}
            step = self.undo_stack.pop()
            data = self.verdicts()
            for i, old in step.items():
                if old is None:
                    data.pop(i, None)
                else:
                    data[i] = old
            self._save("verdicts.json", data)
            self.report()
            return step

    def apply(self, dry=False):
        with self.lock:
            data = self.verdicts()
            text, (removed, failed, headings) = apply_verdicts(read_text(self.list), data)
            counts = {"removed": len(removed), "failed": len(failed), "headings": headings}
            if dry or not (removed or failed):
                return counts
            if removed:      # archive first: nothing is lost if the write fails
                with open(self.dir / "history.jsonl", "a", encoding="utf-8") as f:
                    for p in removed:
                        f.write(json.dumps({"id": p["id"], "applied": now(), **data[p["id"]]},
                                           ensure_ascii=False) + "\n")
            write_atomic(self.list, text)
            for p in removed:
                data.pop(p["id"], None)
            self._save("verdicts.json", data)
            self.undo_stack.clear()
            self.report()
            return counts

    def report(self):
        with self.lock:
            data = self.verdicts()
            out = []
            for p in self.points():
                v = data.get(p["id"])
                if v and v["verdict"] == "fail":
                    note, when = v["note"], v["when"][:10]
                elif not v and p["failed"]:
                    note, when = p["failed"]["note"], p["failed"]["date"]
                else:
                    continue
                out.append("## %s\n\n%s\n- Point: %s\n- Expected: %s\n- What happened (%s): %s\n%s" % (
                    p["title"], "".join("- Link: %s %s\n" % (l["label"], l["url"]) for l in p["links"]),
                    p["do"], p["expect"] or "(not said)", when, note,
                    "".join("- Launch: `%s`\n" % l for l in p["launches"])))
            text = "# Human review: %d failure(s)\n\nFrom %s.\n\n%s" % (len(out), self.list.name, "\n".join(out))
            write_atomic(self.dir / "report.md", text)
            return text


# ---------------------------------------------------------------- the game

class Game:
    """One game at a time, and only ever the one started here."""

    def __init__(self, state_dir):
        self.log = Path(state_dir) / "game.log"
        self.build_log = Path(state_dir) / "build.log"
        self.proc = None
        self.built = False
        self.building = False
        self.error = ""
        self.flags = ""
        self.pending = None
        self.lock = threading.Lock()

    def running(self):
        return self.proc is not None and self.proc.poll() is None

    def stop(self):
        if not self.running():
            return
        if os.name == "nt":    # the console exe starts the game as a child: take our own tree down
            subprocess.run(["taskkill", "/T", "/F", "/PID", str(self.proc.pid)], capture_output=True)
        else:
            self.proc.terminate()
        try:
            self.proc.wait(10)
        except subprocess.TimeoutExpired:
            self.proc.kill()

    def _start(self, argv):
        try:
            with open(self.log, "wb") as out:
                self.proc = subprocess.Popen(argv, cwd=ROOT, stdin=subprocess.DEVNULL, stdout=out,
                                             stderr=subprocess.STDOUT)
        except OSError as e:
            self.error = "could not start %s: %s (set GODOT)" % (argv[0], e)

    def _build(self):
        try:
            with open(self.build_log, "wb") as out:
                code = subprocess.run([os.environ.get("DOTNET") or "dotnet", "build", "UnitSportSwitzerland.csproj",
                                       "-v", "q", "-nologo"], cwd=ROOT, stdin=subprocess.DEVNULL, stdout=out,
                                      stderr=subprocess.STDOUT).returncode
            error = "" if code == 0 else "build failed:\n" + tail(self.build_log)
        except OSError as e:
            error = "could not run dotnet: %s" % e
        with self.lock:
            self.building = False
            self.built = not error
            self.error = error
            argv, self.pending = self.pending, None
            if argv and not error:
                self._start(argv)

    def build(self):
        with self.lock:
            if not self.building:
                self.building, self.error = True, ""
                threading.Thread(target=self._build, daemon=True).start()

    def launch(self, flags, replace=False):
        """flags: a dict from merge_flags. Returns False when ours runs and replace was not asked."""
        bad = [v for vals in flags.values() for v in vals if placeholder(v)]
        if bad:
            raise ValueError("fill in %s first (edit the flags, or put the flag in 'always add')" % ", ".join(bad))
        argv = [os.environ.get("GODOT") or "godot", "--path", ".", "--"]
        for k, vals in flags.items():
            argv += [k, *vals]
        with self.lock:
            if (self.running() or self.pending) and not replace:
                return False
            self.stop()
            self.error, self.flags = "", join_flags(flags)
            if self.built and not self.building:
                self._start(argv)
                return True
            self.pending = argv
        self.build()
        return True

    def state(self, log=False):
        return {"running": self.running(), "building": self.building, "error": self.error, "flags": self.flags,
                "log": tail(self.log) if log else ""}


def tail(path, lines=30):
    try:
        with open(path, "rb") as f:
            f.seek(max(0, os.path.getsize(path) - 16384))
            return "\n".join(f.read().decode("utf-8", "replace").splitlines()[-lines:])
    except OSError:
        return ""


# ---------------------------------------------------------------- the server

class Handler(BaseHTTPRequestHandler):
    review: Review
    game: Game

    def log_message(self, *args):
        pass

    def _send(self, code, body, kind="application/json"):
        data = body if isinstance(body, bytes) else json.dumps(body).encode()
        self.send_response(code)
        self.send_header("Content-Type", kind + "; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.end_headers()
        self.wfile.write(data)

    def _local(self):
        """Only this machine, by name: stops a web page reaching us through DNS rebinding."""
        port = self.server.server_address[1]
        return self.headers.get("Host") in ("127.0.0.1:%d" % port, "localhost:%d" % port)

    def do_GET(self):
        if not self._local():
            return self._send(403, {"error": "bad host"})
        try:
            if self.path == "/":
                return self._send(200, (ROOT / "tools" / "human_review.html").read_bytes(), "text/html")
            if self.path == "/api/data":
                return self._send(200, self.review.data())
            if self.path.startswith("/api/game"):
                return self._send(200, self.game.state(log=self.path.endswith("log=1")))
            return self._send(404, {"error": "not found"})
        except Exception as e:     # the page shows it
            return self._send(500, {"error": str(e)})

    def do_POST(self):
        if not self._local():
            return self._send(403, {"error": "bad host"})
        origin = self.headers.get("Origin")
        if origin is not None and origin != "http://" + self.headers["Host"]:
            return self._send(403, {"error": "bad origin"})
        if (self.headers.get("Content-Type") or "").split(";")[0].strip().lower() != "application/json":
            return self._send(415, {"error": "json only"})
        try:
            size = int(self.headers.get("Content-Length") or 0)
            if not 0 <= size <= 1 << 20:
                return self._send(413, {"error": "too large"})
            body = json.loads(self.rfile.read(size) or b"{}")
            review, game = self.review, self.game
            if self.path == "/api/verdict":
                return self._send(200, {"changed": review.set_verdict(body["ids"], body["verdict"],
                                                                      body.get("note", ""))})
            if self.path == "/api/undo":
                return self._send(200, {"changed": review.undo()})
            if self.path == "/api/apply":
                return self._send(200, review.apply(dry=bool(body.get("dry"))))
            if self.path == "/api/always":
                return self._send(200, {"always": review.always(str(body["always"]))})
            if self.path == "/api/launch":
                flags = merge_flags(str(body["flags"]), review.always())
                if not game.launch(flags, bool(body.get("replace"))):
                    return self._send(409, {"error": "running"})
                return self._send(200, game.state())
            if self.path == "/api/build":
                game.build()
                return self._send(200, game.state())
            if self.path == "/api/stop":
                game.pending = None
                game.stop()
                return self._send(200, game.state())
            return self._send(404, {"error": "not found"})
        except (ValueError, KeyError, TypeError) as e:
            return self._send(400, {"error": str(e)})
        except Exception as e:
            return self._send(500, {"error": str(e)})


class Server(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = os.name != "nt"    # on Windows it would share a busy port instead of failing


def make_server(review, game, port):
    handler = type("BoundHandler", (Handler,), {"review": review, "game": game})
    try:
        return Server(("127.0.0.1", port), handler)
    except OSError:
        return Server(("127.0.0.1", 0), handler)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("command", nargs="?", default="serve", choices=("serve", "apply", "report", "list"))
    ap.add_argument("--list", default=os.environ.get("HUMAN_REVIEW_LIST") or ROOT / "tests" / "TO-TEST-BY-HUMAN.md")
    ap.add_argument("--state", default=os.environ.get("HUMAN_REVIEW_STATE") or ROOT / "test_output" / "human-review")
    ap.add_argument("--port", type=int, default=PORT)
    ap.add_argument("--no-browser", action="store_true")
    a = ap.parse_args(argv)
    for stream in (sys.stdout, sys.stderr):    # a Windows console or pipe is not UTF-8 by itself
        stream.reconfigure(encoding="utf-8", errors="replace")
    review = Review(a.list, a.state)

    if a.command == "apply":
        c = review.apply()
        print("removed %(removed)d point(s) and %(headings)d heading(s), marked %(failed)d failed" % c)
    elif a.command == "report":
        print(review.report())
        print("written to", review.dir / "report.md")
    elif a.command == "list":
        points, verdicts = review.points(), review.verdicts()
        print("%d points in %d sections" % (len(points), len({p["section"] for p in points})))
        for name in ["PC alone", *SETUPS]:
            print("  %-14s %d" % (name, sum((name in p["setups"]) if name in SETUPS else not p["setups"]
                                            for p in points)))
        print("  %-14s %d" % ("with a launch", sum(bool(p["launches"]) for p in points)))
        print("  %-14s %d" % ("failed in list", sum(bool(p["failed"]) for p in points)))
        for v in VERDICTS:
            n = sum(verdicts.get(p["id"], {}).get("verdict") == v for p in points)
            print("  %-14s %d" % ("verdict " + v, n))
    else:
        game = Game(a.state)
        server = make_server(review, game, a.port)
        url = "http://127.0.0.1:%d/" % server.server_address[1]
        print("Human review on %s (Ctrl+C to stop)" % url, flush=True)
        if not a.no_browser:
            webbrowser.open(url)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass


if __name__ == "__main__":
    main()

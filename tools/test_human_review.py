#!/usr/bin/env python3
"""Tests of tools/human_review.py (#3572): python tools/test_human_review.py"""
import http.client
import json
import os
import shutil
import sys
import tempfile
import threading
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import human_review as hr  # noqa: E402

REAL = hr.ROOT / "tests" / "TO-TEST-BY-HUMAN.md"

SAMPLE = """# To be tested

Preamble, never touched.

## Alpha ([#1](https://github.com/o/r/issues/1))

In a window, `--date 2027-07-15`, at Geneva (`--at 1,2`) and Carouge (`--at 3,4`):

- [ ] Walk → it works
- [ ] Pick (Menu → Faces) on the pad → `/give x`
  goes on here

Two players on a server:
- [ ] Both look → the same

## Notes only

- Walk somewhere.

## Beta

- [ ] In VR → fine (`--at 5,6`)
- A plain bullet.

## Gamma

- [ ] Last one
"""


def verdict(v, note="", when="2027-01-02T10:00:00+01:00"):
    return {"verdict": v, "note": note, "when": when}


def points(text):
    return hr.points_of(hr.parse(text)[1])


class Parse(unittest.TestCase):
    def test_points(self):
        a, b, c, d, e = points(SAMPLE)
        self.assertEqual((a["title"], a["do"], a["expect"]), ("Alpha", "Walk", "it works"))
        self.assertEqual(b["do"], "Pick (Menu → Faces) on the pad")
        self.assertIn("goes on here", b["expect"])
        self.assertEqual((b["setups"], c["setups"], d["setups"]), (["pad"], ["second player"], ["vr"]))
        self.assertEqual(c["sub"], "Two players on a server:")
        self.assertEqual(a["launches"], ["--date 2027-07-15 --at 1,2", "--date 2027-07-15 --at 3,4"])
        self.assertEqual(d["launches"], ["--at 5,6"])
        self.assertEqual(a["links"][0]["label"], "#1")

    def test_launches(self):
        f = hr.launches_of
        self.assertEqual(f("`--date 1 --at 2`", "`--at 3` then `--time 4`"), ["--date 1 --at 3 --time 4"])
        self.assertEqual(f("", "`<godot> --path . -- --world fixture`"), ["--world fixture"])
        self.assertEqual(f("", "`/spawn x`, `tools/x.sh`, `--chunks`, `--rail-stations`"), [])
        merged = hr.merge_flags("--chunks D:/... --at 1,2", "--chunks E:/map --at 9,9")
        self.assertEqual(hr.join_flags(merged), "--chunks E:/map --at 1,2")

    def test_check_flags_are_not_launched(self):
        self.assertEqual(hr.launches_of("", "`--sounds`, or after `--arrivalmusiccheck`"), ["--sounds"])
        self.assertEqual(hr.launches_of("", "`--transitcheck server`"), ["--transitcheck server"])

    def test_ids_survive_moves_and_fail_suffix(self):
        ids = [p["id"] for p in points(SAMPLE)]
        moved = "New line\n\n" + SAMPLE.replace("it works", "it works — FAILED 2027-01-01: no")
        self.assertEqual([p["id"] for p in points(moved)], ids)
        self.assertEqual(points(moved)[0]["failed"]["note"], "no")
        self.assertEqual(points(moved)[0]["expect"], "it works")


class Apply(unittest.TestCase):
    def test_nothing_changes_nothing(self):
        for text in (SAMPLE, SAMPLE.replace("\n", "\r\n"), SAMPLE.rstrip("\n")):
            later = {p["id"]: verdict("later") for p in points(text)}
            self.assertEqual(hr.apply_verdicts(text, {})[0], text)
            self.assertEqual(hr.apply_verdicts(text, later)[0], text)

    def test_remove_and_fail(self):
        a, b, c, d, e = points(SAMPLE)
        out = hr.apply_verdicts(SAMPLE, {b["id"]: verdict("pass"), c["id"]: verdict("obsolete")})[0]
        self.assertEqual(out, SAMPLE.replace("- [ ] Pick (Menu → Faces) on the pad → `/give x`\n  goes on here\n", "")
                         .replace("Two players on a server:\n- [ ] Both look → the same\n\n", ""))
        # a heading goes with its last point, unless plain bullets are left
        out = hr.apply_verdicts(SAMPLE, {d["id"]: verdict("pass"), e["id"]: verdict("pass")})[0]
        self.assertEqual(out, SAMPLE.replace("- [ ] In VR → fine (`--at 5,6`)\n", "")
                         .replace("\n## Gamma\n\n- [ ] Last one\n", ""))
        out = hr.apply_verdicts(SAMPLE, {b["id"]: verdict("fail", "broke\n badly")})[0]
        self.assertIn("  goes on here — FAILED 2027-01-02: broke badly\n", out)
        again = hr.apply_verdicts(out, {b["id"]: verdict("fail", "still")})[0]
        self.assertEqual(again.count("FAILED"), 1)
        self.assertIn("FAILED 2027-01-02: still\n", again)

    def test_crlf(self):
        text = SAMPLE.replace("\n", "\r\n")
        a = points(text)[0]
        self.assertEqual(a["id"], points(SAMPLE)[0]["id"])
        out = hr.apply_verdicts(text, {a["id"]: verdict("fail", "n")})[0]
        self.assertIn("it works — FAILED 2027-01-02: n\r\n", out)
        self.assertEqual(out.count("\r\n"), text.count("\r\n"))


class RealList(unittest.TestCase):
    def setUp(self):
        self.raw = REAL.read_bytes()
        self.text = self.raw.decode("utf-8")
        self.sections = hr.parse(self.text)[1]

    def test_round_trip(self):
        all_points = hr.points_of(self.sections)
        self.assertEqual(len(all_points), sum(l.startswith("- [ ] ") for l in self.text.split("\n")))
        self.assertEqual(len({p["id"] for p in all_points}), len(all_points))
        out = hr.apply_verdicts(self.text, {p["id"]: verdict("later") for p in all_points})[0]
        self.assertEqual(out.encode("utf-8"), self.raw)

    def test_pass_one_section_removes_only_it(self):
        for sec in (self.sections[0], self.sections[len(self.sections) // 2], self.sections[-1]):
            if not sec["points"] or sec["bullets"]:
                continue
            out = hr.apply_verdicts(self.text, {p["id"]: verdict("pass") for p in sec["points"]})[0]
            left = hr.parse(out)[1]
            self.assertEqual([s["heading"] for s in left],
                             [s["heading"] for s in self.sections if s is not sec])
            self.assertEqual([p["id"] for p in hr.points_of(left)],
                             [p["id"] for p in hr.points_of(self.sections) if p["section"] != sec["n"]])
            self.assertTrue(out.endswith("\n") and not out.endswith(("\n\n", "\n\r\n")))


class Http(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp())
        (self.tmp / "list.md").write_bytes(SAMPLE.encode())
        self.review = hr.Review(self.tmp / "list.md", self.tmp / "state")
        self.server = hr.make_server(self.review, hr.Game(self.tmp / "state"), 0)
        self.port = self.server.server_address[1]
        threading.Thread(target=self.server.serve_forever, args=(0.05,), daemon=True).start()

    def tearDown(self):
        self.server.shutdown()
        self.server.server_close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def call(self, method, path, body=None, **headers):
        c = http.client.HTTPConnection("127.0.0.1", self.port, timeout=10)
        head = {"Content-Type": "application/json", **{k.replace("_", "-"): v for k, v in headers.items()}}
        c.request(method, path, json.dumps(body) if body is not None else None, head)
        r = c.getresponse()
        data = r.read()
        c.close()
        return r.status, json.loads(data) if path.startswith("/api") else data

    def test_refusals(self):
        self.assertEqual(self.call("GET", "/api/data", Host="evil.test:%d" % self.port)[0], 403)
        self.assertEqual(self.call("POST", "/api/undo", {}, Origin="http://evil.test")[0], 403)
        self.assertEqual(self.call("POST", "/api/undo", {}, Host="evil.test")[0], 403)
        self.assertEqual(self.call("POST", "/api/undo", {}, Content_Type="text/plain")[0], 415)
        self.assertEqual(self.call("GET", "/api/data", Host="localhost:%d" % self.port)[0], 200)

    def test_verdicts_undo_apply(self):
        ids = [p["id"] for p in self.call("GET", "/api/data")[1]["points"]]
        post = lambda **b: self.call("POST", "/api/verdict", b, Origin="http://127.0.0.1:%d" % self.port)[0]
        self.assertEqual(post(ids=ids[:1], verdict="fail", note=" "), 400)
        self.assertEqual(post(ids=["nope"], verdict="pass"), 400)
        self.assertEqual(post(ids=ids[:1], verdict="fail", note="broke"), 200)
        self.assertIn("broke", (self.tmp / "state" / "report.md").read_text(encoding="utf-8"))
        self.assertEqual(post(ids=ids[1:3], verdict="pass"), 200)
        self.assertEqual(len(self.call("POST", "/api/undo", {})[1]["changed"]), 2)
        self.assertEqual(list(self.review.verdicts()), ids[:1])
        self.assertEqual(post(ids=ids[4:], verdict="obsolete"), 200)
        self.assertEqual(self.call("POST", "/api/apply", {"dry": True})[1], {"removed": 1, "failed": 1, "headings": 1})
        self.assertEqual((self.tmp / "list.md").read_bytes(), SAMPLE.encode())
        self.call("POST", "/api/apply", {})
        self.assertNotIn(b"## Gamma", (self.tmp / "list.md").read_bytes())
        self.assertIn(ids[4], (self.tmp / "state" / "history.jsonl").read_text(encoding="utf-8"))

    def test_launch_with_a_stub(self):
        stub = self.tmp / ("stub.cmd" if os.name == "nt" else "stub.sh")
        stub.write_text("@echo %*\r\n@ping -n 30 127.0.0.1 >nul\r\n" if os.name == "nt"
                        else '#!/bin/sh\necho "$@"\nexec sleep 30\n')
        stub.chmod(0o755)
        ok = self.tmp / ("dotnet.cmd" if os.name == "nt" else "dotnet.sh")
        ok.write_text("@exit /b 0\r\n" if os.name == "nt" else "#!/bin/sh\nexit 0\n")
        ok.chmod(0o755)
        saved = {k: os.environ.get(k) for k in ("GODOT", "DOTNET")}
        os.environ.update(GODOT=str(stub), DOTNET=str(ok))
        game = self.server.RequestHandlerClass.game
        try:
            self.assertEqual(self.call("POST", "/api/launch", {"flags": "--chunks D:/..."})[0], 400)
            self.assertEqual(self.call("POST", "/api/launch", {"flags": "--at 1,2"})[0], 200)
            done = threading.Event()
            while not game.running() and not game.error:
                done.wait(0.05)
            self.assertEqual(game.error, "")
            self.assertEqual(self.call("POST", "/api/launch", {"flags": "--at 3,4"})[0], 409)
            first = game.proc
            self.assertEqual(self.call("POST", "/api/launch", {"flags": "--at 3,4", "replace": True})[0], 200)
            self.assertIsNotNone(first.poll())
            self.assertFalse(self.call("POST", "/api/stop", {})[1]["running"])
        finally:
            game.stop()
            for k, v in saved.items():
                os.environ.pop(k, None) if v is None else os.environ.__setitem__(k, v)


if __name__ == "__main__":
    unittest.main()

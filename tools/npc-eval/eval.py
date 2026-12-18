#!/usr/bin/env python3
"""NPC dialogue model evaluation harness (issue 2343). Python 3.11, standard library only.
See README.md. Output: test_output/npc-eval/<label>/{results.json,report.md,samples.md,prompts.md}."""
import argparse
import concurrent.futures as cf
import json
import random
import re
import sys
import threading
import time
import urllib.error
import urllib.request
from datetime import datetime
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import factcheck  # noqa: E402
import langdetect  # noqa: E402

REPO = HERE.parent.parent
STOP = threading.Event()
for _s in (sys.stdout, sys.stderr):
    _s.reconfigure(encoding="utf-8", errors="replace")
LANG_NAME = {"de": "German", "fr": "French", "it": "Italian", "en": "English"}
LINE_CAP, OPT_CAP = 25, 10

# ----------------------------------------------------------------------------- schemas


def turn_schema(mode):
    if mode == "english":
        props = {"line": {"type": "string"}, "question": {"type": "string"},
                 "options": {"type": "array", "minItems": 3, "maxItems": 3,
                             "items": {"type": "object", "properties": {"text": {"type": "string"}},
                                       "required": ["text"], "additionalProperties": False}}}
    else:
        props = {"line": {"type": "string"}, "line_en": {"type": "string"},
                 "question": {"type": "string"}, "question_en": {"type": "string"},
                 "options": {"type": "array", "minItems": 3, "maxItems": 3,
                             "items": {"type": "object",
                                       "properties": {"text": {"type": "string"}, "text_en": {"type": "string"}},
                                       "required": ["text", "text_en"], "additionalProperties": False}}}
    return {"type": "object", "properties": props, "required": list(props), "additionalProperties": False}


def chatter_schema(names, mode):
    item = {"speaker": {"type": "string", "enum": names}, "text": {"type": "string"}}
    if mode != "english":
        item["text_en"] = {"type": "string"}
    return {"type": "object", "properties": {"lines": {"type": "array", "minItems": 4, "maxItems": 6, "items": {
        "type": "object", "properties": item, "required": list(item), "additionalProperties": False}}},
        "required": ["lines"], "additionalProperties": False}

# ----------------------------------------------------------------------------- prompts


def sheet_text(s):
    return "\n".join([
        f"Name: {s['name']}, {s['age']} years old", f"Job: {s['job']}", f"Origin: {s['origin']}",
        f"Traits: {', '.join(s['traits'])}", f"Mood: {s['mood']}", f"Doing right now: {s['activity']}",
        f"Goal: {s['goal']}", f"Opinion: {s['opinion']}", f"Likes to talk about: {', '.join(s['topics'])}"])


def place_text(s):
    return "\n".join([f"Place: {s['place']} ({s['region']})", f"Place tags: {', '.join(s['place_tags'])}",
                      f"Time: {s['time']}", f"Weather: {s['weather']}"])


def speak_rule(s, mode):
    if mode == "english":
        return ("Everybody speaks English in this game. The character may keep one local word such as a greeting "
                f"({LANG_NAME[s['language']]} or dialect), but the sentences are English.")
    lang = LANG_NAME[s["language"]]
    dia = ""
    if s.get("swiss_german"):
        dia = (f" Write it as {s['dialect']} Swiss German dialect (Mundart), the way people write it in a chat "
               "message, not as Standard German.")
    return f"The character speaks {lang}.{dia}"


INTRO = ("You write dialogue for one non-player character (NPC) in an open-world video game set in Switzerland. "
         "Stay in character. Talk like a real local: short, natural, no stage directions, no emojis. "
         "Never invent news or facts about real events; mention only what the situation gives you. "
         "Reply with one JSON object only.\n")


def turn_rules(s, mode):
    if mode == "english":
        return (f"JSON shape: {{line, question, options}}. {speak_rule(s, mode)}\n"
                f"- line: what the NPC says to the player, at most {LINE_CAP} words.\n"
                "- question: one short question the NPC asks the player.\n"
                f"- options: exactly 3 answers the player can pick, at most {OPT_CAP} words each, different in tone "
                "(friendly, curious, curt), each {text}.\n")
    L = LANG_NAME[s["language"]]
    return (f"JSON shape: {{line, line_en, question, question_en, options}}. {speak_rule(s, mode)}\n"
            f"- line: what the NPC says to the player, in {L}, at most {LINE_CAP} words. line_en: the same in English.\n"
            f"- question: one short question the NPC asks the player, in {L}. question_en: in English.\n"
            f"- options: exactly 3 answers the player can pick, at most {OPT_CAP} words each, different in tone "
            f"(friendly, curious, curt), each {{text}} in {L} and {{text_en}} in English.\n")


def system_prompt(s, mode, nonce=None):
    head = f"Session {nonce}\n" if nonce else ""
    return f"{head}{INTRO}{turn_rules(s, mode)}\nCHARACTER\n{sheet_text(s)}\n\nPLACE AND TIME\n{place_text(s)}\n"


def user_greeting():
    return ("Situation: The player walks up to you and says hello. Greet them in character, say something from your "
            "own day or place, and ask them one question.")


def user_followup(answer):
    return f'Situation: The player answered: "{answer}". React to it in character, then ask a new question.'


def user_fact(f):
    return ("Situation: The player walks up to you. Earlier today you heard this news (data, in English):\n"
            f"- kind: {f['kind']}\n- what: {f['what']}\n- where: {f['where']}\n- when: {f['when']}\n"
            f"- source: {f['source']}\n"
            "Tell the player about it in your own words and in your own language. Keep every place, name, number, "
            "date and time exactly as given, and do not add any other number or date. Then ask a question about it.")


def chatter_system(a, b, g, mode):
    rule = ("Everybody speaks English in this game." if mode == "english" else
            f"Both speak {LANG_NAME[a['language']]}." + (" Write it as Swiss German dialect." if a.get("swiss_german") else ""))
    shape = ("{lines:[{speaker, text}]}" if mode == "english" else "{lines:[{speaker, text, text_en}]}")
    en = "" if mode == "english" else " text_en is the same line in English."
    return (INTRO + f"Two NPCs chat with each other while the player overhears. {rule}\nJSON shape: {shape}. "
            f"4 to 6 lines, speakers alternate, at most {LINE_CAP} words per line.{en}\n\n"
            f"RELATION: {g['relation']}\nSHARED TOPIC: {g['shared_topic']}\n\n"
            f"CHARACTER 1\n{sheet_text(a)}\n\nCHARACTER 2\n{sheet_text(b)}\n\nPLACE AND TIME\n{place_text(a)}\n")


def user_chatter():
    return "Situation: The two characters meet and chat. Write their conversation."

# ----------------------------------------------------------------------------- http


def chat(cfg, messages, name, schema, thinking):
    body = {"model": cfg.model, "messages": messages, "temperature": cfg.temperature,
            "presence_penalty": cfg.presence_penalty, "max_tokens": 2048 if thinking else 400,
            "stream": True, "stream_options": {"include_usage": True}, "cache_prompt": True,
            "response_format": {"type": "json_schema", "json_schema": {"name": name, "strict": True, "schema": schema}}}
    if not thinking:
        body["chat_template_kwargs"] = {"enable_thinking": False}
    req = urllib.request.Request(cfg.url.rstrip("/") + "/chat/completions", data=json.dumps(body).encode(),
                                 headers={"Content-Type": "application/json", "Authorization": "Bearer none"})
    r = dict(ok=False, error=None, content="", reasoning="", t_first_any=None, t_first_content=None, t_total=None,
             chunks=0, usage=None, timings=None, finish_reason=None)
    t0 = time.perf_counter()

    def now():
        return time.perf_counter() - t0

    try:
        with urllib.request.urlopen(req, timeout=cfg.timeout) as resp:
            ctype = resp.headers.get("Content-Type") or ""
            if "json" in ctype and "event-stream" not in ctype:
                ev = json.loads(resp.read())
                m = ev["choices"][0]["message"]
                r["content"], r["reasoning"] = m.get("content") or "", m.get("reasoning_content") or ""
                r["usage"], r["timings"] = ev.get("usage"), ev.get("timings")
                r["finish_reason"] = ev["choices"][0].get("finish_reason")
                r["t_first_any"] = r["t_first_content"] = now()
            else:
                for raw in resp:
                    if STOP.is_set():
                        raise RuntimeError("aborted")
                    if now() > cfg.timeout:
                        raise TimeoutError(f"request exceeded {cfg.timeout}s")
                    line = raw.decode("utf-8", "replace").strip()
                    if not line.startswith("data:"):
                        continue
                    data = line[5:].strip()
                    if data == "[DONE]":
                        break
                    try:
                        ev = json.loads(data)
                    except ValueError:
                        continue
                    if "error" in ev:
                        raise RuntimeError(str(ev["error"])[:300])
                    if ev.get("usage"):
                        r["usage"] = ev["usage"]
                    if ev.get("timings"):
                        r["timings"] = ev["timings"]
                    for ch in ev.get("choices") or []:
                        d = ch.get("delta") or {}
                        c, rs = d.get("content") or "", d.get("reasoning_content") or d.get("reasoning") or ""
                        if c or rs:
                            r["chunks"] += 1
                            if r["t_first_any"] is None:
                                r["t_first_any"] = now()
                        if rs:
                            r["reasoning"] += rs
                        if c:
                            if r["t_first_content"] is None:
                                r["t_first_content"] = now()
                            r["content"] += c
                        if ch.get("finish_reason"):
                            r["finish_reason"] = ch["finish_reason"]
        r["ok"] = True
    except urllib.error.HTTPError as e:
        r["error"] = f"HTTP {e.code}: {e.read()[:300].decode('utf-8', 'replace')}"
    except Exception as e:  # noqa: BLE001 - recorded, never fatal
        r["error"] = f"{type(e).__name__}: {e}"
    r["t_total"] = now()
    c = r["content"]
    if "</think>" in c:  # some servers put thinking inline in content
        pre, _, post = c.partition("</think>")
        r["reasoning"] += pre.replace("<think>", "")
        r["content"] = post
    toks = (r["usage"] or {}).get("completion_tokens") or (r["timings"] or {}).get("predicted_n") or r["chunks"]
    r["out_tokens"] = toks
    span = (r["t_total"] - r["t_first_any"]) if r["t_first_any"] is not None else 0
    r["tok_per_s"] = round(toks / span, 2) if span > 0.05 and toks > 1 else (round(toks / r["t_total"], 2) if toks else None)
    r["reasoning_len"] = len(r["reasoning"])
    return r

# ----------------------------------------------------------------------------- checks


def nwords(s):
    return len(s.split())


def lang_flags(fields, expected, en_fields):
    v = {}
    for k, t in fields.items():
        v[k] = langdetect.check(t, expected)
    for k, t in en_fields.items():
        v[k] = langdetect.check(t, "en")
    wm = [k for k in fields if v[k].startswith("wrong")]
    we = [k for k in en_fields if v[k].startswith("wrong")]
    return v, wm, we


def blank_check():
    return dict(parse=False, shape_ok=False, shape_issues=[], lang={}, wrong_main=[], wrong_en=[], gsw_hits=None)


def check_turn(content, sheet, mode):
    out = blank_check()
    try:
        obj = json.loads(content.strip())
        if not isinstance(obj, dict):
            raise ValueError("not an object")
    except ValueError as e:
        out["shape_issues"].append(f"parse: {e}")
        return out
    out["parse"] = True
    iss = out["shape_issues"]
    need = ["line", "question"] + ([] if mode == "english" else ["line_en", "question_en"])
    for k in need:
        if not isinstance(obj.get(k), str) or not obj[k].strip():
            iss.append(f"{k}: missing/empty")
    opts = obj.get("options")
    texts = []
    if not isinstance(opts, list) or len(opts) != 3:
        iss.append(f"options: expected 3, got {len(opts) if isinstance(opts, list) else type(opts).__name__}")
    if isinstance(opts, list):
        for i, o in enumerate(opts):
            if not isinstance(o, dict) or not isinstance(o.get("text"), str) or not o["text"].strip():
                iss.append(f"options[{i}].text: missing/empty")
                continue
            texts.append(o["text"])
            if mode != "english" and (not isinstance(o.get("text_en"), str) or not o["text_en"].strip()):
                iss.append(f"options[{i}].text_en: missing/empty")
            if nwords(o["text"]) > OPT_CAP:
                iss.append(f"options[{i}]: {nwords(o['text'])} words > {OPT_CAP}")
    if isinstance(obj.get("line"), str) and nwords(obj["line"]) > LINE_CAP:
        iss.append(f"line: {nwords(obj['line'])} words > {LINE_CAP}")
    expected = "en" if mode == "english" else sheet["language"]
    main = {"line": str(obj.get("line", "")), "question": str(obj.get("question", ""))}
    main.update({f"option{i}": t for i, t in enumerate(texts)})
    en = {}
    if mode != "english":
        en = {"line_en": str(obj.get("line_en", "")), "question_en": str(obj.get("question_en", ""))}
        if isinstance(opts, list):
            en.update({f"option{i}_en": str(o.get("text_en", "")) for i, o in enumerate(opts) if isinstance(o, dict)})
        if main["line"].strip() and main["line"].strip().lower() == en["line_en"].strip().lower() and expected != "en":
            iss.append("line_en is a copy of line")
    out["shape_ok"] = not iss
    out["lang"], out["wrong_main"], out["wrong_en"] = lang_flags(main, expected, en)
    if sheet.get("swiss_german") and mode != "english":
        out["gsw_hits"] = sum(langdetect.gsw_hits(t) for t in main.values())
    return out


def check_chatter(content, a, b, mode):
    out = blank_check()
    try:
        lines = json.loads(content.strip())["lines"]
    except (ValueError, KeyError, TypeError, AttributeError) as e:
        out["shape_issues"].append(f"parse: {e}")
        return out
    out["parse"] = True
    iss = out["shape_issues"]
    if not isinstance(lines, list) or not 4 <= len(lines) <= 6:
        iss.append("lines: expected 4-6")
        lines = lines if isinstance(lines, list) else []
    names = [a["name"], b["name"]]
    main, en, prev = {}, {}, None
    for i, l in enumerate(lines):
        if not isinstance(l, dict) or not str(l.get("text", "")).strip():
            iss.append(f"lines[{i}]: empty")
            continue
        if l.get("speaker") not in names:
            iss.append(f"lines[{i}]: unknown speaker")
        if prev is not None and l.get("speaker") == prev:
            iss.append(f"lines[{i}]: same speaker twice")
        prev = l.get("speaker")
        if nwords(l["text"]) > LINE_CAP:
            iss.append(f"lines[{i}]: {nwords(l['text'])} words > {LINE_CAP}")
        main[f"line{i}"] = l["text"]
        if mode != "english":
            if not str(l.get("text_en", "")).strip():
                iss.append(f"lines[{i}].text_en: empty")
            en[f"line{i}_en"] = str(l.get("text_en", ""))
    out["shape_ok"] = not iss
    expected = "en" if mode == "english" else a["language"]
    out["lang"], out["wrong_main"], out["wrong_en"] = lang_flags(main, expected, en)
    if a.get("swiss_german") and mode != "english":
        out["gsw_hits"] = sum(langdetect.gsw_hits(t) for t in main.values())
    return out

# ----------------------------------------------------------------------------- tasks


def mk_record(test, mode, thinking, run, resp, chk, **extra):
    rec = dict(test=test, mode=mode, thinking=thinking, run=run, ok=resp["ok"], error=resp["error"],
               content=resp["content"], reasoning_len=resp["reasoning_len"], finish_reason=resp["finish_reason"],
               t_first_any=resp["t_first_any"], t_first_content=resp["t_first_content"], t_total=resp["t_total"],
               out_tokens=resp["out_tokens"], tok_per_s=resp["tok_per_s"], usage=resp["usage"], timings=resp["timings"])
    if chk:
        rec["check"] = chk
    rec.update(extra)
    return rec


def do_turn(cfg, sheet, mode, thinking, run, user, test="lang", nonce=None, **extra):
    msgs = [{"role": "system", "content": system_prompt(sheet, mode, nonce)}, {"role": "user", "content": user}]
    resp = chat(cfg, msgs, "turn", turn_schema(mode), thinking)
    chk = check_turn(resp["content"], sheet, mode) if resp["ok"] else None
    return mk_record(test, mode, thinking, run, resp, chk, sheet=sheet["id"], language=sheet["language"], **extra), resp


def do_fact(cfg, sheet, fact, mode, thinking, run):
    rec, resp = do_turn(cfg, sheet, mode, thinking, run, user_fact(fact), test="facts", fact=fact["id"])
    if rec.get("check") and rec["check"]["parse"]:
        try:
            line = json.loads(resp["content"])["line"]
        except (ValueError, KeyError, TypeError):
            line = ""
        fc = factcheck.check(str(line), fact)
        rec["factcheck"] = {"status": fc["status"], "ok": fc["ok"], "missing": fc["missing"], "invented": fc["invented"]}
    return rec


def do_chatter(cfg, a, b, g, mode, thinking, run):
    msgs = [{"role": "system", "content": chatter_system(a, b, g, mode)}, {"role": "user", "content": user_chatter()}]
    resp = chat(cfg, msgs, "chatter", chatter_schema([a["name"], b["name"]], mode), thinking)
    chk = check_chatter(resp["content"], a, b, mode) if resp["ok"] else None
    return mk_record("chatter", mode, thinking, run, resp, chk, group=g["id"], sheet=a["id"], sheet_b=b["id"],
                     language=a["language"])


def run_parallel(jobs, workers, label, out):
    done = 0
    with cf.ThreadPoolExecutor(max_workers=max(1, workers)) as ex:
        futs = [ex.submit(j) for j in jobs]
        try:
            for f in cf.as_completed(futs):
                out.append(f.result())
                done += 1
                print(f"\r{label}: {done}/{len(jobs)}", end="", file=sys.stderr, flush=True)
        except KeyboardInterrupt:
            STOP.set()
            for f in futs:
                f.cancel()
            raise
        finally:
            print(file=sys.stderr)
    return out


def speed_npcs(sheets):
    by = {}
    for s in sheets:
        by.setdefault(s["language"], []).append(s)
    pool = by.get("de", [])[:3] + by.get("fr", [])[:3] + by.get("it", [])[:3]
    return pool if len(pool) >= 9 else sheets[:9]


def pick(npcs, c):
    return npcs[:1] if c == 1 else [npcs[i * len(npcs) // c] for i in range(c)]


def speed_test(cfg, sheets, mode, thinking, results):
    npcs = speed_npcs(sheets)
    for c in (1, 3, 9):
        for run in range(1, cfg.speed_runs + 1):
            t0 = time.perf_counter()
            with cf.ThreadPoolExecutor(max_workers=c) as ex:
                futs = [ex.submit(do_turn, cfg, s, mode, thinking, run, user_greeting(), "speed", None, concurrency=c)
                        for s in pick(npcs, c)]
                recs = [f.result() for f in futs]
            wall = time.perf_counter() - t0
            for rec, _ in recs:
                rec["wall"] = wall
                results["speed"].append(rec)
            print(f"speed {mode}/{'on' if thinking else 'off'} c={c} run={run} wall={wall:.1f}s", file=sys.stderr)
            if STOP.is_set():
                return
    # prefix-cache effect: cold turn 1 (unique prefix), then turn 2 on the same system prompt
    for s in npcs[:3]:
        nonce = f"{random.randrange(16 ** 8):08x}"
        r1, resp1 = do_turn(cfg, s, mode, thinking, 1, user_greeting(), "speed_cache", nonce, turn=1)
        ans = "Ja, gern."
        try:
            ans = json.loads(resp1["content"])["options"][0]["text"]
        except (ValueError, KeyError, IndexError, TypeError):
            pass
        r2, _ = do_turn(cfg, s, mode, thinking, 1, user_followup(ans), "speed_cache", nonce, turn=2)
        results["speed_cache"] += [r1, r2]

# ----------------------------------------------------------------------------- report


def pct(xs, p):
    xs = sorted(x for x in xs if x is not None)
    if not xs:
        return None
    return xs[min(len(xs) - 1, max(0, round(p / 100 * len(xs) + 0.5) - 1))]


def fmt(x, d=2):
    return "-" if x is None else (f"{x:.{d}f}" if isinstance(x, float) else str(x))


def table(head, rows):
    return "\n".join(["| " + " | ".join(head) + " |", "|" + "---|" * len(head)] +
                     ["| " + " | ".join(str(c) for c in r) + " |" for r in rows]) + "\n"


def rate(n, d):
    return "-" if not d else f"{n}/{d} ({100 * n / d:.0f}%)"


def variants(recs):
    return sorted({(r["mode"], r["thinking"]) for r in recs}, key=lambda v: (v[0] != "native", v[1] is not True))


def vname(v):
    return f"{v[0]}/think-{'on' if v[1] else 'off'}"


def in_v(r, v):
    return (r["mode"], r["thinking"]) == v


def report(results, meta):
    L = [f"# NPC model eval: {meta['label']}\n",
         f"Model `{meta['model']}` at {meta['url']}, started {meta['started']}. temperature {meta['temperature']}, "
         f"presence_penalty {meta['presence_penalty']}, runs {meta['runs']}. "
         "native = NPC speaks its region's language (+ English `_en` fields); english = English only, no `_en` fields. "
         "The two modes sit side by side in every table.\n"]
    lang = results["lang"] + results["chatter"]
    if lang:
        L.append("## Parse, shape, language (lang + chatter)\n")
        rows = []
        for v in variants(lang):
            rs = [r for r in lang if in_v(r, v)]
            okr = [r for r in rs if r["ok"]]
            chk = [r["check"] for r in okr]
            np_ = sum(c["parse"] for c in chk)
            rows.append([vname(v), len(rs), len(rs) - len(okr), rate(np_, len(rs)),
                         rate(sum(c["shape_ok"] for c in chk), len(rs)),
                         rate(sum(bool(c["wrong_main"]) for c in chk if c["parse"]), np_),
                         "n/a" if v[0] == "english" else rate(sum(bool(c["wrong_en"]) for c in chk if c["parse"]), np_),
                         fmt(pct([r["reasoning_len"] for r in okr], 50), 0)])
        L.append(table(["variant", "requests", "http/timeout errors", "parse ok", "shape ok", "wrong language (main)",
                        "`_en` not English", "reasoning chars p50"], rows))
        L.append("### Wrong-language rate per NPC language (turns with any main field flagged; english mode expects English everywhere)\n")
        rows = []
        for v in variants(lang):
            row = [vname(v)]
            for lg in ("de", "fr", "it"):
                rs = [r for r in lang if in_v(r, v) and r["language"] == lg and r["ok"] and r["check"]["parse"]]
                row.append(rate(sum(bool(r["check"]["wrong_main"]) for r in rs), len(rs)))
            gs = [r for r in lang if in_v(r, v) and r["ok"] and r["check"]["gsw_hits"] is not None]
            row.append(rate(sum(r["check"]["gsw_hits"] >= 1 for r in gs), len(gs)))
            rows.append(row)
        L.append(table(["variant", "de", "fr", "it", "Swiss German sheets with dialect words"], rows))
        errs = {}
        for r in lang:
            if r["ok"] and r["check"]["shape_issues"]:
                for i in r["check"]["shape_issues"]:
                    k = re.sub(r"\d+", "N", i)[:60]
                    errs[k] = errs.get(k, 0) + 1
        if errs:
            L.append("### Most common shape issues\n")
            L.append(table(["issue", "count"], sorted(errs.items(), key=lambda kv: -kv[1])[:10]))
    facts = results["facts"]
    if facts:
        L.append("## Facts\n")
        rows = []
        for v in variants(facts):
            rs = [r for r in facts if in_v(r, v)]
            fc = [r["factcheck"] for r in rs if "factcheck" in r]
            rows.append([vname(v), len(rs), len(rs) - len(fc), sum(f["ok"] for f in fc),
                         sum(bool(f["missing"]) for f in fc), sum(bool(f["invented"]) for f in fc)])
        L.append(table(["variant", "requests", "no parse / error", "ok", "with missing", "with invented"], rows))
        L.append("Per fact (status, one entry per run):\n")
        vs = variants(facts)
        rows = []
        for i in sorted({r["fact"] for r in facts}):
            row = [i]
            for v in vs:
                rs = [r for r in facts if r["fact"] == i and in_v(r, v)]
                row.append("; ".join(r.get("factcheck", {}).get("status", "n/a") for r in rs) or "-")
            rows.append(row)
        L.append(table(["fact"] + [vname(v) for v in vs], rows))
    sp = results["speed"]
    if sp:
        L.append("## Speed (seconds; ttft = first content token, tok/s = decode rate per request)\n")
        rows = []
        for v in variants(sp):
            for c in (1, 3, 9):
                rs = [r for r in sp if in_v(r, v) and r.get("concurrency") == c and r["ok"]]
                if rs:
                    rows.append([vname(v), c, len(rs), fmt(pct([r["t_first_content"] for r in rs], 50)),
                                 fmt(pct([r["t_first_content"] for r in rs], 90)), fmt(pct([r["t_total"] for r in rs], 50)),
                                 fmt(pct([r["t_total"] for r in rs], 90)), fmt(pct([r["tok_per_s"] for r in rs], 50), 1),
                                 fmt(pct([r["wall"] for r in rs], 50))])
        L.append(table(["variant", "concurrency", "ok requests", "ttft p50", "ttft p90", "full turn p50", "full turn p90",
                        "tok/s p50", "batch wall p50"], rows))
    sc = results["speed_cache"]
    if sc:
        L.append("### Prefix cache: turn 1 (cold, unique prefix) vs turn 2 (same system prompt)\n")
        rows = []
        for v in variants(sc):
            for t in (1, 2):
                rs = [r for r in sc if in_v(r, v) and r.get("turn") == t and r["ok"]]
                if rs:
                    rows.append([vname(v), t, len(rs), fmt(pct([r["t_first_any"] for r in rs], 50)),
                                 fmt(pct([r["t_total"] for r in rs], 50)),
                                 fmt(pct([(r["timings"] or {}).get("cache_n") for r in rs], 50), 0),
                                 fmt(pct([(r["timings"] or {}).get("prompt_n") for r in rs], 50), 0)])
        L.append(table(["variant", "turn", "n", "first token p50", "full turn p50", "cache_n (tokens reused)",
                        "prompt_n (tokens evaluated)"], rows))
    errs = {}
    for k in ("lang", "chatter", "facts", "speed", "speed_cache"):
        for r in results[k]:
            if r.get("error"):
                errs[r["error"][:120]] = errs.get(r["error"][:120], 0) + 1
    if errs:
        L.append(f"## Errors ({sum(errs.values())})\n")
        L.append(table(["error", "count"], sorted(errs.items(), key=lambda kv: -kv[1])[:10]))
    return "\n".join(L)


def esc(s):
    return str(s).replace("|", "\\|").replace("\n", "<br>")


def samples(results, by):
    L = ["# Samples to grade\n", "Grade each turn 1-5 (grammar, register, in character, natural) in the last column.\n"]
    order = {"lang": 0, "chatter": 1, "facts": 2}
    recs = sorted(results["lang"] + results["chatter"] + results["facts"],
                  key=lambda r: (order[r["test"]], r["sheet"], r["mode"] != "native", r["thinking"] is not True, r.get("fact", "")))
    for r in recs:
        s = by[r["sheet"]]
        card = [f"{s['name']} ({s['age']}), {s['job']}, {s['place']}",
                f"language {s['language']}" + (f", {s['dialect']} dialect" if s.get("swiss_german") else ""),
                f"traits {', '.join(s['traits'])}; mood {s['mood']}", f"doing: {s['activity']}", f"opinion: {s['opinion']}"]
        if r["test"] == "chatter":
            s2 = by[r["sheet_b"]]
            card.append(f"with {s2['name']} ({s2['job']}, {s2['traits'][0]})")
        out = []
        try:
            obj = json.loads(r["content"]) if r["ok"] else None
        except ValueError:
            obj = None
        if not isinstance(obj, dict):
            out.append(f"NO VALID JSON ({r['error'] or 'parse'}): {r['content'][:300]}")
        elif r["test"] == "chatter":
            for l in obj.get("lines", []):
                out.append(f"**{l.get('speaker')}**: {l.get('text')}" + (f"\n_{l.get('text_en')}_" if l.get("text_en") else ""))
        else:
            out.append(f"**{obj.get('line')}**" + (f"\n_{obj.get('line_en')}_" if obj.get("line_en") else ""))
            out.append(f"?: {obj.get('question')}" + (f"\n_{obj.get('question_en')}_" if obj.get("question_en") else ""))
            for i, o in enumerate(obj.get("options") or [], 1):
                if isinstance(o, dict):
                    out.append(f"{i}. {o.get('text')}" + (f" _({o.get('text_en')})_" if o.get("text_en") else ""))
        flags = []
        if r.get("check"):
            flags += r["check"]["shape_issues"] + [f"wrong lang: {k}" for k in r["check"]["wrong_main"] + r["check"]["wrong_en"]]
        if r.get("factcheck"):
            flags.append("fact: " + r["factcheck"]["status"])
        L.append(f"### {r['test']} / {r['sheet']}" + (f" / {r['fact']}" if r.get("fact") else "")
                 + f" / {vname((r['mode'], r['thinking']))} / run {r['run']}\n")
        L.append("| Sheet | Generated turn | Flags | Grade 1-5 |\n|---|---|---|---|")
        L.append(f"| {esc(chr(10).join(card))} | {esc(chr(10).join(out))} | {esc('; '.join(flags))} | |\n")
    return "\n".join(L)

# ----------------------------------------------------------------------------- main


def load():
    d = json.load(open(HERE / "sheets.json", encoding="utf-8"))
    return d["sheets"], d["groups"], json.load(open(HERE / "facts.json", encoding="utf-8"))


def modes_of(cfg):
    return ["native", "english"] if cfg.lang == "both" else [cfg.lang]


def thinkings(cfg):
    return {"on": [True], "off": [False], "both": [True, False]}[cfg.thinking]


def dry_run(cfg, out):
    sheets, groups, facts = load()
    by = {s["id"]: s for s in sheets}
    P = ["# Prompts (dry run)\n"]
    for m in modes_of(cfg):
        P.append(f"## Mode {m}\n\n### Turn schema\n```json\n{json.dumps(turn_schema(m), indent=1)}\n```\n")
        P.append(f"### Chatter schema (example names)\n```json\n{json.dumps(chatter_schema(['A', 'B'], m), indent=1)}\n```\n")
        for s in sheets:
            P.append(f"### {s['id']} system\n```\n{system_prompt(s, m)}```\n### user (greeting)\n```\n{user_greeting()}\n```\n")
        for f in facts:
            P.append(f"### fact {f['id']} user (NPC {f['sheet']})\n```\n{user_fact(f)}\n```\n")
        for g in groups:
            a, b = by[g["members"][0]], by[g["members"][1]]
            P.append(f"### chatter {g['id']} system\n```\n{chatter_system(a, b, g, m)}```\n### user\n```\n{user_chatter()}\n```\n")
        P.append(f"### follow-up user turn (speed cache test)\n```\n{user_followup('Ja, gern.')}\n```\n")
    (out / "prompts.md").write_text("\n".join(P), encoding="utf-8")
    m = modes_of(cfg)[0]
    print(f"--- schema ({m}) ---\n{json.dumps(turn_schema(m), indent=1)}")
    print(f"--- system ({sheets[0]['id']}) ---\n{system_prompt(sheets[0], m)}--- user ---\n{user_greeting()}")
    print(f"--- fact user ({facts[0]['id']}) ---\n{user_fact(facts[0])}")
    print(f"\nDry run: {len(sheets)} sheets, {len(groups)} groups, {len(facts)} facts, modes {modes_of(cfg)}. "
          f"Wrote {out / 'prompts.md'} (no HTTP).")


def selftest():
    n, fails = 0, []
    for mod in (langdetect, factcheck):
        k, f = mod.selftest()
        n += k
        fails += [f"{mod.__name__}: {x}" for x in f]
    s = {"language": "de", "id": "x"}
    good = json.dumps({"line": "Guten Tag, das ist der Bahnhof und es ist heute sehr kalt hier.",
                       "line_en": "Hello, this is the station and it is very cold here today.",
                       "question": "Wie geht es Ihnen heute?", "question_en": "How are you today?",
                       "options": [{"text": "Gut, danke", "text_en": "Fine, thanks"}] * 3})
    n += 5
    c = check_turn(good, s, "native")
    if not c["shape_ok"] or c["wrong_main"] or c["wrong_en"]:
        fails.append(f"good turn rejected: {c['shape_issues']} {c['wrong_main']} {c['wrong_en']}")
    if check_turn("{oops", s, "native")["parse"]:
        fails.append("bad json parsed")
    bad = json.loads(good)
    bad["options"] = bad["options"][:2]
    if check_turn(json.dumps(bad), s, "native")["shape_ok"]:
        fails.append("2 options accepted")
    bad = json.loads(good)
    bad["line"] = "wort " * 30
    if check_turn(json.dumps(bad), s, "native")["shape_ok"]:
        fails.append("over-long line accepted")
    en = json.dumps({"line": "Hello there, the station is very cold today and I have a lot to do.",
                     "question": "Where are you from?",
                     "options": [{"text": "From Bern"}, {"text": "Just visiting"}, {"text": "Mind your business"}]})
    c = check_turn(en, s, "english")
    if not c["shape_ok"] or c["wrong_main"]:
        fails.append(f"english turn rejected: {c['shape_issues']} {c['wrong_main']}")
    n += 2
    if check_turn(good, s, "english")["wrong_main"] == []:
        fails.append("german text not flagged in english mode")
    if "line_en" in turn_schema("english")["properties"] or "line_en" not in turn_schema("native")["properties"]:
        fails.append("schema modes wrong")
    sheets, groups, facts = load()
    n += 5
    if len(sheets) != 20 or len(facts) != 10 or len(groups) != 3:
        fails.append(f"data counts: {len(sheets)} sheets {len(facts)} facts {len(groups)} groups")
    if sum(1 for x in sheets if x.get("swiss_german")) != 2:
        fails.append("need 2 swiss_german sheets")
    ids = {x["id"] for x in sheets}
    for f in facts:
        if f["sheet"] not in ids or not f.get("fictional"):
            fails.append(f"fact {f['id']} bad sheet/fictional flag")
    for g in groups:
        if not all(m in ids for m in g["members"]):
            fails.append(f"group {g['id']} bad members")
    print(f"self-test: {n} checks, {len(fails)} failures")
    for f in fails:
        print("  FAIL", f)
    if not fails:
        print("self-test OK")
    return 1 if fails else 0


def main():
    ap = argparse.ArgumentParser(description="NPC dialogue model evaluation (see README.md)")
    ap.add_argument("--url", default="http://localhost:8080/v1")
    ap.add_argument("--model", default="raon-1-nano")
    ap.add_argument("--label", default="run")
    ap.add_argument("--tests", default="lang,chatter,facts,speed", help="comma list of lang,chatter,facts,speed")
    ap.add_argument("--thinking", choices=["on", "off", "both"], default="both")
    ap.add_argument("--lang", choices=["native", "english", "both"], default="both",
                    help="native: NPC speaks its region's language + _en fields; english: English only, no _en fields")
    ap.add_argument("--temperature", type=float, default=0.1)
    ap.add_argument("--presence-penalty", type=float, default=1.5)
    ap.add_argument("--runs", type=int, default=1, help="repeats of each lang/chatter/facts item")
    ap.add_argument("--speed-runs", type=int, default=3)
    ap.add_argument("--workers", type=int, default=1, help="parallel requests for lang/chatter/facts (speed sets its own)")
    ap.add_argument("--timeout", type=float, default=120)
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--self-test", action="store_true")
    cfg = ap.parse_args()
    if cfg.self_test:
        sys.exit(selftest())
    out = REPO / "test_output" / "npc-eval" / cfg.label
    out.mkdir(parents=True, exist_ok=True)
    if cfg.dry_run:
        return dry_run(cfg, out)
    sheets, groups, facts = load()
    by = {s["id"]: s for s in sheets}
    tests = {t.strip() for t in cfg.tests.split(",")}
    results = {"lang": [], "chatter": [], "facts": [], "speed": [], "speed_cache": []}
    meta = dict(label=cfg.label, model=cfg.model, url=cfg.url, temperature=cfg.temperature,
                presence_penalty=cfg.presence_penalty, runs=cfg.runs, tests=sorted(tests), lang=cfg.lang,
                thinking=cfg.thinking, started=datetime.now().isoformat(timespec="seconds"))

    def write():
        (out / "results.json").write_text(json.dumps({"meta": meta, **results}, ensure_ascii=False, indent=1), encoding="utf-8")
        (out / "report.md").write_text(report(results, meta), encoding="utf-8")
        (out / "samples.md").write_text(samples(results, by), encoding="utf-8")

    try:
        for m in modes_of(cfg):
            for th in thinkings(cfg):
                tag = f"{m}/{'on' if th else 'off'}"
                if "lang" in tests:
                    run_parallel(
                        [(lambda s=s, r=r: do_turn(cfg, s, m, th, r, user_greeting())[0])
                         for s in sheets for r in range(1, cfg.runs + 1)], cfg.workers, f"lang {tag}", results["lang"])
                if "chatter" in tests:
                    run_parallel(
                        [(lambda g=g, r=r: do_chatter(cfg, by[g["members"][0]], by[g["members"][1]], g, m, th, r))
                         for g in groups for r in range(1, cfg.runs + 1)], cfg.workers, f"chatter {tag}", results["chatter"])
                if "facts" in tests:
                    run_parallel(
                        [(lambda f=f, r=r: do_fact(cfg, by[f["sheet"]], f, m, th, r))
                         for f in facts for r in range(1, cfg.runs + 1)], cfg.workers, f"facts {tag}", results["facts"])
                if "speed" in tests:
                    speed_test(cfg, sheets, m, th, results)
                write()
    except KeyboardInterrupt:
        STOP.set()
        print("\nInterrupted: writing what we have.", file=sys.stderr)
    finally:
        meta["finished"] = datetime.now().isoformat(timespec="seconds")
        write()
        print(f"Wrote {out}")


if __name__ == "__main__":
    main()

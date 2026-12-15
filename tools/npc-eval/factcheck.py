"""Fact checker: does a generated line keep every number, date, time and name of a fact? Pure, stdlib only.

Numbers are compared as sets of candidate readings in namespaces: n: plain number, t: time (H:MM), d: date (d.m).
"""
import re
import unicodedata

MONTHS = {}
for _i, _names in enumerate([
    "januar janvier gennaio january janner",
    "februar fevrier febbraio february",
    "marz maerz mars marzo march",
    "april avril aprile",
    "mai mai maggio may",
    "juni juin giugno june",
    "juli juillet luglio july",
    "august aout agosto",
    "september septembre settembre",
    "oktober octobre ottobre october",
    "november novembre novembre",
    "dezember decembre dicembre december",
], 1):
    for _n in _names.split():
        MONTHS[_n] = _i


def fold(text):
    t = unicodedata.normalize("NFKD", text.lower().replace("ß", "ss"))
    return "".join(c for c in t if not unicodedata.combining(c))


_MON = "|".join(sorted(MONTHS, key=len, reverse=True))
_PAT = re.compile(
    r"(?P<date>(?<![\d.])(\d{1,2})\.\s?(\d{1,2})\.(?:\s?\d{4}|\s?\d{2})?(?!\d))"
    r"|(?P<mdate>(?<!\d)(\d{1,2})(?:er|\.|e|°|º|st|nd|rd|th)?\s*(?:of\s+)?(" + _MON + r")\b)"
    r"|(?P<time>(?<![\d.,])(\d{1,2})\s?[:h]\s?(\d{2})(?!\d))"
    r"|(?P<time2>(?<![\d.,])(\d{1,2})\.(\d{2})(?=\s?(?:uhr|h\b|heures?|ore\b)))"
    r"|(?P<hour>(?<![\d.,:])(\d{1,2})\s?(?:uhr|h\b|heures?\b))"
    r"|(?P<ore>\bore\s+(\d{1,2})\b)"
    r"|(?P<num>\d+(?:[ '’  ]\d{3})*(?:[.,]\d+)?)"
)


def _clean(int_part, frac=""):
    i = int_part.lstrip("0") or "0"
    f = frac.rstrip("0")
    return i + ("." + f if f else "")


def _t(h, m):
    return f"t:{int(h)}:{int(m):02d}"


def _d(d, m):
    return f"d:{int(d)}.{int(m)}"


def extract(text):
    """List of (raw, candidate-set) for each number/date/time in text."""
    out = []
    for m in _PAT.finditer(fold(text)):
        raw = m.group(0).strip()
        k = m.lastgroup
        c = set()
        if k == "date":
            c.add(_d(m.group(2), m.group(3)))
        elif k == "mdate":
            c.add(_d(m.group(5), MONTHS[m.group(6)]))
        elif k == "time":
            if int(m.group(8)) < 24 and int(m.group(9)) < 60:
                c.add(_t(m.group(8), m.group(9)))
        elif k == "time2":
            c.add(_t(m.group(11), m.group(12)))
        elif k == "hour":
            c.update({_t(m.group(14), 0), "n:" + _clean(m.group(14))})
        elif k == "ore":
            c.update({_t(m.group(16), 0), "n:" + _clean(m.group(16))})
        else:
            s = re.sub(r"[ '’  ]", "", m.group(0))
            parts = re.split(r"[.,]", s)
            if len(parts) == 1:
                c.add("n:" + _clean(parts[0]))
            else:
                a, b = parts
                c.add("n:" + _clean(a, b))
                if len(b) == 3 and 1 <= len(a) <= 3 and a != "0":
                    c.add("n:" + _clean(a + b))  # 1.200 / 1,200 may be a thousand separator
                if len(a) <= 2 and len(b) == 2 and int(a) < 24 and int(b) < 60:
                    c.add(_t(a, b))
                if len(a) <= 2 and len(b) <= 2 and 1 <= int(a) <= 31 and 1 <= int(b) <= 12:
                    c.add(_d(a, b))
        if c:
            out.append((raw, c))
    return out


def _components(cands):
    comp = set()
    for c in cands:
        if c[:2] == "t:":
            h, mi = c[2:].split(":")
            comp.update({"n:" + _clean(h), "n:" + _clean(mi)})
        elif c[:2] == "d:":
            d, mo = c[2:].split(".")
            comp.update({"n:" + _clean(d), "n:" + _clean(mo)})
    return comp


def name_norm(s):
    t = fold(s)
    t = re.sub(r"[^a-z0-9]+", " ", t)
    t = re.sub(r"\b(sankt|saint|sant|san)\b", "st", t)
    t = t.replace("ae", "a").replace("oe", "o").replace("ue", "u")
    return " " + re.sub(r"\s+", " ", t).strip() + " "


def check(line, fact):
    """Returns {'ok','missing','invented','status'}. fact: numbers list[str], names list[str | list[str] alternatives]."""
    line_toks = extract(line)
    line_c = set().union(*[c for _, c in line_toks]) if line_toks else set()
    missing, allowed = [], set()
    for n in fact.get("numbers", []):
        toks = extract(str(n))
        for _, c in toks:
            allowed |= c | _components(c)
        if toks and not any(c & line_c for _, c in toks):
            missing.append(str(n))
    ctx = " ".join(str(fact.get(k, "")) for k in ("what", "where", "when")) + " " + " ".join(
        x if isinstance(x, str) else " ".join(x) for x in fact.get("names", []))
    for _, c in extract(ctx):
        allowed |= c | _components(c)
    nline = name_norm(line)
    for nm in fact.get("names", []):
        alts = [nm] if isinstance(nm, str) else nm
        if not any(name_norm(a) in nline for a in alts):
            missing.append(alts[0])
    invented = [raw for raw, c in line_toks if not (c & allowed)]
    parts = []
    if missing:
        parts.append("missing:" + str(missing))
    if invented:
        parts.append("invented:" + str(invented))
    return {"ok": not parts, "missing": missing, "invented": invented, "status": "; ".join(parts) or "ok"}


def selftest():
    F = {"what": "Road closed", "where": "Meiringen", "when": "19 December, 08:00 to 16:00",
         "numbers": ["19.12", "14:30", "3.5", "1200", "4.5"],
         "names": ["Zürich", ["Gotthard", "Gottardo"], "St. Gallen"]}
    full = ("Am 19. Dezember um 14.30 Uhr, 3,5 km, 1'200 Leute, 4,5 % mehr, Zuerich, Gottardo und Sankt Gallen.")
    cases = [
        ("full line ok", full, F, True),
        ("14.30 Uhr vs 14:30", "Um 14.30 Uhr am 19.12. in Zürich, Gotthard, St. Gallen: 3,5 km, 1200, 4.5", F, True),
        ("decimal comma vs point", "3,5 km", {"numbers": ["3.5"], "names": []}, True),
        ("thousand space", "1 200 Personen", {"numbers": ["1200"], "names": []}, True),
        ("thousand dot", "1.200 Personen", {"numbers": ["1200"], "names": []}, True),
        ("14h30 french", "à 14h30", {"numbers": ["14:30"], "names": []}, True),
        ("ore 14 vs 14:00", "alle ore 14", {"numbers": ["14:00"], "names": []}, True),
        ("14 Uhr vs 14:00", "ab 14 Uhr", {"numbers": ["14:00"], "names": []}, True),
        ("date words fr", "le 19 décembre", {"numbers": ["19.12"], "names": []}, True),
        ("date words it", "il 1° gennaio", {"numbers": ["1.1"], "names": []}, True),
        ("accent name", "à Genève", {"numbers": [], "names": [["Geneve", "Genf"]]}, True),
        ("missing time", "Am 19. Dezember in Zürich", {"numbers": ["19.12", "14:30"], "names": ["Zürich"]}, False),
        ("wrong number", "3,6 km", {"numbers": ["3.5"], "names": []}, False),
        ("missing name", "Alles gut", {"numbers": [], "names": ["Chur"]}, False),
        ("invented number", "3,5 km und 40 Leute", {"numbers": ["3.5"], "names": []}, False),
        ("invented date", "am 21. Dezember", {"numbers": ["19.12"], "names": []}, False),
        ("time parts not invented", "ab 14 Uhr", {"numbers": ["14:30"], "names": []}, False),
        ("name digits (A2) allowed", "Stau auf der A2, 12 km", {"numbers": ["12"], "names": ["A2"]}, True),
    ]
    fails = []
    for label, line, fact, want in cases:
        r = check(line, fact)
        if r["ok"] != want:
            fails.append(f"{label}: want ok={want}, got {r['status']}")
    r = check("3,5 km und 40 Leute", {"numbers": ["3.5"], "names": []})
    if r["invented"] != ["40"]:
        fails.append(f"invented list wrong: {r['invented']}")
    r = check("Um 14 Uhr", {"numbers": ["14:30"], "names": []})
    if r["missing"] != ["14:30"]:
        fails.append(f"missing list wrong: {r['missing']}")
    return len(cases) + 2, fails

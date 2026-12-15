"""Stopword-frequency language detector for de / fr / it / en, plus Swiss German hints. Pure, stdlib only."""
import re
import unicodedata


def fold(text):
    t = unicodedata.normalize("NFKD", text.lower().replace("ß", "ss"))
    return "".join(c for c in t if not unicodedata.combining(c))


_RAW = {
    "de": "der die das und ist nicht ein eine einen einem einer ich du er es wir ihr mit fur auf von zu den dem des im "
          "auch aber wie wenn dann noch schon sehr hier da wird sind haben hat kann man mir mich dich uns euch heute "
          "gern ja nein bitte oder wo was wer so nur ihnen sich ihre dass wurde gut mal ganz wirklich vielleicht",
    "fr": "le la les un une des et est pas que qui dans pour sur avec je tu il elle nous vous ils elles ce cette ces "
          "au aux du de mais ou comme tres bien aujourd hui c qu l d j n s m y en se sont suis etre avoir fait plus "
          "tout tous alors donc oui non merci bonjour salut moi toi ca voila peu vraiment",
    "it": "il lo gli un una uno e non che di da in con per su tra fra io lui lei noi voi loro questo questa questi "
          "sono sei siamo ma anche come piu molto bene oggi qui qua ho hai ha abbiamo hanno si grazie buongiorno ciao "
          "dell nell all sull del della nel nella al alla cosa perche quando sempre adesso proprio",
    "en": "the a an and is are was were not of to in for on with at by from i you he she it we they this that these "
          "those my your his her our their but or as very well today here there have has had do does did can will "
          "would yes no please hello thanks what who how just really maybe about so out up",
}
GSW = set(fold(w) for w in (
    "isch nöd nid ned chli gsi gsii ond öppis hesch häsch chönd chunnt chum nüt nüd scho gäu äuä grüessech grüezi "
    "wöu sech dr dä eus").split())

_SETS = {k: set(fold(v).split()) for k, v in _RAW.items()}
_ALL = [w for s in _SETS.values() for w in s]
_DUP = {w for w in _ALL if _ALL.count(w) > 1}
STOP = {k: s - _DUP for k, s in _SETS.items()}


def tokens(text):
    return re.findall(r"[a-z]+", fold(text))


def detect(text):
    toks = tokens(text)
    scores = {k: sum(1 for t in toks if t in s) for k, s in STOP.items()}
    gsw = sum(1 for t in toks if t in GSW)
    scores["de"] += gsw
    ranked = sorted(scores.items(), key=lambda kv: -kv[1])
    best, second = ranked[0], ranked[1]
    n = len(toks)
    need = 1 if n <= 4 else 2
    lang = best[0] if best[1] >= need and best[1] > second[1] else "unknown"
    return {"lang": lang, "scores": scores, "gsw": gsw, "n": n}


def check(text, expected):
    """'ok' | 'unknown' (too little evidence) | 'wrong:<lang>'."""
    d = detect(text)
    if d["lang"] == "unknown":
        return "unknown"
    return "ok" if d["lang"] == expected else "wrong:" + d["lang"]


def gsw_hits(text):
    return detect(text)["gsw"]


def selftest():
    cases = [
        ("Guten Tag, ich bin heute mit dem Zug nach Meiringen gekommen und es ist sehr kalt hier.", "de"),
        ("Bonjour, je suis venu aujourd'hui avec le train et il fait très froid dans la ville.", "fr"),
        ("Buongiorno, sono venuto oggi con il treno e fa molto freddo qui in città.", "it"),
        ("Hello, I came here today with the train and it is very cold in the city.", "en"),
        ("Hoi, i bi hüt mit em Zug cho und es isch nöd chli chalt gsi hie.", "de"),
        ("Ja, gern!", "de"),
    ]
    fails = []
    for text, exp in cases:
        r = check(text, exp)
        if r != "ok":
            fails.append(f"detect {exp}: got {r} for {text!r} {detect(text)}")
    if check("Bonjour, je suis venu aujourd'hui avec le train.", "de") != "wrong:fr":
        fails.append("french text must be wrong for expected de")
    if check("The train is late and we are cold.", "fr") != "wrong:en":
        fails.append("english text must be wrong for expected fr")
    if gsw_hits("Es isch nöd gsi, ond öppis chli anders") < 4:
        fails.append("gsw hints not counted")
    if gsw_hits("Das ist nicht so gewesen") != 0:
        fails.append("standard German counted as gsw")
    if check("", "de") != "unknown":
        fails.append("empty text must be unknown")
    return len(cases) + 5, fails

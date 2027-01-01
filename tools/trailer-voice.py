"""Record a film's spoken lines (#3123), run by `tools/trailer.sh voice`.

    python trailer-voice.py LINES.json OUT_DIR

LINES.json is the film's own lines ([{"id", "lang", "text"}]), written by the game from its script.
OUT_DIR gets <id>.wav and manifest.json: per line its text, length and one span of speech a phrase,
and the sound effects the films cue (sfx_*.wav).

The script is read in takes of up to 300 characters (whole lines) and then cut: a short line on its own comes out rushed, or with words
missing ("Hi! I'm Murmel." lost all but "Hi"). The take is split at its pauses into as many spans as the text
has phrases; the lines are cut apart in the middle of the gap between them. Nothing is recorded again while
the script and the settings are unchanged.

The engine is Supertonic 3 (https://github.com/supertone-inc/supertonic, model under OpenRAIL-M),
installed by hand: this tool downloads nothing. Run it with the python that has the `supertonic`
package; the model is in ~/.cache/supertonic/model or where SUPERTONIC_MODEL says.
"""
import hashlib
import json
import os
import re
import sys

VOICE, STEPS, SPEED = "F2", 8, 1.15
TAKES = 6
SENTENCE_PAUSE = 0.2  # a line usually ends on at least this much, s
CHUNK = 300  # the engine cuts a longer text into pieces of its own: a take holds whole lines up to this
# speech is above this share of the take's active level (the pauses), or this many dB under it (a line's quiet ends);
# a gap shorter than MIN_PAUSE is part of a word
PAUSE_LEVEL, FLOOR_DB, MIN_PAUSE = 0.08, -32, 0.08
LEAD, TAIL = 0.01, 0.04  # kept around a line's speech, s
# a take fits when every phrase lasts this share of what its letters suggest at the take's own pace
SHORTEST, LONGEST = 0.55, 1.8
SETTINGS = [VOICE, STEPS, SPEED, TAKES, CHUNK, PAUSE_LEVEL, FLOOR_DB, MIN_PAUSE, LEAD, TAIL, SHORTEST, LONGEST,
            "deess 1, rms 0.1, peak 0.89"]


def fail(message):
    sys.exit(f"[voice] {message}")


try:
    import numpy as np
    import soundfile as sf
except ImportError as e:
    fail(f"{e}: run this with the voice engine's python (VOICE_PYTHON)")


def active(x):
    return np.sqrt(np.mean(x[np.abs(x) > 0.02 * np.abs(x).max()] ** 2))


def deess(x, sr):
    n = 129
    t = np.arange(n) - (n - 1) / 2
    h = np.sinc(2 * 5000 / sr * t) * np.hanning(n)
    h /= h.sum()
    hi = x - np.convolve(x, h, "same")
    b = sr // 1000
    m = len(x) // b + 1
    p = np.pad(hi, (0, m * b - len(hi))) ** 2
    e = p.reshape(m, b).mean(1)
    e = np.sqrt((e + np.concatenate([[0], e[:-1]])) / 2)
    env = np.zeros(m)
    v, a, r = 0.0, np.exp(-1 / 1.0), np.exp(-1 / 25.0)
    for i, q in enumerate(e):
        c = a if q > v else r
        v = c * v + (1 - c) * q
        env[i] = v
    th = active(x) * 10 ** (-14 / 20)
    g = np.where(env > th, (np.maximum(env, 1e-9) / th) ** (1 / 3 - 1), 1.0)
    return x - hi + hi * np.interp(np.arange(len(x)), np.arange(m) * b + b / 2, g)


def spans(x, sr, floor):
    """10 ms frames over the floor, joined across short gaps, s. The rumble under 100 Hz does not count."""
    b = sr // 100
    x = x - np.convolve(x, np.ones(b) / b, "same")
    found = []
    for i in range(0, len(x), b):
        if np.sqrt(np.mean(x[i:i + b] ** 2)) < floor:
            continue
        start, end = i / sr, min(i + b, len(x)) / sr
        if found and start - found[-1][1] < MIN_PAUSE:
            found[-1][1] = end
        else:
            found.append([start, end])
    return found


def phrases(text):
    """How long each phrase of a line is to say, in letters: a phrase ends at punctuation, as LipLine's does."""
    parts = re.split(r"[.!?\u2026,;:\u2014\u2013]+", re.sub(r"(?<=\d),(?=\d)", "", text))
    # a digit is said as a word; the constant is what any phrase takes, however short
    return [3 + sum(4 if c.isdigit() else 1 for c in p if c.isalnum()) for p in parts if any(c.isalnum() for c in p)]


def fit(found, weights):
    """The take's spans joined across their smallest gaps to one a phrase, and each one's length over the expected."""
    found = [list(s) for s in found]
    while len(found) > len(weights):
        i = min(range(len(found) - 1), key=lambda k: found[k + 1][0] - found[k][1])
        found[i:i + 2] = [[found[i][0], found[i + 1][1]]]
    if len(found) < len(weights):
        return found, []
    total = sum(b - a for a, b in found)
    return found, [(b - a) * sum(weights) / (total * w) for (a, b), w in zip(found, weights)]


def fit_lines(raw, lines):
    """For a take that ran some phrases together (a comma read without a pause): the spans shared out to whole lines,
    at the gaps that best give each line its pace, with a pause between two counting for more than none. A line whose
    own phrases are found keeps them, any other one span. None when a line cannot get its share."""
    weights = [sum(phrases(line["text"])) for line in lines]
    if len(raw) < len(lines):
        return None
    rate = sum(b - a for a, b in raw) / sum(weights)

    def cost(i, j, k):
        pause = raw[i][0] - raw[i - 1][1] if i else SENTENCE_PAUSE
        return np.log((raw[j - 1][1] - raw[i][0]) / (rate * weights[k])) ** 2 + 2 * max(0.0, SENTENCE_PAUSE - pause)

    best = {0: (0.0, [])}  # spans used -> (cost, each line's end)
    for k in range(len(lines)):
        best = {j: min((c + cost(i, j, k), ends + [j]) for i, (c, ends) in best.items() if i < j)
                for j in range(k + 1, len(raw) - (len(lines) - k - 1) + 1)}
    ends = best[len(raw)][1]

    own, ratios, joined, i = [], [], 0, 0
    for line, weight, j in zip(lines, weights, ends):
        ratios.append((raw[j - 1][1] - raw[i][0]) / (rate * weight))
        found, fits = fit(raw[i:j], phrases(line["text"]))
        if not fits or min(fits) < SHORTEST or max(fits) > LONGEST:
            found, joined = [[raw[i][0], raw[j - 1][1]]], joined + 1
        own.append(found)
        i = j
    if min(ratios) < SHORTEST or max(ratios) > LONGEST:
        return None
    return joined, ratios, own


def record(tts, sr, lines):
    """One take of these lines, cut: (clip, speech spans) for each."""
    text = " ".join(line["text"] for line in lines)
    counts = [len(phrases(line["text"])) for line in lines]
    weights = [w for line in lines for w in phrases(line["text"])]
    best = None
    for take in range(TAKES):
        wav, _ = tts.synthesize(text, voice_style=tts.get_voice_style(VOICE), total_steps=STEPS, speed=SPEED,
                                lang=lines[0]["lang"], max_chunk_length=max(CHUNK, len(text)) if len(lines) == 1 else CHUNK)
        x = deess(np.asarray(wav).squeeze().astype(np.float64), sr)
        x *= min(0.1 / active(x), 0.89 / np.abs(x).max())
        raw = spans(x, sr, PAUSE_LEVEL * active(x))
        found, ratios = fit(raw, weights)
        fits = bool(ratios) and SHORTEST <= min(ratios) and max(ratios) <= LONGEST
        # a take with one span a phrase of its own beats a joined one, then the closest pace
        print(f"[voice] take {take}: {len(x) / sr:.2f} s, {len(raw)} span(s) for {len(weights)} phrase(s), "
              + (f"pace {min(ratios):.2f}-{max(ratios):.2f}{'' if fits else ', rejected'}" if ratios else "rejected"))
        if fits:
            rank = (0, len(raw) != len(weights), max(abs(np.log(ratios))))
            own, first = [], 0
            for n in counts:
                own.append(found[first:first + n])
                first += n
        else:
            by_line = fit_lines(raw, lines)
            if by_line is None:
                continue
            joined, ratios, own = by_line
            rank = (1, joined, max(abs(np.log(ratios))))
            print(f"[voice]         by line: pace {min(ratios):.2f}-{max(ratios):.2f}, {joined} line(s) without their pauses")
        if best is None or rank < best[0]:
            best = (rank, x, own)
    if best is None:
        fail(f"none of {TAKES} takes reads every line at a believable pace: run again, or reword: {text}")

    _, x, per_line = best
    floor = active(x) * 10 ** (FLOOR_DB / 20)
    cut = []
    for k, own in enumerate(per_line):
        # the middle of the gaps to the neighbouring lines
        start = (per_line[k - 1][-1][1] + own[0][0]) / 2 if k else 0.0
        end = (own[-1][1] + per_line[k + 1][0][0]) / 2 if k + 1 < len(per_line) else len(x) / sr
        part = x[int(start * sr):int(end * sr)]
        quiet = spans(part, sr, floor)
        begin = max(0.0, quiet[0][0] - LEAD)
        clip = part[int(begin * sr):int((quiet[-1][1] + TAIL) * sr)]
        said = [[a - start - begin, b - start - begin] for a, b in own]
        said[0][0], said[-1][1] = quiet[0][0] - begin, quiet[-1][1] - begin
        cut.append((clip, [[round(a, 3), round(b, 3)] for a, b in said]))
    return cut


def engine():
    model = os.environ.get("SUPERTONIC_MODEL") or os.path.expanduser("~/.cache/supertonic/model")
    if not os.path.isdir(model):
        fail(f"no model in {model}: install Supertonic 3 or set SUPERTONIC_MODEL")
    try:
        from supertonic import TTS
    except ImportError as e:
        fail(f"{e}: run this with the voice engine's python (VOICE_PYTHON)")
    tts = TTS(model_dir=model, auto_download=False, intra_op_num_threads=4)
    sr = getattr(tts, "sample_rate", None)
    if not sr:
        with open(os.path.join(model, "onnx", "tts.json")) as f:
            sr = json.load(f)["ae"]["sample_rate"]
    return tts, sr


def takes_of(lines):
    """Whole lines of one language, up to CHUNK characters together."""
    group = []
    for line in lines:
        if group and (line["lang"] != group[0]["lang"] or len(" ".join(l["text"] for l in group + [line])) > CHUNK):
            yield group
            group = []
        group.append(line)
    if group:
        yield group


def sfx(out, sr=44100):
    """The films' few sound effects, synthesised (no download), about 12 dB under a line's level (RMS 0.1)."""
    def at(seconds):
        return np.arange(int(seconds * sr)) / sr

    def tone(f):  # a sine of a changing frequency
        return np.sin(2 * np.pi * np.cumsum(f) / sr)

    t = at(0.09)
    pop = tone(260 + 900 * np.exp(-t / 0.018)) * np.exp(-t / 0.025)
    t = at(0.38)  # a coin: two high partials, the second note a little later
    ding = (np.sin(2 * np.pi * 1975 * t) + 0.5 * np.sin(2 * np.pi * 5230 * t)) * np.exp(-t / 0.06)
    late = t >= 0.07
    ding[late] += 1.3 * np.sin(2 * np.pi * 2637 * (t[late] - 0.07)) * np.exp(-(t[late] - 0.07) / 0.11)
    t = at(0.9)  # the mains going: a hum falling to nothing
    f = 30 + 330 * np.exp(-t / 0.28)
    down = (tone(f) + 0.4 * tone(2 * f) + 0.2 * tone(3 * f)) * np.clip((0.9 - t) / 0.45, 0, 1)
    t = at(0.55)
    ping = (np.sin(2 * np.pi * 1319 * t) + 0.35 * np.sin(2 * np.pi * 2637 * t)) * np.exp(-t / 0.13)
    for name, x in [("pop", pop), ("ding", ding), ("down", down), ("ping", ping)]:
        x = x * np.clip(np.arange(len(x)) / (0.002 * sr), 0, 1)
        x *= min(0.025 / active(x), 0.2 / np.abs(x).max())
        sf.write(os.path.join(out, f"sfx_{name}.wav"), x, sr)


def main(lines_path, out):
    with open(lines_path, encoding="utf-8") as f:
        lines = json.load(f)
    os.makedirs(out, exist_ok=True)
    sfx(out)
    manifest_path = os.path.join(out, "manifest.json")
    key = hashlib.sha256(json.dumps([[[l["text"], l["lang"]] for l in lines], SETTINGS]).encode()).hexdigest()
    old = {}
    if os.path.exists(manifest_path):
        with open(manifest_path, encoding="utf-8") as f:
            old = json.load(f)

    if old.get("key") == key and all(os.path.exists(os.path.join(out, l["file"])) for l in old["lines"]):
        entries = old["lines"]
        print("[voice] the script is unchanged: kept")
    else:
        tts, sr = engine()
        # every take is recorded before any clip is written
        cut = [c for group in takes_of(lines) for c in record(tts, sr, group)]
        entries = []
        for line, (clip, said) in zip(lines, cut):
            name = f"{line['id']}.wav"
            sf.write(os.path.join(out, name), clip, sr)
            entries.append({**line, "file": name, "seconds": round(len(clip) / sr, 3), "speech": said})
        with open(manifest_path, "w", encoding="utf-8") as f:
            json.dump({"engine": "Supertonic 3", "voice": VOICE, "steps": STEPS, "speed": SPEED, "key": key,
                       "lines": entries}, f, indent=1, ensure_ascii=False)
    for e in entries:
        print(f"[voice] {e['seconds']:5.2f} s  {e['speech']}  {e['text']}")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        fail("usage: trailer-voice.py LINES.json OUT_DIR")
    main(sys.argv[1], sys.argv[2])

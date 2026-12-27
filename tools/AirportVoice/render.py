#!/usr/bin/env python3
"""Records every clip of the airports' speakers with a voice given to it (#3026, docs/notes/world/airport-voice.md).

It brings no voice and downloads nothing: name a speech program per language, already installed. The program gets the words on
its standard input, or in place of {text}, and writes a WAV to {out}:

  python tools/AirportVoice/render.py --name NAME --out E:/somewhere/airport_voice \
      --speak "fr=piper -m VOICE_FR.onnx -f {out}" --speak "de=..." --speak "en=..."

Each clip is trimmed, brought to one loudness, written as mono Ogg at 22050 Hz (ffmpeg), and measured. A clip that is there
already is kept, so a stopped run goes on. At the end the folder has clips.tsv; to build the voice into the game's timing, copy it to
src/Airports/Info/airport_voice.tsv, commit, and offer the folder as a download (airport_voice beside the game, or user://voices/airport).
--dry-run says what would be recorded. Try a voice first with --limit 40, then the game with --airportvoice <folder>.
"""
import argparse, array, math, os, shlex, subprocess, sys, tempfile, wave
from concurrent.futures import ThreadPoolExecutor

RATE = 22050
LOUD, PEAK = 0.12, 0.89          # every clip at one RMS, no peak over this
QUIET, EDGE = 0.012, 0.015       # what counts as silence at the ends, and how much of it stays, seconds


def read_list(path):
    clips = []
    for line in open(path, encoding="utf-8"):
        line = line.rstrip("\r\n")
        if line and line[0] != "#":
            file, kind, _, say = line.split("\t")
            clips.append((file, kind, say))
    return clips


def words(file, say):
    # a full stop lets the voice fall, a comma keeps it up: the clip goes on in the next one
    return say[0].upper() + say[1:] + "." if file.endswith("-end") else say + ","


def samples(path):
    with wave.open(path, "rb") as w:
        if w.getnchannels() != 1 or w.getsampwidth() != 2 or w.getframerate() != RATE:
            raise ValueError("ffmpeg did not make 16-bit mono at %d Hz" % RATE)
        s = array.array("h", w.readframes(w.getnframes()))
    if sys.byteorder == "big":
        s.byteswap()
    return [v / 32768 for v in s]


def finish(s):
    """Trimmed and levelled; None for silence."""
    top = max((abs(v) for v in s), default=0)
    if top < 1e-3:
        return None
    heard = [i for i, v in enumerate(s) if abs(v) > top * QUIET]
    edge = int(EDGE * RATE)
    s = s[max(0, heard[0] - edge):heard[-1] + edge]
    rms = math.sqrt(sum(v * v for v in s) / len(s))
    gain = min(LOUD / rms, PEAK / top)
    return [v * gain for v in s]


def run(command, stdin=None):
    p = subprocess.run(command, input=stdin, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if p.returncode:
        raise RuntimeError("%s: %s" % (command[0], p.stderr.decode("utf-8", "replace").strip()[-300:]))


def record(clip, commands, out, quality):
    file, _, say = clip
    target = os.path.join(out, file + ".ogg")
    if not os.path.exists(target):
        os.makedirs(os.path.dirname(target), exist_ok=True)
        text = words(file, say)
        with tempfile.TemporaryDirectory() as tmp:
            raw, plain, done = (os.path.join(tmp, n) for n in ("raw.wav", "plain.wav", "done.wav"))
            command = commands[file.split("/")[0]]
            run([a.replace("{out}", raw).replace("{text}", text) for a in command],
                None if any("{text}" in a for a in command) else (text + "\n").encode("utf-8"))
            run(["ffmpeg", "-v", "error", "-y", "-i", raw, "-ac", "1", "-ar", str(RATE), "-c:a", "pcm_s16le", plain])
            s = finish(samples(plain))
            if s is None:
                raise RuntimeError("the voice said nothing")
            with wave.open(done, "wb") as w:
                w.setnchannels(1); w.setsampwidth(2); w.setframerate(RATE)
                a = array.array("h", (int(max(-1, min(1, v)) * 32767) for v in s))
                if sys.byteorder == "big":
                    a.byteswap()
                w.writeframes(a.tobytes())
            part = target + ".part"      # (a run stopped here leaves no half clip)
            run(["ffmpeg", "-v", "error", "-y", "-i", done, "-map_metadata", "-1", "-c:a", "libvorbis", "-q:a", str(quality), "-f", "ogg", part])
            os.replace(part, target)
    p = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", target], stdout=subprocess.PIPE, check=True)
    return float(p.stdout)


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--list", default=os.path.join(here, "clips-to-record.tsv"))
    p.add_argument("--name", required=True, help="the voice's name, in clips.tsv")
    p.add_argument("--out", required=True)
    p.add_argument("--speak", action="append", default=[], metavar="LANG=COMMAND", required=True)
    p.add_argument("--quality", type=float, default=2, help="libvorbis -q:a")
    p.add_argument("--jobs", type=int, default=2)
    p.add_argument("--limit", type=int, default=0, help="only so many clips, spread over the list, to hear a voice")
    p.add_argument("--dry-run", action="store_true")
    a = p.parse_args()

    commands = {}
    for s in a.speak:
        lang, _, command = s.partition("=")
        commands[lang] = shlex.split(command)
        if not any("{out}" in x for x in commands[lang]):
            p.error("the command for %s has no {out}" % lang)
    clips = read_list(a.list)
    missing = {c[0].split("/")[0] for c in clips} - set(commands)
    if missing and not (a.limit or a.dry_run):
        p.error("no --speak for " + ", ".join(sorted(missing)))
    clips = [c for c in clips if c[0].split("/")[0] in commands]
    if a.limit:
        clips = clips[::max(1, len(clips) // a.limit)][:a.limit]
    if a.dry_run:
        for file, _, say in clips:
            print("%s\t%s" % (file, words(file, say)))
        print("%d clips" % len(clips), file=sys.stderr)
        return 0

    def one(c):
        try:
            return c, record(c, commands, a.out, a.quality), None
        except Exception as e:
            return c, 0, e

    os.makedirs(a.out, exist_ok=True)
    done, failed = [], 0
    with ThreadPoolExecutor(a.jobs) as pool:
        for c, seconds, error in pool.map(one, clips):
            if error:
                failed += 1
                print("FAILED %s: %s" % (c[0], error), file=sys.stderr)
            else:
                done.append((c, seconds))
    size = sum(os.path.getsize(os.path.join(a.out, c[0] + ".ogg")) for c, _ in done)
    print("%d clips, %.0f s, %.1f MB, %d failed" % (len(done), sum(s for _, s in done), size / 1e6, failed))
    if failed:
        return 1     # no index: the game would take the folder for whole
    with open(os.path.join(a.out, "clips.tsv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("# voice: %s\n# file\tkind\tseconds\twords\n" % a.name)
        for (file, kind, say), seconds in done:
            f.write("%s\t%s\t%.3f\t%s\n" % (file, kind, seconds, say))
    return 0


if __name__ == "__main__":
    sys.exit(main())

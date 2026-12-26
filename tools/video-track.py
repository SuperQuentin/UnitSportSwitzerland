#!/usr/bin/env python3
"""Turn a concert or dance video into positions only: the lead's body, mouth and place on the stage, as a .motion file.

    python tools/video-track.py <video or link> [more clips] --song <audio>   clips are found in the song by their sound
    python tools/video-track.py <video>                                       the clip's own time is the song's
    python tools/video-track.py <video> --person 1:20,640,360                 the lead is who is there at 1:20 (px, or 0..1)
    python tools/video-track.py --get-models                                  download the two MediaPipe models (13 MB)
    python tools/video-track.py --selfcheck                                   a made-up concert against its truth

Only what is good is kept; the game fills the rest with its own moves and lips. No picture is ever stored.
Output: test_output/video-track/<name>/<name>.motion, a report .txt; --sheet and --preview draw it. Notes: docs/notes/concert/video-track.md
"""
import argparse
import re
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path

import numpy as np

from video_track import clip as work, detect, draw, extend, fmt, sound, steady, synth
from video_track.common import FPS, ROOT, Fail, clock, probe, progress, seconds, spans


def fetch(link, folder):
    """The video behind a link, through yt-dlp, into a folder that is deleted afterwards."""
    tool = shutil.which("yt-dlp")
    if not tool:
        raise Fail("a link needs yt-dlp, which is not installed")
    progress(0, "downloading the video")
    run = subprocess.run([tool, "--quiet", "--no-playlist", "-f", "bv*[height<=1080]+ba/b[height<=1080]/b", "-o", str(folder / "%(id)s.%(ext)s"), "--", link],
                         capture_output=True, text=True, errors="replace")
    files = [f for f in folder.iterdir() if f.suffix not in (".part", ".ytdl")]
    if run.returncode or not files:
        raise Fail(f"{link}: download failed ({(run.stderr.strip().splitlines() or ['no file'])[-1][:200]})")
    return max(files, key=lambda f: f.stat().st_mtime)


def set_in_song(clips, args):
    """Each clip's place in the song; those that cannot be placed surely are left out. Returns (clips kept, frames, notes)."""
    offsets = [float(seconds(o.lstrip("-"))) * (-1 if o.startswith("-") else 1) for o in args.offset]
    if len(offsets) > len(clips):
        raise Fail("more --offset than clips")
    notes, kept, heard = [], [], None
    length = probe(args.song)[2] if args.song else 0
    for k, c in enumerate(clips):
        if k < len(offsets):
            c.offset, c.placed = offsets[k], "as told"
        elif args.song:
            if not c.sound:
                notes.append(f"{c.name}: left out, it has no sound to place it by (use --offset)")
                continue
            progress(.02, f"finding {c.name} in the song")
            if heard is None:
                heard = sound.features(sound.load(args.song))
            c.offset, c.sure, note = sound.place(sound.features(sound.load(c.path)), heard)
            if c.sure < .5:
                notes.append(f"{c.name}: left out, not sure where it belongs (best {c.offset:.2f} s, confidence {c.sure:.2f}{'; ' + note if note else ''}); --offset says it")
                continue
            c.placed = f"by its sound, confidence {c.sure:.2f}" + (f" ({note})" if note else "")
        kept.append(c)
        if not args.song:
            length = max(length, c.offset + c.seconds)
    if not kept:
        raise Fail(notes[0] if notes else "no clip")
    frames = int(round(length * FPS))
    if frames > fmt.MAX_FRAMES:
        raise Fail(f"{clock(length)} is longer than a track may be ({fmt.MAX_FRAMES // FPS // 60} minutes)")
    return kept, frames, notes


def named_lead(clips, asked):
    """--person [clip@]time,x,y -> the track nearest to that point."""
    out = {}
    for text in asked:
        m = re.fullmatch(r"(?:(\d+)@)?([\d:.]+),([\d.]+),([\d.]+)", text)
        if not m or not 1 <= int(m[1] or 1) <= len(clips):
            raise Fail(f"--person {text}: write [clip number@]time,x,y")
        c = clips[int(m[1] or 1) - 1]
        w, h, *_ = probe(c.path)
        x, y = float(m[3]), float(m[4])
        x, y = (x * c.w, y * c.h) if max(x, y) <= 1 else (x * c.w / w, y * c.h / h)
        i = round((seconds(m[2]) - c.start) * FPS)
        if not 0 <= i < c.n:
            raise Fail(f"--person {text}: outside the clip")
        best = None
        for t in c.tracks:
            if t["shot"] == c.shot[i]:
                k = int(np.abs(np.array(t["at"]) - i).argmin())
                b = t["who"][k]["box"]
                far = np.hypot(max(b[0] - x, 0, x - b[2]), max(b[1] - y, 0, y - b[3])) + .05 * np.hypot(*((b[:2] + b[2:]) / 2 - (x, y)))
                if abs(t["at"][k] - i) < 2 * detect.EVERY and (best is None or far < best[0]):
                    best = (far, t)
        if best is None:
            raise Fail(f"--person {text}: nobody was found there")
        out.setdefault(c.name, []).append(best[1])
    return out


def track(clips, frames, named=(), make=detect.MediaPipe, begin=0.0, end=None, half=False):
    """Clips already placed -> (the song's track, the clips with what was found)."""
    for k, c in enumerate(clips):
        c.on_grid(frames, begin, end)
        progress(.03 + .04 * k / len(clips), f"cutting {c.name} into shots")
        c.cut()
    total = sum(c.n for c in clips)
    with work.workers(make) as pool:
        done = 0
        for c in clips:
            work.first_pass(pool, c, .07 + .35 * done / total, .07 + .35 * (done + c.n) / total)
            done += c.n
        progress(.43, "choosing the lead")
        ncam = work.cameras(clips)
        work.pick_lead(clips, ncam, named_lead(clips, named))
        done = 0
        for c in clips:
            work.second_pass(pool, c, .45 + .45 * done / total, .45 + .45 * (done + c.n) / total)
            done += c.n
    progress(.92, "putting the cameras on one stage")
    for c in clips:
        work.understand(c, ncam, half)
    work.on_stage(clips, ncam)
    work.lips(clips)
    for c in clips:
        work.over_cuts(c)
    return work.merge(clips, frames, ncam)


def report(t, clips, notes):
    n, lines = len(t["has"]), []
    share = lambda bit: 100 * ((t["has"] & bit) > 0).mean()
    lines.append(f"{clock(n / FPS)} of song: body {share(1):.0f}%, lips {share(2):.0f}%, stage {share(4):.0f}%, {t['cameras']} cameras used")
    for c in clips:
        lines.append(f"{c.name}: starts at {c.offset:.2f} s of the song ({c.placed}), {c.n / FPS:.1f} s used, {c.shots} shots, "
                     f"{len(set(c.cam))} cameras seen, lead found in {len(c.got)} shots, {c.people:.1f} people a look")
        if c.cuts_met:
            lines.append(f"  left at {len(c.cuts_met)} cuts before evening out: {np.median(c.cuts_met):.2f} m (median)")
        for part, kept, why in (("body", c.body, c.why), ("lips", c.lips_kept, np.where(c.lips_ok, "shorter than 0.7 s", np.array([*work.body.WHY_LIPS, ""])[c.why_lips])),
                                ("stage", c.placed_, c.why_stage)):
            names, count = np.unique(why[~kept].astype(str), return_counts=True)
            some = ", ".join(f"{100 * k / c.n:.0f}% {w or 'left out'}" for k, w in sorted(zip(count, names), reverse=True)[:5])
            lines.append(f"  {part}: kept {100 * kept.mean():.0f}%; dropped {some or 'nothing'}")
    lines += notes
    for bit, name in ((1, "body"), (2, "lips"), (4, "stage")):
        some = spans((t["has"] & bit) > 0, 1)
        lines.append(f"{name} kept: " + (", ".join(f"{clock(a / FPS)}-{clock(b / FPS)}" for a, b in some) or "nothing"))
    return lines


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("video", nargs="*", help="video files, or links (yt-dlp)")
    ap.add_argument("-o", "--out", help="the .motion file to write")
    ap.add_argument("--song", help="the song's audio: clips are placed in it by their sound, the track is as long as it")
    ap.add_argument("--offset", action="append", default=[], help="where a clip starts in the song (s or m:ss, may be negative); once per clip, in order")
    ap.add_argument("--from", dest="begin", default="0", help="use the clips from this time of theirs")
    ap.add_argument("--to", dest="end", help="and up to this one")
    ap.add_argument("--person", action="append", default=[], metavar="[N@]TIME,X,Y", help="who the lead is, in clip N (default 1)")
    ap.add_argument("--full-body", action="store_true", help="keep the body only with its legs in the picture (else a torso and arms alone go on plain standing legs)")
    ap.add_argument("--no-extend", action="store_true", help="leave the gaps in the dance empty (else the performer's own moves from where the song sounds the same, marked as made up)")
    ap.add_argument("--extend", metavar="MOTION", help="only do that, and steady the place, to a finished file, with --song and -o")
    ap.add_argument("--sheet", action="store_true", help="also a contact sheet .jpg")
    ap.add_argument("--preview", action="store_true", help="also an .mp4 of the skeleton, the mouth and the stage")
    ap.add_argument("--get-models", action="store_true", help="download the missing models first")
    ap.add_argument("--selfcheck", action="store_true")
    args = ap.parse_args([a if not re.fullmatch(r"-\d[\d:.]*", a) else " " + a for a in sys.argv[1:]])
    args.offset = [o.strip() for o in args.offset]
    if args.selfcheck:
        return selfcheck()
    if args.extend:
        t = fmt.read(args.extend)
        if t is None or not args.song or not args.out:
            raise Fail("--extend wants a .motion file, --song and -o")
        t["has"] = t["has"] & ~np.uint8(fmt.GUESS)
        print("\n".join(steady.steady(t) + extend.extend(t, args.song)))
        fmt.write(args.out, t)
        if args.sheet:
            draw.sheet(fmt.read(args.out), Path(args.out).with_suffix(".jpg"))
        return 0
    if args.get_models:
        detect.get_models()
        if not args.video:
            print(f"models are in {detect.CACHE}")
            return 0
    if not args.video:
        ap.error("no video")
    if detect.missing_models():
        raise Fail(f"missing {', '.join(detect.missing_models())} in {detect.CACHE}: run with --get-models to download")
    if args.song and not Path(args.song).is_file():
        raise Fail(f"{args.song}: not found")
    began = time.monotonic()
    with tempfile.TemporaryDirectory(prefix="video-track-", ignore_cleanup_errors=True) as tmp:
        clips = []
        for k, v in enumerate(args.video):
            if re.match(r"https?://", v):
                folder = Path(tmp) / str(k)
                folder.mkdir()
                path = fetch(v, folder)
            else:
                path = Path(v)
                if not path.is_file():
                    raise Fail(f"{v}: not found")
            clips.append(work.Clip(path, f"clip {k + 1}" if len(args.video) > 1 else "clip"))
        name = re.sub(r"[^\w.-]+", "_", Path(args.video[0]).stem if not args.video[0].startswith("http") else Path(clips[0].path).stem)[:60]
        out = Path(args.out) if args.out else ROOT / "test_output" / "video-track" / name / f"{name}.motion"
        out.parent.mkdir(parents=True, exist_ok=True)
        clips, frames, notes = set_in_song(clips, args)
        t = track(clips, frames, args.person, begin=seconds(args.begin), end=seconds(args.end) if args.end else None, half=not args.full_body)
        audio = args.song or (clips[0].path if clips[0].sound and clips[0].offset == 0 else None)
        notes = notes + steady.steady(t)
        if audio and not args.no_extend:
            notes = notes + extend.extend(t, audio)
        lines = report(t, clips, notes)
        out.with_suffix(".txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
        print("\n".join(lines))
        if not t["has"].any():
            raise Fail("nothing in the video was good enough to keep")
        fmt.write(out, t)
        back = fmt.read(out)
        if args.sheet:
            draw.sheet(back, out.with_suffix(".jpg"))
        if args.preview:
            progress(.97, "drawing the preview")
            draw.preview(back, out.with_suffix(".mp4"), audio)
    progress(1, f"done in {time.monotonic() - began:.0f} s: {out}")
    return 0


# ---------------------------------------------------------------- the check

def steady_check():
    """Stands 40 s swaying, goes 3 m aside, stands 15 s, goes 4 m back, stands 15 s; the depth trembles as on real video (half a metre, never still)."""
    rng, n = np.random.default_rng(6), 76 * FPS
    at = np.arange(n) / FPS
    x, z = np.interp(at, [40, 43], [0, 3]), np.interp(at, [58, 62], [0, -4])
    slow = np.convolve(rng.normal(0, 1, n + 24), np.ones(25) / 5, "valid")
    seen = np.stack([x + .15 * np.sin(at * 1.6) + rng.normal(0, .03, n), z + .35 * slow + rng.normal(0, .4, n), 0 * at], 1)
    t = {"has": np.full(n, 4, np.uint8), "stage": seen}
    steady.steady(t)
    s = t["stage"]
    stand, aside, back = at < 38, (at > 45) & (at < 56), at > 64
    return (np.linalg.norm(np.diff(s[stand, :2], axis=0), axis=1).sum(), np.abs(s[aside, 0] - 3).max(), np.abs(s[back, 1] + 4).max())


def extend_check():
    """A song of verse, chorus, verse, chorus with the same dance to each; the second chorus was not seen."""
    rng, sec = np.random.default_rng(4), 12
    part = [rng.normal(0, 1, (sec * 100, sound.BANDS)) * (rng.random((sec * 100, 1)) < .08) for _ in range(2)]
    feat = np.concatenate([part[0], part[1], part[0], part[1]]) + rng.normal(0, .1, (sec * 400, sound.BANDS))
    wave = [np.cumsum(rng.normal(0, 1, (sec * FPS, 17, 3)), 0) for _ in range(2)]
    wave = [np.apply_along_axis(lambda v: np.convolve(v, np.ones(15) / 15, "same"), 0, w) * .02 for w in wave]
    joints = np.concatenate([wave[0], wave[1], wave[0], wave[1]])
    good = np.ones(len(joints), bool)
    a, b = 3 * sec * FPS + FPS, 4 * sec * FPS - FPS
    good[a:b] = False
    guess, _ = extend.fill_gaps(np.where(good[:, None, None], joints, 0), good, feat, np.ones(len(good), bool))
    hands = np.linalg.norm(guess[a:b, 5:9] - joints[a:b, 5:9], axis=2)
    step = np.linalg.norm(np.diff(guess[a - 2:b + 2], axis=0), axis=2) - np.linalg.norm(np.diff(joints[a - 2:b + 2], axis=0), axis=2)
    return hands.mean() * 100, step.max() * 100


def selfcheck():
    began, bad = time.monotonic(), []
    out = ROOT / "test_output" / "video-track" / "selfcheck"
    out.mkdir(parents=True, exist_ok=True)
    song, noisy, video = out / "song.wav", out / "clip.wav", out / "clip.mp4"
    synth.make_song(song, noisy)
    synth.make_video(video, noisy)

    def check(name, value, limit, unit=""):
        ok = bool(value <= limit)
        print(f"{'ok  ' if ok else 'FAIL'} {name}: {value:.3g}{unit} (at most {limit:g}{unit})")
        if not ok:
            bad.append(name)
    c = work.Clip(video, "clip")
    args = argparse.Namespace(song=str(song), offset=[])
    (c,), frames, _ = set_in_song([c], args)
    check("clip placed in the song", abs(c.offset - synth.OFFSET) * 1000, 40, " ms")
    other = np.random.default_rng(9).normal(0, 1, sound.RATE * 20).astype(np.float32) * .1
    check("confidence of a clip of something else", sound.place(sound.features(other), sound.features(sound.load(song)))[1], .5)
    t = track([c], frames, make=synth.Fake)
    print("\n".join(report(t, [c], [])))
    print("\n".join(steady.steady(t)))
    fmt.write(out / "selfcheck.motion", t)
    r = fmt.read(out / "selfcheck.motion")
    if r is None or len(r["has"]) != round(synth.SONG * FPS):
        bad.append("the file")
        r = t
    at = np.arange(len(r["has"])) / FPS - c.offset      # the clip's time of each frame
    has = r["has"]
    inside = (at >= 0) & (at < synth.SECONDS)
    name = np.array([synth.camera(x)[0] if i else "" for x, i in zip(at, inside)])
    real = [synth.truth(x) for x in at]
    joints, spot, opened = np.array([x[0] for x in real]), np.array([x[1] for x in real]), np.array([x[2] for x in real])
    body, lips, stage = (has & 1) > 0, (has & 2) > 0, (has & 4) > 0
    wide = np.isin(name, ["front", "left", "right"])
    err = np.linalg.norm(r["joints"] - joints, axis=2)
    check("joints, mean", err[body].mean() * 100, 5, " cm")
    check("joints, 95 of 100", np.percentile(err[body], 95) * 100, 12, " cm")
    hop = np.array([synth.hop(x) for x in at]) > .15
    check("a hop's height, mean", np.abs(r["joints"][hop & body, 2, 1] - joints[hop & body, 2, 1]).mean() * 100 if (hop & body).any() else 99, 8, " cm")
    turn = np.angle(np.exp(1j * (r["stage"][stage, 2] - spot[stage, 2])))
    check("yaw against the truth, median", np.degrees(np.median(np.abs(turn))), 8, " deg")
    check("yaw, 95 of 100", np.degrees(np.percentile(np.abs(turn), 95)), 18, " deg")
    a, b = r["stage"][stage, :2], spot[stage, :2]        # the middle is the track's own choice
    off = np.linalg.norm(a - np.median(a - b, 0) - b, axis=1)
    check("place on the stage, median", np.median(off) * 100, 25, " cm")
    check("place, 95 of 100", np.percentile(off, 95) * 100, 60, " cm")
    cut = np.flatnonzero(np.diff(r["shot"]))
    near = [(i - 2, i + 4) for i in cut if has[i - 2] & has[i + 4] & 4]
    check("step in place over a cut, worst", max((np.linalg.norm(r["stage"][q, :2] - r["stage"][p, :2] - (spot[q, :2] - spot[p, :2])) for p, q in near), default=9) * 100, 35, " cm")
    check("lips, mean", np.abs(r["lips"][lips, 0] - opened[lips]).mean(), .12)
    check("body missed in the wide shots", 100 * (~body[wide]).mean(), 22, "%")
    check("body kept where there is none", 100 * body[~wide].mean(), 0, "%")
    inside_of = lambda span: (at > span[0] + .1) & (at < span[1] - .1)
    check("kept while nobody is found", (has[inside_of(synth.LOST)] & 5 > 0).mean(), 0)
    check("body kept while left and right are mixed up", body[inside_of(synth.FLIPPED)].mean(), 0)
    check("lips kept behind the microphone", lips[inside_of(synth.HIDDEN)].mean(), 0)
    towards = np.abs(spot[:, 2] - synth.camera(18)[1]) < .75
    check("lips missed in the close-up", 100 * (~lips[(name == "close") & towards & ~((at > synth.HIDDEN[0] - .1) & (at < synth.HIDDEN[1] + .1))]).mean(), 30, "%")
    paced, late, gone = steady_check()
    check("a singer who stands, depth unsure: walked in 40 s", paced, .3, " m")
    check("then walks 3 m aside: off by, from 2 s after", late * 100, 30, " cm")
    check("and 4 m to the back: off by, from 2 s after", gone * 100, 80, " cm")
    again = extend_check()
    check("a dance that comes back with its chorus, hands", again[0], 6, " cm")
    check("steps where a made up part joins, worst", again[1], 12, " cm a frame")
    check("cameras, off by", abs(len(set(c.cam)) - 5), 0)
    q = np.random.default_rng(1).uniform(.5, .9, (2, 500))   # two clips about as good, then the first one gone
    q[0, 300:] = 0
    used = work.best_source(q)
    check("changes between two clips", np.count_nonzero(np.diff(used)), 1)
    check("frames of a clip that has nothing", int((used[300:] == 0).sum()), 0)
    draw.sheet(r, out / "selfcheck.jpg")
    print(f"{'FAILED: ' + ', '.join(bad) if bad else 'RESULT: ok'} in {time.monotonic() - began:.0f} s, {out}")
    return 1 if bad else 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Fail as e:
        print(f"video-track: {e}", file=sys.stderr)
        sys.exit(1)

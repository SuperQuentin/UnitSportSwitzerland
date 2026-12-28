"""
Whether the lead sings into a hand microphone, and in which hand: no model knows one, so it is read off what is measured anyway.

A hand holding one stays closed just under the mouth for seconds at a time, over much of the singing. A hand that brushes the
face is gone within a second, one on a headset is beside the mouth, not under it, and a gesture before the face is open.
When in doubt: none (the game's headset). Every frame with both a mouth and a wrist counts, close-ups too.
Order everywhere: the rig's L (the person's own right), then R.
"""
import numpy as np

from .common import FPS, spans
from .fmt import MIC_L, MIC_R

# from the mouth to the fist, in face heights: under it, not far to either side
BELOW, ABOVE, ASIDE = 1.1, .15, .9
CLOSED = .65             # hands.judge: more open than this holds nothing
RUN = FPS                # frames a hand stays there before it counts
BRIDGE = 10              # frames: a hole this short in a run is closed
SHARE = .35              # of the singing judged: with a hand so held
TIME = 4 * FPS           # and this long all together
FACE_PER_SHOULDERS = .55


def measure(img, face, mouth, jaw, open_):
    """One clip: (judged n x 2, at the mouth n x 2, sung n). img n x 33 x 3; face n x 3 (yaw, height px, share hidden);
    mouth n x 2 px; jaw: raw jawOpen; open_ n x 2: 0 fist .. 1 open, nan not known. All nan where not seen."""
    from_face = ~np.isnan(mouth[:, 0])
    lips = np.where(from_face[:, None], mouth, img[:, 9:11, :2].mean(1))
    size = np.fmax(face[:, 1], FACE_PER_SHOULDERS * np.linalg.norm(img[:, 11, :2] - img[:, 12, :2], axis=1))
    judged, at = np.zeros((len(img), 2), bool), np.zeros((len(img), 2), bool)
    for s, (wrist, little, index) in enumerate(((16, 18, 20), (15, 17, 19))):
        off = (img[:, [wrist, little, index], :2].mean(1) - lips) / np.maximum(size, 1)[:, None]
        judged[:, s] = (img[:, wrist, 2] > .5) & ~np.isnan(off[:, 0])
        closed = ~(open_[:, s] > CLOSED)
        at[:, s] = judged[:, s] & closed & (off[:, 1] > -ABOVE) & (off[:, 1] < BELOW) & (np.abs(off[:, 0]) < ASIDE)
    # the mouth open, or something before it, or no face to tell by
    sung = ~from_face | (jaw > .12) | (face[:, 2] > .25)
    return judged, at, sung


def held(at):
    """The frames of each hand's runs at the mouth that are long enough to be holding something."""
    out = np.zeros(at.shape, bool)
    for s in range(2):
        x = at[:, s].copy()
        for a, b in spans(~x, 1):
            if 0 < a and b < len(x) and b - a <= BRIDGE:
                x[a:b] = True
        for a, b in spans(x, RUN):
            out[a:b, s] = True
    return out


def decide(judged, at, sung):
    """(hand per frame: 0 L, 1 R, or None for no hand microphone; the report's line)."""
    both = held(at)
    some = judged.any(1) & sung
    have = both.any(1) & some
    share = have.sum() / max(1, some.sum())
    seen = f"a closed hand held under the mouth in {100 * share:.0f}% of {some.sum() / FPS:.0f} s of singing with a hand seen"
    if have.sum() < TIME or share < SHARE:
        return None, f"microphone: none in the hand (headset in the game): {seen}"
    only = np.flatnonzero(both[:, 0] != both[:, 1])     # both there: the one before goes on
    if not len(only):
        return None, f"microphone: none in the hand (headset in the game): both hands always together, {seen}"
    mine = both[only, 1].astype(int)
    hand = mine[np.clip(np.searchsorted(only, np.arange(len(at)), "right") - 1, 0, None)]
    changes = int((np.diff(hand) != 0).sum())
    names = ("their right", "their left")
    main = int(hand[some].mean() > .5)
    return hand, f"microphone: in the hand, mostly {names[main]}, changes hands {changes} times: {seen}"


def mark(t, clips):
    """Sets the microphone's bit over the whole track when the clips show one. Returns the report's line."""
    n = len(t["has"])
    judged, at, sung = np.zeros((n, 2), bool), np.zeros((n, 2), bool), np.zeros(n, bool)
    for c in clips:
        j, a, s = measure(c.img, c.face, c.mouth, c.raw[:, 0], c.hands)
        judged[c.n0:c.n0 + c.n] |= j
        at[c.n0:c.n0 + c.n] |= a
        sung[c.n0:c.n0 + c.n] |= s
    hand, line = decide(judged, at, sung)
    if hand is not None:
        t["has"] |= np.where(hand == 0, MIC_L, MIC_R).astype(np.uint8)
    return line

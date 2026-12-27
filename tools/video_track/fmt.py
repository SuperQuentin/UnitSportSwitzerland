"""The .motion file, as src/Audio/Cd/Motion/MotionTrack.cs reads it."""
import gzip
import os
import struct
from pathlib import Path

import numpy as np

JOINTS = ["Head", "Neck", "Pelvis", "ShoulderL", "ShoulderR", "ElbowL", "ElbowR", "WristL", "WristR",
          "HipL", "HipR", "KneeL", "KneeR", "AnkleL", "AnkleR", "ToeL", "ToeR"]
BODY, LIPS, STAGE, GUESS = 1, 2, 4, 8    # GUESS: joints made up (extend.py), never with BODY
MIC_L, MIC_R = 16, 32                    # a hand microphone, in the rig's L or R hand (mic.py): the whole stretch it is held
FRAME = np.dtype([("has", "u1"), ("conf", "u1"), ("joints", "<i2", (17, 3)), ("x", "<i2"), ("z", "<i2"), ("yaw", "<i2"),
                  ("shot", "<u2"), ("lips", "u1", 4), ("mood", "i1", 2), ("hands", "u1", 2)])
assert FRAME.itemsize == 2 + 17 * 6 + 8 + 6 + 2
OLD = np.dtype(FRAME.descr[:-1])         # version 1: without the hands
MAX_FRAMES = 45000


def pack(track):
    """track: has, conf 0..1, joints m, stage (x, z m, yaw rad), shot, lips (open wide round press smile brow), hands (L R, 0 fist..1 open, nan not known), cameras, rate."""
    n = len(track["has"])
    f = np.zeros(n, FRAME)
    has = f["has"] = track["has"]
    i16 = lambda v, scale: np.clip(np.round(np.nan_to_num(v) * scale), -32767, 32767)
    f["conf"] = np.clip(np.round(track["conf"] * 255), 0, 255)
    f["shot"] = track["shot"]
    body, lips, stage = (has & (BODY | GUESS)) > 0, (has & LIPS) > 0, (has & STAGE) > 0
    f["joints"][body] = i16(track["joints"][body], 1000)
    f["x"][stage], f["z"][stage] = i16(track["stage"][stage, 0], 100), i16(track["stage"][stage, 1], 100)
    f["yaw"][stage] = i16((track["stage"][stage, 2] + np.pi) % (2 * np.pi) - np.pi, 1000)
    f["lips"][lips] = np.round(np.clip(track["lips"][lips, :4], 0, 1) * 255)
    f["mood"][lips] = np.round(np.clip(track["lips"][lips, 4:], -1, 1) * 127)
    f["hands"] = np.where(np.isnan(track["hands"]) | ~body[:, None], 0, 1 + np.round(np.clip(np.nan_to_num(track["hands"]), 0, 1) * 254))
    return gzip.compress(b"UMOT" + struct.pack("<BBii", 2, track["rate"], n, track["cameras"]) + f.tobytes(), 9, mtime=0)


def write(path, track):
    tmp = Path(str(path) + ".part")
    tmp.write_bytes(pack(track))
    os.replace(tmp, path)


def read(path):
    """The same rules as MotionTrack.Read; None when it would refuse the file."""
    try:
        raw = gzip.decompress(Path(path).read_bytes())
    except (OSError, EOFError):
        return None
    if len(raw) < 14 or raw[:5] not in (b"UMOT\x01", b"UMOT\x02"):
        return None
    rate, n, cams = struct.unpack("<Bii", raw[5:14])
    kind = OLD if raw[4] == 1 else FRAME
    if not 5 <= rate <= 50 or not 1 <= n <= MAX_FRAMES or len(raw) < 14 + n * kind.itemsize:
        return None
    f = np.frombuffer(raw, kind, n, 14)
    hands = np.where(f["hands"] > 0, (f["hands"] - 1.0) / 254, np.nan) if kind is FRAME else np.full((n, 2), np.nan)
    return {"rate": rate, "cameras": cams, "has": f["has"], "conf": f["conf"] / 255, "joints": f["joints"] / 1000, "shot": f["shot"],
            "stage": np.stack([f["x"] / 100, f["z"] / 100, f["yaw"] / 1000], 1),
            "lips": np.concatenate([f["lips"] / 255, f["mood"] / 127], 1), "hands": hands}

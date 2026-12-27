# refsheet (#2550): reference sheets of a real person, and their saved look

Runs locally; sends nothing anywhere. Photos, videos and sheets are never committed: input lives
wherever you keep it, output goes to `test_output/refsheets/<name>/` (gitignored).

```
python tools/refsheet/refsheet.py <name> <photo | video | folder | http(s) URL> [more ...] [--install]
    [--user-dir DIR] [--out DIR] [--pick N] [--fps 2.5] [--section 1:20-2:45]... [--playlist]
    [--no-expressions] [--no-gestures]
```

## Setup (once, Python 3.11)

```
python -m venv tools/refsheet/.venv
tools/refsheet/.venv/Scripts/python -m pip install -r tools/refsheet/requirements.txt   # Linux: .venv/bin/python
tools/refsheet/.venv/Scripts/python tools/refsheet/refsheet.py quentin photos/ clip.mp4 --install
```

Models download once (segformer clothes parsing from Hugging Face; MediaPipe face and pose landmarkers into
`~/.cache/refsheet`). CPU is enough; a CUDA torch is used when present.

What it does: samples frames (videos at `--fps`, default 2.5), finds every face with MediaPipe (52 blendshapes), clusters
faces into identities and takes the most prominent one as the subject (`candidates.png` lists all identities,
`--pick N` chooses another). The subject's sharpest, most neutrally lit frames are segmented into hair, skin, top,
bottom and shoes; the stage/colour cast of each frame is estimated (grey-world on the non-person pixels) and removed
before measuring. Colours are medians in Lab, snapped to `palettes.json` (low confidence trusts lightness over hue).
Eyes are measured only when both irises are open and at least 7 px in radius, otherwise `null`.

URLs (YouTube and anything yt-dlp supports) are downloaded video-only, at most 1080p, into
`test_output/refsheets-input/<name>/` and reused on later runs; `--section` keeps only the given range (needs ffmpeg).
No cookies or logins are used; a failing URL is reported and skipped. Downloaded videos stay local under `test_output/`
and are never committed; the person's rights and the site's terms are yours to respect.

Output in `test_output/refsheets/<name>/`: `sheet.png`, `look.json`, `expressions.png`, `gestures.png`, `candidates.png`
(when several identities) and the individual crops (`face.png`, `body_N.png`, `hair.png`, `expr_N.png`, `gesture_N.png` ...).

## Files (the interface between the tool and the game)

### `tools/refsheet/palettes.json` (generated, committed)
Written by `RefsheetPaletteTests` from `Avatar.Appearance`; the test fails when it is stale.
Colours are sRGB 0-255; the index in each list is the Appearance index.
```json
{
  "skin":  [[r,g,b], ...],          // Appearance.SkinTones
  "eyes":  [[r,g,b], ...],          // Appearance.EyeColours
  "hair":  [[r,g,b], ...],          // Appearance.HairColours
  "builds":     ["name", ...],      // BodyBuild enum names, by value
  "hairStyles": ["name", ...],      // HairStyle enum names, by value
  "faces":      ["name", ...]       // face preset names, by Appearance.Face value
}
```

### `test_output/refsheets/<name>/look.json` (tool output)
```json
{
  "name": "Quentin",
  "appearance": { "build": 0, "face": 0, "eyes": 2, "skin": 1, "hair": 0, "hairColour": 3 },
  "guessed": ["build", "face", "hair"],   // fields the tool could not measure: defaults, to be decided by hand
  "measured": { "skin": [r,g,b], "hair": [r,g,b], "eyes": [r,g,b] | null,
                "top": [r,g,b] | null, "bottom": [r,g,b] | null, "shoes": [r,g,b] | null },
  "sources": ["IMG_0001.jpg", "clip.mp4#t=3.2", "https://youtu.be/ID#t=83.2"],
  "sourceInfo": [ { "url": "...", "title": "...", "uploader": "..." } ],   // one per downloaded URL
  "confidence": { "skin": 0.75, "hair": 0.75, "top": 0.75, "bottom": 0.0, "shoes": 0.0, "eyes": 0.0 },
  "expressions": [ { "label": "mouthSmile: grin", "blendshapes": { "mouthSmileLeft": 0.46 },   // mean ARKit blendshapes, only > 0.02
                     "crop": "expr_0.png", "count": 12, "times": ["clip.mp4#t=19.6"] } ],
  "gestures": [ { "label": "left arm raised", "landmarks": [[x, y, z, visibility] x 33],   // MediaPipe pose, x/y normalised to the frame
                  "crop": "gesture_0.png", "count": 4, "times": ["clip.mp4#t=35.6"] } ],
  "gestureSequences": [ { "label": "energetic moment", "source": "clip.mp4#t=34.6", "fps": 10,
                          "frames": [ [[x, y, z, visibility] x 33], ... ] } ]
}
```
`confidence` is 0..1 per measured colour: 1 under neutral light and a big mask, lower the stronger the colour cast of
the lit frames (stage gels) and the smaller the mask; `0.0` with a `null` measurement. Trust lightness (very pale skin,
black hair, black clothes) over hue when it is low. `eyes` is `null` (and listed in `guessed`) when the iris is too
small to read. `expressions` and `gestures` are skipped with `--no-expressions` / `--no-gestures`; `gestures` only keeps
frames where both shoulders are visible and wider than the face, so close-up footage yields few or none.
`appearance.eyes` is 0 and in `guessed` when `eyes` is null.

### `user://looks.json` (the game's saved looks)
```json
{ "looks": [ { "name": "Quentin",
               "appearance": { "build": 0, "face": 0, "eyes": 2, "skin": 1, "hair": 0, "hairColour": 3 } } ] }
```
Fields, not packed bits. Indices out of range are clamped on load. `--install` appends (or replaces
the entry with the same name) in this file; the game reads it when the Character menu opens.
Godot's `user://` on Windows: `%APPDATA%/Godot/app_userdata/<project name>/` (the tool finds it
from `project.godot`'s `config/name`, or `--user-dir`).

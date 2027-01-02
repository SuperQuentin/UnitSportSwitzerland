# Film scripts (#3571): a short as one JSON file

An explainer described as data, no C# per film: `src/Trailer/Script/`, sample `docs/trailer/scripts/water-power.json`.
An outside AI is meant to write these (the studio MCP server, part 2), so the file is **untrusted**: strict, bounded,
and every problem comes back at once with the allowed values.

```
SCRIPT=docs/trailer/scripts/water-power.json tools/trailer.sh stills|voice|render
<godot> --headless --path . -- --trailer-script-check <file>   # {"ok","name","problems":[{"where","message"}]}
bash tools/unit.sh --filter FilmScriptTests
```

A bad script ends the run before any world is built: every problem, `[script] RESULT: FAILED`, exit 1. The film's name
is the script's `name` (a slug; it is the folder of its versions). Style rules are `docs/trailer/workshop.md`'s.

- `FilmScript.cs` (pure, unit-tested): parser and validator. Catalogues arrive as data (`FilmCatalogue`).
- `ScriptFilm.cs`: `Catalogue`, `Read(path)`, `Report`, `Use(film)`, `Build(film, voice)`; laid by `Explainer.Lay`, the
  same code as episode 1.
- `ScriptProps.cs`: the curated prop list (name, description, size); **a new prop is one line there**.
- `ScriptBoards.cs`: the board drawings `number`, `bars`, `arrow`, `list`, `text`.

## The file

```
{ "name", "title", "sources": [{"id","text","url"}],
  "scenes": [{ "name", "say": ["..| ..", ...], "hold": 0..5, "night": bool,
    "where": {"place": "Zermatt" | "at": [E,N], "heading": 0..360, "hour": 0..24, "weather": clear|cloudy|snow},
    "views": [{"sentence": 0, "camera", "push"}],
    "host":  [{"on": cue, "face", "gesture"}],
    "props": [{"prop", "at": slot, "scale": 0.2..5, "turn", "enter": cue, "leave": cue,
               "motion": none|spin|bob|pulse|slide, "to": slot, "move": cue}],
    "flows": [{"from": slot, "to": slot, "colour": amber|green|grid, "on": cue, "off": cue}],
    "board": [{"on": cue, "draw": number{value,label} | bars{bars:[{label,value,colour}]} | arrow{from,to}
                                  | list{items} | text{text}, "colour": white|amber|green|grid}],
    "sounds": [{"on": cue, "name": pop|ding|down|ping}],
    "sources": [source ids] }] }
```

- **Cue**: `"1"` the start of sentence 1 (from 0), `"1:word"` when that word is said, either with `" +0.5"`.
- **`|`** splits a sentence into captions (the voice reads it whole); a caption is at most 42 characters, a word 18.
- **No `where`**: the Workshop. Cameras `close table near board wide`; slots `table-left|centre|right|front|above`,
  `floor-left|right`, `board-left`. The table stands only when a slot or flow uses it.
- **`where`**: the host on the real ground, facing `heading`, the landscape behind. Cameras `close medium wide orbit
  rise`; slots `left right front-left front-right back-left back-right above-left above-right`; the board stands on an
  easel behind. `close` shows the host alone. Vehicles (`car road-bike motorbike`) are outdoors only.
- **Limits**: 64 KB, 14 scenes, 4 sentences and 12 props a scene, 70 s at a reading pace.
- **A figure** (digits, percent, number words) in `say` or on the board needs a `sources` entry on its scene.

## Outdoors needs the Earth's leaves

The real ground is cube leaves: with a chunk folder that has no `_cube` twin, pass them
(`ARGS="--leaves X:/UnitSportSwitzerland/terrain_chunks_cube_ch"`), else the run stops with `no real terrain`.
A Workshop-only script needs no terrain.

## Not checked by the validator

- A steep slope: the host may stand a little off the ground. Pick flat ground (a crest, a col, a shore).
- The outdoor spot: a town's `place` is its centre, often among buildings. The run warns
  `something stands between the camera and the host` (a ray to the host's head); look at the stills.
- Whether a source says what the script says.

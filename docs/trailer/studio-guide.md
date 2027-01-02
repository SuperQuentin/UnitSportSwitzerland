# Writing a short in the film studio

You write one script (JSON); the game films it: a vertical short (1080x1920, at most 70 s) in which Murmel, a marmot,
explains one thing. No code, no new props, no other files.

## Workflow

1. `list_catalogue`: what a script may name. `find_place` for a town's coordinates.
2. Write the script and `save_script`. A script with any problem is not saved; fix all of them and send it whole again.
3. `record_voice`, then poll `job_status` until `done` (a few minutes). Timing and lips follow the recording.
4. `make_stills` (all shots first, later only the ones you changed), poll, then `see_stills`. Look: is the host whole and
   clear of the captions, is the prop visible, does the board read, is anything behind the host confusing? Fix and repeat.
5. `request_approval`. The person reads the script and the stills in the game window and clicks Approve or Reject.
   Poll `job_status` (`approvals`). Any change to the script needs a new approval.
6. `render`, poll `job_status` until `done` (many minutes). `list_films` gives the file.

One job runs at a time. Poll every 20 to 60 s, not faster.

## The script

```json
{ "name": "my-film", "title": "A question the viewer has?",
  "sources": [{ "id": "src1", "text": "who says what", "url": "https://www.example.org/page" }],
  "scenes": [ {
    "name": "Hook",
    "say": ["What powers your lamp?| In Switzerland, mostly water."],
    "views": [{ "sentence": 0, "camera": "near", "push": 0.25 }],
    "host":  [{ "on": "0", "face": "Surprised", "gesture": "Present" }],
    "props": [{ "prop": "house-lit", "at": "table-centre", "scale": 0.6, "enter": "0:lamp" }],
    "flows": [{ "from": "table-left", "to": "table-centre", "colour": "green", "on": "0:water" }],
    "board": [{ "on": "0:water", "draw": "text", "text": "Mostly water" }],
    "sounds": [{ "on": "0:lamp", "name": "pop" }],
    "sources": ["src1"]
  } ] }
```

- `name`: a slug (a-z, 0-9, -), the film's folder.
- A **cue** (`on`, `enter`, `leave`, `move`): `"1"` the start of sentence 1 (from 0), `"1:word"` when that word is said,
  either with `" +0.5"` seconds.
- `say`: 1 to 4 sentences a scene. `|` splits a sentence into captions; a caption is at most 42 characters, a word 18.
- `hold`: up to 5 s more after the last sentence. `night`: the Workshop's blue light.
- `views`: one view is one shot. The first starts at sentence 0, each later one at a later sentence.
- `props`: `at` a slot, `scale` 0.2 to 5, `turn` degrees, `motion` none, spin, bob, pulse, or slide (with `to`, `move`).
- `board` draws: `number` {value, label}, `bars` {bars: 2 or 3 of {label, value, colour}}, `arrow` {from, to},
  `list` {items: up to 3}, `text` {text: five words at most}. Give only the members of the chosen draw; `colour` (white, amber, green, grid) is optional.
- `sources`: every figure said or drawn (digits, percent, number words) needs a source on its scene, and it must really
  say it. Give full https addresses; the person checks them.

## Places

- No `where`: the Workshop, a room with a table, a board and shelves. Cameras `close table near board wide`; slots
  `table-left table-centre table-right table-front table-above floor-left floor-right board-left`.
- `where`: on the real ground of Switzerland, e.g. `{"place": "Zermatt", "heading": 180, "hour": 11, "weather": "clear"}`
  or `"at": [2597289, 1103232]` (LV95 East, North). `heading` is where the host faces, the landscape behind them.
  Cameras `close medium wide orbit rise`; slots `left right front-left front-right back-left back-right above-left
  above-right`. Vehicles stand only outdoors.

**Outdoor ground:** pick flat, open ground: a lake shore, a col, a wide summit, a meadow. A town's name is its centre,
often between buildings: prefer `at` with a spot outside it. On a slope the host may stand off the ground. Check every
outdoor still: nothing between the camera and the host.

## Style

- Hook first: a question about the viewer's own money, home or surroundings. Then one fact a scene, each usable or
  surprising, with its source. A short recap and a question back at the end.
- About 150 spoken words, short plain sentences. The host is curious, never a know-it-all.
- Show the fact with something that moves on the table or a number drawn large: the picture alone should tell it.
- Cut often (a view 2 to 6 s); something moves every 2 s; vary the gestures.
- The top 12 % and the bottom 22 % of the frame belong to phone apps: nothing essential there.
- Flow colours mean: amber solar, green stored or water, grid grey-blue.
- The voice is machine-made: the text of any post with the film must say "AI voice". Tell the person so.

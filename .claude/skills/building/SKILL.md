---
name: building
description: Give one specific real Swiss building a custom interior in UnitSportSwitzerland - draft its rooms, doors, windows and stairs from an address plus a description, a plan image or a PDF, validate them on the real footprint, show the result and open the editor. Use when the user runs /building, or asks to create, draw, change or delete the interior of a particular building or address.
---

# Building: a custom interior for one real building

The result is `assets/custom_interiors/<egid>.json`. Rules and limits: `docs/notes/tools/custom-interiors.md`
(read it once per session). Interiors only: the outside stays the game's. Numbers come from the footprint, the
user or a scaled plan. **Never guess that a layout is right: the checks decide, then the user.**

Tiles: `terrain_chunks` when it holds `.bldg` files, else set `LAYOUTS_CHUNKS` to the tile folder (ask, or see the
memory notes). A nationwide folder is huge: never list, glob or `find` in it.

## 1. Find the building

- An address: `curl -sG "https://api3.geo.admin.ch/rest/services/api/SearchServer" -d type=locations -d origins=address -d sr=2056 -d limit=5 --data-urlencode "searchText=<address>"`.
  Per hit: the EGID is `attrs.featureId` before the `_`, **E is `attrs.y`, N is `attrs.x`**. More than one
  plausible hit: ask which.
- `tools/building.sh lookup <egid> <e> <n>` (EGID 0: whatever stands at the point). Use the EGID **it** returns: it
  can differ from the address's. Say which building it is (kind, floors, size) when they differ. EGID 0: stop, it
  cannot take a custom interior. A church, an IKEA or a site office keeps its own plan: say so and stop.
- `customFile: true`: start from that file, change only what was asked.
- **The street door:** ask the user where the front door is (which side, or the street). Then
  `tools/building.sh door <egid> <e> <n>` (needs godot: `$GODOT`, else `godot`): it prints the real door's wall, x and z in the
  layout's frame. The game puts the entry there, whatever is drawn, so the front door is drawn on that wall, into a Hall.
  If the user's answer and the printed wall differ, say so and ask.

## 2. Draft

Write `test_output/building/<egid>.json`:

```json
{ "version": 2, "egid": 1, "e": 0, "n": 0, "yawDeg": 0, "storeyHeight": 2.7,
  "floors": [ { "level": 0,
    "rooms": [ { "type": "Living", "points": [[-7,-4.3],[0,-4.3],[0,4.3],[-7,4.3]] } ],
    "openings": [ { "kind": "door", "x0": -4, "z0": -4.3, "x1": -3, "z1": -4.3 } ],
    "stairs": [ { "x0": -2, "z0": -1, "x1": -1, "z1": 3, "up": "+z" } ] } ] }
```

- `e`, `n`, `yawDeg` are the lookup's `frame`, unchanged. Coordinates are metres in the frame of its `rings`.
- Rooms stay inside the rings and share walls **exactly** (the same numbers on both sides). No gaps: what is left
  over is a Hall or a Corridor. Types: `HouseLayout.RoomTypes` and `CustomRoomTypes`, spelled as there.
- **Vary the shapes, rooms are polygons:** choose the hall for the building and the request: L, T or U shaped, a
  central hall, an offset one, or none (an open living area with the stair). A straight corridor from end to end is one
  option, not the default. Living areas and bedrooms may be L shaped too. Two buildings should not get the same plan.
- An opening lies on a wall: a door 0.9 m (front door 1.0), a window 1 to 2 m, an arch to open two rooms. Ground
  floor: one front door, on the wall `building.sh door` printed (step 1), near its x, opening into a Hall. A window in every living room, bedroom,
  kitchen and office that has an outer wall.
- A stair is 0.9 to 1.2 m wide and about 4 m long, inside one room, and arrives inside a room of the floor above.
  Levels are consecutive. At most 60 rooms a floor.
- Swiss sizes when nothing is said: living 20 to 35 m2, bedroom 10 to 16, kitchen 8 to 15, bathroom 4 to 8, WC 1.5
  to 3, hall and corridor 1.2 m wide. Wet rooms near each other and stacked over the floors. A bedroom or a
  bathroom opens off a hall, never through another bedroom.
- From a plan: take the scale from a written dimension or the footprint, never by eye. Say what you could not read
  instead of inventing it. A plan is the user's: do not commit it.
- More than a few rooms: compute the coordinates with a short script in `test_output/`, not by hand.

## 3. Check, fix, repeat

1. `tools/building.sh check test_output/building/<egid>.json` until exit 0. Fix the cause, do not delete a room that
   was asked for to make an error go away. Stuck after about five rounds: show the problem and ask.
2. `<godot> --headless --path . -- --houselayoutcheck test_output/building/<egid>.json --chunks <tiles>`
   (`docs/notes/general/godot-exe.md`): read the `RESULT` line. It plans the building as the game will. Compare the
   SVG in `test_output/houselayout/` with the request: every room there, doors where they should be. Read every
   `WARNING` line: the drawn front door not on the real door's wall, the entry in another room than the drawn one,
   a room that came out bare. Fix the layout (move the door, the rooms, enlarge a room) and rerun; a warning left
   standing is told to the user in step 4 with its reason.
   The same run prints one `feng shui: <Room> 8/9, broken: ...` line per room (information) and a WARNING when a bed,
   desk, sofa or stove rule is broken. Furnishing is automatic by those rules, so leave the walls free: a bedroom needs a
   solid stretch of wall as long as its bed for the headboard and a door not in the middle of every wall (the bed should
   see the door without standing in its line); a living room needs a free wall for the sofa and one opposite for the TV;
   do not put a window or door on every wall of a small room, and keep a toilet off the wall facing its door. Details:
   `docs/notes/tools/custom-interiors.md`.

## 4. Show it and hand over

1. Copy the file to `assets/custom_interiors/<egid>.json` only when both checks pass. Replacing an existing one the
   user did not ask to change: ask first.
2. Pictures (windowed): `<godot> --path . -- --flattour,test_output/building/<egid>.png --block layout:test_output/building/<egid>.json --chunks <tiles>`
   (or the file in `assets/custom_interiors`): one picture per room of each floor, `<egid>_floor<level>_<type>.png`. Look at
   them, send the good ones, say which look wrong (a wall in the view, a narrow hall).
3. `tools/building.sh edit <egid> <e> <n>` in the background, and open the URL it prints for the user. **Save to
   game** there writes the file; stop the editor when they are done.
4. Tell them, short: the rooms per floor with areas, what you assumed, what the checks said, what was not checked.

Then run step 3 again on the file if they edited it. Commit only when asked, with the repo's workflow. A running
game keeps a plan already in memory: restart it (or the server) to see a change.

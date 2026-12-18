# refsheet (#2550): reference sheets of a real person, and their saved look

Runs locally; sends nothing anywhere. Photos, videos and sheets are never committed: input lives
wherever you keep it, output goes to `test_output/refsheets/<name>/` (gitignored).

```
python tools/refsheet/refsheet.py <name> <photo-or-video> [more ...] [--install]
```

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
  "sources": ["IMG_0001.jpg", "clip.mp4#t=3.2"]
}
```

### `user://looks.json` (the game's saved looks)
```json
{ "looks": [ { "name": "Quentin",
               "appearance": { "build": 0, "face": 0, "eyes": 2, "skin": 1, "hair": 0, "hairColour": 3 } } ] }
```
Fields, not packed bits. Indices out of range are clamped on load. `--install` appends (or replaces
the entry with the same name) in this file; the game reads it when the Character menu opens.
Godot's `user://` on Windows: `%APPDATA%/Godot/app_userdata/<project name>/` (the tool finds it
from `project.godot`'s `config/name`, or `--user-dir`).

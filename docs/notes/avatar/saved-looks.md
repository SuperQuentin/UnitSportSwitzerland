# Saved looks (#2550): named appearances in `user://looks.json`, and the palettes the photo tool snaps to

- **What**: the Character menu's Look page ends with a "Saved looks" section: a row per look (Apply, Delete) and
  "Save current as..." (a name prompt; an existing name is replaced after a confirm). Apply sets the six
  `Appearance` fields the way the option rows do (`GameSettings.AppearanceBits`, `NotifyChanged`, `SaveOnly`), so the
  preview, the option rows and the network follow; nothing new replicates.
- **Files**: `src/Avatar/SavedLooks.cs` (plain C#, unit tested in `SavedLooksTests`: parse, clamp, replace by name
  case-insensitively, round trip; a missing, empty or corrupt file is an empty list with `Warning`, never an exception),
  `src/Avatar/SavedLooksStore.cs` (the Godot side: load with `FileAccess`, save with `JsonStore`, `Appearance` <-> `AppearanceCode`),
  the section itself in `src/Ui/CharacterPage.cs` (`FillSaved`). The list is re-read from disk whenever the page becomes visible,
  so `tools/refsheet --install` shows up without a restart.
- **Formats**: `user://looks.json` (fields, not packed bits; indices clamped on load) and `look.json` / `palettes.json` are pinned in
  `tools/refsheet/README.md`. Names are one line, at most 24 characters (`SavedLooks.Clean`).
- **`tools/refsheet/palettes.json`** is generated, not edited: `RefsheetPaletteTests` builds it from `Appearance`'s skin, eye and hair
  tables, the `BodyBuild` and `HairStyle` names and `FaceGenome.PresetName` (reading `HumanMeshBuilder.Body.cs`, which the test project
  cannot compile) and fails when the committed file differs. After touching those tables:
  `REFSHEET_WRITE=1 dotnet test tests/UnitSportSwitzerland.Tests --filter RefsheetPaletteTests`, then commit the file.
  Tables are append only, so a change to existing entries is a bug elsewhere first (`appearance`).
- **Controls**: no new action. Apply, Delete and Save are ordinary focusable buttons under the page's scroll container, so keyboard
  Tab / pad D-pad focus and A / the VR laser reach them like the option rows above; Esc / B closes the name prompt and the
  confirms (`Ui/Modal`), and focus returns to "Save current as..." after a delete or replace. No `InputHints` and no `vr-action-map` row.

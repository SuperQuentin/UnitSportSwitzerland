# The realistic textures are a download of their own (#3299)

`assets/realistic/materials` is ~436 MB imported (~190 MB of sources). Desktop exports leave it out; a player gets it
once, when Realistic− or Realistic+ is first picked.

- **Where the files are in the project** (editor, checks, dev runs, Android and iOS) nothing happens: everything is
  behind `RealisticPack.Missing` (stamped build, not headless, `meadow_ah.webp` not in `res://`).
- **The pack**: a `.zip` mounted with `ProjectSettings.LoadResourcePack`: each texture's `.import` and its `s3tc`
  `.ctex`, at their `res://` paths (`tools/realistic_pack.gd`, from an imported project). One for all desktops: the
  presets of Windows and Linux export only `s3tc_bptc`; macOS takes the same one (Apple Silicon reads BC; not tried on
  a Mac yet). Zip, not pck: it is deflated, so the download is smaller, and nothing has to be unpacked.
- **Name**: `realistic-materials-s3tc-<hash>.zip`, the hash of the folder's `git ls-files -s` (sources and `.import`
  settings). Unchanged materials keep their name. `release.sh` never rebuilds a published pack: it takes that asset's
  size and SHA-256. If `realistic_pack.gd` changes what it writes, bump the `s3tc 1` literal in `release.sh`.
- **A new pack needs the LFS files**: the materials' images are Git LFS. From pointers, `realistic_pack.gd` fails
  ("no s3tc texture") and `release.sh` stops before publishing anything. `.github/workflows/release.yml` checks out
  without LFS, so a CI release stops there whenever the pack is new: publish that one by hand (`tools/release.sh`).
- **A failed `gh release view`** (network) cannot replace a published asset: the pack is built again, the upload
  without `--clobber` is refused, and the run stops before the game release.
- **Stamp**: `config/realistic_pack="name|size|sha256"` under `config/version` in `project.godot`, by `release.sh`.
  No stamp, no pack (a hand export then has no textures: stamp it, or keep the folder).
- **Release**: tag `realistic-pack`, prerelease, never latest, no `v`; uploaded before the game release, only when the
  asset is not there. **Never delete its assets**: older game versions download them.
- **In game**: `Styles/RealisticPack` (stored in `user://realistic/`, mounted at start when the size matches; SHA-256
  is checked once, after the download) and `Ui/RealisticPackPrompt` (asks with the size, `Ui/FileDownload`, check on a
  worker thread, mount, then the style). Older packs are deleted only after the new one mounted.
  - Picking a realistic style (settings, `/style`) keeps the previous one until the pack is in.
  - A saved realistic style without the pack shows Cartoon for the session (the setting is kept) and asks at the title.
    So a realistic style never draws without its textures, and `RealGround`/`RealTowns`/`RealPlants` never cache a failure.
  - Mouse, keys, pad and the VR panel: ordinary modals on a layer of their own. No new action.
- **A program started during the download** (a hosted world's CD burning) inherits Godot's write handle on the
  `.part` on Windows: `PackFile.Keep` reads it with write sharing and copies when the rename is refused; the next
  start deletes the `.part`. Any other Godot `HttpRequest` download renamed right away has the same trap.
- **A dialog asked in the world** takes the focus back (`Modal.KeepFocus`, each frame), and `ChatUi` does not open
  the chat over a modal on Enter or `/`.
- **Testing an export**: stamp `project.godot`, export, serve the zip (`python -m http.server`) and run with
  `--packfeed http://127.0.0.1:8000/` and `APPDATA` pointed at a scratch folder. What the file must be stays the
  stamp's. Log lines: `[pack] …`, then `[ground] 19 materials …`.

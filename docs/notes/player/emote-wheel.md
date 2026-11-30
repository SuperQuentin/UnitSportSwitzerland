# Emote wheel: any dance or gesture, any time (#404)

- **Input**: hold `emote_wheel` (B; pad D-pad up) on foot. `Player/EmoteWheel` (a `CanvasLayer` made by
  `ClientWorld` beside the items) opens a ring of ten, first slot at the top, clockwise; the captured
  mouse pushes a virtual stick (`Relative / 90`, as the quick wheel), the right stick aims directly.
  Release picks; a left click picks too. Pages: mouse wheel, Q / E, `ui_left` / `ui_right` (D-pad, left
  stick). A tap (< 0.25 s, nothing aimed) stops the dance, or replays the last emote. Esc closes
  without a change. It registers with `UiFocus` while open, so the body does not walk. From the quick
  menu (#840) it opens **latched** (`Open(latched: true)`): no key is held, so a click or A picks.
- **Not with the hammer in hand**: its D-pad up turns the piece. Nor mounted, swimming, sliding,
  knocked out or on a zipline/ladder (`FootPlayer.CanEmote`).
- **Wire**: nothing new. `FootPlayer.DanceId` (already replicated) is 0 none, 1 the radio dance,
  `EmoteDanceBase` (2) + the catalog index for an emote. Every peer draws it the same way.
- **Clock**: an emote follows the nearest music's beat when there is some (`RadioManager.NearestMusic`),
  else `FootPlayer.FreeBpm` (120) off `ClockSync.ServerNow`, the shared clock, so remote copies step
  together without a replicated beat. `StepEmote` keeps the emote through its ease-out and crossfades a
  new pick over 0.25 s (`PrevMove`/`MoveBlend`).
- **Stopping**: E stops it (as the radio dance), the wheel's tap, or anything `DanceAllowed` refuses.
  Emoters do not count in the radio dance's crowd (`DancersAround` counts `DanceId == 1`).
- **Catalog**: `HumanMeshBuilder.Emotes.cs`, `EmoteTable` (append only: the index is on the wire),
  `EmotePages` names the pages of `EmotesPerPage`. Moves: `docs/notes/avatar/dance-moves.md`.
  Page 4 "Break & groove" (#748) holds the #728 moves; Windmill and Headspin loop the whole break set
  (`EmoteMoveAt`: `BreakDown` then the power slot, two bars each, by the bar of the emote clock), so the
  drawn `Move` of those two is a `BreakMoves` number, not `EmoteMoves + index`.
- **Faces pages (#2168)**: after the four emote pages come five Faces pages (`Avatar.Face.HeldFaces.Pages`,
  `PageNames`: happy, cheeky, sad & mad, shocked, worn out; 9/8/8/8/8 slots, all 41 `FaceExpression`s once;
  "No face" (Neutral) is the top slot of the first). Their page dots are rings. Each slot shows that expression on
  the big-eyed anime preset (0, as `--bodies expressions3`: on small eyes Happy, Proud and Excited read alike)
  in the player's skin and eye colour, drawn by the figures' face code itself
  (`shaders/body/face_icon.gdshader`: a `canvas_item` shader that includes `face.gdshaderinc` with `#define
  instance`, so the four instance uniforms become one material's per slot, set when the page turns). A pick
  holds the face (`FootPlayer.SetHeldFace`) and **leaves `DanceId` alone**: a dance goes on with the face. The
  wheel opens on the Faces page last used, else the playing emote's page. Tap, latched and quick-menu
  behaviour are unchanged (a tap still stops or replays the dance). Same inputs on keyboard, pad and VR.
- **Wire (#2168)**: `FootPlayer.HeldFace` (int, a `FaceExpression`, 0 none) replicated on change beside
  `DanceId` (protocol 103), in `OnChangeProperties` and the movie's `ActorIo.Names`. Written by the body's
  authority like `DanceId` (the owner, the server for a bot) through `SetHeldFace`, which refuses a
  non-authority call and a number out of range; every peer reads `HeldExpression` (`HeldFaces.Clamp`: a number
  out of range draws no face). Held in every state until changed; the wheel offers it where it offers emotes.
- **Checks**: `--emotecheck` (every emote builds, moves, differs, at 32 phases standing and walking);
  `--emotewheelcheck --world fixture [--view third]` drives the wheel with input events (windowed:
  `test_output/emotewheel_*.png`); `tools/emotenetcheck.sh` (two clients: the remote copy dances the
  same emote on the same beat, no music, then rests; then dances holding Excited: the copy shows it,
  `face_extra` and all, with its sparkles). The wheel check picks Proud off a Faces page while dancing
  (windowed: `test_output/faces/phaseB/*.png`). `HeldFaceTests`: the pages, the clamp, the priority.

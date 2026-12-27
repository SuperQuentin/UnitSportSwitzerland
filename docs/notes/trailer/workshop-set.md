# The Workshop set (#3123)

What: `src/Trailer/WorkshopSet.cs`, the explainer films' studio; `WorkshopScript.cs` (`FILM=workshop`) is the model to copy.
Format and how to use it: `docs/trailer/workshop.md`.

- **Cameras** (`CameraSetup`, set metres): framed for 1080x1920, nothing essential in the top 12 % or bottom 22 %. A tall
  frame is narrow: check a new prop or host spot with `stills`. Walls stand to 4.8 m and the floor runs past the open
  front so no frame sees out of the room.
- **Board**: a `SubViewport` with `UpdateMode.Once`, asked again on the drawing's `Draw`: no per-frame render.
- **Interiors' furniture outside a room** (bookcase, plants, hard hat rack): `InteriorMeshBuilder.Build` of a layout with
  only furniture, normals generated, `HumanMeshBuilder.Material()`. The rooms' own shader is lit by a room light table,
  not by the set's lamps.
- **A suited character**: `Character.Suit`; `Actor` sets `FootPlayer.FursuitCode` and registers it for the NPC's rider
  index (cleared for a bare one: actors of later shots reuse the index).
- **Faces and emotes over time**: `Cast.Cues` (`ActorCue`), on the actor's clock (pre-roll included). The held face is set
  again when it lapses.
- **Spoken lines**: `Cast.Lines` (`SpokenLine`: time, seconds, text) on the captions' clock (film time, no pre-roll) draws
  the lips (`FootPlayer.FilmLips`, film only, no sound). `WorkshopScript` speaks each caption at 14 characters a second.
- **Captions** of a frame taller than wide: `CaptionLayout` (tested); a wide frame is unchanged. Chat, bubbles and supers
  are still sized from the height.
- A run whose shots are all sets films without real terrain (`TrailerDirector.OnlySets`).

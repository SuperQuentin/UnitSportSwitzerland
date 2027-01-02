# The Workshop set (#3123)

What: `src/Trailer/WorkshopSet.cs`, the explainer films' studio; `Explainer.cs` what the films share, `WorkshopScript.cs`
(`FILM=workshop`) and `SolarScript.cs` (`FILM=solar`, episode 1) the models to copy.
Format and how to use it: `docs/trailer/workshop.md`.

- **Cameras** (`CameraSetup`, set metres): framed for 1080x1920, nothing essential in the top 12 % or bottom 22 %. A tall
  frame is narrow: check a new prop or host spot with `stills`. `TableClose` is for a 0.95 m
  model on the table (two thirds of the frame wide; the board shows from about row 330). Walls stand to 4.8 m and the floor runs past the open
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
  the lips (`FootPlayer.FilmLips`, film only). `WorkshopScript` speaks each caption at 14 characters a second.
- **Events on the voice**: a shot's length and everything that happens in it come from `SpeechTiming` (tested), and the
  set moves through a `SetDriver` node (`Drive(filmTime)`, a pure function of it). A film with shots of their own
  lengths uses a `Song` whose bar is 0.1 s.
- **Recorded voice**: `tools/trailer.sh voice` (`tools/trailer-voice.py`) reads the script in takes of whole lines up
  to 300 characters (a short line alone loses words; a comma read without a pause is matched by line) and writes a clip a line and `manifest.json` with a span of speech a phrase; the director (`--trailer-voice`, `VoiceTrack`) then lays each phrase of `LipLine` on its span
  when the counts match, and reads the lips 0.05 s ahead. It copies each clip beside its shot
  (`shotNN.voice<k>_<ms>.wav`), so the cut mixes them at the right frames whichever shots were filmed again, and
  gains the mix to -16 LUFS.
- **Captions** of a frame taller than wide: `CaptionLayout` (tested), lines evened by `CaptionLayout.Balance` (no
  lone short last word); a wide frame is unchanged. Chat, bubbles and supers
  are still sized from the height.
- A run whose shots are all sets films without real terrain (`TrailerDirector.OnlySets`). It still waits for the ground to
  stream: the set is under it (-400 m), and the coarse tiles drawn first sag below that and fill the frame. On a loaded
  machine that took over 150 s, hence `--trailer-stage-timeout 600` in `tools/trailer.sh`.

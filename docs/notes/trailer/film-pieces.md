# Film pieces and vertical films (#3121)

- **`IFilmPiece`** (`FilmPiece.cs`): a node made for a film, `Show(double t)` a pure function of the shot's time, so stills
  and renders agree in any order. `Shot.Pieces` places them (`FilmPiece(spot, bearing, make)`); the director sets
  `Floor` (the ground under a point) and calls `Show` every frame. A `Shot.Set` that is one is shown too.
- **`FilmFigure`** (`SevenGates/`): a skinned figure posed by `Beats` (time, place, heading, `Move`, face, blend, lift)
  instead of an actor's autopilot. The sword blow lands 0.42–0.55 s into `SwordStrike`; `Severed` and `Burn` freeze the move before them.
  `Frozen(piece, at)` stops any piece's clock.
- **`Shot.Near`**: the game's near plane cuts bodies open in a close-up (you see through them); a film of close-ups sets
  0.03. It does not help when somebody walks *through* the camera: keep the extras' lanes off the camera's path,
  and check with dense stills (`ARGS="--trailer-stills-count 15"`, a to o), three a shot miss it.
- **Lights** in a piece must be `SkyMode = LightOnly`, or the sky draws a second sun.
- **Vertical** (`SIZE=1080x1920`, the default of `FILM=sevengates`): `Captions` letters by the width, wraps, and keeps the low
  22 % free for the networks' own buttons. Nothing readable in the picture may sit at 70–80 % of the height, the captions' place.
- **Captions in French** are the film's own text, burnt in; the cues call a shot's text English, so `tools/trailer.sh` renames this film's track to French.
- `--trailer-stage-timeout` is 600 s for this film: the first shot off a cold, slow drive needs minutes.
- **`Key`'s last number is a lens in millimetres**, not an angle: 22-24 holds a 20 m giant and a man in one vertical picture, 30 is a
  figure, 38 a face. A chain or a road seen along its length packs solid: put the camera so that it crosses the picture.
- **`Together(pieces)`** shows its pieces in order in one frame, so a later one reads an earlier one (`RedChain.Path` from `FilmFigure.HandAt`
  and `ChestTransform`). `Slowed(piece, pace)` gives a giant its weight. A smoothed path wants evenly spaced points.
- **Hands that hold hands**: close up, `HandClasp` is the one grip (`SlippingHands`, `HeldHands`): the grown hand from above round the child's,
  one fitted path in and out (`At(..., apart)`), so nothing crosses. Figures: `TakeHand` with the near RIGHT hand, `HandHeld` with the near left one,
  `HandSpacing` apart; `HelpUp`/`HelpedUp` start together, 0.74 m apart. On real ground give `Together` a `LevelAt`: each figure stands on its own
  floor, and a slope of 8 cm between them parted hands that met in the model viewer. Look at the hands in the filmed shot, full size.
- **Noise cells are counted in `int`** (`film_common.gdshaderinc`, `jag` in `film_rift`): in floats the compiler folds the `+1` into the sine
  hash's own sum, neighbours then disagree on their shared corner and the picture breaks (the Gate's flat cut). `round()` does not stop it.
- **`FILM=sevengates2`** (#3150) plays on leaves of its own (`LEAVES`, see `docs/trailer/sept-portes-2.md`).
- **`FilmStage`** (parts 3 to 7): one origin and bearing for a whole part, `On(x, y, z, make)` in its own metres, y above the ground *at that
  spot*; `Deck` (an altitude) gives a flat floor instead, for a bridge or a stage over water. `Cut(...)` makes a shot from bars.
- **A film's place is checked with stills before anything is framed**: overhead stills show no heights, and three of the four places first
  chosen stood against a wall, on a pier or under a cliff.
- An incremental build can leave old piece geometry in the DLL: `tools/build.sh UnitSportSwitzerland.csproj --no-incremental` before a film.

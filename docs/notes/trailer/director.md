# The trailer director (`src/Trailer/`, #706)

- **What it is**: `--trailer all|N|A-B|N,M` stages and films the shots of a film one after the
  other in the real world, with the game's own machines. A `ToolRun` row in `Core/Probes/WorldTools` (it places
  the camera itself: the spectator, freed like `ShotRunner`'s).
- **The films** (`--trailer-film`, `FILM=` in `tools/trailer.sh`): `drognens` (`DrognensScript`,
  `docs/trailer/drognens.md`, #717: the 30 s music clip at the barracks) and
  `story` (default, `StoryScript`, the script `docs/trailer/script.md`: four friends and a fondue,
  the features shown only through what they do) and `showcase` (`TrailerScript`, the storyboard
  `docs/trailer/storyboard.md`: one feature a shot). The story reuses the showcase's helpers,
  places and machine constants (`internal`, `using static`).
- **Films abroad** (#2294, `london`: `LondonScript`, `docs/trailer/london.md`): a film on another region's cube
  leaves. `tools/trailer.sh` runs `FILM=london` under `--frame earth` on `LEAVES` (default the London playtest's
  `E:/UnitSportSwitzerland/ontario/london`, `CHUNKS` its empty `terrain_chunks` beside a `cube_global` junction),
  `--sun real --weather clear`. Spots stay LV95 notation (`WorldOrigin.ToWorld` goes through ECEF), made from a
  latitude and longitude by `Spot.Geo` (the rigorous `SwissGeodesy`, as `--at lat,lon`) and moved in metres on the
  ground by `Spot.Ahead(trueBearing, m)`: at London LV95's grid is 1.7 of its metres a ground metre and its north
  far from true, so `Toward` is wrong there. `Shot.TrueNorth`: the shot's bearings are from true north already
  (`TrueNorthOf` leaves them). Hours: `Shot.Hour` is the world (Swiss) clock; the script turns Toronto's wall hours
  into it (`ClockZone.Of(CivilZone.Toronto).ToSwiss`). The film runs 44 of the song's bars (`Song with { End }`),
  the cut fading it out.
- **One shot** (`TrailerDirector`): `Next` (style through the chat's `/style`, the sea state, the
  traffic count, the clock held at the shot's hour, `Traffic.Forget()`, the origin moved to the place
  with `OriginShifter.ShiftTo`) → `Stage` (the camera at its first key until
  `ChunkManager.CompleteNear` 3 rings has held 3 s: every tile at the detail it is wanted at, with
  its roads, buildings and collision. `SettledNear`, some mesh on every tile, let shots start on the
  coarse ground still waiting for its fine build. A world only drawn for 45 s is filmed as it is,
  with a warning; 150 s at most) → `Place` (the actors: road, body, mount, launch; 60 s at most; a
  prop item is set with its lowest point on the floor, a path's or a road's collision included) →
  `Preroll` (the actors move for `Shot.Preroll` s, the camera already on its first key) → `Roll`
  (the keys for the shot's length, the captions on top) → the next shot.
- **A song per film** (`Song` is a record, `Shot.Song`; the cut is checked against the film's): `VoxelRevolution` for
  the trailers, `IGotAStick` for the clip (121 BPM, first downbeat 0.322 s, 15 bars to 30.07 s);
  `tools/trailer.sh` fetches the film's own.
- **Film sets** (`Shot.Set`, `SetAt`): a room the director builds (the dormitory, `DormSet`, after
  the army's photo of room 61-405), put 400 m under the sea under the place it stands for and lit by
  its own lamps. Camera points `Pt.Set`, actors `Cast.InSet` (put inside with `EnterInterior`, so
  nothing measures them against the terrain), props `Prop.InSet` (items rest on what is under them:
  the table), `Prop.Seated` (a character sitting, the passengers' `SeatedFigure`), `Cast.Use` (the
  held item used on cue: a drink at the mouth). `MeshScratch.Build` bakes a half turn, so a set's
  meshes are turned back (`Unturn`) to match its lights, collision and points; the roll logs where
  the camera starts in the set's metres.
- **Night**: the game's night leaves olive and dark machines black on black tarmac, a directional
  light barely lifts them (the terrain's shaders keep their night); `Shot.Moon` adds a soft blue one
  anyway. A race was moved to first light instead.
- **Time**: shots run from a bar line of the song (`Song.Bar(k)`: 123 BPM, first downbeat 0.186 s);
  a recorded shot has `round(End·fps) − round(Start·fps)` frames, so cuts never drift off the bars.
- **Actors** (`Actor`, a `Cast` each): a `FootPlayer` with `Npc = true` (no camera, anchors its own
  ground and collision) unless it walks (an NPC on foot only stands). `Drive.Road` = the race
  `AutoPilot` on a `RaceRoute` built from the spot toward `Toward` (`RouteBook`, shared by name);
  `Drive.Follow` = pure pursuit at `Speed` (trucks and buses have no autopilot); `Drive.Controls` =
  a `RideInput` script; `Drive.Fly` = `DebugLaunch` at the spot's height, then `FootPlayer.FlyControls`
  (scripted flight, several craft at once); `Drive.Walk` = `WalkControls`. Boats get in on a dry
  `Board` spot, then `PlaceBoat` on the water. `Dance`, `Item` (held), `Doors` (the freighter's
  ramp is bit 3), `Trailer`, `Lights`, `Seed` (looks). `StopAt` stops a `Follow` driver at an arc
  (3 m/s² of braking).
- **Scripted buses** (`Shot.Coaches`, a `Coach` each, #2294; `TrailerDirector.Coaches.cs`): the bus lines' own 12 m
  model (`TransitVehicleModels`, a livery), its signs set (line, headsign, colours), moved by the director from the go
  along the straight line `From` to `To` on the ground at `Speed`, braking at 1.2 m/s² to stand at `StopAt` m, then
  kneeling and opening its doors. No collision. For a bus in frame: the traffic spawns its buses 300 m out (cars 180 m),
  so ambient traffic leaves a short street shot empty. Under `--frame earth` the race routes (`Drive.Road`/`Follow`)
  find no roads (`RouteBook` reads the flat world's source): cars there drive on `Drive.Controls`.
- **Characters** (`Character`: a name, a chat colour, an `Appearance` and the clothes worn): a
  `Cast.Who` has the same face and clothes in every shot. `FromDoor` puts one on the step of the
  front door nearest its spot, the door opened (`InteriorManager.OpenDoorForCamera`). `Aboard` puts
  one on another actor's machine at `Deck` (its frame) once that one is under way, launched with
  its velocity (the steamer's deck, the freighter's hold).
- **Camera** (`ShotCamera`, in `src/Cinema` with the keys since #2622: every build has it, the story's cutscenes use it): keys of eye + look, each a world `Spot` (height above the surface, or
  `Spot.Alt`), a point in an actor's travel frame (`Pt.On(actor, right, up, back)`), a point on a
  shot's road at an arc (`Pt.Road`), the driver's seat (`Pt.Cockpit`: the rig's `EyeFrame` as the
  cockpit camera has it; with `Cast.FirstPerson` the car draws its cockpit; 0.7 m behind the eye
  shows the wheel, dash and hands), or for a look a compass direction (`Pt.Dir`). A cubic through the keys with Catmull-Rom slopes per second (the
  move keeps its speed through every key), the lens eased per key (full-frame mm, 24 mm film height),
  `Smooth` damping, `Shake` (slow sines, not jitter), never under the surface. `KeysFrom` lets
  several shots carry one move on (the three style shots).
- **On top** (`Captions`, the one layer left): `Captions` (low line or middle title), `Chat`
  (the friends' group chat bottom left, names in their colours, typed in; a null `Who` is a
  system line), `Bubbles` (below), `Supers` (place and hour, top left), `Photo` (at that second a view is rendered once
  with `PhotoCapture`: the film's camera, or `PhotoFrom`'s key, a photographer's of its own; a
  white flash, then a polaroid settling on screen, the title under it and a low line over it), fades.
- **Speech bubbles** (`Shot.Bubbles`, #862: the films' dialogue, in place of `Chat`, which still
  works): `new Bubble(T, actorIndex, "Text", BubbleShape.Say|Shout|Whisper|Think)`, optional
  `Seconds` (default: long enough to type and read, `BubbleGeometry.ReadingTime`, never past the
  shot), `At` (a point of the frame, 0..1, for a voice off; the actor index is then ignored),
  `Colour` (a tint washed into the white; default the actor's `Character.Colour`), `Id`
  (subtitles). The tail ends on the actor's `FootPlayer.HeadTop`, projected through the film's
  camera every frame (behind the camera: mirrored under the frame); the bubble is kept on screen,
  leans away from the near edge, sits against the top with a shorter tail, beside or under the
  head when there is no room over it; bubbles never overlap (`BubbleLayout`: a later one climbs
  over an earlier one, else goes beside or under it, never over a speaker's head), and one pushed
  far from its speaker goes under the others (its long tail too). Comic look (`Ui/Bubbles/SpeechBubble`):
  white body, black ink twice as wide as it shows (the fills cover its inner half and the joint
  of tail and body), a soft offset shadow, capitals in the system's comic face (Comic Sans MS on
  macOS and Windows, Comic Neue where installed; a plain bold elsewhere), a shout spiky with a
  zigzag tail and 18 % larger, a whisper dashed and in small letters, a thought a cloud with three
  circles to the head (none for a thinker off the frame). Lettering 3.2 % of the frame's height;
  typed in at 32 letters a second (45 shouted, 24 whispered), a pop from 60 % through 108 % in
  0.3 s from the tail's root, faded out over 0.2 s unless it lasts to the cut. Demo and check:
  `FILM=bubbles tools/trailer.sh stills` (`BubbleDemoScript`, the four friends on the Gornergrat,
  every shape at once, then speakers at both edges and a voice off; not a film to show).
- **Subtitles** (#862): every English line (caption text and sub, bubble, chat line) has an id,
  its `Id` or else the slug of its English (`SubtitleTrack.Slug`: "Who stole the fondue?!" →
  `who-stole-the-fondue`, at most 48 letters): retiming or moving a line keeps it, rewording the
  English makes a new line (its translations then show as missing, never silently stale). Supers
  (place names and hours) are not subtitled. Each filmed shot gets `shotNN.cues.json` beside its
  MP4 (`{"shot", "fps", "frames", "cues": [{"id", "kind", "en", "from", "to"}]}`, frames from the
  shot's first, `to` excluded), so a cut of shots from several versions adds them up frame-exactly.
  Translations: `docs/trailer/<film>.subtitles.json`, `{"id": {"en": "...", "fr": "...", "de": "...",
  "it": "...", "rm": "..."}}` (`rm` Rumantsch Grischun); `tools/trailer.sh lines` adds the film's
  lines to it (translations kept, reworded and unused ids listed). `tools/trailer.sh cut` (and
  `render`) runs Godot headless (`--trailer-subtitles DIR`) to write `<film>.<lang>.srt` into
  the version folder for English and every language the file has (a missing translation is the
  English, with a warning), lines on together merged into one subtitle each stretch (`mov_text`
  cannot overlap; two speakers each on a dashed line), then muxes them into `trailer.mp4` and
  `trailer_share.mp4` (`-c:s mov_text`, `language=eng|fra|deu|ita|roh`, `title` and
  `handler_name` = the language's own name, which players list; none on by default: the bubbles are
  burnt in, in English). ffmpeg's mp4 muxer always enables the first track of a kind when none is
  default (QuickTime would then show English), so `subtitles_off` clears the `tkhd` enabled flag
  of the text tracks with a few lines of python3 (`ffprobe` then reads `default=0` on all five).
  With four speakers in a tight frame a late bubble can still end up over a face (every spot
  clear of heads taken): frame wider or let a line go before the next comes. A version filmed before #862 has no cues: its
  cut has no subtitles. Checked on the demo (`FILM=bubbles tools/trailer.sh render`, 12 s,
  360 frames, five tracks of 13 cues, `rm` falling back once). Check a cut: `ffprobe -v error -show_entries stream=index,codec_name:stream_tags=language,title trailer.mp4`.
- **Picture**: the root renders at `--trailer-size` (1920x1080) whatever the window
  (`ContentScaleMode.Viewport`), every `CanvasLayer` but the captions hidden (walked once, then
  `NodeAdded`), `Captions` sized from the frame's height, fades as a black veil.
- **Recording** (`FrameRecorder`): with `--fixed-fps 30`, each frame is read after
  `RenderingServer.FramePostDraw` and piped raw RGBA into ffmpeg (x264, CRF 16); time in a recorded
  roll is frames written / fps, never the clock. Without `--fixed-fps` it warns: frames follow the
  wall clock. `tools/trailer.sh render` films the shots and cuts them with the song (`-ss` the first
  shot's start from `shotNN.start`, `-shortest`); `render 19,24` films those again and re-cuts
  them with the last version's others, `cut` re-cuts the newest. The 36 showcase shots take
  ~15 min on this machine, the 38 of the story ~25; either film is exactly 3810 frames, 127.000 s.
- **Takes, pinned lights, settling** (#2294): a shot `with { Take = true }` is an alternative, filmed only
  by number (`render 19`): the cut's checks and `all` leave it out and its files are `takeNN.*`, so the
  cut never picks it. `LightsAt` + `RedAt` pin the traffic lights: the head near that spot facing the
  first eye turns red `RedAt` s into the clip, every junction on that clock (the server's otherwise, so
  a light's phase in a film was chance). `--trailer-settle-rings N` (3) and `--trailer-settle-hold S`
  (3 s) make a heavy shot wait for more of the ground before it rolls. A film from the air takes `ARGS="--lift off"`:
  offline it stills the thermals and with them their white cloud puffs, flat plates from above
  (`world/air-lift`); a cast car's driver gets its looks from `Seed` (`Appearance.ForSeed`), and a
  mohawk goes through a low roof (#2917), so pick another seed.
- **Versions**: every render is a new folder, never written over: `test_output/trailer/<film>/v1`,
  `v2`, ... in the **main checkout** (`TRAILERS=` elsewhere), so a film outlives the worktree it
  was made in. Each holds `trailer.mp4`, `trailer_share.mp4` (CRF 23, to send), `<film>.<lang>.srt`,
  `shots/` (with each shot's `.start` and `.cues.json`),
  `render.log` and `version.txt` (when, the commit and whether there were local changes, which
  shots were filmed and from which version the others came, and since #924 the run's pins: Godot,
  GPU, terrain fingerprint, date, occasions, song, settings; each shot's in `shotNN.pins.json`).
  Every run plays in a fresh `user://` with the render settings and the film's own date, every
  shot's chance seeded from (film, shot): `render-pins`. `VERSION=2 tools/trailer.sh cut`
  re-cuts an older one. Stills stay scratch, in the checkout's `test_output/trailer/<film>/stills`.
- **The full-tier row** (`tools/lib/checkmap.txt`, #1861): `tools/trailer.sh stills 2,3,9`, the story film's door,
  road bike on the race autopilot and works machinery, the three shots whose every tile round the cameras is on the D:
  test region (Lausanne, Pully). Before, `2,5,12` (the showcase film's numbers, read in the story film since it became
  the default) needed 205 tiles round Bern and the Lauterbrunnen valley. No boat or airliner shot is clean on that
  region (story 4, Lavaux: 55 tiles east; 8 and 21, Geneva airport: 20-32 west; 22: 2 east of Lausanne). Stills need no
  song (the director pins its hash, `missing` is fine); `preview`, `render` and `cut` download it from incompetech.com
  into the main checkout's `test_output/trailer/`.
- **Measuring a shot's drift** (#924): `TRACKS=DIR tools/trailer.sh stills 5` dumps every actor
  and staged object each frame from the go (`--trailer-tracks`), `tools/trailer-drift.py A B`
  compares two dumps (`render-pins`).
- **Framing a shot**: `tools/trailer.sh stills 5` (first, middle, last frame) with `LOG=1`
  (`--trailer-log`): every actor's LV95, speed and arc twice a second, and each road dumped every
  5 m to `test_output/trailer/routes/shotNN_<road>.csv`, to put a camera where a car will be.
- **Placing a shot**: `--trailer-scout "E,N,H;E,N,H"` takes a still straight down from H m over each
  spot, north up, 24 mm (so H/1080 m a pixel at 1920x1080): put an LV95 grid over it to read off a
  street's axis, a shore, a castle, a runway end. `--trailer-log` then times the actors.
- **The cut** is checked at start (`CutProblems`): shot numbers ascending, each shot starting on the
  bar the one before ends, the last ending with the song; a problem fails the run's RESULT.
- **Real terrain only** (#882): every scene shows real tiles, never the generated fill. Before the
  first shot the run logs `[trailer] real tiles: N` and stops (`RESULT: FAILED`, exit 3) with none
  (the terrain drive unmounted: runs fell back to the generated world for hours). Then each shot
  (`FilmCoverage`, tier 0 `FilmCoverageTests`): every tile within 5 km of each camera key's eye and
  of each actor, craft, sighting and herd spot (8 km for an eye over 2,200 m, its height read from the
  manifest's tile tops) must be one the manifest lists, unless it is abroad (the embedded country map,
  `CountryData.Covered`, has no swissALTI3D tile there: Italy, France, the French half of Lake
  Geneva): nothing to build it from, so it is allowed and only counted in the log (decided
  2026-10-19); a shot that fails is reported with its tiles
  and fails the run, and all of them go to `test_output/trailer/<film>/missing_tiles.txt` (`E-N` a
  line, for `MapSetup --tiles-file`). `--trailer-allow-generated` films it anyway (tests, the
  fixture demo). Sets are skipped (far under the ground). Under `--frame earth` (the world hands the director
  its leaf store, `TrailerDirector.Leaves`) the check is on leaves (`CheckLeaves`, `FilmCoverage.MissingLeaves`):
  every leaf within `RegionRadius` (1.5 km) of an eye or actor must be built; a region is a box of a few km, so
  its generated fill may show on the horizon (#2294). No real leaf at all stops the run as no tile does.
- **The film kit** (#882, `film-kit` note): scripted jumps, fights, hats, swimmers, saucer actors and
  UFO props (crashed, landed, the mothership) with real beams, walking down a ramp, beamable props,
  parked vehicles, placed looks, built pieces, item cues (fishing lines), the game's screens on cue,
  occasions per shot.
- **The song** is not committed: `tools/trailer.sh` downloads it from incompetech.com (CC BY 4.0,
  credited on the end card, `Song.Credit`).
- **Staging gotchas** (each cost a stills pass):
  - An autopilot put down mid-route must be seeded (`D.Near = IndexAt(arc)`): it searches forward
    from the start and, on a zigzag like the Tremola, locks onto the leg metres away and drives that.
  - The race pilot launches motorbikes at walking pace (wheelie, low profile); bikes use
    `Drive.Follow`, which banks a two-wheeler (`tan φ = v²κ/g`) and slows for bends itself.
  - A pigeon on the ground (and one launched from there) takes off only on a flap (`Up`), not on the stick.
  - A boat is mounted on dry ground (`Board`) and then `PlaceBoat`ed: its spot must be water
    (`WaterField.TryLevelAt`), or it waits forever; the steamer floats at 1.6 m (`Draught`).
  - A flyer whose spot is over water swims there and can never mount (`SetRide` wants the floor):
    give it a dry `Board` spot, where it mounts before it is launched at its spot (the AN-124 off Nyon).
  - A shot framed on the generated fill moves once real tiles are built there: Nyon's jetty camera
    stood in a slope and lost the AN-124 behind trees; check stills after a region download.
  - Skis are gravity only and carving is their brake: face them down the real fall line (try
    several headings with `--trailer-log`), keep the steer small.
  - A road route's direction is the road's, not `Toward`'s: read it off the route dump before
    giving an actor a negative arc.
  - A swimmer is `Cast.Swim` (a walker put in the water from a dry `Board`; it strokes with its
    `Walk`), in water deeper than ~1.5 m: shallower, the game ends the swim and it wades.
  - A fixed camera beside a road sees whatever stands there (barns, bridge parapets): put it on the
    road, or high, or check it in a still.
  - Every actor runs under the one local peer, and a figure's look is found by its rider index
    (`Appearance.For`): left alone, every figure wore the same face. An NPC actor is named as a race
    entrant of owner 0 (`npc_0_<n>`, an index of its own) and its look registered there; a walker
    registers its own (one walker a shot keeps its look).
  - An NPC body on foot only falls and stands: it never boards a deck (Léa stood in the lake under
    the steamer). An actor `Aboard` is a walking body, and it and its machine ignore each other's
    bodies: the hull shoving a body put down inside it is a crash, and the steamer and the freighter
    were wrecked by their own passengers.
  - The steamer is real: 3 km/h after 10 s, 90 % of its speed after 71 s. A short pre-roll leaves it
    standing; it reads as at anchor from afar.
  - A walker out of a door on a slope vaults the bank in front of the step: stand it there instead.
  - The director's warnings (an actor left out, placing timed out) go to stderr; `stills` now
    tees both into `stills.log`.
  - A still from a run whose log has `ERROR: timeout waiting for fence` (Metal GPU timeouts: too many
    Godot instances at once) can show garbage geometry (the "giant broken shapes over Riddes", #881):
    take it again with the machine quieter. `tools/trailer.sh stills` and `preview` run at
    `--fixed-fps 30` like `render`, so a slow frame no longer skips film time.

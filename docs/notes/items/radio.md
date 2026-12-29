# Radio: a thrown world item that plays CDs everyone hears in time (#104)

- **The first world item.** `ItemId.Radio` with `ItemUse.Throw`: Use opens its panel in the hand,
  Aim + hold Use winds up a throw (`ThrowAim`, the `throw-drop` note; Q drops it at your feet) and it
  leaves the inventory. It lives on
  as a `RadioBody` (`RigidBody3D`) under `World/Radios`, spawned for everyone by `RadioManager`
  through `World/RadioSpawner` — the `VehicleManager` pattern: offline `AddChild`, online
  request/grant RPCs (`RequestThrow`, `RequestPickUp`, `RequestPlay`, `RequestStop`).
- **Who simulates what.** The thrower is the authority over the fall (`Sync` synchronizer: position,
  rotation, `Settled`); once at rest (`Sleeping`, 1 s still, or 8 s) it freezes and the sync drops
  to 0.5 Hz. Every other peer keeps the body frozen in kinematic mode and is moved by the sync.
  The dedicated server never simulates (no ground): a radio whose thrower left is re-spawned by
  `ForgetOwner` server-owned and `Settled`. The **server** owns what plays (`State` synchronizer,
  authority 1: `CdId`, `StartedAt`, `Playing`, on-change and with the spawn for late joiners).
- **Tap on, tap off; hold for the panel (#725).** `RadioTap`: E on the pointed radio, or Use on the
  one in the hand (Aim + Use still throws), is timed from the press; up before `HoldTime` (0.35 s)
  it is a tap and switches the radio on or off, still down then it opens `RadioUi`. Looking away or
  changing slot cancels it. A tap clacks (`SfxSynth.Clack`, local), the world radio hops
  (`RadioBody.Poke`), and switching on toasts "♪ title". Off -> on plays the CD it had (the world
  radio's `CdId`; for the held one `RadioPlay.Off`, "cd;0;len;mode;off", which `Decode` reads as
  silence and `DecodeAny` as the CD to put back), else the first in play order. Pad: the same
  buttons. VR: poke the red key with a controller tip (`XrHands.PokeRadio`, `RadioBody.KeyPosition`);
  the grip still opens the panel. The prompt reads "Radio on / off · hold: open it", then
  "Keep holding". `--radiopanelcheck` taps on, off (CD kept), on, off, then holds to open.
- **It stays on the last song (#732).** A world radio keeps its `CdId` when stopped or run out;
  picking it up carries that CD switched off (`RadioBody.CarriedData`, `RadioPlay.Off`), throwing a
  switched-off one keeps it in the thrown radio (silent), and the panel's Play with nothing on plays
  that CD (`RadioUi.LastCd`) before falling back to the first of the list. `--radiopanelcheck` checks it.
- **Heavy (#725):** throws at `ThrowAim.HeftOf` 0.55 of the speed, 7 kg, low bounce (`throw-drop`).
- **The back harness (#725):** `FootPlayer.Back.StrapMesh`, per side a closed loop (handle, padded
  shoulder, front, chest, under the arm, a tab at the radio's lower corner), a slider on each front
  run and a chest strap with a buckle; "Radio backpack" in the model viewer.
- **Pointed at, Use (click) with an empty hand takes it straight into the hand (#261, #390)**: `ItemController.TakeRadio` (the
  mesh flies to the hand, the server's pick-up as before, the stack keeps the CD/start/mode, the
  slot is selected or swapped in from the pack). **E** on the pointed radio switches it or opens `RadioUi` (#725), and only
  then (#390): a radio merely within reach but not looked at no longer takes E from the door or the
  dance, nor Use from a held tool (`core/input-conventions`). Use opens the panel on the radio in the hand, R on a car stereo (below).
- **Carried, it keeps playing (#261)**: `Inventory.RadioSlot()` (the hand's radio, else the first
  with a CD, else the first) writes `FootPlayer.HeldRadio`; one not in the hand sets the replicated
  `FootPlayer.BackItemId` (OnChange) and is drawn on the back (`FootPlayer.Back.cs`, on the posed
  chest frame, child of the body mesh, with straps), bouncing to its beat at 0.55 size. The
  changer (`RadioUi.Changer`) follows that slot too. Only one radio sounds at a time.
- **It bounces (#261)**: `RadioBody.Bounce(phase, beat, half, amount)` squashes on the beat about the
  bottom face, springs up 3 cm and rocks to alternate sides; the world radio while its speaker
  really plays, the one in the hand (figure 0.7, viewmodel 0.45) and on the back from
  `RadioBody.BeatOf(cd, startedAt, clock)`.
- **The panel is a music picker (#211), one view (#3126)**, menu look (`UiTheme`/`UiKit`, glass 0.95): 408 px
  down the right edge, full height less the 16 px gutter (inside a phone's safe area), so at 1280x720 the screen's
  middle, where the freed cursor appears, stays the world's. Layout in `RadioUi.Layout.cs`, behaviour in `RadioUi.cs`;
  what plays is only ever `RadioUi.Now` (#2126). Top to bottom: title, who hears it, Pick up (world radio), close;
  the **song card** (title, what is known of it in words or "Live station...", seek and time, previous / Play-Stop /
  next, volume, **Mix** which opens Voice and Band and says in its tooltip why it is off, and "At the end": Stop,
  Repeat, Next, Shuffle = `RadioMode`); search and **+ Song** (link, Paste, File..., Everyone / Only me, what the
  choice does), the burn's progress; All / Shared / Mine (and Stations in a car) over the list. Station: no seek, no
  "At the end". Silent: the same, Play puts the last CD back. Church: fixed volume. Passenger: transport, modes, volume
  and rows disabled with a banner; search, filters and adding work. A screen too short for it (a phone) scrolls the
  whole panel. Rows (44 px) are title, badges, length; bpm and style are in the tooltip; the playing one amber with a
  play mark; the bin on your own, its width kept on the others so badges line up. The list is rebuilt only when the
  library, the search or the filter changes, and keeps its scroll and focused row. Opens with the focus on Play / Stop
  (a passenger: the filter); `/`, Ctrl+F and pad Y go to the search; **closing** (#392,
  `core/input-conventions`): Esc / B, the key that opened it (E for a world or church radio, unless a text box has
  focus; Use from the pad for the held one, R for the car), or a click outside; a half-typed link is kept.
  Controls are Named (`play_stop`, `mode_all`, `cd_<id>`, `station_<id>`) for the checks.
- **Modes (`RadioMode`, `RadioQueue`)**: Play once / Repeat this CD / Play the list (shared by id,
  then mine by title) / Shuffle. Applied by **whoever owns the play state**: the server for a world
  radio (`RadioBody.Mode`, a 5th property on the `State` synchronizer; `RadioManager.Queue`:
  `SetMode` -> `RequestMode`, and `Ended` puts the next CD on when the 1 Hz housekeeping sees one
  run out, so up to 1 s of gap; after a personal CD "the list" goes on with shared ones), and the
  holder / driver for hand and car radios: `RadioUi.Changer` runs every frame, open or not, and
  writes the next `RadioPlay` (the mode is its optional 4th field, `cd;at;len;mode`) starting where
  the last one ended on the clock. A thrown radio starts on "once" (`RadioState` carries no mode);
  a pick-up keeps it.
- **Playback is clock-driven, not streamed.** `RadioSpeaker` (an `AudioStreamPlayer3D`, world or hand)
  fetches the Ogg once (`CdCache`, through `ChunkStreamer` as `AssetKind.Cd` — a CD is a file the
  client lacks, metered like a tile) and plays it from `ClockSync.ServerNow − StartedAt` (plus the
  output latency, so the ears hear the clock), pulling small errors away with `PitchScale` (15 ms
  deadband, 3% at most) and seeking when the heard position is off by more than 80 ms. Check runs use
  Godot's Dummy audio driver, whose clock is ~1.7 % slow: seeks alone never held `carcdcheck`'s 0.1 s. The server ends a CD when the
  replicated `Length` runs out (set with the CD: it may not know a personal CD's duration).
- **Changing CD bug (#168).** The speaker kept one Ogg path for its whole life (`_oggPath`, set on the
  first load, never cleared) and a sticky `_fetchFailed`: a new CD loaded the *old* file on the new
  CD's clock, everywhere, so "Play" looked like it did nothing. Everything loaded or fetching is now
  keyed by CD id (`RadioSpeaker.TryLoad`); `LoadedCd`/`LoadedLength` let the probe check the file.
- **Shown song vs heard song (#2126).** The panel showed one song and the radio played another
  because the *list* was wrong, not the speaker: a client's `CdLibrary` loads its own folder at
  start (before it is online) and burns what it lacks there (an exported game's default CDs, the
  chess type beat in a fresh user dir). A burn (or re-analysis) still running when the server's list
  arrived landed in that list under its *local* id, so the panel showed the local song's title and
  length for an id whose audio, fetched from the server, is another song; `Save()` then wrote the
  server's list into the client's own `library.json`, so offline the ids pointed at other local
  files for good. Now such a result goes to the client's own folder only (`CdLibrary.KeepOwn`) and
  the server's list is never touched. The radio code itself (modes, next/prev, held, thrown, the
  remote peer) showed no mismatch: `RadioUi.Showing` (what the panel shows) against the speaker's
  `LoadedCd`, `LoadedLength` and `HeardPosition`, every frame. **Check:** `tools/radiosongcheck.sh`
  (full tier: two windowed clients, ~4 min, port 7823): a row, next x3 faster than the server
  answers, previous, Repeat / Play the list / Shuffle over CDs that run out by themselves, Play once
  to silence, on a thrown radio and then picked up in the hand; the op has its own user dir with a
  song burning as it joins; the watcher judges the same radio as a remote peer.
- **Loudness.** Since #734 each radio has its own volume, shared, that sets its gain and reach (`docs/notes/items/beat-field.md`); the panel slider turns it, the slider can also scrub the song (the progress bar). Before: `RadioSpeaker`: −8 dB base, unit size 3, max 45 m (was 0 dB, 8, 120 m — it drowned
  the world), on the Music bus (the panel slider is Settings' Music volume) and muffled by walls
  and doorways (`docs/notes/audio/hearing.md`).
- **In the hand (#168).** The playing CD lives in the radio's `ItemStack.Data` as a `RadioPlay`
  (`cd;startedAt;length`): Play/Stop in the held panel rewrite it (`Inventory.SetData`), a throw
  carries it into the world (`RequestThrow` keeps it if `TrustedLength` vouches), a pick-up carries
  the world radio's back into the stack. `ItemController` copies the held stack's data to the
  replicated `FootPlayer.HeldRadio` (OnChange), and `RadioManager.UpdateHeld` hangs a `RadioSpeaker`
  ("HeldRadio", 1.1 m up) on every player holding a playing radio, the holder included. Held
  radios count for dancing too since #261 (`NearestMusic`).
- **Dancing.** `NearestMusic(pos, DanceRadius 20 m)` (a world radio or a carried one) decides whether E toggles `FootPlayer.DanceId`
  (replicated int; prompt "Dance"/"Stop dancing"). The beat is never replicated: every peer calls
  `RadioBody.BeatOf(cd, startedAt, ClockSync.ServerNow)`, so figures on every screen step on the same beat, and a
  client still downloading the CD dances in silence. See `docs/notes/avatar/dance-moves.md`.
- **Car stereo (#211):** `PlayerInput.RadioPanel` (R, keyboard only like U / P; shared with the travel picker: in a vehicle with a stereo R opens the radio and `ClientWorld` skips the picker, on foot R is the picker; F1 row, prompt
  "Radio") opens the panel on `FootPlayer.StereoOwner`: yourself at the wheel of a car/truck/bus, or
  the driver when riding along (read only: rows dimmed, "Only the driver changes the music"). A CD
  is the driver's replicated `FootPlayer.CarCd` (a `RadioPlay`, OnChange, `FootPlayer.CarCd.cs`),
  never together with `CarRadio`: picking either clears the other (U / P clear the CD too).
  `ApplyRide` clears it, `CaptureVehicle` keeps it in `VehicleState.Cd` (`"cd"`, validated by
  `RadioPlay.Decode`), so a parked car (`VehicleBody.Cd`, spawn data) plays on and getting back in
  restores it. `WebRadio.Scan` hangs a `RadioSpeaker` "CarCd" (1 m up) on every source with a CD:
  no relay, the boombox's clock-driven playback; not headless. A CD played "once" is taken out
  when it ends; a parked car plays its CD to the end, nobody advances it. A car coasts while the
  panel is open (it holds `UiFocus`, as chat does).
- **No error flood when the link drops (#211):** `ClientWorld.GetLocalNetPlayer` (behind every
  `LocalPlayer`, so `RadioManager.Players`, `WebRadio.Players`, `RadioUi`) and the per-frame
  `IsServer` checks go through `Net/NetLink`; see `docs/notes/net/netlink-dead-peer.md`.
- **Check:** `tools/carcdcheck.sh` (flat test world, port 7811): a headless driver works the panel (a
  station row, mode to "the list", CD A's row), A runs out and its changer puts on B, then it parks;
  a windowed watcher must hear A and B from the car and B from the parked car within 0.1 s.
  Its times are wall-clock (Godot caps `_Process` delta in stalls; the CDs do not stop). The watcher runs on the
  real audio driver (WASAPI, PulseAudio, CoreAudio: the Dummy mix clock runs slow on a busy PC), silent: a muted
  bus layout in its own `user://userdata_carcd_watch` from engine start, then master volume 0, and it fails if Master
  is unmuted. It needs a PC with
  processor to spare: traced frame by frame, a jump lands within 0.004 s of the clock, but a busy PC (75 % and more
  on average) leaves the sound card with nothing mixed for 0.1-0.7 s, several times in the 5 s the check asks for.
  `<godot> --path . -- --carcdcheck shots` (offline, windowed) writes `test_output/radio_car.png`,
  `radio_held.png` and `radio_world.png`. Both write the shared user dir (fixture CDs in `cds/`, a
  radio in `inventory.json`): back those up.
- **Check:** `tools/radiocheck.sh` (`CHUNKS=<dir>` in a worktree): server burns two fixture CDs of
  different lengths (`--cdfixture` twice), a headless thrower throws, plays A, dances, changes to B,
  picks up, plays A in the hand, burns and plays a personal CD (`--radiopersonal <wav>`); a windowed
  watcher must hear each in sync (0.1 s) from the right file (`LoadedLength`), and silence for the
  personal CD. Takes ~3.5 min. Read the RESULT lines.
- **Use again closes the held radio's panel** (#375, #392): the cursor comes back in the middle of
  the screen, and the click meant to close used to land on the first CD and start it (the chess type
  beat). Since #392 the panel leaves the middle free, so that click is "outside" and closes;
  the old "until the mouse moves" hack is gone. `--radiopanelcheck --world fixture` (quick tier) also
  works the panel (a row, the scrubber, the modes, filters, search, the add form) and, windowed,
  pictures each case at 1280x720.
- **Several radios at once (#813)**: the radio loudest at this machine's ears plays at its own level,
  every other music speaker ducks 12 dB under it, faded over a second. `RadioFocus` (pure,
  `RadioFocusTests`) is the rule: level at the ears = the speaker's level before the duck (`SourceDb`:
  base, its own volume, `Hearing`'s occlusion) minus the inverse-distance fall-off, heard only inside
  `MaxDistance`; the focus holds until another is 3 dB louder, so halfway between two radios does not
  flip. A radio one carries (hand or back) and the stereo of the car one sits in (`Hearing.Close`)
  always win. `Audio.MusicFocus` picks once a frame over every `RadioSpeaker` (world, carried, church)
  and `WebRadioSpeaker` (car stereo) in the tree (`IMusicSpeaker`); each adds its `DuckDb` to its
  volume. Local ears only, nothing on the wire. Loudest, not nearest: a turned-down radio next to you
  loses to a loud one across the square. Dancers still follow `RadioManager.NearestMusic`.
  **Check:** `tools/radiofocuscheck.sh` (tier full, windowed: `--radiofocuscheck --world fixture`).

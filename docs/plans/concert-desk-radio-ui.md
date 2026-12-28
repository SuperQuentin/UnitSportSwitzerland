# Concert desk and radio: simpler interfaces, song icons

Status: **approved** Dec 27 2026, phase 3 (the desk) in progress; the tracking page is built. Issue [#3126](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/3126). The design was settled with the owner on mockups on Dec 27 2026.

## Decisions

- **Desk**: seven tabs become three (Songs, Live, Setup), with a music bar that is always there.
- **Radio**: one side panel on the right with the song list always visible, in place of the player and library views. No queue.
- **Every song row**, in both, has three icons: lyrics with their version, dance tracked, lips tracked.
- **Lyrics version** is a new number, stored with the song and sent to players. It is not the voice analysis's number.

No server rule changes: who may host, cue, change songs, film or add songs stays as it is.

## What each screen holds

### Radio (`RadioUi`)

408 px wide, right edge, full height less the gutter. From top to bottom:

1. Title, who hears it, Pick up (world radio only), Close.
2. The song: title, what is known of it, time and seek, previous, Play / Stop, next, volume, Mix (opens Voice and Band).
   "At the end": Stop, Repeat, Next, Shuffle (`RadioMode` Once, Repeat, List, Shuffle, all visible instead of one button that cycles).
3. Search, + Song (link, Paste, File..., Everyone / Only me, progress).
4. Filter: All, Shared, Mine, and Stations in a car. Then the list; the bin stays on the player's own songs.

| Where | Difference |
|---|---|
| Hand | no Pick up |
| Car, driver | Stations; a live station has no seek, Mix or "At the end" |
| Car, passenger | "Only the driver changes the music."; search and + Song still work |
| Church | the volume is fixed and says so |
| Nothing playing | Play puts the last song back (`LastCd`) |

### Desk (`ConcertDeskUi`)

- **Header**: the artist and tour, who runs the show, the tabs, Close.
- **Music bar**, on every tab: previous, Play / Stop, next, the song and the one after, seek, Everyone (PA level), Only me (own volume), Mix (Voice, Band).
- **Songs**: the server's library (search, Add, + New song with "Track dance and lips" and "Add to the set") beside tonight's set. Pressing a song
  of the set opens it in place: details, Play now, Play next, up, down, remove. Shuffle and Reset (tonight's set) above.
- **Live**: Follow song / Calm / Groove / Chorus / Peak, Next section; Flames, CO2, Confetti, Sparks, Pyro; light level, Blackout; the effect on the
  big screens (a few, then all); lyric emoji; the picture on air, Record, Full screen, Auto director, Film it myself, the cameras.
- **Setup**: a list on the left, one page on the right.
- **Nobody runs the show, or someone else does**: a banner says so, "Run this show" for an admin; what the player may not use is greyed, the rest works.

Where today's controls go (none is dropped):

| Today | New place |
|---|---|
| Show: Host this set | the banner's "Run this show", Setup > The show |
| Show: New random set, Release | Setup > The show |
| Show: GO, sections, Follow song, Screen effect | Live |
| Show: Beat debug; Lights: Tap tempo | Setup > Timing |
| Music: previous, next, Stop PA, PA level, My volume | music bar, with a seek bar (today only the command `/concert song seek`) |
| Music: Restart | previous (after 5 s it restarts the song, as the server does already) |
| Music: the set, Add a CD, Shuffle, Tonight's set, New song | Songs |
| Lights: Master, Blackout, Lyric emoji | Live |
| Lights: PA mix | music bar > Mix |
| Effects | Live |
| Cameras: cards, Cut, Operate / Leave, Program view, Record, Auto | Live (a press cuts to a camera, or films it while "Film it myself" is on) |
| Cameras: Recordings (the folder) | Setup > Video out |
| Tracking: switches | Setup > Singer's moves |
| Tracking: skeleton, face, stage, strip | Songs > a song > Tracking |
| Network: Art-Net, sACN, OSC, Export patch | Setup > Lighting programs |
| Network: NDI out | Setup > Video out |
| Network: rig files and MVR-xchange | Setup > Stage rig |

The "i" marker beside each button goes: a plain name or a line under it says what it does. The command stays in the tooltip.

### Icons

| Icon | Shown | Crossed out |
|---|---|---|
| Lyrics | `CdInfo.Lyrics` is there: `v<n>`; amber with an arrow when `n` is under this build's | null: not read yet, or not possible on that server |
| Dance | `Motion.Dance` > 0 | none |
| Lips | `Motion.Lips` > 0 | none |

Crossed out is a different shape, not only a paler colour. The same facts in words are in the tooltip and in an opened song. A song that was read and leans no way (no events) counts as read.

### Tracking a song

Added Dec 27 2026, approved on the mockup. Songs tab: **Tracking** in an opened song of the set shows a page in place of the library; the set stays in sight, an arrow goes back.

- **Status**: Not tracked, Waiting its turn, Tracking (percent, step, bar), Tracked, Stopped, Failed (with the reason). While it runs the percent is also on the song's row.
- **One button**: Start tracking, then Stop while it runs, then Track again once the videos changed. Remove tracking is apart. Stopping or failing leaves the performance the song had.
- **Moves** (what a tracked song opens on; **Videos** is the other view of the page): the live picture, `MotionView` as it is today: the skeleton with its hands, the face (mouth and brows,
  all the face a track keeps), the place on the stage. Each says whether it is seen, made up or the game's own at that moment.
- **Mini timeline** under it: dance, lips and place along the song, light where a video shows it, with the share at the end of the row and the playhead. It is `MotionStrip`, made smaller.
- The picture follows the song when it is the one playing. For another song of the set a play button previews it **without sound, for this player only**, and a click on the timeline picks the moment;
  on the playing song that click does nothing, the music bar moves the song. So a performance can be judged before the show gets to it.
- Setup > Singer's moves keeps the switches (dance, lips, place, gaps) and a link to this page; the picture and the strip move here, so they are in one place.
- **Videos**: a list of up to `CdLimits.TrackInputs` (12) with add and remove, locked while it runs. After a run each says Used, or Not used and why. A video is named by its title when known, else by its link.
- Adding a video tracks all of them again, since no video is kept: a few minutes a video. The song keeps its performance until the new one is ready.
- The radio shows only the dance and lips icons.

## Corrections to the mockups, from the code

- A set holds **40** songs (`ConcertService.MaxSetSongs`), not 12: the set scrolls, and the count reads "9 songs". 12 is only the most the seed draws.
- "No lyrics" would be wrong for a song that was not read: the text is **"Lyrics not read"**.
- A camera's button also has to say when it is not on this stage or when another player films it, as its card does today.
- The music bar needs its other states: PA stopped, between two songs, outside the show's hours, an empty set, a song still on its way to this machine.
- Voice and Band need a CD with stems, and on a world radio its owner (`MayMix`): Mix says why when it is off.

## The lyrics version

- `LyricGate.Current = 1` and `LyricTimeline.Version`, stored in the CD's JSON. A timeline without one reads as 1.
- Set where a timeline is made (`CdLibrary.Scored`), kept by `Outdated`, sent as `v` in the lyrics part of `CdInfo.ToDict`.
- **What is re-read is still decided by `ConfigHash`**, unchanged. The number is for people. So it starts at 1 and this change makes no server read its library again.
- It is raised by hand when the lyric config or the gate changes. A unit test pins their fingerprint to the number and fails when one moves without the other,
  as `RpcFingerprintTests` does. The scorer's model is left out of it: it depends on the machine.
- Consequence: **every song shows v1 at first**. v2 and the amber arrow appear with the first real change to the lyrics reading.
- No protocol bump: no RPC changes, a dictionary gains a key, and a missing key reads as 1. `CdAnalysis.CurrentVersion` is not touched.

## Play next

The one new server action: `/concert song after <n | title | cd id>` puts a song straight after the one playing. It moves a song of the set, or adds one from the library.
`HeldSet.PlayNext` does the maths and the playing song does not jump. Same permission as the other song verbs, in `ServeSong`, so a bot has it too. No new RPC.

## Tracking: what the server gains

Today `/concert track` works on the song playing only, cannot be stopped, tells its progress to who asked, and forgets the links.

- **Any song of the set**: `/concert track` takes a song (`<n | title | cd id>`) before its links; without one it is the song playing, as now.
- **Stop**: `/concert track stop [song]`. A token of its own for the running job in `CdLibrary.TryTrack`, linked to the one of the shutdown; the temp folder is deleted as today. A waiting song just leaves the queue.
- **One queue**: the one of `/concert song new` (`_newSongs`), so tracking asked for either way waits its turn and shows as such.
- **Status for everyone at the desk**: song, state, percent, step and position in the queue, sent on change and to a late joiner. At most once a second.
  Whether it is a new field or RPC is settled in phase 3; if the RPC set changes, the protocol number goes up.
- **The links stay with the song**, in its JSON on the server, with what each was used for: `SongLink.Allowed` again when read, 12 at most, 300 characters each. Links only, never a video, and no path of a local file is sent to clients.
- **Why a video was left out**: `tools/video-track.py` already says it in its notes; it has to print it in a form the server reads, as the `[track]` lines.
- **Who**: starting is who may burn (`MayBurn`); stopping is who started it, the show's operator or an admin; replacing or removing a performance is the operator or an admin, as now. All checked on the server.
- Bots: nothing to do, a bot runs no show. Keyboard, pad and VR: buttons and rows of the desk, no new key.

## Phases: three PRs

Each leaves the game whole. In order, since 2 and 3 use what 1 adds.

1. **Lyrics version and song icons** (small). `LyricGate`, `LyricTypes`, `CdLibrary.Lyrics`, `CdInfo`; four drawings in `Ui/Icons`; a shared `Ui/SongBadges`.
   The icons go on today's radio library rows at once, so they can be judged in the game.
2. **Radio side panel** (medium). `RadioUi` split into what it does (kept: `Now`, `PlayCd`, `Skip`, `MayChange`...) and its layout (new, `RadioUi.Layout.cs`).
   `ShowLibrary`, `LibraryLabel` and `PlayerLabel` go, and the checks that press them follow: `RadioPanelProbe`, `RadioSongCheck`, `CarCdCheck`.
3. **Concert desk** (large). One PR for the three tabs, because a desk that is half old and half new would be worse than either. A file per tab: `ConcertDeskUi.Songs.cs`, `.Live.cs`,
   `.Setup.cs`, `.Bar.cs`, `.Track.cs` (the tracking page); commits in that order. Control names the checks look up (`song_up_2`, `master`, `record`...) are kept where the control still exists;
   `op_5` becomes film mode, then the camera. Old tab ids map to the new ones in
   `SelectTab`, so `ConcertDeskProbe`, `ConcertEmojiProbe`, `ConcertRecordProbe` and `MotionShots` change little.

## Keyboard, gamepad, touch, VR

- No new key. Desk: LB / RB (PgUp / PgDn) step the tabs as today. Radio: `/`, Ctrl+F and pad Y go to the search.
- The radio opens with the focus on Play / Stop; the desk remembers its tab. Going back from a list returns to where the focus was.
- A song of the set opens with A / Enter / a tap; up and down are buttons. Dragging is a mouse extra, never the only way.
- VR: both stay on the `XrUi` panel for the ray. Rows and buttons are at least 44 px high.
- Narrow window or phone: the desk's two columns become one with a switch (Library / Set); the radio takes the width less the gutters.
- `xr/vr-action-map` and `bots/bot-capability-map` rows are updated in the same PRs.

## Watch out

- **[#2126](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/2126)** (song shown is not the song heard) is still open, although #2128 and #2129 worked on it. This is a layout change: what is shown keeps
  coming from `RadioUi.Now` and `HeldSet.Now`, never worked out again. `RadioSongCheck` and `--concertsongcheck` have to pass before and after.
- **#3124** (concert GPU, draft) changes the camera pictures and the recorder that Live shows. Merge it first, or rebase phase 3 on it.
- The camera picture on Live costs rendering: it is live only while that tab is in front (`HoldProgram`), as the Cameras tab today.
- Rows are built when the library or the set changes, never per frame; times and labels change only when their text does.
- The radio in a car must not cover the speed and the map: check it in the game.

## Checks

| Phase | Checks |
|---|---|
| 1 | unit: an old JSON without a version, round trip, a missing or hostile `v`, the pinned fingerprint. A client sees the server's number. Icons in both states |
| 2 | `--radiopanelcheck`, the radio song and car CD checks; pictures of the six cases at 1280x720, 800x600 and 1920x1080 |
| 3 | `--concertdeskcheck` (with `newsong` and `tracking`), `--concertsongcheck`, `tools/concertsongcheck.sh`, `--concertrecordcheck`, `--concertemojicheck`; unit tests for `PlayNext`, the track command's words and the stored links; `tools/concertmotioncheck.sh` with a stand-in tracker: start, the status on a second client, stop, a song that keeps its old performance; pictures of each tab, also for a player who does not run the show |
| all | `tools/test.sh quick`; `net` for 1 and 3; the checklist of `ui/ux-guidelines`; what needs a hand, a pad or a headset goes to `tests/TO-TEST-BY-HUMAN.md` |

Notes to update: `items/radio`, `concert/concerts`, `concert/new-song`, `concert/desk-tracking`, `concert/tracked-performance`, `concert/video-track`, `concert/record`, `audio/lyric-mood`.

## Not in this

A radio queue, a change of who may do what, new effects or cameras, and re-reading the lyrics.

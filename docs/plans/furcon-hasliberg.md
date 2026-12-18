# Furcon at Hasliberg Reuti: a multi-day furry convention festival (plan, nothing built)

Status: approved plan, Dec 15 2026 (#2342); owner's answers in Decisions. Phases 1 to 7 are built on `feat/2342-furcon` (one draft PR, one commit series per phase); what phase 7b could not do is under "Phase 7b" in `docs/notes/occasions/festival-furcon.md`.

## What and why

A five-day furry convention held as a **festival** at its real site, Hasliberg Reuti (Bernese Oberland). Players arrive by the
Meiringen–Reuti cable car or the bus, stay in a hotel and a hostel, and spend the days on fursuit lounges, walks, a dance contest,
a puppet show, a dealers' den, fondue, the heated outdoor pool, a campfire and parties. Bots in suits fill the crowd.

The activities follow what a real convention held at this site does. The event is **our own**: an invented name, logo, colours
and mascot. It never uses the real convention's name, branding, website text, people or programme, and nothing in the game, the
notes or the commits names it.

- **Name: "FursPaws"**, decided by the owner (Dec 16 2026). Player text reads `FurconBrand.Name`; code ids use `furcon`, so a rename only touches that constant and the logo.
- **Theme**: a meadow at dusk. Teal and rose on cream, an edelweiss-paw logo and a plush marmot mascot (a fursuit preset). It
  deliberately avoids an autumn-gold or leaf look.
- Fursuits come from #2178 (merged, `docs/notes/avatar/fursuits.md`). This plan adds no suit geometry, only things to do in one.

## Overlap search (Dec 15 2026)

Searched `gh issue/pr list --state all` for event, occasion, concert, festival, fursuit, Hasliberg, convention and furcon. There is
no convention, Hasliberg or Reuti work. Nearby work:

- The festival framework (#1269, PR #1295) and its festivals (Christmas markets #1348, 1 August #1355, Montreux Jazz #1394,
  Fasnacht #1357 and others).
- The fursuit builder (#2178, PR #2179, merged).
- The stadium concert (PR #897), its desk (#2060, #2127) and the open concert issues #1466 (bots as spectators) and #1203 (LED wall
  shaders). The dance contest touches the same crowd and stage code as #1466, so coordinate on that issue.

`grep` finds no mention of Hasliberg, Reuti or Meiringen in `src/`, `docs/` or `tools/`: nothing at the site is hand-made today.

## The site (real coordinates)

All points come from geo.admin.ch (address search, GWR and the gazetteer). Height comes from swissALTI3D.

| Place | LV95 E / N | WGS84 lat / lon | Source / data |
|---|---|---|---|
| **Hotel** (dining room, main stage) | 2658804.5 / 1176024.4 | 46.732826 / 8.207984 | Address Engi 448a; GWR EGID 1397536, GKLAS 1211 hotel, 6 floors, 2798 m²; ground 1061 m (confirmed by the owner) |
| **Hostel** (rooms, common rooms, terrace, pool, campfire) | 2658744.3 / 1176092.0 | 46.733439 / 8.207205 | **Engi 449d**, GWR EGID 1397537, 3 floors, 647 m² (confirmed by the owner) |
| Cable-car station Reuti (top of Meiringen–Reuti, bottom of Reuti–Bidmi) | 2658897 / 1176032 | 46.732886 / 8.209195 | Didok stop "Hasliberg Reuti (Gondelbahn)"; GWR Engi 485a, GKLAS 1241, 1107 m² |
| Meiringen–Reuti line (gazetteer point) | 2658247 / 1175773.5 | 46.730618 / 8.200659 | swissNAMES3D, "Luftseilbahn" |
| Bus stop "Hasliberg Reuti, Dorf" | 2658968 / 1175969 | 46.732313 / 8.210116 | Didok; about 170 m from the hotel |
| Bus stop "Hasliberg Reuti, Gondelbahn" | 2658893 / 1176016 | | Didok, at the station |
| Village core (gazetteer "Hasliberg Reuti") | 2659126.5 / 1175877.8 | | swissNAMES3D |

The hotel stands about 90 m west of the station, across the station square, and the hostel about 90 m north-west of the hotel.
The village shop's exact building is not looked up yet: Phase 0 takes it from the OSM `shop=*` point the ground-floor shop
pipeline already reads.

**How positions are held** (`general/working-during-g2`, `flat-lv95-ratchet`):

- Code holds `GlobalPos` and uses `OffsetTo` / `HorizontalDistanceTo`, with heights from `IWorldGround`.
- Data rows store lat/lon (plus E/N only as notation), like `Interiors/Landmarks.cs`.
- No new hand-written LV95 distances and no LV95-keyed store.
- The one `FestivalSite(Name, E, N, RadiusM)` row follows the existing festival precedent. If C (G2) has already moved
  `FestivalSite` to `GlobalPos`, we follow that.

### Buildings: real ones, dressed

Both buildings exist in swissBUILDINGS3D, so we **keep the real solids** and do not model new outsides.

- **Landmark rows**: two `Landmark` rows, at a lat/lon strictly inside each footprint, turn the solids into
  `BuildingType.ConHotel` and `BuildingType.ConHostel` through `BuildingTypes.Detect`. The IKEA pattern (`terrain/ikea.md`) is a
  pure function of the tile, with no network.
- **Insides** (owner's choice): **generated rooms**, through the existing `InteriorGenerator` (rooms at `InteriorBaseY`, doors via
  `DoorSpot`), with a **convention room programme** made for these two buildings: a `ConHotel` / `ConHostel` layout recipe says which rooms
  the generator must place and how big, and a props table dresses each room. Phase 0 looks for public layout information (room counts,
  floor use, the dining room and hall sizes from public descriptions and floor plans the owners publish) and uses it to size the recipe; no
  plan is copied, only numbers. Where nothing is found, the recipe uses sizes that fit 300 people.
  - Hotel: lobby with the con desk; dining room (fondue tables); ballroom with the main stage; two lounge rooms; dealers' den
    hall; bar.
  - Hostel: dorm rooms (2-10 bunks); common room (lounge 2 option); stairs to the terrace.
- **Outside, in the world (not the interior)**:
  - The hostel terrace with the **heated outdoor pool** and the **campfire ring**, a small `FurconSite` scene placed beside the
    hostel footprint.
  - A banner arch at the hotel door and a flag ring. `FestivalOccasion` already draws 16 flag poles round a site; ours fly the
    FursPaws flag.
- If the dining room should be visible through windows, that needs `plans/interior-exterior-connection`, which is undecided. v1
  keeps the game's usual inside-is-elsewhere model.

### Getting there

- **Cable car Meiringen–Reuti**: the ropeway system builds any swissTLM3D aerial line by itself (`world/ski-lifts`). Phase 0
  checks that this line is in the tiles and that OSM `aerialway=cable_car` turns it into a two-cabin `CableCar`. Boarding is
  only at the bottom station (Meiringen), and riders get off at the top (Reuti), which is the direction we need. Riding down
  needs the existing "board at the top" gap closed or accepted (risk R5).
- **Bus**: GTFS buses run if the PostAuto line serving Reuti is in `transit_lines.json`; Phase 0 checks. The `VillageStop` POI
  flag should land on "Reuti, Dorf".
- **Spawn**: a "Travel to FursPaws" entry in the festival's Journal page, through the existing fast-travel path, plus a
  `--furcon` launch flag for checks.

## Schedule

- **Festival window**: five days, Wednesday to Sunday. The proposed rule is the fourth Wednesday of October plus 4 days
  (`10-wed#4 .. +4`), which puts 2026 at 28 Oct to 1 Nov. Whether to use those real dates is question 2.
- **Days**: `FestivalDay` rows.
  - Wed: arrival.
  - Thu: lounges, walk, dealers.
  - Fri: night walk, puppet show at prime time.
  - Sat: dealers, dance contest, end party.
  - Sun: farewell breakfast and departure.
- **Time of day**: the server's sky clock opens each programme item, as Montreux's Jazz Night and the 1 August show already do.
  A `FurconProgramme` table lists (day, from, to, activity, place). The Journal "Festival" page shows it, with a "now / next"
  line on the HUD.
- **Same dates as the real week** (owner's choice): `10-wed#4 .. +4`.
- **Halloween edition** (owner's choice): Halloween's window is `09-01..10-31`, so it runs on the con's first four days. The con
  **welcomes** it rather than hiding it: while the Halloween occasion is active at the site, the programme swaps in Halloween variants
  (`FurconProgramme` rows carry an optional `Edition = "halloween"`):
  - the night walk becomes a spooky lantern walk (jack-o'-lantern lanterns, Halloween mist);
  - the dance party on the 31st becomes a costume ball with a "spookiest suit" category in the dance contest's vote;
  - pumpkins and cobweb props in the lounges and the dining room; a pumpkin soup at dinner;
  - a Halloween con shirt variant at the dealers' den.
  Phase 0 checks how the two occasions' sky and props stack (Halloween priority 10, the festival 8).

## Activities: what exists, what is new

Legend: **Reuse** = an existing system with a new row or config. **Extend** = a small change to an existing system.
**New** = new code.

| Activity | Where | How | Kind |
|---|---|---|---|
| **Two fursuit lounges** (fans, dryers) | Hotel lounge room; hostel common room | Benches, standing fans and a hand dryer (props, rigid nodes, fan blades turned by node). Sitting in a lounge in a suit refills a new "cool" meter that a suit drains slowly outdoors in the sun or while dancing. This is not a punishment: a cool suit gives a small cosmetic sparkle and a Batzen bonus on the walk. Sitting uses the existing seat interaction | New (small): `SuitHeat` meter, lounge props |
| **Group fursuit walk to the village and photo spots** | Hotel → Reuti, Dorf → village core → viewpoint → back | A guided walk: a handler bot (the con's "walk lead") walks a route; joining it is an invite (`InviteService`, kind `FurconWalk`). Stops are new curated `PhotoSpots` rows (the station square in front of the hotel, the village core, a viewpoint above Reuti: exact spots chosen in Phase 0). The server scores a group photo by `PhotoJudge` plus suits counted in frame | Reuse invites and photo spots; New: walk route + group-photo bonus |
| **Night walk with torches and lanterns** | Same loop after dark, Friday | Reuses the 1 August lampion walk (lampion item, walk route, light). Adds a torch item (held light, flame shader of `hoehenfeuer`) | Reuse + Extend (torch item) |
| **Fursuit dance contest** | Main stage, Saturday | Contestants sign up at the stage; each gets a 45 s turn on stage under the stage lights with a track from the concert music. Dance moves are the existing beat-driven `DancePick` moves; the score is the **audience vote** (spectators press interact on a contestant's turn = cheer, one per voter per turn, server-counted) plus a small on-beat score from the server's view of the dancer's steps. Top three get a rosette cosmetic and Batzen | New: `DanceContest` game; reuse stage, lights, music, dance moves |
| **Evening dance party / end party** | Ballroom (Thu, Sat end party) | The concert stack at small scale: a DJ booth stage plan, DMX rig, crowd dancing (existing). The end party ends with the festival's `ClosingShow.Fireworks` over the station square | Reuse concert + fireworks |
| **Bar night, free cocktails** | Hotel bar | `AlcoholService.ServeDrink` with new drinks: three cocktails and three alcohol-free ones, both offered (owner's choice), alcohol-free listed first. Free = no Batzen, one per 20 min per player | Extend alcohol drinks |
| **Puppet show** (Friday prime time) | Main stage | A scripted show of puppets on the stage: a puppet booth prop, two hand puppets as rigid nodes on rods, moved by a timeline (`ShowTimeline` rows: puppet, pose, time). Voice lines are synthesised babble with subtitles. Spectators sit; watching to the end gives a stamp. Written as our own small story about the mascot. The movie studio's puppets (`movie/movie-puppets`) are a different tool and are not reused | New: `PuppetShow`, sound in the sound player |
| **Dealers' den** (two afternoons, Thu and Sat) | Hotel hall | The Christmas market stall pattern (`ChristmasRules.Layout`, Batzen buy via `FestivalService.Spend`, then `AdventureService.Grant`). Stalls: prints (a framed art item for player homes), plush, badges, the **con shirt** (a clothing item in the con colours), stickers. Stalls are run by NPC dealers **and players** (owner's choice): a player rents a free table for the afternoon (server-held, one per player, 8 tables), sets prices in Batzen for items from their own inventory or a print of their own fursuit design (its share code), and buyers pay the seller through `FestivalService.Spend` plus a server transfer | Reuse stalls; New: items (shirt, badge, print, plush), player tables |
| **Swiss meals and cheese fondue** | Hotel dining room | `FondueTable` already runs at a dining venue's table: 2-8 seats. Breakfast, lunch and dinner windows on the programme; meals are a buff (stamina) and a stamp. Fondue on Thursday evening, raclette on Saturday | Reuse fondue; Extend meal windows |
| **Heated outdoor pool** | Hostel terrace | Swimming already exists, but there is no pool. New: a pool basin (mesh) with a water volume, steam shader on the surface (shader, not mesh rebuilds), warm-water flag so swimming in it in late October does not chill. A suit in the water gets "soaked" (darker fur via a shader param once) and goes back to normal in a lounge with a dryer | New: `Pool` water volume + steam; links lounges |
| **Evening campfire** | Hostel terrace | The existing campfire (fondue runs at one) placed as a site prop; seats round it, marshmallow/cervelat on a stick (Sechseläuten's cervelat), guitar music | Reuse fire + cervelat |
| **Hiking and free time** | Hasliberg, Reuti–Bidmi gondola, Käserstatt | GPX routes and the existing POI discovery and photo spots; a con "hike of the day" card in the Journal (route + photo spot), done alone or with a party | Reuse GPX/places |
| **Player-proposed events** | Anywhere on site | A "Propose a meet" board in the lobby (and in the Journal page): title from a small list or free text (filtered like chat), place (one of the site's rooms or "here"), start time within the next 3 in-game hours. Others see it on the board and on the HUD "next" line; joining is an invite. The proposer can cancel. Server-held, capped at 6 open per site, one per player | New: `MeetBoard` on top of `InviteService` |

Batzen and the party board come from the framework as they are: stamps per activity, milestones for a crew.

## Bots (`general/new-feature-bots`, #837)

- Today, bots wear suits (one in ten), but festivals count bot acts and never pay bots or walk them to a stall. The convention
  needs bots as **the crowd**, so it adds a **`FurconBrain`**, a server-run schedule follower. At each programme item it picks
  bots (suit wearers first) and walks them through `WalkControls` intents to the item's place. It does not read `Input`.
- Each activity gets a server method a bot can call, and a row in `bots/bot-capability-map`:

| Activity | Bot behaviour | Server seam |
|---|---|---|
| Lounges | Go and sit | Seat interaction (exists) |
| Walk | Follow the lead bot | `FurconService.ServeJoinWalk(peer)`; the lead *is* a bot |
| Photo stop | Stand in a group in front | Nothing new |
| Night walk | Hold a lampion or torch | Item grant (exists) |
| Dance contest | Sign up and dance | `ServeContestSignUp(peer)`; dancing = existing bot dance |
| Dance contest, audience | Vote with a seeded preference | `ServeContestVote(peer, contestant)`; bots never decide the winner alone, see below |
| Parties | Dance in the crowd | Concert crowd (exists for NPCs) |
| Bar | Order an alcohol-free drink | `ServeDrink(peer, kind)` |
| Puppet show | Sit and watch | Nothing new |
| Dealers | Browse; no buying (no Batzen); bots never run a table | None |
| Fondue / meals | Sit at tables in dining windows | `ServeSit(peer, table)` (exists) |
| Pool | — | Bots do not enter the pool: they cannot climb out (a known gap) |
| Campfire | Sit round the fire | Nothing new |
| Meet board | Join a player's meet | `ServeJoinMeet(peer, id)`; bots never propose |

- **Fairness**: bot votes count at a weight of 0.5, and a bot never wins the contest or gets Batzen (`Award` already refuses
  bots).
- Bot counts scale with the server's bot budget. The default is 30 suited bots on site at peak.

## Keyboard, pad, VR (`general/new-action-three-devices`)

Every new interaction goes through the existing interact action. There are no new keys.

| Interaction | Keyboard | Pad | VR | Hint |
|---|---|---|---|---|
| Sit on a lounge bench or campfire seat | E | Interact (A) | Grip the seat | Existing seat hint |
| Join a walk / meet | E on the lead or board, or accept the invite | A, invite accept | Grip, or the pad through `XrPad` | `InputHints` "Join walk" |
| Dance contest sign-up | E at the stage sign-up stand | A | Grip the stand | "Sign up" |
| Dance on stage | Existing dance (beat-driven) | Existing | Whatever VR dance exists today; checked in Phase 4 | — |
| Vote / cheer | E while a contestant dances | A | Raise a controller above the head (new gesture read; to check in VR) | "Cheer" |
| Buy at a stall | E, then the stall menu | A, menu | Grip, menu panel | Existing stall hints |
| Order a drink | E at the bar | A | Grip the counter | "Order" |
| Hold a torch | Hotbar item | Hotbar | Grip | Existing held-item hints |
| Propose a meet | Board menu (form) | Menu (D-pad) | Menu panel | — |
| Pool | Swim as now | As now | As now | — |

The rows go into `xr/vr-action-map`. New menus (the programme page, meet board, contest panel) follow `ui/ux-guidelines` and the
self-review checklist, with their look from `ui/style-guide`.

## Networking and authority

- The dedicated server owns all convention state, as `FestivalService` does.
- **`FurconService`** at `World/Adventure/Festivals/Furcon` holds the programme clock, contest state, meet board, walk state and
  pool soak flags.
  - Server to client RPCs: `TellProgramme` (once per item change), `TellContest` (turns, current dancer, votes per turn), `TellMeets`
    (on change), `TellWalk` (route index).
  - Client to server: `RequestSignUp`, `RequestVote`, `RequestMeet`, `RequestCancelMeet`, `RequestJoinWalk`.
  - Each is checked on the server: place (within the stage, board or lead radius), time window, rate (one vote per turn, one
    meet per player), and text filtered and length-capped.
- **Nothing new per frame on the wire.**
  - Puppets move from a timeline played from the server's show start time (`ClockSync.SimNow`), like ropeway carriers.
  - Pool steam and fans are local.
  - Soaked fur is a replicated bool on `FootPlayer`, set by the server when it sees a player in the pool volume. It changes a
    shader param once, never the mesh.
- Lean net-check clients must accept the new RPCs on stub nodes (the #1890 lesson). Bump the protocol once for the whole feature.
- Offline play: peer 1 is the server, as for every festival.

## Phases (one draft PR per phase, Sonnet subagents per phase, commits pushed as they land)

| Phase | Content | Test tier |
|---|---|---|
| **0. Site check** (no game code) | Check the tiles hold the hotel and hostel solids, the Meiringen–Reuti line (and whether OSM makes it a `CableCar`), the bus line and the shop. Pick the inside-footprint points. Check how Halloween and the festival stack. Gather public layout information for both buildings. Write `occasions/festival-furcon` | Headless probe screenshots of the site (`test_output/`) |
| **1. Festival shell** | `FurconFestival` def (site, days, programme table, Journal page, flags with the logo), `Landmark` rows + building types, the site props (arch, flags), spawn/travel, `--furcon` flag, `--furconcheck` | Unit (`FurconProgrammeTests`, `FestivalFrameworkTests`), `tools/test.sh quick` |
| **2. Insides** | Generated hotel and hostel interiors from the con room recipes (rooms listed above) and their props tables, lounge props and `SuitHeat`, dining room tables with fondue/meals, bar + new drinks | quick + `--furconcheck` rooms + model viewer `[Showcase("Furcon")]` |
| **3. Outdoors** | Terrace, heated pool (water volume, steam, soak and dry), campfire, photo spots, walk route + night walk + torch item + the Halloween lantern walk | quick + `--swimcheck` on the pool + `tools/test.sh net` (soak replicated, walk seen on the remote peer) |
| **4. Stage** | Dance contest, puppet show, party nights with the concert rig, closing fireworks; puppet voices and fan/dryer sounds in the sound player | quick + `tools/furconnetcheck.sh` (two clients: B sees A's turn, votes counted once, puppets in step) |
| **5. Dealers and meets** | NPC stalls and items (shirt, badge, print, plush, Halloween shirt), player tables and the seller transfer, meet board | quick + net (meet appears on B, cancel, caps) |
| **6. Bots** | `FurconBrain`, server seams, capability map rows | quick + net with bots (30 on site, through the existing bot flags): bots reach places and are seen on the remote peer |
| **7. Polish** | PS1 and Realistic passes, `tests/TO-TEST-BY-HUMAN.md` (pad, VR cheer, VR torch, real-size site with 30 bots), playtest scenarios in `tests/playtests/` | full tier before ready |

Phases 2 and 3 can run in parallel; so can 4 and 5. Each phase merges before the next one that needs it.

## Risks

- **R1, impersonation**: the event copies a real convention's activities at its real site. Mitigations: our own name, logo,
  mascot, colours, puppet story and programme wording; no real names or people; the real hotel and hostel are left unnamed in
  game (they are "the hotel" and "the hostel", like shop fronts showing only a kind word). Question 1 settles whether even the
  activity list is close enough to need more distance.
- **R2, data gaps**: the hostel's GWR entry (Engi 449d versus 449) and whether the line, bus and shop are in the tiles. Phase 0
  answers this before any code.
- **R3, interiors**: generated rooms must fit a programme (ballroom with a stage, dining room for many tables). The generator may
  need a "required rooms" input it does not have today; Phase 2 starts by checking that.
- **R3b, player tables**: a seller-to-buyer Batzen transfer is new; Batzen today only comes from `Award`. It must be server-only,
  logged, and unable to create Batzen (the buyer pays, the seller gets the same amount, the festival caps apply).
- **R4, Halloween** shares the first four days: the editions above welcome it; Phase 0 checks the two occasions stack cleanly.
- **R5, the cable car** only boards at the bottom station. That is fine for arriving, but leaving by it needs "board at the top":
  a separate follow-up issue, #2341, not part of this feature.
- **R6, performance**: up to 30 suited bots plus players in one ballroom. Suits are skinned (no rebuilds), but 30 fur materials
  with paint layers need a measured frame budget (`perf-no-per-frame-allocations`); a crowd LOD may be required.
- **R7, contest fairness**: votes can be gamed by alt clients. Mitigations: one vote per peer per turn, voters must stand in the
  ballroom, and bot votes are weighted.
- **R8, alcohol**: free cocktails alongside an alcohol model. Alcohol-free drinks are the default offer, and the existing BAC
  effects apply.
- **R9, G2 (Earth frame)** may move `FestivalSite` or interiors under us: ask before touching what C rewrites
  (`general/working-during-g2`).

## Decisions (owner, Dec 15 2026)

1. Name: **FursPaws** (decided Dec 16 2026; the look is the teal / rose / cream edelweiss-paw of phase 1).
2. Dates: **the same dates** (`10-wed#4 .. +4`), with **Halloween editions** of some activities.
3. Buildings: hostel **Engi 449d** (EGID 1397537) and the hotel **Engi 448a** (EGID 1397536) confirmed.
4. The real buildings stay **unnamed** in game.
5. Cocktails: **both** alcoholic and alcohol-free.
6. Bots: about 30 suited bots at peak, half-weight votes, never winning: **yes**.
7. Dealers' den: **NPC and player** stalls.
8. Interiors: **generated rooms with props, built for this event**, sized from public layout information where it exists.
9. Cable car down: **a follow-up issue** for boarding at the top (#2341).
10. Crowd size: **16 bots by default** (decided Dec 16 2026; `--furconbotcount 30` brings the whole table).
11. Contest dancers may use the floor in front of the stage (the deck plus a 4 m apron count as the stage): **decided, kept** (Dec 16 2026).
12. Teletext as a source: **dropped**, not part of this work.

## Still open

- The event's name, logo and theme (decision 1).

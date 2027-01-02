# Inventory and items (`src/Items/`)

Inventory data, held items and the item controller.

Index only: one line per note in `docs/notes/items/<name>.md`. Read a note only when the task
touches its topic; search with `grep -ril <word> docs/notes/items`.

## Architecture

- `inventory` — Inventory: (`src/Items/`): `Inventory` is pure data — a 6-slot hotbar plus a 27-slot pack, stacks, `Changed` —...
- `viewmodel-poses` — ViewPose enum, SetPose/PlayOneShot, aim poses, viewmodel drawn over the world (depth squeeze, own layer vs portals); use one-shots (eat, hat), GPS screen, binocular sway
- `cursor-inventory` — The panel works like Minecraft's: a carried stack on the cursor, click/right-click/shift/double-click/drag, click outside to drop on the ground, menu look (#208)...
- `wear-slots` — Ten body slots after the bag slot: Fits/ChangeWorn (a dress takes the bottom), Wear/QuickMove/click, legacy hat migration, the Wearing card (#251)
- `pixel-icons` — 16x16 item icons: grids + palette, generic fallback, held card, --iconsheet
- `shotgun-feel` — Shotgun ADS pose + bead reticle, recoil/camera punch, pump fore-end + sound, rate limit, eye-origin shots, remote jolt
- `camera-zoom` — Camera focal-length zoom (wheel while aiming), LookScale, viewfinder readout + autofocus hunt, --zoom
- `cash-account` — Money is a counter, not an item: `Inventory.Cash`, lost when knocked out, deposited at a bank counter to the server-kept account...
- `inventory-transfer` — `/transfer <from> <to>`: a whole inventory and pocket cash to another online player, through the server; your own is yours, others' an admin's (#649)
- `radio` — Radio: tap E / Use on or off, hold for the panel (`RadioTap`, #725), heavy throw; a thrown RigidBody world item (thrower simulates the fall, server owns what plays), plays in the hand too (stack data + FootPlayer.HeldRadio), RadioSpeaker keyed by CD id (the track-change bug), shown vs heard song (#2126, a client's own burn in the server's list), volume, E to dance; music-picker side panel (song card, search, + Song, filters, list; `RadioUi.Layout.cs`, modes once/repeat/list/shuffle, song badges `Ui/SongBadges` #3126), car stereo CDs (FootPlayer.CarCd, R in a vehicle); `tools/radiocheck.sh`, `tools/carcdcheck.sh`, `tools/radiosongcheck.sh`
- `beat-field` — Things near a radio move with its music (#734): per-radio shared volume sets gain and reach (RadioLoudness), BeatField sources + At(), visual-only reactions (dropped items, registered meshes, IBeatReactive parked cars, tree/prop shaders via world_music globals), panel scrubber; `tools/beatfieldcheck.sh`
- `radio-sparkles` — Beat-synced star glints on a playing radio (world, hand, back): one shared static mesh + vertex-shader particles from TIME, one draw call, instance uniforms only on change; `--sparklecheck`
- `church-radio` — The radio by the pastor rat (#370): the shipped chess type beat burnt once (`CdLibrary.RatBeatId`), `ChurchRadios` play table, rat + congregation as figures (`ChurchStage`), intro camera cuts, night club shader/lights, instant reset, players' `RatDance` moves anywhere; `--churchstagecheck`
- `polaroid` — Camera prints photos: shoots only through the viewfinder, PhotoCapture renders the eye's view (no HUD), ItemId.Photo + ItemStack.Data, develop, album, sticking, wall posters, PhotoTransfer sharing, --photocheck
- `item-net-events` — ItemEvents.Send (shot, photo flash relayed to others) and PlacedObjects (server-kept, saved flags/photos, kind factories)
- `fishing` — Rod (#493): cast/strike/reel on use/aim (all three devices), float + line as item events 9-10, 38 real species by basin, lake (by level) and water kind, Red List / closed seasons / min sizes / Constance whitefish ban, FishFight, cooking, catch book + journal Fish page; `--fishcheck`, `tools/fishcheck.sh`
- `gun-serials` — Every firearm has a serial number in `ItemStack.Data` (#2498): `Guns.IsGun` by the tables, `GunSerial` (60 random bits, `K7QM-3XPD-R94T`), minted at one choke point `Inventory.Seal`, kept through saves, drops, chests, matches; the range's zero is kept per number
- `swiss-items` — alphorn (radar for the blower, a marker for whoever hears it), fondue pot (feeds everyone within 4 m), smoke canister (hides from the radar), item events 6-8 (#478)
- `flag-plant` — Swiss flag: placement ghost (green/red, pick-up halo), raise-and-stab / pull-up strokes, replicated Plant arms, spawn thud + dirt
- `bags` — Bag slot adds pack rows (pouch/handbag/backpack/hiking +9..+36), one array with a moving Capacity, ChangeBag compacts or refuses, found in wardrobes/halls/nightstands (#208)
- `throw-drop` — Drop (Q / Ctrl+Q / pack panel), pointing outline (inverted hull overlay), E pick-up, grenade-style charged throw (arc, ring, shoulder cam, wind-up arm pose), local proxy + remote prediction, CCD + under-terrain rescue, ImpactFx, Minecraft-style floating/spinning look at rest (DropFloat); `tools/dropcheck.sh` (#206)
- `interact-outline` — What E / pad / VR grip acts on is outlined (#1286): `Interaction` = words + `Outline`, one rule `InteriorManager.Interacting` in TryInteract's order, furniture pieces built alone into a proxy, boxes for baked things, `Outranks` over items/car doors; `InteractOutlineTests`, `--outlinecheck`
- `throw-hits` — A thrown item hitting a player (#261): thrower-side path test, `ItemEventKind.Bonk` relayed by the server, non-lethal damage (floor 5), flinch on every copy, bonk + oof + dizzy tune
- `catalogue` — Item catalogue (#262): every item as tiles, tabs + search, click 1 / right 10 / shift stack, money + clear buttons; only sends chat commands, so the server checks admin
- `barracks-items` — Cards, chips, beer, Gamelle and the TAZ 90 uniform (#716): held meshes in `BarracksMeshes`, camo as `Finish.Camo`, where they are sold and found, viewer commands
- `traffic-tool` — An admin's traffic tool (#971): held, the traffic endpoints show and a ghost where Use places a generator (or a halo on one Use opens); its settings window (`TrafficGeneratorUi`); from the debug menu only
- `likes` — the strand (#3291): likes on gadgets left in the world, who counts (server only), thumbs-up emote, grouped toast and away summary, labels, the Journal's Likes tab, `tools/strandnetcheck.sh`
- `adventure/reward-gadgets` (in docs/notes/adventure/) — Bergkristall, the treasure detector (`ItemUse.Detector`), the travel flag (`PlacedKind.TravelFlag`), the bottled gust (`ItemUse.Gust`, `ItemEventKind.Gust`), the Alpine set; ItemId 400-410 (#1227)
- `adventure/alcohol` (in docs/notes/adventure/) — a drink with `ItemDef.DrinkMl` / `Abv` is logged by `ItemController` (and drinkable at full health), the Breathalyzer, the Breath test and the alcohol-free beer (ItemId 486-488), `ItemUse.Breath` (hold Use 5 s) (#1271)
- `smart-binoculars` — Held at a building's door (or inside): reads out its loot table (LootTables.BuildingTable); no aim, no zoom (#165)
- `terrain-scan` — Use with the smart binoculars sends a pulse (#3292): `TerrainScan` (pure classes from the walk's limits), `TerrainScanner` (MultiMesh marks + depth-buffer ring, built at 1 ms a frame), item event 15; `--scancheck`, `tools/scannetcheck.sh`
- `telescope` — Telescope on a tripod (#1440): `Placeables` item, one viewer at a time (`Telescopes`), `TelescopeView` zoom 100-500,000 mm (planets as discs, #1813), lock and a target menu with an info HUD (#1530), `CameraLens` frustum below 1°, the moon in the sky (`World/MoonDisc`, NASA LROC map), `--telescopecheck`, `tools/telescopecheck.sh`

- `vehicles/pallets` (in docs/notes/vehicles/) — `Pallets` (load byte, ids, fork rule), `PalletNode`, `PalletService` at World/Pallets (server-owned, session-only), `PalletCheck`, `PalletNetProbe` (#583)
- `sky-balloon` — Sky balloon tied to yourself or the player in front (#3293): server rules and consent, flight and pop, `BalloonRig` on every peer, `--ballooncheck`, `tools/balloonnetcheck.sh`
- `fass-90` — the Swiss army rifle in two versions and nine colours (18 items, `Fass90` table, one family helper, `Fass90Mesh`, muzzle reach, Aim pose, ids 554-570, no protocol bump) (#2489)
- `cardboard-box` — hide under it (PoseKind 12), the "!" when seen moving, parcel post by train, two under one box (#3294)

## Commands

- `commands` — Commands: --invcheck, --invuicheck, --econcheck, --iconsheet, tools/placedcheck.sh, --photocheck, tools/gunshotcheck.sh, tools/useanimcheck.sh, tools/radiocheck.sh, tools/carcdcheck.sh, --carcdcheck shots, --cdfixture, tools/dropcheck.sh, tools/bonkcheck.sh, --interactcheck, --churchstagecheck, --fishcheck, tools/fishcheck.sh

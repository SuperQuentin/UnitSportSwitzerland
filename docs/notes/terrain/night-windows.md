# Night windows (#3284)

Which facade windows are lit at night, and in what light. Street life (#2250), from the r7 street-look audit: Geneva Pâquis had an office block lit end to end at 21:30.

## The rule

- **Data.** Each building's use and seed reach the facade shader in the building mesh's **CUSTOM3** (not CUSTOM1: an Earth leaf's ground pattern, `LeafPattern.Into`, writes CUSTOM1 and CUSTOM2 on the same surface, and a code there read as the pattern's data showed as white speckle in every lit window) (`MeshData.Uses`, one float per vertex: `NightWindows.Code`, the use whole and the seed in the fraction). In the shader it rides in `wall_frame.w`, so it needs no new varying (the Realistic build is at 32). Filled by `BuildingMeshBuilder.Build`, `BuildProxies` and `BuildingOcclusion.SplitByCell`; a mesh without it reads 0, the old rule.
- **Use** (`NightWindows.Of`):
  - House, Apartment and Other (no register match) are homes.
  - Commercial is a shop: a shop window on the ground floor, the storeys above homes or offices by the seed. A large office look (`LargeLook.Offices`/`GlassOffices`) makes the whole building offices.
  - Industrial, Agricultural, Annex, Garage and building sites are works.
  - Civic is public.
  - A church, a castle and a typed building (brand, venue) keep their own rule.
  - Hotels and hospitals are not on the leaf: the register's class is folded into Commercial and Civic.
- **Hour.** `world_clock` (shader global): the local hour by the minute (`WorldClock.LocalHour`), and 1 on a Saturday or Sunday (`SunPath.Today`). `DayNight` writes it on change. Every peer reads the same world clock, so every peer sees the same windows lit.
- **Share** (`night_share` in `shaders/body/building.gdshaderinc`; its twin `NightWindows.Share` on the CPU, keep the two alike). It is the share lit at full night (`world_night`, from the sun as before):
  - **Homes:** rise from 15:30 to 0.70 at 19:30, fall from 21:30 to 0.12 at 1 h, a small rise round 6 h.
  - **Offices:** 0.58 by day, falling from 17:30 to 19:30, a few rooms to 21 h, then 0.03. Also a stairwell column in fourteen at 0.95 all night, a cleaners' floor in five 18:30-21:30, and the lobby at 0.25-0.45. Weekends keep 15 % of the activity.
  - **Shop windows:** 0.88 while open and until 22 h, then 0.33 (a display).
  - **Works:** 0.28 by day, 0.03 at night.
  - **Public:** offices × 0.8, at least 0.10 all night (a hospital, a home for the old).
  - Each building's hours shift by up to 3/4 h either way (its seed).
- **Lit or not.** Each window has a fixed hash salted by its building's seed (`nw_salt`); it is lit where the hash is over `night_lit_from`. The hour slides the threshold, so the same windows go out first every night. Players inside still lower it by up to 0.45 (`occupancy`).
- **Tone.** `night_tone` is applied once, at emission, over the facade's glow:
  - homes warm (`window_lit` × 0.85-1.15), one in four a cooler white, one in sixteen a television's blue;
  - offices, works and public buildings neutral white;
  - shop windows as they were.

  A festive bulb on a home's wall takes that window's tone too.

## Skyline

A city's mix at full night (`NightWindowsTests`, which prints it): 0.58 at 20 h, 0.48 at 22 h, 0.12 at 1 h, against the old rule's 0.65 all night. The far stand-ins (`ont_tower_far`) average the same share.

## Pictures

`tools/nightwindows-shots.sh <out> [paquis servette lignon nyon]`: a street view and a view 90 m up at 20, 22 and 1 h. It runs on the fixed day of screenshot runs (sunset 18 h), so all three hours are full night. Run it from a checkout without the change and from one with it.

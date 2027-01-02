# Rules for a feature that changes a building, its doors or its rooms (#3301)

## 1. Who decides a building
A new feature names its place in this order and does nothing for a building an earlier one owns.
1. Tile read: `TownBlocks.Apply` (`CachingChunkSource`) may change a solid's kind before anything sees it.
2. Doors: `BuildingFootprint.Compute` places every outside door (estate entrances, venue and unit doors, shop fronts).
3. `InteriorGenerator.Generate(tile, ...)`: a building site is `SiteOffice`; a church group is `Church`.
4. A drawn house (`HouseLayouts.For(egid)`, not for a group's type) replaces the generated plan when it validates.
5. Else `Type` Bank is set by `BuildingFootprint.IsBank` (never with a restaurant or bar inside), then the first planner
   that takes it: IKEA, bowling, cinema, arcade, industrial site, block of flats (`TryApartments`), cored plan (`TryCored`), one room.
6. Restaurants, cafés and bars take ground-floor rooms (`DiningUnits`). They own that floor: no shop ground plan and no
   staff door there (`_venueGround`).
7. `FitRooms`, `FrontWindows`, `ShopKinds`, `Furnish`, `StaffDoors` (only `Type` None or Bank).

Castles (`Castles.Match`) dress the facade only and claim no plan.

## 2. Plans are pure
Same building key, same plan on the server and every client: nothing of the plan is sent.
- A new choice uses `Core.Fnv.Unit(key + "|yoursalt")` with its own salt. Drawing from the shared `rng` moves every later draw.
- No clock, no unseeded `Random`, nothing that depends on load order.
- In the Earth frame the key is the leaf's: a hash-picked building (a bank) is another one than in the flat tiles.

## 3. Numbers
- Enums stored or sent as numbers are append only. On a merge `main`'s values keep their numbers, yours move after them.
- `InteriorLayout.CurrentVersion`: bump when a stored plan of the old code would now be wrong.
- `Handshake.Protocol`: bump when an RPC, a sent field or enum, or shared world geometry changes; then `RpcFingerprint`
  (`RpcFingerprintTests` gives the value).
- Take both numbers last, when merging `main` just before the PR goes ready: one above `main`'s, one history line each.

## 4. Doors
- Outside doors belong to door planning ([doors-planned](doors-planned.md), [doors-only-where-they-open](doors-only-where-they-open.md)).
  An interior feature never moves or adds one.
- A moved door in `--doorcheck`'s baseline is a finding to explain, not to write away with `--door-baseline write`.
- Inner locks go through `StaffDoorLock` and `InnerDoorPlan.Lock`; what opens one is made by the server (`StaffPass`,
  `StaffPuzzles`), never worked out from the plan, which every client has. The staff side always opens. A room with two ways in
  is not locked (it is a way through).

## 5. Code shape
- A new building topic: its own `InteriorGenerator.<Topic>.cs` partial and its own probe or `--<topic>check`.
- Shared files (`InteriorGenerator.cs`, `InteriorLayout.cs`, `InteriorMeshBuilder.cs`, `InteriorManager.cs`) get the
  hook line and the stored fields only. Rows for the probe and the feature go in `tools/lib/checkmap.txt`.
- Before naming a type, search for the name: an enum `GroundPlan` collided with a method `main` added meanwhile.

## 6. Judging a room
- By what is done in it: a served desk, seats, a clear way from the door. Floor fill alone does not say that.
- Look at pictures before setting a limit. A changed limit is stated in the PR with the old and the new value.

## 7. Checks
| Change | Run |
|---|---|
| any interior | `tools/test.sh quick` (picks by `tools/lib/checkmap.txt`: `--doorcheck`, `--zfightcheck`, `--shopcheck`, ...) |
| shops, banks | `--commercecheck`, `tools/shopcheck.sh` |
| restaurants, flats | `--diningcheck` |
| inner doors, locks | `tools/staffdoorcheck.sh` |
| money in a bank | `tools/bankcheck.sh` ([banks](../loot/banks.md)) |

Unit tests run through `tools/unit.sh` ([testing](../general/testing.md)). Traps met:
- A two-client check with a hard-coded spot goes stale when keys change (the bank spot, #3301): make sure the spot still has it.
- The nationwide tile set is too slow for them: the server indexes it for minutes and the clients give up. Use a subset.
- A subset needs the `_cube` leaves beside it (`<CHUNKS>_cube`), or there are no doors.

## 8. Other people's work
- Before starting and before merging, search open PRs that touch `src/Interiors` (`gh pr list`).
- Merge `main` often: #3301 was 454 commits behind within days.
- After a merge, build, then look for clashes of meaning in files that merged without a conflict: a venue newly
  found on the leaves started to take rooms of a shop ground plan that had never met one there.

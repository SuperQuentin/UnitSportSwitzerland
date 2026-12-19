# Garage buildings and their roll-up doors (#56, #139)

- **Data**: GWR GKLAS 1242 is `BuildingKind.Garage = 10` since `.bldg` v2 (same layout as v1,
  decoders take both; `NetworkChunkSource` deletes and refetches a cached `.bldg` older than v2).
  Riddes has 58. Rebuild: `--features-only --buildings <gpkg> --gwr <gwr data.sqlite>` — the GWR
  must be the canton's (`gwr_vs` for Riddes); the VD file matches 0 of 1,159 buildings and
  classifies everything Other. See `tools/gwr-classify-gklas-gkat`.
- **Facade** (`BuildingMeshBuilder`, `ps1_building.gdshader`): sheet-metal grey walls (0.66, in
  the range of the other kinds), no window grid, a painted lintel band over the door (the
  workshop-blue board with a blank light face is gone since #2422: GKLAS 1242 is mostly private
  garages and sheds, and a board with no word read as a shop's blank sign; a play shop's or a
  bank's name goes on its own plate, `Interiors.BankSigns`) and a
  0.5 m **painted stripe** under the eave (`garage_stripe`, rust red, shaded like the wall), which
  still reads as a line across the valley. Flags ride in UV2.y: 1 = sign face (unused since #2422), 2 = garage wall
  (then UV = metres along/up and UV2.x = eave height).
  **Never magenta, never a magenta/black chequer**: the first version (near-black wall, hot-pink
  neon sign, pink/black chequer band) read in game exactly like an engine's missing-texture
  pattern, and the owner took it for a bug.
- **The output is not sRGB-encoded**: a vertex colour goes through `SrgbToLinear` and is shown
  as that linear value, so a "dark grey" 0.26 renders almost black. Pick building and prop
  colours by what they render as (0.6 for a mid grey), not by their sRGB value.
- **A garage is an interior** (#139), entered through its door's portal like every other building
  (`terrain/door-portals`). The hollow bay of #56 (cut facade, a room in the building mesh,
  terrain carved under it) is gone: no facade cut, no terrain holes, the building mesh and
  collision are the plain solid again. The owner's call: "rendered like other interiors, with a
  portal door; hollow are not a great idea". `InteriorGenerator` plans it as one `RoomType.Garage`
  room whose entry is as wide and tall as the facade door (`BuildingFootprint.VehicleDoor`: garages
  and barns; `DoorHeightFor(kind, clear)` caps both at the hall's headroom so the openings match),
  with a lane from the door kept clear of furniture (`InteriorGenerator.Lane`: a garage's to 0.7 m
  short of its back wall, a barn's 9 m deep), so the prop car only fits in a double garage.
- **Roll-up door**: the facade bakes the shut slatted door in the leaf's own plane (6 cm out), which
  `ps1_building` drops at every height while the portal shows; the live one is
  `DoorLeaf.CreateRollUp`, on `DoorLink.Outside` like a barn's pair (`DoorLeaf.OnFacade`), hung from
  the lintel and squashed up into it by the shared door swing (1 s, `RollSeconds`). Never solid:
  shut, the facade is; from inside, a slatted `DoorLeaf.CreateShutter` is shown and solid while shut,
  as for a barn's pair (a shut door was a hole you walked or drove out through).
  The step is flush (a car would hit a kerb). The old client-side `GarageDoors` node is gone.
- **Opening**: on foot, E like any door. Mounted, `InteriorManager.OpenForVehicle` asks the server
  to open a garage's or barn's door the vehicle heads at (outside within 10 m and 0.6 rad of
  square, aimed at the opening: `DoorIndex.VehicleDoorAhead`; inside, any of the building's
  doorways it heads at), by travel direction, so reversing in works; each door asked at most every
  4 s. The server allows vehicle doors from 16 m (`ServerVehicleDoorReach`). A car at 40 km/h from
  12 m out gets through: plan, interior build and 0.6 s swing are done in time.
- **Tuning inside**: `GarageUi.GarageNear` is true within 8 m of a garage door, or in a built garage
  interior (`InteriorManager.LayoutAt`).
- **Generated world**: side-street houses get a flat-roofed 3.4 x 6.2 m garage in the gap beside
  them half the time (position hash, not the village RNG; yielded last per tile, so no other
  building's index moved). ~20 around spawn.
- Checks (loopback, generated world, **`--traffic 0`**: a traffic car shoved the test car 7 m
  sideways off a barn's door): server `--server --port 7839 --generated-world --admin-password
  pw139`; client `--traffic 0 --garagecheck watch --heading 0 --at 2585068.1,1114176.0`, then client
  `--traffic 0 --garagecheck drive pw139 --at 2585063.5,1114176.7 --heading 49.7` (garage
  2585_1114_52, Village 699, since #138's relief). The driver drives in, stops, gets out (car
  parked inside), back in, reverses out: `RESULT: ok`; it traces its position against the door and
  what it hits. The watcher logs the leaf and screenshots `test_output/garage_bay_entering_watch.png`
  / `garage_bay_inside_watch.png` (the inside shot aims through the door's map). `--doorkind
  Agricultural` does a barn: watch `--heading 0 --at 2584777.2,1114135.5`, drive `--at
  2584775.6,1114131.2 --heading 331.2` (barn 2584_1114_2). **Finding a door**: drive with no
  `--heading` looks for the nearest door of the kind within 1.5 km for 25 s and logs its LV95 and
  bearing (spawn near a village with `--at`; with none it lists the nearest villages). Online the
  teleport to it is undone ~0.4 s later (both clients, cause not found), so rerun with the logged
  position: driver 12 m out along the bearing, heading the bearing + 180.
  The search, its 1.5 km reach and the give-up are `Interiors.DoorSearch`, shared with
  `--interiorcheck` (#507): the give-up lists the doors of the kind that are drawn and why each
  was refused, before the villages.
  `--portaldemo` has a garage (F): open, rolling, shut, from inside.

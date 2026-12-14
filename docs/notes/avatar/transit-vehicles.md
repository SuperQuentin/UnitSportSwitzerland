# Transit vehicles (#2071)

`src/Avatar/Transit/`: the timetabled vehicles' models behind `TransitVehicleModels` (`TransitVehicle.cs` is the pinned
interface: sections, near/far, doors, signs, poles, the next-stops display).

## Buses

- `TransitBuses` builds `Bus12`, `Bus18` and `Trolleybus18` from the walkable buses: `BusMeshBuilder.Build(spec, section, 0)` of
  `HeavyCatalog`'s Citaro (CityBus) and Citaro G (ArticulatedBus). No second bus: the walls with door holes, panes, saloon,
  seats, poles and driver's place are the drivable bus's. The parts are cached per (articulated, livery, section), the
  extra and far meshes per (kind, livery, section); a vehicle is only nodes over shared meshes.
- Livery 0 is TPG (`HeavyLook.InTpg()`: white, orange-red skirt `#E2401C`, dark grey band over the windows), livery 1 the
  catalog operator's (VBZ, Bernmobil). `TransitBuses.Liveries` = 2; `Create` wraps any other number.
- Spec = the catalog's sections end to end: Bus12 `[12.135]`, Bus18 / Trolleybus18 `[9.6, 8.525]`, gangway 0 (the bellows are
  the rear section's first 0.9 m; the joint is 0.45 m into it). 2.55 x 3.12 m. Doors 3 and 2+2; `DoorsAt` from
  `HeavyLook.Doors` (Bus12 +4.92, +0.27, -4.23; Bus18 front +3.65, -1.0; rear +1.76, -2.54).
- Near model: the parts moved from the rig's origin (under the centre of mass) to the section's middle (`cg - L/2`); the
  shell painted as `HeavyRig` (`MeshScratch.Paint`, `FigureMaterial` + `CarRig.GlassMaterial`); lamps lit with one shared
  unshaded material; static wheels, instruments and steering wheel. The interior is not separated in `HeavyParts`, so it stays
  in the near model (no `AddInterior`). Door leaves: their hinge pivots, open = turned by `HeavyDoorLeaf.OpenYaw` (as `HeavyRig`).
- Signs (`AddSign`): the bus's front display, a side plate on the right behind the front door, a rear plate; amber
  `Label3D`s on black plates (`TransitBusMeshes.Extras`). The `NextStopsDisplay` hangs 2.35 m behind the front, over the aisle.
- Trolleybus: `TransitBusPoles` — bases 3.6 m behind the front (0.8 m behind the front axle), ±0.3 m, pivot 3.65 m high on
  the traction kit (2.5-7.2 m, top 3.5 m); hooks 5.4 m back. `SetPoles`'s maths turns the pole about a pivot whose -Z is the
  pole, which points forward in the section frame; the pivot therefore sits in a mount scaled z = -1, so the pole trails back
  and the tip still lands at the wire's height and lateral offset. Poles drawn to 400 m (past the far switch).
- Far model (`TransitBusMeshes.Far`): one surface, ~13 boxes, the livery's skirt, belt, window band, top band, wheels.
  `[Showcase("Vehicles", "Transit far")]` shows it alone (the viewer's camera never passes 150 m).
- Cost (measured): near Bus12 27 surfaces / 3,700 vertices + 3 labels; Bus18 37 / 5,140; Trolleybus18 39 / 5,308; plus the
  next-stops display (2 meshes, its viewport drawn once per change). Far: 1 surface / 88 vertices per section.
- Check: `--models,<dir> --modelsonly "Transit - Bus"` and `"Transit - Trolley"`, `"Transit far"`; the screen inside with
  `--modelsonly "Transit - Bus12" --modelslook 0,2.5,2.42,3 --modelsyaw 0 --modelspitch 0`.
## Trams

- **Two kinds**, `TransitTrams.Spec`/`Create`, both TPG Be 6/8, 2.30 m wide, bidirectional (a cab at each end):
  - `TramTango` (Stadler Tango): sections `[14.6, 13.8, 14.6]`, gangway 0.5 → 44.1 m, height 3.6 m (folded pantograph),
    doors `[2, 2, 2]`; pointed (plan narrows 34 %) and raked nose (`Point`, `ScreenTop`, `RakeTop` in its `Shape`).
  - `TramFlexity` (Bombardier Cityrunner / Flexity Outlook): `[11.2, 4.6, 9.4, 4.6, 11.2]`, gangway 0.25 → 42.1 m,
    height 3.5 m, doors `[2, 1, 1, 1, 2]`; rounder, less raked nose; the short sections carry no bogie.
  - `Spec.DoorsAt` comes from the same `DoorPositions` the meshes cut their holes with: doors spread evenly between the
    cab partition (or end) and the section's other end, 0.9 m clear; a short middle section's single door at its middle.
- **Authored +Z forward**, right (boarding) side at authored −X; `MeshScratch.Build` turns it to −Z / +X. Nodes placed by
  hand (door leaves, signs, pantograph, display) use node space directly: `(−x, y, −z)` of the authored point.
- **Near model** per section: one body mesh (walls as slabs with real door holes on the right, the left's doors drawn
  shut over the wall, glass `Pane`s in the second surface, nose = two `Loft`s, lower to the sill and header over the
  windscreen, with panes between; end walls with a passage; bellows on every section but the head, reaching forward over
  the gangway; roof fairings; bogies). Double-leaf plug doors: one shared leaf mesh per kind + livery, each leaf its own
  `MeshInstance3D`, open = 0.1 m out and 0.65 m aside. Pantograph: shared mesh, folded, its own node `Pantograph` on
  the roof (raise it by turning/replacing that node later). Signs: `Label3D` front and rear on the dark header (tilted
  with the rake), and right side near the head on a dark board.
- **Interior** (`AddInterior`): ceiling + light strips, two ceiling handrails with hangers, door poles (two by the
  opening, one mid-aisle), 2+1 seating in facing bays (pairs left, singles right), a lining under the windows, cab
  partition with door, desk, driver's seat at each end; `NextStopsDisplay` under the head section's ceiling just behind
  the partition, facing the passengers.
- **Far model**: ~8 boxes, one surface, livery colours.
- **Livery** 0 is TPG (white, orange-red band, black skirt, dark window band, white doors); others reuse
  `TrafficModeMeshBuilder.Liveries`. Everything is cached per (kind, section, livery); materials are one shared
  `StyleKit.Solid` body and `CarRig.GlassMaterial()`.
- **Cost (whole vehicle, Nov 2026)**: Tango near 39 draws / 5.9k vertices (interior included), far 3 draws / 184
  vertices; Flexity near 49 / 6.1k, far 5 / 280. The door leaves (2 surfaces each) are most of the near draws.
- **Check**: `--models,<dir> --modelsonly "Transit - Tram"`; `--modelslook` takes model-space points with the head's
  front at z = 0 and the tram running back along +Z (e.g. `0,1.9,6,4.5 --modelsyaw 0` looks forward down the head
  section's aisle at the display).

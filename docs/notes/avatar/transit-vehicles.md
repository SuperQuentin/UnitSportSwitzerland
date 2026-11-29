# Transit vehicles (#2071)

`src/Avatar/Transit/`: `TransitVehicle` (the node the traffic drives), `TransitVehicleModels` (factory + model viewer set
"Vehicles / Transit"), `TransitBuses`, `TransitTrams`.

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

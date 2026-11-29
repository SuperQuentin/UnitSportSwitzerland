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

# The solar home (#3123)

The solar equipment and the cutaway house of the explainer film "How does a solar home work at night?".
`src/World/Energy/`, namespace `UnitSport.World.Energy`. Models only: no power system, item, placement or network.

## Interface

- `SolarMeshes.Module() / Inverter() / Battery(charge) / Meter() / Charger()`: real-world metres, facing +Z, standing on
  their lowest point at the origin (the charger on its hanging cable).
- `SolarHouse.Build()`: table model, origin at the centre of its base, open toward +Z, 0.95 x 0.55 x about 0.75 m with its pole.
- `SolarHouse.Show(in EnergyState, time)`: every frame; the same inputs give the same picture.
- `SolarHouse.SetBattery(size)`: 0 hides the battery and its cable (a home without one), 1 in place, between them as it pops in.
- `EnergyState` and the meaning of the flows are in `EnergyFlow.cs` (pure, `EnergyFlowTests`).

## Flows

| Cable | State | Colour |
|---|---|---|
| roof to inverter | `Solar` | amber |
| inverter and battery | `ToBattery` / `FromBattery` (the bigger one) | amber toward the battery, green back, beads reversed |
| trunk to fridge, lamp, TV | `House` | the biggest source: amber sun, green battery, grey-blue grid |
| pole, meter, inverter | `Grid` in, `ToGrid` out | grey-blue in; amber with beads reversed while the surplus is sold |

A flow of 0 is a dim cable without beads. `Charge` lights the battery's bars, `Lights` the lamp and TV, `Sun` the panels' sheen.

## How it is drawn

- Cables are tubes built once, UV.x the metres along the flow; `shaders/energy_flow.gdshader` swells them into beads that
  travel by the `phase` uniform. Nothing is rebuilt.
- All cables run in one plane just off the back wall, so they never cross: keep that when moving a device.
- The living floor and the roof's front stop short of the open side, so the rooms stay visible from above.
- The house reuses the equipment builders scaled down, with a bigger `lift` (the depth of a layer on a face) so the layers stay
  over 8 mm apart at house scale (`--zfightcheck "Energy /"`).

Pictures: `--models,test_output/energy --modelsonly "Energy " --style cartoon --modelsyaw 0 --modelsfrontlight`.

using Godot;

namespace UnitSport.World.Energy;

/// <summary>
/// The power flows of a solar home at one moment (#3123), each 0..1: what <see cref="SolarHouse.Show"/> draws.
/// <paramref name="Solar"/> roof to inverter, <paramref name="ToBattery"/> and <paramref name="FromBattery"/> between inverter and battery,
/// <paramref name="House"/> inverter to lamp, fridge and TV, <paramref name="Grid"/> pole to meter to house; <paramref name="Charge"/> the
/// battery's level, <paramref name="Lights"/> the lamp and TV glow, <paramref name="Sun"/> sunlight on the panels,
/// <paramref name="ToGrid"/> the surplus sold: house to meter to pole.
/// </summary>
public readonly record struct EnergyState(
    float Solar, float ToBattery, float FromBattery, float House, float Grid, float Charge, float Lights, float Sun, float ToGrid = 0f);

/// <summary>Where the house's power comes from, which colours its trunk.</summary>
public enum PowerSource { None, Sun, Battery, Grid }

/// <summary>What the flows of <see cref="EnergyState"/> mean, without any node: unit tested.</summary>
public static class EnergyFlow
{
    public static readonly Color Amber = new(0.98f, 0.72f, 0.10f);
    public static readonly Color Green = new("3ddc74");
    public static readonly Color GridBlue = new("8fb0e0");

    /// <summary>Metres between two beads, and how fast they travel, m/s (the house's own metres).</summary>
    public const float BeadSpacing = 0.05f, BeadSpeed = 0.08f;

    /// <summary>The battery's bars.</summary>
    public const int BarCount = 5;

    private const float Idle = 0.01f;

    /// <summary>A flow this weak is drawn as an unlit cable.</summary>
    public static bool Flows(float strength) => strength > Idle;

    /// <summary>The biggest of the three sources while the house draws power; a tie goes to the sun, then the battery.</summary>
    public static PowerSource HouseSource(in EnergyState s)
    {
        if (!Flows(s.House)) return PowerSource.None;
        if (Flows(s.Solar) && s.Solar >= s.FromBattery && s.Solar >= s.Grid) return PowerSource.Sun;
        if (Flows(s.FromBattery) && s.FromBattery >= s.Grid) return PowerSource.Battery;
        return Flows(s.Grid) ? PowerSource.Grid : PowerSource.None;
    }

    public static Color ColourOf(PowerSource source) => source switch
    {
        PowerSource.Sun => Amber,
        PowerSource.Battery => Green,
        _ => GridBlue,
    };

    /// <summary>The battery line: true while it charges (amber, toward the battery), false while it feeds (green, back).</summary>
    public static bool Charging(in EnergyState s) => s.ToBattery >= s.FromBattery;

    /// <summary>The grid line: its strength, and true while the surplus goes out (amber, away from the house) rather than power comes in.</summary>
    public static (float Strength, bool Export) GridFlow(in EnergyState s) => s.ToGrid > s.Grid ? (s.ToGrid, true) : (s.Grid, false);

    /// <summary>How far the beads have moved at <paramref name="time"/> s, within one spacing: the same time, the same picture.</summary>
    public static float BeadPhase(double time) => (float)(time * BeadSpeed % BeadSpacing);

    /// <summary>The bars lit at <paramref name="charge"/> 0..1: any charge lights one.</summary>
    public static int Bars(float charge) => Mathf.Clamp(Mathf.CeilToInt(charge * BarCount - 0.05f), 0, BarCount);
}

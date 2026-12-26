using UnitSport.Player;

namespace UnitSport.Avatar;

/// <summary>A traffic model's measures about the middle of its wheelbase, from the vehicle's own data, so its box and its gaps fit what is drawn (#2746).</summary>
public sealed partial record TrafficModel
{
    public CarSpec? Car { get; } = CarCatalog.For(Kind);
    public HeavySpec? Heavy { get; } = HeavyCatalog.For(Kind);

    public float Length => Car?.Body.Length ?? Heavy!.Sections[0].Length;
    public float Width => Car?.Body.Width ?? Heavy!.Sections[0].Width;
    public float Height => Car?.Body.Height ?? Heavy!.Sections[0].Height;
    /// <summary>Half the wheelbase (m).</summary>
    public float HalfBase => Car is { } c ? (c.FrontAxle + c.RearAxle) * 0.5f : (Heavy!.Sections[0].Axles[^1].At - Heavy.Sections[0].Axles[0].At) * 0.5f;
    /// <summary>From the middle of the wheelbase to the front bumper and to the rear one (m).</summary>
    public float Front => Car is { } c ? c.Body.Length * 0.5f : Heavy!.Sections[0].Axles[0].At + HalfBase;
    public float Back => Length - Front;
}

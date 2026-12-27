using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

public enum PaintColour : byte { White, Yellow, Red }

/// <summary>What a painted line belongs to: tests and the debug view ask for one kind.</summary>
public enum PaintPart : byte
{
    ThresholdStripe, ThresholdBar, Designator, CentreLine, SideStripe, AimingPoint, Touchdown, DisplacedArrow,
    TaxiCentre, LeadOn, TaxiEdge, RunwayHold, IlsHold, TaxiHold,
    StandLead, StandStop, StandNumber, StandSafety,
}

/// <summary>
/// A painted line: a centre line and a width, square ends. Every mark is one or some of these, a figure's strokes and an aiming
/// point's bars too, so one piece of code cuts, drapes and draws all the paint.
/// </summary>
/// <param name="Of">The id of the runway or stand it belongs to; empty for the taxiways'.</param>
public sealed record PaintLine(PaintPart Part, PaintColour Colour, SitePoint[] Points, double Width, string Of = "", Provenance Provenance = Provenance.Mapped)
{
    public double Length => SiteGeometry.Length(Points);
}

public enum LightColour : byte { White, WarmWhite, Yellow, Red, Green, Blue }

public enum LightPart : byte
{
    RunwayEdge, Threshold, WingBar, RunwayEnd, RunwayCentre, Touchdown, Approach, ApproachSide, ApproachFlash, Papi,
    TaxiCentre, TaxiEdge, StopBar, RunwayGuard,
}

/// <summary>
/// An airfield light.
/// </summary>
/// <param name="Up">Its height above the ground there, m.</param>
/// <param name="Heading">The way its beam points, degrees from true north; NaN shows all round.</param>
/// <param name="Back">What shows from behind, for a light with two faces; null shows nothing there.</param>
/// <param name="Group">The stop bar or guard light it switches with, or the approach it is part of (<see cref="AirfieldPlan.Approaches"/>); -1 for none.</param>
public readonly record struct AirfieldLight(LightPart Part, LightColour Colour, SitePoint At, double Up, double Heading,
    LightColour? Back = null, int Group = -1);

/// <summary>A runway end's approach lights: they stand level with its threshold where the ground falls away.</summary>
public readonly record struct ApproachPlan(string Runway, string Designator, SitePoint Threshold);

/// <summary>A PAPI: four units in a row beside the runway, outermost first.</summary>
/// <param name="Heading">The landing's direction, degrees from true north.</param>
/// <param name="Units">Where they stand, from the outer one in.</param>
/// <param name="Settings">The angle each turns from red to white at, degrees, in the same order: the outer one is the lowest.</param>
public sealed record PapiPlan(string Runway, string Designator, double Heading, SitePoint[] Units, double[] Settings)
{
    /// <summary>The units showing white to an eye seen <paramref name="angle"/> degrees above the horizontal: 2 on the glide path.</summary>
    public int Whites(double angle)
    {
        int n = 0;
        foreach (double s in Settings) if (angle > s) n++;
        return n;
    }

    /// <summary>The same for an eye in the plan, <paramref name="up"/> metres above the units.</summary>
    public int Whites(SitePoint eye, double up)
    {
        double along = -SiteGeometry.Dot(eye - (Units[0] + Units[^1]) * 0.5, SitePoint.Dir(Heading));
        return along <= 0 ? 0 : Whites(Math.Atan2(up, along) * 180 / Math.PI);
    }
}

/// <summary>One panel of a sign.</summary>
public enum SignLook : byte
{
    /// <summary>White on red: do not pass without leave.</summary>
    Mandatory,
    /// <summary>Yellow on black: where one is.</summary>
    Location,
    /// <summary>Black on yellow: which way.</summary>
    Direction,
}

/// <param name="Text">What it says; '&lt;' '&gt;' '^' and the like are arrows (<see cref="PaintFont"/>).</param>
public readonly record struct SignPanel(SignLook Look, string Text);

/// <summary>A sign beside a taxiway, read when rolling on <paramref name="Heading"/>.</summary>
/// <param name="At">The middle of its foot.</param>
public sealed record AirfieldSign(SitePoint At, double Heading, SignPanel[] Panels, double PanelHeight, Provenance Provenance = Provenance.Inferred);

/// <summary>An apron's floodlight mast.</summary>
/// <param name="Heading">Where its lamps look, degrees from true north.</param>
public readonly record struct FloodMast(SitePoint At, double Heading, double Height);

/// <summary>A windsock on its mast.</summary>
public readonly record struct WindsockPlan(SitePoint At, bool Circle);

/// <summary>The control tower: the shaft (from the ground, or on a mapped building's roof) and the cab above it.</summary>
/// <param name="Shaft">The shaft's radius, or 0 when the mapped building carries the cab itself.</param>
/// <param name="Foot">Where the shaft begins above the building's ground, m.</param>
/// <param name="CabFloor">The controllers' floor above the building's ground, m.</param>
/// <param name="CabRadius">The cab's radius at the floor, m.</param>
/// <param name="Building">The mapped building's index in <see cref="AirportSite.Buildings"/>, -1 for one the rules put there.</param>
public sealed record TowerPlan(SitePoint At, double Heading, double Shaft, double Foot, double CabFloor, double CabRadius, int Building, Provenance Provenance);

/// <summary>The fire station: engine bays in a mapped building's wall, or a whole building where none is mapped.</summary>
/// <param name="At">The middle of the bay wall's foot.</param>
/// <param name="Heading">Out of the bays, toward the runway.</param>
/// <param name="Building">The mapped building's index, -1 for one the rules put there.</param>
public sealed record FireStationPlan(SitePoint At, double Heading, int Bays, double Width, double Depth, double Height, int Building, Provenance Provenance)
{
    /// <summary>Between the middles of two doors, m.</summary>
    public double Pitch => Math.Min(5.6, (Width - 1) / Bays);
}

/// <summary>
/// Everything on an airfield that is not pavement (#2607): made from <see cref="AirportSite"/> alone by the rules of
/// <see cref="RunwayMarkings"/>, <see cref="TaxiMarkings"/>, <see cref="ApronMarkings"/>, <see cref="AirfieldLights"/>,
/// <see cref="AirfieldSigns"/> and <see cref="AirfieldBuildings"/>. Pure and deterministic: the same on every machine.
/// </summary>
public sealed class AirfieldPlan
{
    public AirfieldRules Rules { get; init; }
    public List<PaintLine> Paint { get; } = new();
    public List<AirfieldLight> Lights { get; } = new();
    public List<ApproachPlan> Approaches { get; } = new();
    public List<PapiPlan> Papis { get; } = new();
    public List<StopBar> StopBars { get; } = new();
    public List<AirfieldSign> Signs { get; } = new();
    public List<FloodMast> Masts { get; } = new();
    public List<WindsockPlan> Windsocks { get; } = new();
    public List<TowerPlan> Towers { get; } = new();
    public List<FireStationPlan> FireStations { get; } = new();

    public static AirfieldPlan Of(AirportSite site)
    {
        var plan = new AirfieldPlan { Rules = AirfieldNorms.RulesFor(site) };
        var ground = new AirfieldGround(site);
        TaxiMarkings.Add(plan, ground);
        RunwayMarkings.Add(plan, ground);
        ApronMarkings.Add(plan, ground);
        AirfieldLights.Add(plan, ground);
        AirfieldBuildings.Add(plan, ground);
        AirfieldSigns.Add(plan, ground);
        return plan;
    }
}

/// <summary>A row of red lights across a taxiway at a runway-holding position, switched as one (<see cref="AirfieldLight.Group"/>).</summary>
/// <param name="Node">The holding position in <see cref="TaxiGraph.Nodes"/>.</param>
public readonly record struct StopBar(int Node, string Runway, SitePoint At, double Heading);

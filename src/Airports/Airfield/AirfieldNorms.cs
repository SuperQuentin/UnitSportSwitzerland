using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>Whose rules an airfield is marked, lit and signed by where they differ.</summary>
public enum AirfieldRules
{
    /// <summary>ICAO Annex 14 as Europe applies it.</summary>
    Icao,
    /// <summary>Canada (TP 312): the same markings, North American approach lights.</summary>
    Canada,
}

/// <summary>
/// The numbers of an airfield's paint and lights (#2607): ICAO Annex 14 volume I, as read from the public texts of the UK's
/// RA 3514 and RA 3515 that follow it. Metres. No airport is named here: a runway's length, width, code number and approach say it all.
/// </summary>
public static class AirfieldNorms
{
    // ---- runway paint ----

    /// <summary>From the threshold to its stripes, their length, and their width.</summary>
    public const double StripesAt = 6, StripeLength = 30, StripeWidth = 1.8;
    /// <summary>A designator's figures, the gap before them (after the stripes or the figures), and before the first centre stripe.</summary>
    public const double FigureHeight = 9, FigureWidth = 3, FigureGap = 12, LetterGap = 6;
    public const double ThresholdBar = 1.8;

    /// <summary>How many threshold stripes a runway's width takes.</summary>
    public static int ThresholdStripes(double width) => width < 20.5 ? 4 : width < 26.5 ? 6 : width < 37.5 ? 8 : width < 55 ? 12 : 16;

    /// <summary>The stripes reach to 3 m from the edge, never more than 27 m from the centre line.</summary>
    public static double StripesReach(double width) => Math.Min(width / 2 - 3, 27);

    public static double CentreLineWidth(SiteRunway r) =>
        r.Approach == RunwayApproach.Precision ? 0.9 : r.Approach == RunwayApproach.NonPrecision && r.CodeNumber >= 3 ? 0.45 : 0.3;

    /// <summary>The side stripes, outer edge on the runway's edge, never more than 30 m from the centre line.</summary>
    public static double SideStripeWidth(double width) => width >= 30 ? 0.9 : 0.45;

    /// <summary>The aiming point's two bars for a landing distance: where they begin, their length and width, and the space between them.</summary>
    public static (double At, double Length, double Width, double Space) AimingPoint(double landing, double runwayWidth)
    {
        var (at, length, width, space) = landing < 800 ? (150.0, 30.0, 4.0, 6.0)
            : landing < 1200 ? (250.0, 30.0, 6.0, 9.0)
            : landing < 2400 ? (300.0, 45.0, 6.0, 18.0)
            : (400.0, 60.0, 9.0, 18.0);
        double room = StripesReach(runwayWidth);
        if (space / 2 + width > room) { space = Math.Min(space, Math.Max(3, 2 * (room - width))); width = Math.Min(width, room - space / 2); }
        return (at, length, width, space);
    }

    /// <summary>The touchdown zone's pairs for a landing distance.</summary>
    public static int TouchdownPairs(double landing) => landing < 900 ? 1 : landing < 1200 ? 2 : landing < 1500 ? 3 : landing < 2400 ? 4 : 6;

    /// <summary>The bars of a pair's side with distance coding: three at the threshold's end, one at the last.</summary>
    public static int TouchdownBars(int index, int pairs) => Math.Clamp((pairs - index + 1) / 2, 1, 3);

    public const double TouchdownEvery = 150, TouchdownLength = 22.5, TouchdownWidth = 1.8, TouchdownSpace = 1.5, TouchdownClear = 50;

    // ---- taxiway paint ----

    public const double TaxiLine = 0.15;
    /// <summary>A lead-on line runs beside the runway's centre line this far off it, this far past the curve.</summary>
    public const double LeadOnOffset = 0.9;
    public static double LeadOnLength(int codeNumber) => codeNumber >= 3 ? 60 : 30;
    /// <summary>A holding position's lines and gaps (pattern A2), its dashes; pattern B2's two lines, and its rungs.</summary>
    public const double HoldLine = 0.3, HoldDash = 0.9, HoldLadder = 1.5, HoldRungs = 3;

    // ---- lights ----

    /// <summary>Runway edge lights stand this far outside the edge.</summary>
    public const double EdgeLightOut = 1.5;
    public static double EdgeLightEvery(SiteRunway r) => r.Approach == RunwayApproach.Visual ? 100 : 60;
    /// <summary>The last part of the runway's edge lights is yellow: 600 m or a third, whichever is less.</summary>
    public static double CautionZone(double length) => Math.Min(600, length / 3);
    /// <summary>Apart further than this, the edge rows need lights on the centre line.</summary>
    public const double CentreLightsFrom = 50;
    public const double TaxiLightEvery = 30, TaxiCurveLightEvery = 7.5, TaxiEdgeLightEvery = 60, TaxiEdgeLightOut = 1.5, StopBarEvery = 3;

    /// <summary>
    /// Whether a runway is lit for low visibility: centre line and touchdown zone lights, green taxiway centre lines and stop bars. A
    /// mapped category II/III holding position says so, else its width, where the edge rows are too far apart to steer by.
    /// </summary>
    public static bool LowVisibility(AirportSite site, SiteRunway r) =>
        r.Surface == SiteSurface.Paved && r.Approach == RunwayApproach.Precision
        && (r.Width + 2 * EdgeLightOut > CentreLightsFrom || site.Taxi.Nodes.Any(n => n.Kind == TaxiNodeKind.HoldIls && n.Runway == r.Id));

    /// <summary>The landing distance over an end: from its threshold to the far end of the pavement.</summary>
    public static double Landing(RunwayEnd from, RunwayEnd to) => from.Threshold.DistanceTo(to.At);

    /// <summary>The rules by where the airport is: the first letter of its ICAO code.</summary>
    public static AirfieldRules RulesFor(AirportSite site) =>
        site.Code.Length == 4 && site.Code[0] is 'C' or 'K' ? AirfieldRules.Canada : AirfieldRules.Icao;
}

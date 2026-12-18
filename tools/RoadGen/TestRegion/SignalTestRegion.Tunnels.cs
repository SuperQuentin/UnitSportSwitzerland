namespace UnitSport.Tools.RoadGen.TestRegion;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;

/// <summary>
/// Tunnels (#2515, the user: "add some road and rail tunnels to the test world"), each under a hill of its own (<see cref="DesignHill"/>:
/// the region's ground is flat), its approaches in cuttings: the motorway's twin tubes between the parclo and the curve into Perly
/// (<see cref="Highway"/>), a two-way road tunnel off a lit T east of the parclo (<see cref="TunnelTiles"/>), and a double-track and a
/// single-track rail tunnel on the rail row's empty east tiles. Every mouth is a place (Tab finds it).
/// </summary>
public static partial class SignalTestRegion
{
    /// <summary>Ground over a mouth's crown (m): under <see cref="RoadTunnels.MouthCover"/>, so the end is a mouth the build opens.</summary>
    public const double MouthCoverM = 1.5;

    /// <summary>The km tile the road tunnel adds: inside the highway network's block's extent (E 2910-2913, N 1316-1319), so its frame stays.</summary>
    private static readonly HashSet<(int E, int N)> TunnelTiles = [(2913, 1318)];

    // ---- the motorway tunnel ------------------------------------------------------------------------------------

    /// <summary>The motorway tunnel's hill: its ridge runs west-east across the motorway at this N.</summary>
    public const double MotorwayHillN = 1318220;
    /// <summary>The tubes' axes lie this far either side of the motorway's centre between the portals (m: 30 m apart, as mined twin tubes).</summary>
    public const double TubeHalf = 15;
    /// <summary>The carriageways part to the tubes over this much outside each portal (m).</summary>
    public const double TubeSpread = 180;

    private static DesignHill MotorwayHill() => new()
    {
        Id = "H1-motorway-tunnel", Height = 30, Crest = 80, Flank = 180,
        Ridge = [Local((ParcloE - 150, MotorwayHillN)), Local((ParcloE + 150, MotorwayHillN))],
    };

    /// <summary>A mouth's distance from its hill's ridge (m, whole): where the hill stands <see cref="MouthCoverM"/> over the bore's crown.</summary>
    private static double MouthDistance(DesignHill hill, RoadClass cls) => Math.Round(hill.DistanceAt(RoadFormat.TunnelHeight(cls) + MouthCoverM));

    /// <summary>The motorway tunnel's portals, LV95 N: south and north.</summary>
    public static (double South, double North) MotorwayPortalsN
    {
        get
        {
            double d = MouthDistance(MotorwayHill(), RoadClass.Motorway);
            return (MotorwayHillN - d, MotorwayHillN + d);
        }
    }

    /// <summary>
    /// The share of <see cref="TubeHalf"/> a carriageway takes at LV95 <paramref name="n"/> on the motorway's straight: all of it between the
    /// portals, easing to none over <see cref="TubeSpread"/> outside them.
    /// </summary>
    private static double TubeShare(double n)
    {
        var (s, nn) = MotorwayPortalsN;
        double outside = n < s ? s - n : n > nn ? n - nn : 0;
        double t = Math.Clamp(1 - outside / TubeSpread, 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>The motorway's straight is drawn every 10 m (not 50) between these LV95 N, on its 50 m points' grid: the tubes' S-curves.</summary>
    private static (double Bottom, double Top) TubeZone(double fromN)
    {
        var (s, n) = MotorwayPortalsN;
        return (fromN - 50 * Math.Ceiling((fromN - (s - TubeSpread)) / 50), fromN - 50 * Math.Floor((fromN - (n + TubeSpread)) / 50));
    }

    // ---- the road tunnel off a lit T (tile 2913_1318) and the rail tunnels (the rail row's empty tiles) ----------------

    /// <summary>The lit T south of the road tunnel (J27): a cantonal road west-east, the tunnel road north (east of the parclo, tile 2913_1318).</summary>
    public const double TunnelTeeE = 2913500, TunnelTeeN = 1318150;
    /// <summary>The road tunnel's south mouth lies this far north of the T (m): its north mouth inside <see cref="ArmReach"/>, so the T's traffic drives through.</summary>
    private const double TunnelTeeToMouth = 70;

    private static DesignHill RoadHill(double ridgeN) => new()
    {
        Id = "H2-road-tunnel", Height = 18, Crest = 10, Flank = 110,
        Ridge = [Local((TunnelTeeE - 150, ridgeN)), Local((TunnelTeeE + 150, ridgeN))],
    };

    /// <summary>The rail tunnels' hill: its ridge runs south-north at this E across the rail row's empty east tiles.</summary>
    public const double RailHillE = 2916700;
    /// <summary>The rail tunnels' lines run west-east on these N: the double track (one line), the single track. 120 m apart: a
    /// parallel rail within <see cref="Network.RailTracks.FarReach"/> (60 m) would make the double line one track of a pair.</summary>
    public const double RailDoubleN = 1324440, RailSingleN = 1324560;

    private static DesignHill RailHill() => new()
    {
        Id = "H3-rail-tunnels", Height = 25, Crest = 40, Flank = 150,
        Ridge = [Local((RailHillE, RailN - 100)), Local((RailHillE, RailN + 100))],
    };

    /// <summary>
    /// 27. Tunnels off the highway network (#2515): a two-way road tunnel (6 m road, a 152 m bore) north of a lit T on a cantonal road (J27),
    /// its north mouth within the T's traffic reach, so the region's cars drive through it; on the rail row's empty east tiles a
    /// double-track line (one line, as TLM draws an axis with no partner) and a single track through one hill. Every tile they add or
    /// fill lies inside its block's extent, so no block's frame moves and every other tile stays as it was.
    /// </summary>
    private static void Tunnels(List<DesignRoad> lines, List<Junction> junctions, List<DesignHill> hills, List<DesignPlace> places)
    {
        // ---- the road tunnel: the T's road west-east, its stem north through the hill to a dead end
        {
            const double te = TunnelTeeE, tn = TunnelTeeN, arm = 350;
            double mouth = MouthDistance(RoadHill(0), RoadClass.Road), south = tn + TunnelTeeToMouth, ridge = south + mouth, north = ridge + mouth;
            hills.Add(RoadHill(ridge));
            lines.Add(Line("TUW", "8m Strasse", "Durchgangsstrasse", "Kanton", Every50((te - arm, tn), (te, tn)), "secondary"));
            lines.Add(Line("TUE", "8m Strasse", "Durchgangsstrasse", "Kanton", Every50((te, tn), (te + arm, tn)), "secondary"));
            lines.Add(Line("TUS", "6m Strasse", "Verbindungsstrasse", "Gemeinde", Every50((te, tn), (te, south)), "tertiary"));
            lines.Add(Line("TUT", "6m Strasse", "Verbindungsstrasse", "Gemeinde", Every50((te, south), (te, north)), "tertiary", Structure: "Tunnel"));
            lines.Add(Line("TUN", "6m Strasse", "Verbindungsstrasse", "Gemeinde", Every50((te, north), (te, north + 230)), "tertiary"));
            static Dictionary<string, string?> Open() => new() { ["W"] = null, ["E"] = null, ["S"] = null, ["N"] = null };
            junctions.Add(new Junction("J27-tunnel-tee", te, tn, "a T 70 m south of a two-way road tunnel: its traffic drives through the tunnel", Open()));
            places.Add(new DesignPlace { Id = "T2-road-tunnel-south", At = Local((te, south - 30)), Note = "the two-way road tunnel's south mouth, 30 m out" });
            places.Add(new DesignPlace { Id = "T2-road-tunnel-north", At = Local((te, north + 30)), Note = "its north mouth" });
        }

        // ---- the rail tunnels: west to east across the hill, from the rail row's main line's end eastward to the area's edge
        {
            var hill = RailHill();
            hills.Add(hill);
            double mouth = MouthDistance(hill, RoadClass.Railway), w = RailHillE - mouth, e = RailHillE + mouth, e0 = 2916050, e1 = 2917950;
            foreach (var (id, n, flags) in new[] { ("RTD", RailDoubleN, RoadFlags.DoubleTrack), ("RTS", RailSingleN, RoadFlags.None) })
            {
                lines.Add(Line(id + "w", "", "", "", Every50((e0, n), (w, n)), "", Rail: flags));
                lines.Add(Line(id + "t", "", "", "", Every50((w, n), (e, n)), "", Rail: flags, Structure: "Tunnel"));
                lines.Add(Line(id + "e", "", "", "", Every50((e, n), (e1, n)), "", Rail: flags));
            }
            places.Add(new DesignPlace { Id = "T3-rail-tunnels-west", At = Local((w - 40, RailN)), Note = "the rail tunnels' west mouths, 40 m out between the lines" });
            places.Add(new DesignPlace { Id = "T3-rail-tunnels-east", At = Local((e + 40, RailN)), Note = "their east mouths" });
        }
    }

    /// <summary>A straight from a to b with a point every 50 m (the region's traffic walks its lines point by point).</summary>
    private static (double E, double N)[] Every50((double E, double N) a, (double E, double N) b)
    {
        double len = Dist(a, b);
        int n = Math.Max(1, (int)Math.Ceiling(len / 50 - 1e-9));
        return [.. Enumerable.Range(0, n + 1).Select(i => (a.E + (b.E - a.E) * i / n, a.N + (b.N - a.N) * i / n))];
    }
}

using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A solid read twice (#3249). swissBUILDINGS3D's sheets overlap, and the building stage reads every sheet whose bounds touch a batch
/// and keeps every solid with a vertex inside it, so a building on two sheets came out twice. Over the street rebuild's 1,561
/// leaves (90,592 solids) 16 solids were another solid again, at the same place to the centimetre: about 3,000 triangles
/// drawn twice, z-fighting faces, and two shells where one stands.
///
/// <para>A twin has the same EGID as a solid already kept, a plan within <see cref="PlanM2"/> m², a height within
/// <see cref="HeightM"/> m and a footprint centre within <see cref="CentreM"/> m: the same building read again. Its triangles
/// need not match: 6 of the 16 were cut a little differently on their two sheets (114 and 122 triangles, 276 and 280). Two
/// buildings of one EGID that merely look alike stand metres apart (3.8 m and 10 m in that build) and stay. Solids without an
/// EGID are left alone: nothing says two of them are one building. Of two twins the one with the fuller record stays (a year,
/// storeys, a known kind), then the one with more triangles, then the first.</para>
/// </summary>
public static class SolidTwins
{
    public const float PlanM2 = 1f, HeightM = 0.1f, CentreM = 0.5f;

    /// <summary>Drops the twins from <paramref name="buildings"/> in place, keeping their order; returns how many went.</summary>
    public static int Drop(List<Building> buildings)
    {
        // the kept solids by EGID, as their index in the list being rebuilt
        var byEgid = new Dictionary<uint, List<int>>();
        var kept = new List<Building>(buildings.Count);
        var shape = new List<(float X, float Z, float Area)>(buildings.Count);
        int dropped = 0;
        foreach (var b in buildings)
        {
            var foot = SettlementMap.Footprint(b);
            int at = -1;
            if (b.Egid != 0 && byEgid.TryGetValue(b.Egid, out var same))
                foreach (int i in same)
                    if (Twins(kept[i], shape[i], b, foot)) { at = i; break; }
            if (at >= 0)
            {
                dropped++;
                if (Better(b, kept[at])) (kept[at], shape[at]) = (b, foot);
                continue;
            }
            if (b.Egid != 0)
            {
                if (!byEgid.TryGetValue(b.Egid, out var list)) byEgid[b.Egid] = list = new List<int>();
                list.Add(kept.Count);
            }
            kept.Add(b);
            shape.Add(foot);
        }
        if (dropped > 0)
        {
            buildings.Clear();
            buildings.AddRange(kept);
        }
        return dropped;
    }

    private static bool Twins(Building a, (float X, float Z, float Area) fa, Building b, (float X, float Z, float Area) fb) =>
        MathF.Abs(fa.Area - fb.Area) <= PlanM2
        && MathF.Abs((a.MaxY - a.MinY) - (b.MaxY - b.MinY)) <= HeightM
        && (fa.X - fb.X) * (fa.X - fb.X) + (fa.Z - fb.Z) * (fa.Z - fb.Z) <= CentreM * CentreM;

    /// <summary>Whether <paramref name="b"/> should stand instead of its twin <paramref name="kept"/>.</summary>
    private static bool Better(Building b, Building kept) =>
        Fullness(b) != Fullness(kept) ? Fullness(b) > Fullness(kept) : b.TriangleCount > kept.TriangleCount;

    /// <summary>How much of the register a solid carries: a year, storeys, a kind other than the catch-all.</summary>
    public static int Fullness(Building b) =>
        (b.YearBuilt > 0 ? 1 : 0) + (b.Floors > 0 ? 1 : 0) + (b.Kind != BuildingKind.Other ? 1 : 0);
}

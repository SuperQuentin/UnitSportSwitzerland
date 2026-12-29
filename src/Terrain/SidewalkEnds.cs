using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Where a tile's sidewalk sides end (#3355): the one rule the slab (<c>RoadStreetBuilder</c>) and the
/// ground under it (<c>TerrainMeshBuilder.ComputeRoadBlend</c>) both read. A side's end is open unless
/// another segment meets that node carrying a sidewalk on the same side of the street. Plain C# over
/// TerrainFormat: tools/BlendCheck compiles the blend.
/// </summary>
public static class SidewalkEnds
{
    /// <summary>An at-grade segment with something beside its carriageway on either side.</summary>
    public static bool Walks(RoadSegment s) =>
        s.PointCount >= 2 && RoadEmbankment.IsAtGrade(s)
        && (s.Attributes.Left.OuterDm > 0 || s.Attributes.Right.OuterDm > 0);

    /// <summary>Endpoint identity, quantised to a centimetre (as <c>RoadMeshBuilder.Key</c>).</summary>
    public static (int, int) Key(RoadSegment seg, int i) =>
        ((int)MathF.Round(seg.Points[i * 3] * 100f), (int)MathF.Round(seg.Points[i * 3 + 2] * 100f));

    /// <summary>The ends of a tile's sidewalk-carrying segments, by node.</summary>
    public sealed class Index
    {
        private readonly RoadTile _tile;
        private readonly Dictionary<(int, int), List<(int Seg, bool AtStart)>> _ends = new();

        /// <param name="walks">Which segments carry a sidewalk (the slab leaves out an Engadin tile's flush lanes).</param>
        public Index(RoadTile tile, Func<RoadSegment, bool> walks)
        {
            _tile = tile;
            for (int s = 0; s < tile.Segments.Count; s++)
            {
                var seg = tile.Segments[s];
                if (!walks(seg)) continue;
                foreach (bool atStart in (ReadOnlySpan<bool>)[true, false])
                {
                    var key = Key(seg, atStart ? 0 : seg.PointCount - 1);
                    if (!_ends.TryGetValue(key, out var list)) _ends[key] = list = new List<(int, bool)>();
                    list.Add((s, atStart));
                }
            }
        }

        /// <summary>
        /// Whether another segment meets this end and carries a sidewalk on the same side of the street. A side with a
        /// vertical kerb next to a crossing's lowered one (#711) ends there (its end face closes the step between the two
        /// kerbs) unless <paramref name="anyKerb"/>: then any sidewalk there counts.
        /// </summary>
        public bool Continues(int s, bool atStart, bool right, bool anyKerb = false)
        {
            var seg = _tile.Segments[s];
            if (!_ends.TryGetValue(Key(seg, atStart ? 0 : seg.PointCount - 1), out var list)) return false;
            foreach (var (other, otherAtStart) in list)
            {
                if (other == s) continue;
                var o = _tile.Segments[other].Attributes;
                // end to start runs the same way: same side; end to end or start to start: the other side
                bool sameWay = atStart != otherAtStart;
                var theirs = sameWay == right ? o.Right : o.Left;
                if (theirs.OuterDm > 0 && (anyKerb || !(o.Has(RoadAttrFlags.LoweredKerbs) && !seg.Attributes.Has(RoadAttrFlags.LoweredKerbs))))
                    return true;
            }
            return false;
        }
    }
}

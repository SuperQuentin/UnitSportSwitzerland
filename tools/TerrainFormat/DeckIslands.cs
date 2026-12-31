namespace UnitSport.Terrain.Format;

/// <summary>
/// A raised island that stands on a road bridge's deck (#3309): a merged dual carriageway's median carried over a
/// bridge, a refuge on a deck. The network stage writes it at the piece's line height, as on the ground, but a deck is
/// drawn <see cref="RoadPaintGeometry.BridgeLift"/> above its line; without the same lift the island's top lies in the
/// asphalt's plane and the two z-fight (Sarnia Rd, London: all 15 medians on decks). Read in the game, so stores built
/// before the fix are drawn right too.
/// </summary>
public static class DeckIslands
{
    /// <summary>How far a vertex may lie from its deck's line height and still stand on it.</summary>
    public const float HeightTolerance = 0.05f;

    /// <summary>How far past a deck's half width a vertex may lie in plan (an island reaches its kerbs, not past).</summary>
    public const float WidthTolerance = 0.5f;

    /// <summary>
    /// The lift of each of <paramref name="tile"/>'s area props, by index: <see cref="RoadPaintGeometry.BridgeLift"/> for an
    /// island or planter every vertex of which stands on a bridge piece (within its half width in plan, at its line height),
    /// 0 for everything else. Null when nothing in the tile is lifted, the usual case (a tile with no bridge costs one scan).
    /// </summary>
    public static float[]? Lifts(RoadTile tile)
    {
        List<RoadSegment>? decks = null;
        foreach (var s in tile.Segments)
            if ((s.Flags & RoadFlags.Bridge) != 0 && s.Class != RoadClass.Railway && s.PointCount >= 2)
                (decks ??= new()).Add(s);
        if (decks == null) return null;
        float[]? lifts = null;
        for (int k = 0; k < tile.AreaProps.Count; k++)
        {
            var p = tile.AreaProps[k];
            if (p.Type is not (AreaPropType.Island or AreaPropType.ParkingIsland) || p.Vertices.Length < 9) continue;
            if (!OnDecks(p.Vertices, decks)) continue;
            (lifts ??= new float[tile.AreaProps.Count])[k] = RoadPaintGeometry.BridgeLift;
        }
        return lifts;
    }

    /// <summary>How far above a lifted island's stored top a point prop's foot may stand and still be on it (a kerb, 0.12-0.25 m).</summary>
    public const float PropReach = 0.6f;

    /// <summary>
    /// <paramref name="tile"/>'s point props as they stand: a sign, totem or piece of furniture on an island that
    /// <see cref="Lifts"/> lifts goes up with it (RoadGen stores its foot at the line + kerb, #3309). The tile's own list,
    /// not copied, when nothing is lifted; built with the tile, never per frame.
    /// </summary>
    public static IReadOnlyList<RoadPointProp> Props(RoadTile tile)
    {
        if (tile.PointProps.Count == 0 || Lifts(tile) is not { } lifts) return tile.PointProps;
        List<RoadPointProp>? moved = null;
        for (int i = 0; i < tile.PointProps.Count; i++)
        {
            var p = tile.PointProps[i];
            float lift = 0f;
            for (int k = 0; k < lifts.Length && lift == 0f; k++)
                if (lifts[k] > 0f && IslandY(tile.AreaProps[k], p.X, p.Z) is { } y && p.Y >= y - HeightTolerance && p.Y <= y + PropReach)
                    lift = lifts[k];
            if (lift == 0f && moved == null) continue;
            moved ??= new List<RoadPointProp>(tile.PointProps.GetRange(0, i));
            moved.Add(lift == 0f ? p : p with { Y = p.Y + lift });
        }
        return moved ?? (IReadOnlyList<RoadPointProp>)tile.PointProps;
    }

    /// <summary>The stored height of island <paramref name="p"/> at (x, z), or null where (x, z) lies outside it in plan.</summary>
    internal static float? IslandY(RoadAreaProp p, float x, float z)
    {
        var v = p.Vertices;
        var ix = p.Indices;
        for (int t = 0; t + 2 < ix.Length; t += 3)
        {
            int a = ix[t] * 3, b = ix[t + 1] * 3, c = ix[t + 2] * 3;
            float det = (v[b + 2] - v[c + 2]) * (v[a] - v[c]) + (v[c] - v[b]) * (v[a + 2] - v[c + 2]);
            if (MathF.Abs(det) < 1e-9f) continue;
            float wa = ((v[b + 2] - v[c + 2]) * (x - v[c]) + (v[c] - v[b]) * (z - v[c + 2])) / det;
            float wb = ((v[c + 2] - v[a + 2]) * (x - v[c]) + (v[a] - v[c]) * (z - v[c + 2])) / det;
            float wc = 1f - wa - wb;
            if (wa < -1e-4f || wb < -1e-4f || wc < -1e-4f) continue;
            return wa * v[a + 1] + wb * v[b + 1] + wc * v[c + 1];
        }
        return null;
    }

    /// <summary>The lift of area prop <paramref name="index"/> in <paramref name="lifts"/> (from <see cref="Lifts"/>).</summary>
    public static float At(float[]? lifts, int index) => lifts == null ? 0f : lifts[index];

    /// <summary>Whether every (x, y, z) of <paramref name="vertices"/> stands on one of <paramref name="decks"/>.</summary>
    internal static bool OnDecks(float[] vertices, List<RoadSegment> decks)
    {
        for (int i = 0; i + 2 < vertices.Length; i += 3)
        {
            bool on = false;
            foreach (var d in decks)
                if (OnDeck(vertices[i], vertices[i + 1], vertices[i + 2], d)) { on = true; break; }
            if (!on) return false;
        }
        return true;
    }

    /// <summary>Whether a point lies over <paramref name="deck"/> in plan and at its line's height there.</summary>
    public static bool OnDeck(float x, float y, float z, RoadSegment deck)
    {
        var p = deck.Points;
        float reach = deck.Width * 0.5f + WidthTolerance;
        for (int i = 0; i + 1 < deck.PointCount; i++)
        {
            float ax = p[i * 3], ay = p[i * 3 + 1], az = p[i * 3 + 2];
            float bx = p[i * 3 + 3], by = p[i * 3 + 4], bz = p[i * 3 + 5];
            float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            float u = l2 < 1e-9f ? 0f : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0f, 1f);
            float ex = x - (ax + dx * u), ez = z - (az + dz * u);
            if (ex * ex + ez * ez > reach * reach) continue;
            if (Math.Abs(y - (ay + (by - ay) * u)) <= HeightTolerance) return true;
        }
        return false;
    }
}

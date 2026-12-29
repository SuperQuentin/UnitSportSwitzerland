using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// What a generated terminal (#2579) takes from the ground it stands on, as a leaf is read or made: the data's own solid of that
/// building goes (the terminal draws its outside itself), so do trees inside it, and the ground is laid under its floor and to the
/// height <see cref="TerminalApron"/> gives it round the walls, its own again <see cref="Blend"/> metres off. A function of the airport's network alone, so every peer that has
/// it stands on the same ground. Any thread; <see cref="Add"/> on the main one.
/// </summary>
public static class TerminalGround
{
    /// <summary>The ground is this far under the floor, and back at its own height this far from the walls, metres.</summary>
    public const float Under = TerminalApron.Under, Blend = TerminalApron.Blend;
    /// <summary>What an apron's slab is, the ground at its edge, and an <see cref="ApronStrip"/>.</summary>
    public const CoverClass Paving = CoverClass.Runway;
    /// <summary>A solid of the data with this much of its faces inside the outline is that terminal's, and goes whole.</summary>
    private const float Same = 0.55f;
    /// <summary>A leaf's points are within this of its anchor, m (a level-14 leaf is ~610 m a side).</summary>
    private const double LeafReach = 600;

    private static volatile TerminalPlace[] _places = [];

    private sealed record Moved(int Times, HashSet<CubeKey> Leaves);
    private static volatile Moved _moved = new(0, []);

    /// <summary>
    /// How often a terminal's street changed the <see cref="Roads"/> of some leaves, and the leaves it ever did: whoever keeps roads read
    /// from leaves (the traffic's graphs) reads those again when the count moved.
    /// </summary>
    public static (int Times, IReadOnlySet<CubeKey> Leaves) RoadsMoved => _moved is var m ? (m.Times, m.Leaves) : default;

    private static void Changed(TerminalPlace p)
    {
        if (p.Street != null || p.Site.Landside.Forecourts.Count > 0 || p.Site.Landside.Lots.Count > 0 || p.Site.Landside.CarParks.Exists(c => c.House != null)) _moved = new Moved(_moved.Times + 1, [.. _moved.Leaves, .. Leaves(p, 14)]);
    }

    /// <summary>The terminals the ground is laid for.</summary>
    public static IReadOnlyList<TerminalPlace> Places => _places;

    /// <summary>
    /// The ground is laid for one more terminal from here on. Only for one that has a plan: until then the data's own building
    /// stands there, and one that cannot be planned keeps it. It takes the place of the one of its key, from an older network.
    /// Whoever holds some of the <see cref="Leaves"/> of either reads them again.
    /// </summary>
    public static void Add(TerminalPlace place, TerminalPlan plan)
    {
        place.Laid ??= (new TerminalApron(plan), plan.Frame);
        if (Has(place)) return;
        _places = [.. _places.Where(p => p.Key != place.Key), place];
        Changed(place);
    }

    /// <summary>The terminal of this key is no more: its ground and the data's building are as they were.</summary>
    public static void Remove(string key)
    {
        foreach (var p in _places)
            if (p.Key == key) { _places = [.. _places.Where(o => o != p)]; Changed(p); return; }
    }

    public static bool Has(TerminalPlace place) => Array.IndexOf(_places, place) >= 0;

    /// <summary>Another world has other airports.</summary>
    public static void Clear() => _places = [];

    /// <summary>
    /// The leaves that change as a terminal's ground comes or goes: those it reaches, and with the first of an airport's terminals to
    /// come and the last to go those of its open car parks (#3266) and parking houses (#3398), which are laid while any of them stands.
    /// </summary>
    public static HashSet<CubeKey> Leaves(TerminalPlace p, int leafLevel)
    {
        var leaves = Reached(p, leafLevel);
        if (Array.Find(_places, o => o.Site == p.Site) is not { } first || first == p) leaves.UnionWith([.. OpenParks.Leaves(p.Site, leafLevel), .. ParkHouseSites.Leaves(p.Site, leafLevel)]);
        return leaves;
    }

    /// <summary>The leaves a terminal's ground reaches.</summary>
    private static HashSet<CubeKey> Reached(TerminalPlace p, int leafLevel)
    {
        var leaves = new HashSet<CubeKey>();
        var (lo, hi) = (p.Outline.Min - new Vector2(Blend, Blend), p.Outline.Max + new Vector2(Blend, Blend));
        if (p.Street is { } street) (lo, hi) = (lo.Min(street.Min), hi.Max(street.Max));
        // a covered forecourt before it (#3192)
        foreach (var q in p.Site.Landside.Forecourts.SelectMany(c => c.Decks.SelectMany(d => d.Outer).Append(c.At)))
            if (p.In(q) is var at && at.Length() < p.Radius + 400) (lo, hi) = (lo.Min(at - new Vector2(Blend, Blend)), hi.Max(at + new Vector2(Blend, Blend)));
        int nx = (int)MathF.Ceiling((hi.X - lo.X) / 60), nz = (int)MathF.Ceiling((hi.Y - lo.Y) / 60);
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
                leaves.Add(CubeKey.FromEcef(p.Frame.ToEcef(Mathf.Lerp(lo.X, hi.X, (float)i / nx), 0, Mathf.Lerp(lo.Y, hi.Y, (float)j / nz)), leafLevel));
        return leaves;
    }

    public static void Dress(CubeLeafContent leaf)
    {
        var places = _places;
        // the streets first: a terminal's walls are planned for the ground its neighbour's street leaves (TerminalPlace.Of)
        foreach (var p in places) if (p.Street is { } street) Lower(leaf, p, street);
        foreach (var p in places) Dress(leaf, p, cap: false);
        // two side by side: what one lays outside it stays under the other's floor
        foreach (var p in places) Dress(leaf, p, cap: true);
    }

    /// <summary>A leaf's roads with those on a terminal's street side brought down with its ground (<see cref="KerbRoads"/>).</summary>
    /// <param name="raw">A leaf's roads as the region has them.</param>
    public static RoadTile Roads(CubeKey leaf, RoadTile roads, Func<CubeKey, RoadTile?> raw)
    {
        foreach (var p in _places)
            if (p.Street is { } street && !Far(leaf.Anchor, p, street.Max.DistanceTo(street.Min))) roads = KerbRoads.Lowered(leaf, roads, p.Frame, street, raw);
        return roads;
    }

    /// <summary>The ground of a terminal's street side as <see cref="KerbGround"/> has it, paved before the doors.</summary>
    private static void Lower(CubeLeafContent leaf, TerminalPlace p, KerbGround street)
    {
        if (leaf.Heights is not { } ground || Far(leaf.Key.Anchor, p, street.Max.DistanceTo(street.Min))) return;
        var into = Into(leaf.Key.Anchor, p.Frame);
        var v = CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
        float[]? heights = null;
        byte[]? paved = null;
        var cover = leaf.Cover is { } c && c.Length >= ground.Side * ground.Side ? c : null;
        for (int k = 0; k < ground.Side * ground.Side; k++)
        {
            float h = ground.Heights[k];
            if (float.IsNaN(h)) continue;
            var q = into * new Vector3(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
            var at = new Vector2(q.X, q.Z);
            float to = street.Settled(at, q.Y);
            if (to != q.Y) (heights ??= [.. ground.Heights])[k] = h - q.Y + to;
            if (cover != null && cover[k] is not ((byte)CoverClass.Water or (byte)CoverClass.PavedArea or (byte)CoverClass.Runway) && street.Paved(at))
                (paved ??= [.. cover])[k] = (byte)CoverClass.PavedArea;
        }
        if (paved != null) leaf.Cover = paved;
        if (heights != null) leaf.Heights = new CubeTile { Key = ground.Key, Bits = ground.Bits, Heights = heights, Quantum = ground.Quantum, Roads = ground.Roads, Buildings = ground.Buildings };
    }

    /// <summary>Whether a leaf is out of reach of what a terminal does this far round its walls.</summary>
    private static bool Far(EnuFrame anchor, TerminalPlace p, float round)
    {
        var (dx, dy, dz) = (anchor.Origin.X - p.Frame.Origin.X, anchor.Origin.Y - p.Frame.Origin.Y, anchor.Origin.Z - p.Frame.Origin.Z);
        double reach = LeafReach + p.Radius + round;
        return dx * dx + dy * dy + dz * dz > reach * reach;
    }

    private static void Dress(CubeLeafContent leaf, TerminalPlace p, bool cap)
    {
        var anchor = leaf.Key.Anchor;
        if (Far(anchor, p, Blend)) return;
        var into = Into(anchor, p.Frame);
        if (leaf.Heights is { } ground)
        {
            if (!cap && leaf.Cover is { } cover && Pave(ground, cover, p, into) is { } paved) leaf.Cover = paved;
            if (!cap && leaf.Cover is { } spotted && Reached(p, leaf.Key.Level).Contains(leaf.Key) && Whole(ground, spotted, p, into) is { } whole) leaf.Cover = whole;
            if (Level(leaf, ground, p, into, cap) is { } level) leaf.Heights = level;
        }
        if (cap) return;
        Vector2 At(float x, float z) { var q = into * new Vector3(x, 0, z); return new Vector2(q.X, q.Z); }
        if (leaf.Buildings is { } tile)
        {
            List<Building>? left = null;
            for (int i = 0; i < tile.Buildings.Count; i++)
                if (Without(tile.Buildings[i], p.Whole, p.Towers, At) is { } b) (left ??= [.. tile.Buildings])[i] = b;
            if (left != null) leaf.Buildings = tile.With(left);
        }
        bool Gone(Vector2 at) => p.Outline.Contains(at) || p.Strip?.Paved(at) == true;
        if (leaf.Trees is { } trees && trees.Any(t => Gone(At(t.X, t.Z)))) leaf.Trees = trees.Where(t => !Gone(At(t.X, t.Z))).ToList();
    }

    /// <summary>
    /// A building without what is inside the outline, null when nothing is. Its place in the list stays, with no triangles. A control
    /// tower's own walls stay, down to the ground: they are those that lie in its outline whole (#2965).
    /// </summary>
    public static Building? Without(Building b, Region outline, IReadOnlyList<Region> towers, Func<float, float, Vector2> at)
    {
        var t = b.Triangles;
        float all = 0, inside = 0;
        int n = t.Length / 9;
        var (drop, tower) = (new bool[n], new bool[n]);
        for (int k = 0; k + 8 < t.Length; k += 9)
        {
            var (p, q, r) = (new Vector3(t[k], t[k + 1], t[k + 2]), new Vector3(t[k + 3], t[k + 4], t[k + 5]), new Vector3(t[k + 6], t[k + 7], t[k + 8]));
            var mid = at((p.X + q.X + r.X) / 3, (p.Z + q.Z + r.Z) / 3);
            float area = (q - p).Cross(r - p).Length() / 2;
            foreach (var o in towers) tower[k / 9] |= Round(o, at(p.X, p.Z)) && Round(o, at(q.X, q.Z)) && Round(o, at(r.X, r.Z));
            if (tower[k / 9]) continue;
            all += area;
            // (its walls stand on the outline)
            if (mid.X < outline.Min.X - 2 || mid.Y < outline.Min.Y - 2 || mid.X > outline.Max.X + 2 || mid.Y > outline.Max.Y + 2) continue;
            bool isIn = outline.Contains(mid);
            drop[k / 9] = isIn;
            if (isIn || outline.EdgeDistance(mid) < 1.5f) inside += area;
        }
        if (inside <= 0) return null;
        if (tower.Contains(true)) Roofs(t, tower);
        bool whole = inside >= Same * all;
        if (!whole && !drop.Contains(true)) return null;
        if (whole) for (int i = 0; i < n; i++) drop[i] = !tower[i];
        var kept = new List<float>();
        for (int i = 0; i < n; i++) if (!drop[i]) kept.AddRange(t.AsSpan(i * 9, 9));
        if (tower.Contains(true)) Down(t, tower, kept);
        return new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, FloorLift = b.FloorLift, Triangles = [.. kept], Shaft = whole && tower.Contains(true) };

        static bool Round(Region o, Vector2 p) => o.Contains(p) || o.EdgeDistance(p) < TowerSkin;
    }

    /// <summary>A tower's data stands this far outside its mapped outline, m.</summary>
    private const float TowerSkin = 0.8f;

    // (to the centimetre: two faces' own copies of one corner)
    private static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 100), (int)MathF.Round(p.Y * 100), (int)MathF.Round(p.Z * 100));
    private static ((int, int, int), (int, int, int)) Key(Vector3 a, Vector3 b) => Key(a) is var p && Key(b) is var q && p.CompareTo(q) < 0 ? (p, q) : (q, p);
    private static Vector3 Corner(float[] t, int face, int c) => new(t[face * 9 + c % 3 * 3], t[face * 9 + c % 3 * 3 + 1], t[face * 9 + c % 3 * 3 + 2]);
    private static Vector3 Normal(float[] t, int face) => (Corner(t, face, 1) - Corner(t, face, 0)).Cross(Corner(t, face, 2) - Corner(t, face, 0));
    private static bool Level(float[] t, int face) => Normal(t, face) is var n && Math.Abs(n.Y) > 0.8f * n.Length();

    /// <summary>The bits of the building's own roof that lie in a tower's outline are not the tower's: a roof that goes on outside it.</summary>
    private static void Roofs(float[] t, bool[] tower)
    {
        var roof = new HashSet<((int, int, int), (int, int, int))>();
        void Add(int i) { for (int c = 0; c < 3; c++) roof.Add(Key(Corner(t, i, c), Corner(t, i, c + 1))); }
        for (int i = 0; i < tower.Length; i++) if (!tower[i] && Level(t, i)) Add(i);
        for (bool again = true; again;)
        {
            again = false;
            for (int i = 0; i < tower.Length; i++)
            {
                if (!tower[i] || !Level(t, i)) continue;
                for (int c = 0; c < 3 && tower[i]; c++) tower[i] = !roof.Contains(Key(Corner(t, i, c), Corner(t, i, c + 1)));
                if (tower[i]) continue;
                Add(i);
                again = true;
            }
        }
    }

    /// <summary>A tower's walls end at the roof they stood on: from every lower edge of theirs that nothing goes on from, a wall down to the building's foot.</summary>
    private static void Down(float[] t, bool[] tower, List<float> into)
    {
        float foot = float.MaxValue;
        for (int i = 1; i < t.Length; i += 3) foot = Math.Min(foot, t[i]);
        var edges = new Dictionary<((int, int, int), (int, int, int)), int>();
        for (int i = 0; i < tower.Length; i++)
            for (int c = 0; c < 3 && tower[i]; c++)
            {
                var key = Key(Corner(t, i, c), Corner(t, i, c + 1));
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        for (int i = 0; i < tower.Length; i++)
        {
            if (!tower[i] || Normal(t, i) is var n && Math.Abs(n.Y) > 0.3f * n.Length()) continue;
            for (int c = 0; c < 3; c++)
            {
                var (a, b, o) = (Corner(t, i, c), Corner(t, i, c + 1), Corner(t, i, c + 2));
                if (o.Y < Math.Max(a.Y, b.Y) + 0.05f || Math.Abs(a.Y - b.Y) > 0.5f || Math.Min(a.Y, b.Y) < foot + 0.05f || edges[Key(a, b)] > 1) continue;
                Vector3 la = a with { Y = foot }, lb = b with { Y = foot };
                foreach (var v in (Vector3[])[a, la, lb, a, lb, b]) into.AddRange([v.X, v.Y, v.Z]);
            }
        }
    }

    /// <summary>A spot of open ground up to this many of the ground's points across, closed in by paving, is a gap between two mapped shapes and no green (#2901).</summary>
    public const int SpotAcross = 4;

    /// <summary>
    /// The leaf's cover with such spots inside the airport paved as what is round them, null when it has none. One at the leaf's edge
    /// stays: what is past it is not known.
    /// </summary>
    private static byte[]? Whole(CubeTile ground, byte[] cover, TerminalPlace p, Transform3D into)
    {
        int n = ground.Side;
        if (cover.Length < n * n) return null;
        static bool Paved(byte c) => c is (byte)CoverClass.PavedArea or (byte)CoverClass.Runway;
        float[]? v = null;
        byte[]? whole = null;
        var spot = new List<int>();
        for (int j = 1; j < n - 1; j++)
            for (int i = 1; i < n - 1; i++)
            {
                int k = j * n + i;
                // a spot is met at its first point, with paving before it and over it
                if (cover[k] != (byte)CoverClass.Open || !Paved(cover[k - 1]) || !Paved(cover[k - n]) || !Closed(k)) continue;
                v ??= CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
                var q = into * new Vector3(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
                if (!p.InAirport(new Vector2(q.X, q.Z))) continue;
                whole ??= [.. cover];
                foreach (int s in spot) whole[s] = cover[k - 1];
            }
        return whole;

        // whether the open ground a point is in ends within SpotAcross on every side, at paving; it is in spot then
        bool Closed(int from)
        {
            spot.Clear();
            spot.Add(from);
            int x0 = from % n, x1 = x0, y0 = from / n, y1 = y0;
            for (int at = 0; at < spot.Count; at++)
            {
                int x = spot[at] % n, y = spot[at] / n;
                (x0, x1, y0, y1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(y0, y), Math.Max(y1, y));
                if (x1 - x0 >= SpotAcross || y1 - y0 >= SpotAcross || x == 0 || y == 0 || x == n - 1 || y == n - 1) return false;
                for (int b = -1; b <= 1; b++)
                    for (int a = -1; a <= 1; a++)
                    {
                        int o = (y + b) * n + x + a;
                        if (Paved(cover[o]) || spot.Contains(o)) continue;
                        if (cover[o] != (byte)CoverClass.Open) return false;
                        spot.Add(o);
                    }
            }
            return true;
        }
    }

    /// <summary>The leaf's cover with <see cref="Paving"/> round the slab and in the strip between wall and apron, null when there is none on it.</summary>
    private static byte[]? Pave(CubeTile ground, byte[] cover, TerminalPlace p, Transform3D into)
    {
        if (p.Laid is not { } laid || cover.Length < ground.Side * ground.Side) return null;
        var (apron, frame) = laid;
        const float reach = ApronStrip.Widest;
        var v = CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
        byte[]? paved = null;
        var (lo, hi) = (p.Outline.Min - new Vector2(reach, reach), p.Outline.Max + new Vector2(reach, reach));
        for (int k = 0; k < ground.Side * ground.Side; k++)
        {
            if (float.IsNaN(ground.Heights[k])) continue;
            var q = into * new Vector3(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
            if (q.X < lo.X || q.Z < lo.Y || q.X > hi.X || q.Z > hi.Y) continue;
            var at = new Vector2(q.X, q.Z);
            if (!apron.Paved(frame.In(at)) && (cover[k] == (byte)CoverClass.Water || p.Strip?.Paved(at) != true)) continue;
            (paved ??= [.. cover])[k] = (byte)Paving;
        }
        return paved;
    }

    /// <summary>The leaf's ground laid under the terminal, null when it does not reach it.</summary>
    private static CubeTile? Level(CubeLeafContent leaf, CubeTile ground, TerminalPlace p, Transform3D into, bool cap)
    {
        if (p.Laid is not { } laid) return null;
        var (apron, frame) = laid;
        int n = ground.Side;
        var v = CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
        float[]? heights = null;
        var (lo, hi) = (p.Outline.Min - new Vector2(Blend, Blend), p.Outline.Max + new Vector2(Blend, Blend));
        for (int k = 0; k < n * n; k++)
        {
            float h = ground.Heights[k];
            if (float.IsNaN(h)) continue;
            var q = into * new Vector3(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
            if (q.X < lo.X || q.Z < lo.Y || q.X > hi.X || q.Z > hi.Y) continue;
            var at = new Vector2(q.X, q.Z);
            // the plan's floor is a plane, the heights are over the ellipsoid: q.Y is how far over the plane the vertex is
            if (cap && apron.Covers(frame.In(at))) (leaf.Floored ??= new bool[n * n])[k] = true;
            float? wanted = cap ? apron.Covers(frame.In(at)) && q.Y > -Under + 0.001f ? -Under : null : apron.Ground(frame.In(at), q.Y);
            if (wanted is not { } to) continue;
            (heights ??= [.. ground.Heights])[k] = h - q.Y + to;
        }
        if (heights == null) return null;
        return new CubeTile { Key = ground.Key, Bits = ground.Bits, Heights = heights, Quantum = ground.Quantum, Roads = ground.Roads, Buildings = ground.Buildings };
    }

    /// <summary>From a leaf's anchor frame into the terminal's.</summary>
    private static Transform3D Into(EnuFrame from, EnuFrame to)
    {
        var o = to.ToLocal(from.Origin);
        Vector3 Axis(double x, double y, double z)
        {
            var e = from.ToEcef(x, y, z);
            var (ax, ay, az) = to.ToLocal(e);
            return new Vector3((float)(ax - o.X), (float)(ay - o.Y), (float)(az - o.Z));
        }
        return new Transform3D(new Basis(Axis(1, 0, 0), Axis(0, 1, 0), Axis(0, 0, 1)), new Vector3((float)o.X, (float)o.Y, (float)o.Z));
    }
}

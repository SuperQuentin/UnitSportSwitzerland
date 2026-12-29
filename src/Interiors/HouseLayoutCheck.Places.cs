using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Interiors;

/// <summary>
/// The places the code lists by LV95 points, on the real map (#3269): <c>--houselayoutcheck places --chunks dir --leaves dir</c> finds
/// every castle and IKEA store standing on both the flat tiles and the leaves: a castle must be the same solid by its box, a store
/// must get the same rooms floor by floor; the Africa Twin's parking bays are searched on both. A castle's rooms are not compared: a
/// generated plan is drawn by the building's key, which names its tile, so any building gets other rooms on a leaf. A place with no
/// leaf is left out and counted.
/// </summary>
public partial class HouseLayoutCheck
{
    private sealed record PlaceOn(BuildingTile Tile, int Index, RoadTile? Roads, ChunkGrid? Grid);

    private void Places(string chunks, string leaves)
    {
        var src = new LocalChunkSource(chunks);
        var store = LeafStore.Open(leaves);
        var stands = new Dictionary<CubeKey, LeafStand?>();
        LeafStand? Stand(CubeKey key)
        {
            if (stands.TryGetValue(key, out var held)) return held;
            return stands[key] = store.Get(key) is { Heights: not null } content
                ? LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k)).Stand : null;
        }
        // a solid belongs to the tile or leaf holding its middle, which a big one's point need not: the ones around are asked too
        IEnumerable<T> Around<T>(double e, double n, Func<double, double, T> of) =>
            (from de in new[] { 0, -200, 200 } from dn in new[] { 0, -200, 200 } select of(e + de, n + dn)).Distinct();
        // the roads and the ground are read for a plan only: preparing a leaf takes seconds
        PlaceOn? OnFlat(double e, double n, Func<BuildingTile, int> find, bool plan)
        {
            foreach (var id in Around(e, n, TileId.FromLv95))
                if (src.LoadBuildingsAsync(id).GetAwaiter().GetResult() is { } t && find(t) is >= 0 and var i)
                    return !plan ? new(t, i, null, null) : new(t, i, src.LoadRoadsAsync(id).GetAwaiter().GetResult(), src.LoadChunkAsync(id).GetAwaiter().GetResult());
            return null;
        }
        PlaceOn? OnLeaf(double e, double n, Func<BuildingTile, int> find, bool plan)
        {
            foreach (var key in Around(e, n, Leaf))
            {
                if (store.Sections(key, LeafKind.Buildings)?.Buildings is not { Buildings.Count: > 0 } raw) continue;
                var t = LeafStandIn.Buildings(raw, LeafStandIn.Id(key));
                if (find(t) is not (>= 0 and var i)) continue;
                if (!plan) return new(t, i, null, null);
                if (Stand(key) is { Buildings: { } standing } s && find(standing) is >= 0 and var j) return new(standing, j, s.Roads, s.PlanGrid);
            }
            return null;
        }

        var (compared, off) = (new Dictionary<string, int>(), 0);
        void Compare(string kind, string name, double e, double n, Func<BuildingTile, int> find, bool plan)
        {
            if (store.Get(Leaf(e, n)) is not { Heights: not null }) { off++; return; }
            stands.Clear();   // a prepared leaf is big, and the places stand far apart
            var flat = OnFlat(e, n, find, plan);
            var leaf = OnLeaf(e, n, find, plan);
            if (flat == null) { GD.Print($"[houselayout] {kind} {name}: not on the flat tiles either"); return; }
            if (leaf == null) { Check(false, $"{kind} {name}: on the flat tile, not found on the leaf"); return; }
            compared[kind] = compared.GetValueOrDefault(kind) + 1;
            var (here, there) = (BoxOf(flat), BoxOf(leaf));
            Check(Math.Abs(here.Long - there.Long) < 0.3 && Math.Abs(here.Short - there.Short) < 0.3, $"{kind} {name}: another solid, {BoxText(here)} on the flat tile, {BoxText(there)} on the leaf");
            if (!plan) { GD.Print($"[houselayout] {kind} {name}: found, {BoxText(here)} on the flat tile, {BoxText(there)} on the leaf"); return; }
            var (a, b) = (PlanText(flat), PlanText(leaf));
            Check(a.Rooms == b.Rooms, $"{kind} {name}: another plan\n    flat {a.Size}: {a.Rooms}\n    leaf {b.Size}: {b.Rooms}");
            GD.Print($"[houselayout] {kind} {name}: {(a.Rooms == b.Rooms ? "same rooms" : "OTHER ROOMS")}, {a.Size} on the flat tile, {b.Size} on the leaf");
        }

        for (int c = 0; c < Castles.List.Length; c++)
        {
            int castle = c;
            var points = Castles.List[c].Points;
            for (int p = 0; p + 1 < points.Length; p += 2)
            {
                var (e, n) = (points[p], points[p + 1]);
                Compare("castle", $"{Castles.List[c].Name} {p / 2}", e, n, t =>
                {
                    if (Castles.Match(t) is not { } held) return -1;
                    var (x, z) = GlobalPos.Lv95In(t.Id, e, n);
                    return Enumerable.Range(0, held.Length).Where(i => held[i] == castle && t.Buildings[i].Covers((float)x, (float)z)).DefaultIfEmpty(-1).First();
                }, plan: false);
            }
        }
        foreach (var (name, _, _, _, e, n) in Landmarks.All)
            Compare("IKEA", name, e, n, t =>
            {
                var map = BuildingTypes.For(t);
                return Enumerable.Range(0, t.Buildings.Count).Where(i => map.TypeOf(i) == BuildingType.Ikea).DefaultIfEmpty(-1).First();
            }, plan: true);
        foreach (string kind in new[] { "castle", "IKEA" })
            Check(compared.GetValueOrDefault(kind) > 0, $"no {kind} stands on both maps here");

        var (ee, en) = SwissGeodesy.ToLv95(World.AfricaTwinEgg.Lat, World.AfricaTwinEgg.Lon);
        var egg = Leaf(ee, en);
        // on a worker, as the game does: the leaf's source comes back to the thread that asked, which would wait for itself
        List<World.AfricaTwinEgg.Slot> Slots(IChunkSource from, TileId id) => Task.Run(() => World.AfricaTwinEgg.FindSlots(from, id, ee, en)).GetAwaiter().GetResult();
        var onFlat = Slots(src, TileId.FromLv95(ee, en));
        var onLeaf = Slots(new StandInChunkSource(src, Stand, store.Get), LeafStandIn.Id(egg));
        Check(onLeaf.Count > 0, $"the Africa Twin has no bay on leaf {egg}, {onFlat.Count} on the flat tile");
        // where the game parks the bike: a leaf's bay is named and measured in the leaf's own frame, its height too, so both by GlobalPos
        GlobalPos Placed(World.AfricaTwinEgg.Slot s)
        {
            var (e, n, height, _, _) = s;
            return GlobalPos.FromLv95(e, n, height);
        }
        double FromPlace(World.AfricaTwinEgg.Slot s) => Metres(Placed(s), GlobalPos.FromLv95(ee, en, Placed(s).Alt));
        double far = onLeaf.Count == 0 ? 0 : onLeaf.Max(FromPlace);
        double dz = onLeaf.Count == 0 || onFlat.Count == 0 ? 0 : Math.Abs(onLeaf.Average(s => Placed(s).Alt) - onFlat.Average(s => Placed(s).Alt));
        Check(far < 90 && dz < 2, $"the Africa Twin's bays are {far:F0} m off their place, {dz:F1} m off in height");
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[houselayout] Africa Twin: {onFlat.Count} bays on the flat tile, {onLeaf.Count} on leaf {egg}, at most {far:F0} m from its place, heights {dz:F2} m apart"));
        GD.Print($"[houselayout] places: {string.Join(", ", compared.Select(k => $"{k.Value} {k.Key}"))} on both maps, {off} with no leaf here");
    }

    private static CubeKey Leaf(double e, double n) => CubeKey.FromEcef(SwissGeodesy.ToEcef(e, n, 500), LeafFrames.LeafLevel);

    private static double Metres(GlobalPos a, GlobalPos b)
    {
        double x = a.Ecef.X - b.Ecef.X, y = a.Ecef.Y - b.Ecef.Y, z = a.Ecef.Z - b.Ecef.Z;
        return Math.Sqrt(x * x + y * y + z * z);
    }

    private static (double Long, double Short) BoxOf(PlaceOn at) => BuildingTypes.For(at.Tile).Boxes[at.Index] is { } b
        ? (Math.Max(b.Width, b.Depth), Math.Min(b.Width, b.Depth)) : (0, 0);

    private static string BoxText((double Long, double Short) b) => string.Create(CultureInfo.InvariantCulture, $"{b.Long:F1} x {b.Short:F1} m");

    /// <summary>A plan as text: each floor's rooms by type, and the building's box.</summary>
    private static (string Rooms, string Size) PlanText(PlaceOn at)
    {
        var l = InteriorGenerator.Generate(at.Tile, at.Index, at.Roads, at.Grid);
        if (l == null) return ("no interior", "-");
        return (string.Join(" | ", l.Floors.Select((f, k) => $"{k - l.Below}: " + string.Join(" ", f.Rooms.GroupBy(r => r.Type.ToString()).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Count()} {g.Key}")))),
            string.Create(CultureInfo.InvariantCulture, $"{l.Width:F1} x {l.Depth:F1} m"));
    }
}

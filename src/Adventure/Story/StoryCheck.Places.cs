using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Adventure.Story;

/// <summary>
/// <c>--prologuecheck --prologue-places &lt;leaves' folder&gt;</c> (#2659): every place where somebody of the prologue stands is clear on the
/// map as it is built, from the leaves alone (any light world: <c>--world fixture --chunks fixture:flat</c>). The map is dressed by plans that
/// change (door steps, gardens, hedges, street clutter: #2676 put its pieces on the leaves and into a scene): run it after such a change.
/// A place that is not clear prints what stands round it and a plan of where one could stand.
/// </summary>
public partial class StoryCheck
{
    private const int PlanM = 12;

    private async Task StandAll(string leaves)
    {
        await Seconds(0.1);
        var store = LeafStore.Open(leaves);
        var spots = StoryCast.Places.Select(p => (p.Cast, At: (AreaTarget)p.At)).Where(p => p.Cast != "remo")
            .Concat(StoryCatalog.Main.Missions.SelectMany(m => m.Story!.Actors.Select(a => (a.Cast, At: (AreaTarget)a.At))))
            .Where(p => StoryCast.Get(p.Cast) is not { IsProp: true }).Distinct().ToList();
        string? only = CmdArgs.Value("--prologue-cast");
        foreach (var (cast, at) in spots)
            if (only == null || cast == only) Stand(store, cast, at);
    }

    private void Stand(LeafStore store, string cast, AreaTarget at)
    {
        var (lat, lon) = SwissGeodesy.ToLatLon(at.E, at.N, 0);
        var key = LeafFrames.LeafAt(lat, lon);
        if (store.Get(key) is not { Heights: not null } content) { Fail($"{cast} at {at.Name}: no leaf {key}"); return; }
        var solid = LeafCollision.Prepare(content, store.RoadsOf);
        var stand = solid.Stand;
        // the place in the stand-in tile
        var t = LeafFrames.Swiss.TransformOf(key);
        var (px0, py0) = t.Frame.Plane.ToPlane(lat, lon);
        var (x, _, z) = t.PlaneToLocal(px0, py0, 0);
        var c = new Vector3((float)(x + LeafStandIn.Offset), 0, (float)(z + LeafStandIn.Offset));
        float Ground(float px, float pz) => (float)stand.Grid.HeightMetersAt(Math.Clamp(Mathf.RoundToInt(px), 0, 1000), Math.Clamp(Mathf.RoundToInt(pz), 0, 1000));

        var near = new List<(char Of, Vector3 A, Vector3 B, Vector3 C)>();
        void Take(char of, IReadOnlyList<Vector3> f)
        {
            for (int i = 0; i + 2 < f.Count; i += 3)
            {
                var box = new Aabb(f[i], Vector3.Zero).Expand(f[i + 1]).Expand(f[i + 2]).Grow(1);
                if (box.Position.X < c.X + PlanM && box.End.X > c.X - PlanM && box.Position.Z < c.Z + PlanM && box.End.Z > c.Z - PlanM)
                    near.Add((of, f[i], f[i + 1], f[i + 2]));
            }
        }
        Take('e', stand.ExtraFaces);
        Take('s', stand.SiteFaces);
        foreach (var b in stand.Buildings?.Buildings ?? [])
        {
            var tri = new Vector3[b.Triangles.Length / 3];
            for (int i = 0; i < tri.Length; i++) tri[i] = new Vector3(b.Triangles[3 * i], b.Triangles[3 * i + 1], b.Triangles[3 * i + 2]);
            Take('B', tri);
        }
        // all a body collides with there, the ground and the roads' own things (walls, signs, platforms) included
        var shift = LeafStand.ToAnchor(Vector3.Zero);
        foreach (var patch in LeafCollision.PatchesOf(key))
            Take('r', solid.Patch(patch).Select(v => v - shift).ToList());
        // what a standing figure touches from the knee up, or nothing
        char At(float px, float pz)
        {
            float y = Ground(px, pz);
            foreach (var (of, a, b, d) in near)
                for (float h = 0.6f; h < 1.9f; h += 0.2f)
                    if (ToTriangle(new Vector3(px, y + h, pz), a, b, d) < 0.3f) return of;
            return '.';
        }
        char here = At(c.X, c.Z);
        Expect(here == '.', $"{cast} at {at.Name} ({at.E}, {at.N}) stands clear on the map ({here switch { 'e' => "a door's stoop, a pole, clutter", 's' => "the village's dressing or a site", 'B' => "a building", 'r' => "a road's wall, sign or platform, or the ground", _ => "" }})");
        if (here == '.' && CmdArgs.Value("--prologue-cast") == null) return;
        foreach (var item in stand.Dressing?.VillageItems ?? [])
            if ((item.At - new Vector2(c.X, c.Z)) is var d && d.Length() < PlanM)
                GD.Print(FormattableString.Invariant($"{Log}   {item.Kind} {item.Length:F1} m, {d.X:F1} east {-d.Y:F1} north, {item.Y - Ground(c.X, c.Z):F1} up, variant {item.Variant}, yaw {Mathf.RadToDeg(item.Yaw):F0}"));
        for (int dz = -PlanM; dz <= PlanM; dz++)
            GD.Print($"{Log}   {string.Concat(Enumerable.Range(-PlanM, 2 * PlanM + 1).Select(dx => dx == 0 && dz == 0 ? '@' : At(c.X + dx, c.Z + dz)))}");
    }

    private static float ToTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var n = (b - a).Cross(c - a);
        if (n.LengthSquared() > 1e-10f)
        {
            n = n.Normalized();
            float off = (p - a).Dot(n);
            var q = p - n * off;
            if ((b - a).Cross(q - a).Dot(n) >= 0 && (c - b).Cross(q - b).Dot(n) >= 0 && (a - c).Cross(q - c).Dot(n) >= 0) return Mathf.Abs(off);
        }
        float Edge(Vector3 u, Vector3 v) => p.DistanceTo(Geometry3D.GetClosestPointToSegment(p, u, v));
        return Mathf.Min(Edge(a, b), Mathf.Min(Edge(b, c), Edge(c, a)));
    }
}

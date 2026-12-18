using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>
/// <c>--rangecheck --rangerays [--rangeshots &lt;folder&gt;] [--rangeplaces name,...|all] --chunks &lt;real tiles&gt; --at E,N</c> (#2407): the sight lines in the real game. At each of <see cref="Places"/> it
/// waits until both ends of every range there are built and the ground, the houses and their collision stand, then looks from the shooter's eye of EVERY shootable lane to five points of its target
/// (the centre, the bottom, the top and both sides of the black, which all must be seen) and to the same four at the card's edge (counted, a hidden one is no fault): a physics ray that must meet nothing, and the same line against the triangles of everything drawn (a mapped wall has no collision, a house's eave neither), which must meet
/// nothing before the lane's own card and meet the card; and nothing solid but the range's own posts may stand in the room over its pad. Every lane that fails is printed with what it hit. With a folder it then takes the pictures of the places marked for it, in
/// Cartoon and PS1. <c>all</c> goes to every range of the region with real ground (over an hour's worth of streaming: minutes each are rare, 10-20 s the rule). Needs a window for the pictures, not for the rays. RESULT ok or FAILED.
/// </summary>
public partial class RangeRayCheck : Node3D
{
    public static bool Requested() => RangeCheck.Requested() && CmdArgs.Has("--rangerays");

    /// <summary>A place: its name, a row standing there (the rows round it are all looked at), and whether pictures are taken.</summary>
    private sealed record Place(string Name, string Row, bool Pictured = false);

    /// <summary>Inside the region whose earth leaves are built (Geneva to Lausanne and Vallorbe); elsewhere the ground is generated and proves nothing.</summary>
    private static readonly Place[] Places =
    [
        new("lancy", "{67868F22-46E4-4B45-9D87-64E925585ABF}", Pictured: true),   // Petit-Lancy St-Georges: 300, 50 and 25 m, a mapped wall across the 300 m lanes
        new("jussy", "{CDF6538A-07A4-4730-ABE6-905AB845034A}", Pictured: true),   // Jussy: the 300 m range filed apart from the 50 and 25 m ones standing in its lanes
        new("versoix", "{A0D0C146-1BDD-4AAD-AB52-0CA38025DD97}"),   // Versoix: 300, 50 and 25 m
        new("echandens", "{7B089D85-A980-4A91-A343-03A9A3622CA8}"),   // Echandens: 300, 50 and 25 m
        new("vernand", "{CA9280F0-CFDE-4CDF-85E3-461D29C02091}"),   // Lausanne Vernand: 37 lanes at 300 m, 30 at 50 m, 17 at 25 m
        new("lutry", "{D49EB421-1D62-40B7-9920-6BD035C53702}"),   // La Croix (Lutry): 300, 50 and 25 m
        new("gingins", "{83352F18-D16E-47A0-AE79-BCA7DF5A2E33}"),   // Gingins: 300 and 50 m, over rising ground with the platform lifted
        new("duillier", "{A2CA8BD2-D65C-421B-AFB4-AF80B226E551}"),   // Duillier: 300 and 50 m
        new("chamoson", "{A594234F-CF01-44BC-B751-FFEEC3D79A7E}"),   // Chamoson: 300 and 50 m
    ];

    private const double LoadTimeoutS = 240, HoldS = 3, ShotHoldS = 2;

    /// <summary>The eyes of a lane over its platform, m: prone on the mat, and standing at a pistol table.</summary>
    private static float[] Eyes(int distanceM) => RangeParts.HasMat(distanceM) ? [0.35f] : [0.35f, 1.55f];

    private readonly IWorldGround _ground;
    private readonly WorldOrigin _origin;
    private readonly Camera3D _camera;
    private readonly Func<bool> _idle;
    private readonly string? _shots = CmdArgs.Value("--rangeshots", notFlag: true);
    private readonly List<string> _faults = new();
    private readonly List<Place> _places;
    private readonly Node3D _far = new() { Name = "RangeRayFar" };
    private int _place = -1, _lanes, _failed, _partly;
    private List<RangeLayout> _ranges = new();
    private double _since, _held;
    private readonly Queue<(string Style, Func<(Vector3 Eye, Vector3 Look)> Pose, string File, float Fov)> _queue = new();
    private bool _posed;
    private readonly float _fov;

    public RangeRayCheck(IWorldGround ground, WorldOrigin origin, Camera3D camera, Func<bool> idle, Func<EcefPos, bool> real)
    {
        _ground = ground;
        _origin = origin;
        _camera = camera;
        _fov = camera.Fov;
        _idle = idle;
        var only = CmdArgs.Value("--rangeplaces", notFlag: true)?.Split(',');
        _places = Places.Where(p => only == null || only.Contains(p.Name) || only.Contains("all")).ToList();
        if (only?.Contains("all") != true) return;
        // every other range whose ground is real from end to end, each with those round it once
        var seen = _places.SelectMany(p => ShootingRanges.Around(ShootingRanges.List.First(r => r.Id == p.Row))).Select(r => r.Id).ToHashSet();
        foreach (var r in ShootingRanges.List.OrderByDescending(r => r.DistanceM).ThenBy(r => r.Id, StringComparer.Ordinal))
        {
            if (r.FiringA is not { } a || r.FiringB is not { } b || seen.Contains(r.Id) || !new[] { r.TargetA, r.TargetB, a, b }.All(p => real(p.Geo.ToEcef()))) continue;
            seen.UnionWith(ShootingRanges.Around(r).Select(o => o.Id));
            _places.Add(new Place(r.Site.Length > 0 ? r.Site : r.Id, r.Id));
        }
    }

    private static void Log(string s) => GD.Print("[rangerays] " + s);

    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    public override void _Ready()
    {
        AddChild(_far);
        Next();
        _ground.AddAnchor(this, collision: true);
        _ground.AddAnchor(_far, collision: true);
    }

    public override void _ExitTree()
    {
        _ground.RemoveAnchor(this);
        _ground.RemoveAnchor(_far);
    }

    private void Next()
    {
        _place++;
        _since = _held = 0;
        if (_place >= _places.Count) { Finish(); return; }
        var row = ShootingRanges.List.First(r => r.Id == _places[_place].Row);
        _ranges = ShootingRanges.Around(row).Select(RangeLayout.Of).OrderByDescending(l => l.Row.DistanceM).ThenBy(l => l.Row.Id, StringComparer.Ordinal).ToList();
        Stand();
    }

    /// <summary>The anchors at the two ends of the place's longest range, the camera over its firing line; again each frame, for the origin moves.</summary>
    private void Stand()
    {
        var l = _ranges[0];
        double z = l.FiringLine is { } f ? (f.A.Z + f.B.Z) / 2 : 0;
        GlobalPosition = At(l, 0, z, 2);
        _far.GlobalPosition = At(l, 0, 0, 2);
        if (_queue.Count == 0) _camera.GlobalPosition = At(l, 0, z, 12);
    }

    /// <summary>A point of a range's frame in the world, so high over the ground there (the table's where the tile is not in).</summary>
    private Vector3 At(RangeLayout l, double x, double z, double over)
    {
        var p = _origin.Frame.FromEcef(l.ToEcef(new RangePoint(x, l.TableGround(x, z), z)));
        if (_ground.TryGetHeight(p, out float h)) p.Y = h;
        return p + Vector3.Up * (float)over;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_place >= _places.Count || _queue.Count > 0) return;
        Stand();
        _since += delta;
        string? missing = Missing();
        _held = missing == null ? _held + delta : 0;
        if (_held < HoldS)
        {
            if (_since < LoadTimeoutS) return;
            _faults.Add($"{_places[_place].Name}: not standing after {LoadTimeoutS} s ({missing})");
            Log($"FAIL {_faults[^1]}");
            Next();
            return;
        }
        Look();
        if (_shots != null && _places[_place].Pictured) Picture(); else Next();
    }

    /// <summary>What the place still waits for; null when all of it stands.</summary>
    private string? Missing()
    {
        foreach (var l in _ranges)
        {
            if (!RangePlacement.Placed.Any(p => p.Row == l.Row.Id && p.TargetEnd) || GetTree().Root.FindChild($"{l.Row.Id}-targets", true, false) == null) return $"targets of {l.Row.Id}";
            if (l.Lanes.Any(x => x.Firing != null && !x.Shared) && GetTree().Root.FindChild($"{l.Row.Id}-firing", true, false) == null) return $"firing end of {l.Row.Id}";
            double far = l.FiringLine?.A.Z ?? 0;
            for (double z = 0; z <= far + 10; z += 25)
            {
                var p = At(l, 0, z, 1);
                if (!_ground.HasCollisionAt(p)) return Inv($"the ground's collision {z:F0} m from the targets of {l.Row.Id}");
                if (!_ground.BuildingCollisionDoneAt(p)) return Inv($"the houses' collision {z:F0} m from the targets of {l.Row.Id}");
            }
        }
        return _idle() ? null : "the streaming";
    }

    // ---- the rays -----------------------------------------------------------------------------------------------------------------------------------------

    private void Look()
    {
        var place = _places[_place];
        var space = GetWorld3D().DirectSpaceState;
        var ray = new PhysicsRayQueryParameters3D { CollisionMask = uint.MaxValue, HitFromInside = true, HitBackFaces = true };
        var drawn = Drawn();
        int lanes = 0, failed = 0;
        foreach (var l in _ranges)
        {
            // the ground must be the real one: near the table's own heights
            var mid = _origin.Frame.FromEcef(l.TargetMiddle);
            double off = _ground.TryGetHeight(mid, out float g) ? g - mid.Y : double.NaN;
            if (!(Math.Abs(off) <= 4))
                Fault(Inv($"{place.Name}: the ground at the targets of {l.Row.Id} lies {off:F1} m off the table: not the real tiles"));
            int open = 0, bad = 0, partly = 0;
            foreach (var lane in l.Lanes)
            {
                if (!lane.Shootable || lane.Firing is not { } f) continue;
                open++;
                var middle = At(l, lane.Target.X, 0, l.TargetLiftM + lane.FaceHeight);
                var toward = ((At(l, lane.Target.X, 1, 0) - At(l, lane.Target.X, 0, 0)) with { Y = 0 }).Normalized();
                var right = ((At(l, lane.Target.X + 1, 0, 0) - At(l, lane.Target.X, 0, 0)) with { Y = 0 }).Normalized();
                var why = new List<string>();
                string? edge = null;
                if (Within(space, l, lane, f) is { } house) why.Add($"its pad stands in {house}");
                foreach (float eye in Eyes(l.Row.DistanceM))
                {
                    var from = At(l, f.X, f.Z, lane.PadLift + eye);
                    foreach (var (point, x, up, must) in Points(l.Face))
                    {
                        var aim = middle + right * x + Vector3.Up * up + toward * 0.01f;   // a centimetre before the card
                        if (Sees(space, ray, drawn, from, aim, l.Row.Id) is not { } what) continue;
                        if (must) why.Add($"eye {Inv($"{eye}")} m, {point}: {what}"); else edge ??= $"{point}: {what}";
                    }
                }
                if (edge != null && why.Count == 0)
                {
                    partly++;
                    Log($"{place.Name}: {l.Row.DistanceM} m {l.Row.Id} lane {lane.Number} sees the black, not the whole card ({edge})");
                }
                if (why.Count == 0) continue;
                bad++;
                foreach (var w in why) Log($"FAIL {place.Name}, {l.Row.DistanceM} m {l.Row.Id} lane {lane.Number}: {w}");
            }
            lanes += open;
            failed += bad;
            _partly += partly;
            Log($"{place.Name}: {l.Row.DistanceM} m {l.Row.Id}: {l.Lanes.Count} lanes, {open} shootable, {open - bad} see the whole black, {open - bad - partly} the whole card; lifts {Inv($"{l.FiringLiftM:F1}/{l.TargetLiftM:F1}")} m, {l.Lanes.Count(x => !x.HasTarget)} targets left out, ground {Inv($"{off:F2}")} m off the table"
                + $"{(l.Row.Bank.Length > 0 ? ", bank limited" : "")}{(l.Row.ClearWalls ? ", walls cleared" : "")}");
        }
        _lanes += lanes;
        _failed += failed;
        if (failed > 0) Fault($"{place.Name}: {failed} of {lanes} lanes blocked");
        else Log($"ok   {place.Name}: all {lanes} shootable lanes see their target ({drawn.Count} meshes near)");
    }

    /// <summary>The points of a face looked at, right and up of its centre, m, and whether the lane must see it: the black's, then the card's a centimetre inside its edge.</summary>
    private static IEnumerable<(string Name, float X, float Up, bool Must)> Points(TargetFace face)
    {
        yield return ("the centre", 0, 0, true);
        foreach (var (what, reach, must) in new[] { ("the black's", (float)face.BlackRadius, true), ("the card's", (float)face.CardHalf - 0.01f, false) })
        {
            yield return ($"{what} bottom", 0, -reach, must);
            yield return ($"{what} top", 0, reach, must);
            yield return ($"{what} left", -reach, 0, must);
            yield return ($"{what} right", reach, 0, must);
        }
    }

    /// <summary>What stands between an eye and a point of the card, or null when it is seen.</summary>
    private static string? Sees(PhysicsDirectSpaceState3D space, PhysicsRayQueryParameters3D ray, List<(Node3D Node, Aabb Box, Vector3[] Faces)> drawn, Vector3 from, Vector3 aim, string row)
    {
        // there and back: a house's walls are solid from outside only, so an eye inside one is seen by the ray coming back
        (ray.From, ray.To) = (from, aim);
        var hit = space.IntersectRay(ray);
        if (hit.Count == 0)
        {
            (ray.From, ray.To) = (aim, from);
            hit = space.IntersectRay(ray);
        }
        if (hit.Count > 0) return Inv($"the physics ray meets {Name((Node)hit["collider"])} after {from.DistanceTo((Vector3)hit["position"]):F1} m of {from.DistanceTo(aim):F1}");
        var (node, t) = First(drawn, from, aim);
        if (node != null) return Inv($"the line of sight meets the drawn {Name(node)} after {t * from.DistanceTo(aim):F1} m of {from.DistanceTo(aim):F1}");
        var (card, _) = First(drawn, aim, aim + (aim - from).Normalized() * 0.1f);
        return card == null || !Name(card).Contains(row) ? $"no card at the end of the line ({(card == null ? "nothing" : Name(card))})" : null;
    }

    /// <summary>What solid stands in the room over a lane's pad, from 0.6 m up to a man's height, the ranges' own posts and tables aside; null for nothing.</summary>
    private string? Within(PhysicsDirectSpaceState3D space, RangeLayout l, RangeLane lane, RangePoint f)
    {
        double z = f.Z + RangeLayout.PadBehind - RangeLayout.PadDepth / 2;
        var centre = At(l, f.X, z, 0);
        centre.Y = At(l, f.X, f.Z, lane.PadLift + 1.25).Y;
        var back = ((At(l, f.X, z + 1, 0) - At(l, f.X, z, 0)) with { Y = 0 }).Normalized();
        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = new BoxShape3D { Size = new Vector3((float)l.PadWidthM - 0.1f, 1.3f, (float)RangeLayout.PadDepth - 0.1f) }, CollisionMask = uint.MaxValue,
            Transform = new Transform3D(new Basis(Vector3.Up.Cross(back), Vector3.Up, back), centre),
        };
        return space.IntersectShape(query).Select(h => Name((Node)h["collider"])).FirstOrDefault(n => !n.Contains("-firing") && !n.Contains("-targets"));
    }

    private void Fault(string what)
    {
        _faults.Add(what);
        Log("FAIL " + what);
    }

    /// <summary>A node by its own name and the two above it.</summary>
    private static string Name(Node n) => string.Join('/', new[] { n.GetParent()?.GetParent()?.Name.ToString(), n.GetParent()?.Name.ToString(), n.Name.ToString() }.Where(s => s != null));

    /// <summary>Everything drawn near the place's lanes: its triangles in the world. Many-instance meshes (trees, grass) instance by instance.</summary>
    private List<(Node3D Node, Aabb Box, Vector3[] Faces)> Drawn()
    {
        Aabb? all = null;
        foreach (var l in _ranges)
            foreach (var lane in l.Lanes)
                if (lane.Firing is { } f)
                    foreach (var p in new[] { At(l, f.X, f.Z, 0), At(l, lane.Target.X, 0, 3) }) all = all?.Expand(p) ?? new Aabb(p, Vector3.Zero);
        var found = new List<(Node3D, Aabb, Vector3[])>();
        if (all is not { } near) return found;
        near = near.Grow(2);
        var faces = new Dictionary<ulong, Vector3[]>();
        void Add(Node3D node, Mesh? mesh, Transform3D at)
        {
            if (mesh == null || !(at * mesh.GetAabb()).Intersects(near)) return;
            if (!faces.TryGetValue(mesh.GetInstanceId(), out var own)) faces[mesh.GetInstanceId()] = own = mesh.GetFaces();
            if (own.Length == 0) return;
            var world = new Vector3[own.Length];
            for (int i = 0; i < own.Length; i++) world[i] = at * own[i];
            found.Add((node, at * mesh.GetAabb(), world));
        }
        foreach (var n in GetTree().Root.FindChildren("*", "GeometryInstance3D", true, false))
        {
            if (n is MeshInstance3D m && m.IsVisibleInTree()) Add(m, m.Mesh, m.GlobalTransform);
            else if (n is MultiMeshInstance3D { Multimesh: { } mm } many && many.IsVisibleInTree())
            {
                int count = mm.VisibleInstanceCount < 0 ? mm.InstanceCount : mm.VisibleInstanceCount;
                if (mm.TransformFormat != MultiMesh.TransformFormatEnum.Transform3D) continue;
                for (int i = 0; i < count; i++) Add(many, mm.Mesh, many.GlobalTransform * mm.GetInstanceTransform(i));
            }
        }
        return found;
    }

    /// <summary>The first drawn triangle on a line, and how far along it (0..1).</summary>
    private static (Node3D? Node, float T) First(List<(Node3D Node, Aabb Box, Vector3[] Faces)> drawn, Vector3 from, Vector3 to)
    {
        Node3D? node = null;
        float best = 1;
        foreach (var d in drawn)
        {
            if (!d.Box.Grow(0.01f).IntersectsSegment(from, to)) continue;
            for (int i = 0; i + 2 < d.Faces.Length; i += 3)
                if (Geometry3D.SegmentIntersectsTriangle(from, to, d.Faces[i], d.Faces[i + 1], d.Faces[i + 2]) is { VariantType: Variant.Type.Vector3 } at)
                {
                    float t = from.DistanceTo((Vector3)at) / from.DistanceTo(to);
                    if (t < best) (best, node) = (t, d.Node);
                }
        }
        return (node, best);
    }

    // ---- the pictures ------------------------------------------------------------------------------------------------------------------------------------------

    private void Picture()
    {
        string name = _places[_place].Name;
        var longest = _ranges.First(l => l.Lanes.Any(x => x.Firing != null && x.Shootable));
        // the prone views: the middle open lane of the longest range at each distance
        var views = new List<(string, Func<(Vector3, Vector3)>)>();
        foreach (var band in _ranges.Where(l => l.Lanes.Any(x => x.Firing != null && x.Shootable)).GroupBy(l => l.Row.DistanceM))
        {
            var l = band.OrderByDescending(x => x.Lanes.Count(y => y.Firing != null && y.Shootable)).First();
            var open = l.Lanes.Where(x => x.Firing != null && x.Shootable).ToList();
            var lane = open[open.Count / 2];
            var f = lane.Firing!.Value;
            views.Add(($"b_prone_{band.Key}m_lane{lane.Number}", () => (At(l, f.X, f.Z, lane.PadLift + 0.35), At(l, lane.Target.X, 0, l.TargetLiftM + lane.FaceHeight))));
            if (band.Key >= 100) views.Add((views[^1].Item1 + "_telescope", views[^1].Item2));   // the same eye through a lens: the face itself
            double half = Math.Max(4, (open[^1].Firing!.Value.X - open[0].Firing!.Value.X) / 2), mid = (open[^1].Firing!.Value.X + open[0].Firing!.Value.X) / 2;
            views.Add(($"a_firing_line_{band.Key}m", () => (At(l, mid + half * 0.7, f.Z - 6 - half * 1.1, 2.6 + l.FiringLiftM), At(l, mid, f.Z, 1.2 + l.FiringLiftM))));
        }
        double zf = longest.FiringLine!.Value.A.Z;
        views.Add(("c_overview", () => (At(longest, 45, zf + 50, 60), At(longest, 0, zf * 0.55, 0))));
        views.Add(("c_overview_targets", () => (At(longest, 30, Math.Min(zf * 0.35, 90), 25), At(longest, 0, 0, 0))));
        foreach (string style in new[] { "cartoon", "ps1" })
            foreach (var (file, pose) in views.OrderBy(v => v.Item1, StringComparer.Ordinal))
                _queue.Enqueue((style, pose, $"{name}_{style}_{file}.png", file.EndsWith("_telescope") ? 5 : _fov));
        _posed = false;
    }

    public override void _Process(double delta)
    {
        if (_queue.Count == 0) return;
        var (style, pose, file, fov) = _queue.Peek();
        if (!_posed)
        {
            Styles.StyleCommand.Run("/style " + style);
            _posed = true;
            _held = _since = 0;
        }
        foreach (var n in GetTree().Root.FindChildren("*", "CanvasLayer", true, false)) ((CanvasLayer)n).Visible = false;
        _camera.Current = true;
        _camera.Fov = fov;
        _camera.Near = 0.05f;   // prone, the pad is 0.35 m below the eye: the default cuts through it
        var (eye, look) = pose();
        _camera.GlobalTransform = new Transform3D(Basis.LookingAt(look - eye, Vector3.Up), eye);
        _since += delta;
        _held = _idle() ? _held + delta : 0;
        if (_held < ShotHoldS && _since < 120) return;
        if (_held < ShotHoldS) Log($"{file}: the streaming never settled, taken as it is");
        string path = System.IO.Path.Combine(_shots!, file);
        if (GetViewport().GetTexture()?.GetImage() is not { } image || image.SavePng(path) != Error.Ok) Fault($"no picture {path}");
        else Log($"picture {path}");
        _queue.Dequeue();
        _posed = false;
        if (_queue.Count == 0) Next();
    }

    private void Finish()
    {
        if (_places.Count == 0) _faults.Add("no place to look at");
        Log($"{_places.Count} places, {_lanes} shootable lanes, {_failed} blocked, {_partly} seeing the black but not the whole card");
        GD.Print(_faults.Count == 0 ? "[rangerays] RESULT: ok" : $"[rangerays] RESULT: FAILED ({_faults.Count}): {string.Join("; ", _faults.Take(8))}");
        GetTree().Quit(_faults.Count == 0 ? 0 : 1);
    }
}

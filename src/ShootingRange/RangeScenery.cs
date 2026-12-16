using Godot;
using UnitSport.Core;
using UnitSport.Occasions;

namespace UnitSport.ShootingRange;

/// <summary>A range end built: its node (in the range's frame, <see cref="RangePoint"/> axes: X to the shooters' right, Y up, Z toward the shooters) and what it cost.</summary>
public sealed record RangeBuilt(Node3D Root, int Triangles);

/// <summary>
/// The models of a shooting range (#2407, stage 2), built from a <see cref="RangeLayout"/> and a ground. Two ends, each one mesh and a few labels:
/// <see cref="Targets"/> (a frame with its ring face and lane number per lane, the stop butt behind: a timber front and an earth bank, only
/// where the ground behind does not already rise) and <see cref="Firing"/> (per lane a concrete pad outside the facade, a mat or a table,
/// a number plate; a light canopy on posts; a red flag on a pole). Authored in the range's frame; the placement sets the root's transform.
/// Built when a tile is furnished, never per frame; solids (posts, the butt's front, tables) are boxes in a <c>StaticBody3D</c> on the trees' layer.
/// Cartoon first: flat vertex colours through the prop material, so every style shows them.
/// </summary>
public static class RangeScenery
{
    // ---- colours (matte: the prop shader reads alpha as a light) -------------------------------------------------------------------------
    private static readonly Color Timber = PropColors.Matte(0.60f, 0.43f, 0.26f), TimberDark = PropColors.Matte(0.36f, 0.25f, 0.15f),
        Card = PropColors.Matte(0.95f, 0.94f, 0.88f), Black = PropColors.Matte(0.07f, 0.07f, 0.08f), Line = PropColors.Matte(0.88f, 0.88f, 0.84f),
        Dark = PropColors.Matte(0.15f, 0.15f, 0.16f), Earth = PropColors.Matte(0.45f, 0.36f, 0.24f), Grass = PropColors.Matte(0.32f, 0.50f, 0.24f),
        Concrete = PropColors.Matte(0.70f, 0.70f, 0.67f), Roof = PropColors.Matte(0.36f, 0.45f, 0.54f), Mat = PropColors.Matte(0.22f, 0.36f, 0.25f),
        Plate = PropColors.Matte(0.95f, 0.95f, 0.92f), Pole = PropColors.Matte(0.90f, 0.90f, 0.88f), Steel = PropColors.Matte(0.45f, 0.47f, 0.50f);

    /// <summary>Faces of more lanes than this are drawn with 8 segments and no ring lines (a 40-lane stand would be 28 k triangles).</summary>
    public const int FullFaceLanes = 8;

    /// <summary>How far the butt's crown stands over a face's top, m: SSV RSAnl 1.10.4040 (2022) 4.4 (2 m; 1 m exceptionally).</summary>
    public const double CrownOverFace = 2.0;

    /// <summary>The butt reaches this far past the outermost target, m (RSAnl 4.4: 2 m each side).</summary>
    public const double ButtOverhang = 2.0;

    private const float ButtFrontZ = -0.55f, ButtWall = 0.30f, CrownWidth = 1.0f, BackSlope = 1.5f;

    /// <summary>The prop material the world's props wear (fog set), or a fresh one for a showcase.</summary>
    public static ShaderMaterial NewMaterial()
    {
        var m = Styles.StyleKit.Material(Styles.MaterialRole.Prop);
        m.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(m);
        return m;
    }

    // ---- the target end ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The target end: frames with faces and numbers, the stop butt. <paramref name="ground"/> gives the ground's Y in the range frame at (X, Z).
    /// A row of unknown facing (<see cref="RangeLayout.BothSides"/>) gets frames with a face on both sides and no butt.
    /// </summary>
    public static RangeBuilt Targets(RangeLayout l, Func<double, double, double> ground, Material? material = null)
    {
        var m = new RangeMesh();
        var root = new Node3D { Name = "RangeTargets" };
        var body = NewBody();
        bool detail = l.Lanes.Count <= FullFaceLanes;
        var face = TargetFace.Of(l.Type);
        foreach (var lane in l.Lanes)
        {
            double yg = ground(lane.Target.X, 0);
            AddFrame(m, body, l.Type, lane.Target.X, yg, lane.FaceHeight, l.BothSides, detail);
            AddNumber(root, lane.Number, new Vector3((float)lane.Target.X, (float)(yg + lane.FaceHeight + face.CardHalf + 0.18 + NumberHeight(l.Type) / 2), 0.02f),
                NumberHeight(l.Type), l.BothSides);
        }
        if (!l.BothSides) AddButt(m, body, l, ground, face);
        Finish(root, m, body, material);
        return new RangeBuilt(root, m.Triangles);
    }

    private static float NumberHeight(TargetType t) => t == TargetType.Rifle300 ? 0.45f : 0.22f;

    /// <summary>One target frame: two posts, a backing board and the ring face, a face on both sides when the facing is unknown.</summary>
    private static void AddFrame(RangeMesh m, List<(Vector3, Vector3)> solids, TargetType type, double x, double yGround, double faceHeight, bool both, bool detail)
    {
        var face = TargetFace.Of(type);
        float half = (float)face.CardHalf, cy = (float)(yGround + faceHeight), top = cy + half + 0.12f, bottom = (float)yGround - 0.4f;
        float bz = both ? 0f : -0.035f, gap = both ? 0.035f : 0.035f;
        float px = (float)x;
        // the posts, either side of the card
        foreach (int s in new[] { -1, 1 })
        {
            var c = new Vector3(px + s * (half + 0.09f), (top + bottom) / 2, bz);
            var size = new Vector3(0.12f, top - bottom, 0.12f);
            m.Box(c, size, TimberDark);
            solids.Add((c, size));
        }
        // the backing board, then the face
        m.Box(new Vector3(px, cy, bz), new Vector3(half * 2 + 0.06f, half * 2 + 0.06f, 0.05f), Timber);
        var geo = FaceGeometry(type, detail);
        m.Append(geo, new Transform3D(Basis.Identity, new Vector3(px, cy, bz + gap)));
        if (both) m.Append(geo, new Transform3D(new Basis(Vector3.Up, Mathf.Pi), new Vector3(px, cy, bz - gap)));
    }

    private static readonly Dictionary<(TargetType, bool), RangeMesh> Faces = new();

    /// <summary>A face's rings in the plane Z = 0 facing +Z, centred: zones and ring lines as one planar partition (no overlap, nothing to z-fight), built once.</summary>
    private static RangeMesh FaceGeometry(TargetType type, bool detail)
    {
        lock (Faces)
        {
            if (Faces.TryGetValue((type, detail), out var cached)) return cached;
            var f = TargetFace.Of(type);
            var g = new RangeMesh();
            int seg = detail ? 12 : 8;
            double w = detail ? (type == TargetType.Rifle300 ? 0.004 : type == TargetType.Pistol ? 0.0015 : 0.0004) : 0;
            var bands = new List<(double R0, double R1, Color C)>();
            double r = 0;
            for (int i = 0; i < f.RingRadii.Count; i++)
            {
                double edge = f.RingRadii[i];
                bool black = (r + edge) / 2 < f.BlackRadius;
                bands.Add((r, edge - w, black ? Black : Card));
                if (w > 0) bands.Add((edge - w, edge + w, edge <= f.BlackRadius + 1e-9 ? Line : Dark));
                r = edge + w;
            }
            var outer = r;
            foreach (var (r0, r1, c) in bands)
                for (int s = 0; s < seg; s++)
                {
                    double a0 = s * 2 * Math.PI / seg, a1 = (s + 1) * 2 * Math.PI / seg;
                    var p1 = Pt(r1, a0); var p2 = Pt(r1, a1);
                    if (r0 <= 0) g.Tri(Vector3.Zero, p1, p2, Vector3.Back, c);
                    else g.Quad(Pt(r0, a0), p1, p2, Pt(r0, a1), Vector3.Back, c);
                }
            // the card outside the last ring: its corners sit on sector boundaries (12 and 8 segments are multiples of 4)
            for (int s = 0; s < seg; s++)
            {
                double a0 = s * 2 * Math.PI / seg, a1 = (s + 1) * 2 * Math.PI / seg;
                g.Quad(Pt(outer, a0), Square(f.CardHalf, a0), Square(f.CardHalf, a1), Pt(outer, a1), Vector3.Back, Card);
            }
            return Faces[(type, detail)] = g;
        }
    }

    private static Vector3 Pt(double r, double a) => new((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)), 0);

    private static Vector3 Square(double half, double a)
    {
        double c = Math.Cos(a), s = Math.Sin(a), k = half / Math.Max(Math.Abs(c), Math.Abs(s));
        return new((float)(c * k), (float)(s * k), 0);
    }

    /// <summary>The stop butt behind the targets: a timber front standing on the ground and an earth bank behind it, per lane, left out where the ground behind rises past the crown already.</summary>
    private static void AddButt(RangeMesh m, List<(Vector3, Vector3)> solids, RangeLayout l, Func<double, double, double> ground, TargetFace face)
    {
        int n = l.Lanes.Count;
        double p = l.PitchM, over = l.Lanes[0].FaceHeight + face.CardHalf + CrownOverFace;
        // section borders: between lanes, and the outer ones 2 m past the last targets
        var xs = new double[n + 1];
        for (int i = 0; i <= n; i++) xs[i] = l.Lanes[0].Target.X - p / 2 + i * p;
        xs[0] -= ButtOverhang;
        xs[n] += ButtOverhang;
        bool Needed(int lane)
        {
            double x = l.Lanes[lane].Target.X, yg = ground(x, 0);
            // the hillside behind already as high as the crown: nothing to stop the bullets with
            return ground(x, -4.0) - yg < over - 0.5;
        }
        (double Front, double Crown, double Back, double BackZ) Section(double x)
        {
            double gF = ground(x, ButtFrontZ), crown = ground(x, 0) + over;
            double z = ButtFrontZ - ButtWall - CrownWidth - BackSlope * Math.Max(0.5, crown - gF);
            return (gF, crown, ground(x, z), z);
        }
        for (int i = 0; i < n; i++)
        {
            if (!Needed(i)) continue;
            var a = Section(xs[i]); var b = Section(xs[i + 1]);
            float x0 = (float)xs[i], x1 = (float)xs[i + 1];
            float zf = ButtFrontZ, zw = ButtFrontZ - ButtWall, zc = zw - CrownWidth;
            var timber = i % 2 == 0 ? Timber : TimberDark;
            float f0 = (float)a.Front - 0.3f, f1 = (float)b.Front - 0.3f, c0 = (float)a.Crown, c1 = (float)b.Crown;
            // the timber front, its top, the crown, the back slope
            m.Quad(new(x0, f0, zf), new(x1, f1, zf), new(x1, c1, zf), new(x0, c0, zf), Vector3.Back, timber);
            m.Quad(new(x0, c0, zf), new(x1, c1, zf), new(x1, c1, zw), new(x0, c0, zw), Vector3.Up, TimberDark);
            m.Quad(new(x0, c0, zw), new(x1, c1, zw), new(x1, c1, zc), new(x0, c0, zc), Vector3.Up, Grass);
            float bz0 = (float)a.BackZ, bz1 = (float)b.BackZ, bg0 = (float)a.Back - 0.3f, bg1 = (float)b.Back - 0.3f;
            m.Quad(new(x0, c0, zc), new(x1, c1, zc), new(x1, bg1, bz1), new(x0, bg0, bz0), new Vector3(0, 0.55f, -1), Earth);
            // the ends of a run: closed with the bank's profile
            if (i == 0 || !Needed(i - 1)) Cap(m, x0, f0, c0, zf, zw, zc, bz0, bg0, Vector3.Left);
            if (i == n - 1 || !Needed(i + 1)) Cap(m, x1, f1, c1, zf, zw, zc, bz1, bg1, Vector3.Right);
            // the front is solid: a box per lane from its foot to the crown
            float lo = Math.Min(f0, f1), hi = Math.Max(c0, c1);
            solids.Add((new Vector3((x0 + x1) / 2, (lo + hi) / 2, (zf + zw) / 2), new Vector3(x1 - x0, hi - lo, ButtWall)));
        }
    }

    /// <summary>The butt's end: its profile (front, wall top, crown, back slope) as a polygon facing <paramref name="outward"/>.</summary>
    private static void Cap(RangeMesh m, float x, float foot, float crown, float zf, float zw, float zc, float backZ, float backFoot, Vector3 outward)
    {
        var p = new Vector3[] { new(x, foot, zf), new(x, crown, zf), new(x, crown, zc), new(x, backFoot, backZ) };
        m.Quad(p[0], p[1], p[2], p[3], outward, Earth);
    }

    // ---- the firing end -------------------------------------------------------------------------------------------------------------------------

    /// <summary>Which lanes get a mat (rifle and 50 m pistol) and which a table (25 m and shorter): the same rule as the face.</summary>
    public static bool HasMat(int distanceM) => distanceM >= 50 || distanceM == 0;

    /// <summary>
    /// The firing end: for every lane with a firing point, a pad just outside the facade, a mat or a table, a number plate; a light canopy on posts over them
    /// and a red flag on a pole. Empty (a root with nothing) for an unresolved row.
    /// </summary>
    public static RangeBuilt Firing(RangeLayout l, Func<double, double, double> ground, Material? material = null)
    {
        var m = new RangeMesh();
        var root = new Node3D { Name = "RangeFiring" };
        var body = NewBody();
        var lanes = l.Lanes.Where(x => x.Firing != null).ToList();
        if (lanes.Count == 0) return new RangeBuilt(root, 0);
        double p = l.PitchM;
        bool mats = HasMat(l.Row.DistanceM);
        double zRear = lanes[0].Firing!.Value.Z + 1.2;        // the facade's front edge: 1.5 m nearer than the nominal line, the firing point 2.7 m
        float depth = 3.0f;
        var plates = new List<(int, Vector3)>();
        foreach (var lane in lanes)
        {
            var f = lane.Firing!.Value;
            float x = (float)f.X, z0 = (float)f.Z + 1.2f, z1 = z0 - depth;
            // the pad stands on the lowest ground under it, its top level at the firing point's ground
            float top = (float)ground(f.X, f.Z) + 0.05f;
            float low = top - 0.05f;
            foreach (double dx in new[] { -p / 2, p / 2 })
                foreach (float zz in new[] { z0, z1 })
                    low = Math.Min(low, (float)ground(f.X + dx, zz));
            low -= 0.1f;
            m.Box(new Vector3(x, (top + low) / 2, (z0 + z1) / 2), new Vector3((float)p - 0.02f, top - low, depth), Concrete);
            if (mats)
                m.Box(new Vector3(x, top + 0.015f, (float)f.Z), new Vector3(0.8f, 0.03f, 2.0f), Mat);
            else
            {
                // a shooter's table for the pistol: top at 0.85 m, in front of the standing place
                var tc = new Vector3(x, top + 0.43f, (float)f.Z - 0.5f);
                var ts = new Vector3(Math.Min(1.0f, (float)p - 0.3f), 0.86f, 0.5f);
                m.Box(tc with { Y = top + 0.85f - 0.02f }, new Vector3(ts.X, 0.04f, ts.Z), Timber);
                foreach (float lx in new[] { -ts.X / 2 + 0.05f, ts.X / 2 - 0.05f })
                    m.Box(new Vector3(x + lx, top + 0.4f, tc.Z), new Vector3(0.06f, 0.8f, 0.06f), TimberDark);
                body.Add((tc with { Y = top + 0.43f }, ts));
            }
            plates.Add((lane.Number, new Vector3(x, 0, z1 + 0.1f)));
        }
        // the canopy: posts at the front corners of every second pad, a tilted roof from the facade out over the pads
        double xl = lanes[0].Firing!.Value.X - p / 2, xr = lanes[^1].Firing!.Value.X + p / 2;
        float roofFront = (float)lanes[0].Firing!.Value.Z + 1.2f - depth - 0.2f, roofRear = (float)lanes[0].Firing!.Value.Z + 1.2f;
        float yFront = (float)ground((xl + xr) / 2, roofFront) + 2.45f, yRear = yFront + 0.5f;
        var roofC = new Vector3((float)((xl + xr) / 2), (yFront + yRear) / 2, (roofFront + roofRear) / 2);
        float tilt = Mathf.Atan2(yRear - yFront, roofRear - roofFront);
        m.Box(roofC, new Vector3((float)(xr - xl) + 0.4f, 0.08f, Mathf.Sqrt((roofRear - roofFront) * (roofRear - roofFront) + (yRear - yFront) * (yRear - yFront))),
            Roof, new Basis(Vector3.Right, tilt));
        var postXs = new List<double> { xl + 0.1 };
        for (double px = xl + 2 * p; px < xr - 0.5 * p; px += 2 * p) postXs.Add(px);
        postXs.Add(xr - 0.1);
        foreach (double px in postXs)
        {
            float g = (float)ground(px, roofFront + 0.15f), h = yFront + 0.04f - g + 0.3f;
            var c = new Vector3((float)px, g - 0.3f + h / 2, roofFront + 0.15f);
            var s = new Vector3(0.12f, h, 0.12f);
            m.Box(c, s, TimberDark);
            body.Add((c, s));
        }
        // the number plates, hung on the front edge over each lane
        foreach (var (num, spot) in plates)
        {
            // hung from the roof's underside (0.08 m thick), its top touching it
            float roofY = yFront + (spot.Z - roofFront) * Mathf.Tan(tilt) - 0.04f / Mathf.Cos(tilt) - 0.2f;
            var at = spot with { Y = roofY };
            m.Box(at, new Vector3(0.5f, 0.4f, 0.03f), Plate);
            AddNumber(root, num, at + new Vector3(0, 0, 0.02f), 0.3f, both: false, dark: true);
        }
        // the flag's pole, off the left end of the firing line
        float fx = (float)xl - 0.8f, fz = (float)lanes[0].Firing!.Value.Z - 0.6f, fg = (float)ground(fx, fz);
        m.Box(new Vector3(fx, fg - 0.2f + 2.35f, fz), new Vector3(0.07f, 4.7f, 0.07f), Pole);
        body.Add((new Vector3(fx, fg + 1.2f, fz), new Vector3(0.1f, 2.4f, 0.1f)));
        var cloth = new MeshInstance3D
        {
            Name = "Flag", Mesh = Occasions.Festivals.Fahnen.FahnenFlag.Cloth(), MaterialOverride = FlagMaterial(),
            Transform = new Transform3D(Basis.FromScale(new Vector3(0.9f, 0.6f, 1f)), new Vector3(fx + 0.04f, fg + 4.0f, fz)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(cloth);
        Finish(root, m, body, material);
        return new RangeBuilt(root, m.Triangles + 96);
    }

    private static ShaderMaterial? _flag;

    /// <summary>The range flag's cloth: the festival flag's shader, rippling by <c>TIME</c> in the shader (no mesh change), the cross painted over in the red.</summary>
    private static ShaderMaterial FlagMaterial()
    {
        if (_flag != null) return _flag;
        var red = new Color(0.80f, 0.08f, 0.08f);
        _flag = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/flag_cloth.gdshader") };
        _flag.SetShaderParameter("field", red);
        _flag.SetShaderParameter("cross_colour", red);
        _flag.SetShaderParameter("swing", 0.15f);
        return _flag;
    }

    // ---- shared parts -------------------------------------------------------------------------------------------------------------------------

    private static List<(Vector3, Vector3)> NewBody() => new();

    private static void Finish(Node3D root, RangeMesh m, List<(Vector3, Vector3)> solids, Material? material)
    {
        root.AddChild(new MeshInstance3D { Name = "Structure", Mesh = m.Build(), MaterialOverride = material ?? NewMaterial() });
        if (solids.Count == 0) return;
        var sb = new StaticBody3D { Name = "Solid", CollisionLayer = World.TreeColliders.Layer, CollisionMask = 0 };
        foreach (var (c, s) in solids)
            sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = s }, Position = c });
        root.AddChild(sb);
    }

    /// <summary>A lane's number as lettering facing +Z (never mirrored: a Label3D reads from its front), another turned half round for a two-sided frame.</summary>
    private static void AddNumber(Node3D root, int number, Vector3 at, float height, bool both, bool dark = false)
    {
        const int fontSize = 64;
        Label3D One(float yaw, float z) => Styles.ZoomRanges.Track(new Label3D
        {
            Name = "Number" + number,
            Text = number.ToString(),
            Font = Interiors.NeonSign.SignFont(),
            FontSize = fontSize,
            PixelSize = height / fontSize / 0.72f,
            Modulate = dark ? new Color(0.12f, 0.12f, 0.13f) : new Color(0.97f, 0.97f, 0.93f),
            OutlineSize = dark ? 0 : 8,
            OutlineModulate = new Color(0.12f, 0.12f, 0.13f),
            Shaded = false,
            DoubleSided = false,
            VisibilityRangeEnd = 140f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = new Transform3D(new Basis(Vector3.Up, yaw), at with { Z = at.Z * z }),
        });
        root.AddChild(One(0, 1));
        if (both) root.AddChild(One(Mathf.Pi, -1));
    }

    // ---- the model viewer (--models): each end of a few ranges, on level ground ------------------------------------------------------------------

    private static RangeLayout Sample(int distance, double length, bool resolved)
    {
        var a = UnitSport.Terrain.Format.ShootingPoint.FromLv95(2600000, 1200000, 500);
        var b = UnitSport.Terrain.Format.ShootingPoint.FromLv95(2600000 + length, 1200000, 500);
        var row = new UnitSport.Terrain.Format.ShootingRangeRecord("sample", a, b, resolved ? distance : 0,
            resolved ? UnitSport.Terrain.Format.ShootingSide.Left : UnitSport.Terrain.Format.ShootingSide.None,
            resolved ? UnitSport.Terrain.Format.ShootingPoint.FromLv95(2600000, 1200000 + distance, 500) : null,
            resolved ? UnitSport.Terrain.Format.ShootingPoint.FromLv95(2600000 + length, 1200000 + distance, 500) : null, "sample",
            resolved ? UnitSport.Terrain.Format.ShootingConfidence.Mapped : UnitSport.Terrain.Format.ShootingConfidence.Unresolved, "", "");
        return RangeLayout.Of(row, []);
    }

    [Showcase("Shooting range")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcases()
    {
        foreach (var (label, dist, len, resolved) in new[] { ("300 m", 300, 17.0, true), ("50 m", 50, 9.6, true), ("25 m", 25, 4.5, true), ("Unresolved", 0, 6.8, false) })
        {
            var l = Sample(dist, len, resolved);
            yield return ($"Targets {label}", () => Targets(l, l.TableGround).Root);
            if (resolved)
                yield return ($"Firing {label}", () =>
                {
                    var built = Firing(l, l.TableGround).Root;
                    built.Position = new Vector3(0, 0, -(float)l.Lanes[0].Firing!.Value.Z);   // the firing end next to the origin
                    var holder = new Node3D();
                    holder.AddChild(built);
                    return holder;
                });
        }
        foreach (var t in Enum.GetValues<TargetType>())
            yield return ($"Face {t}", () =>
            {
                var m = new RangeMesh();
                var solids = NewBody();
                AddFrame(m, solids, t, 0, 0, RangeLayout.FaceHeightFor(t == TargetType.Rifle300 ? 300 : 50), both: false, detail: true);
                var root = new Node3D();
                Finish(root, m, solids, null);
                return root;
            });
    }
}

/// <summary>Flat-shaded vertex-coloured triangles in a list, baked into one <see cref="ArrayMesh"/>: no normals, colours linear, front faces clockwise as Godot wants.</summary>
public sealed class RangeMesh
{
    private readonly List<Vector3> _v = new();
    private readonly List<Color> _c = new();
    private readonly List<int> _i = new();

    public int Triangles => _i.Count / 3;
    public int Vertices => _v.Count;

    private int Add(Vector3 p, Color c)
    {
        _v.Add(p);
        _c.Add(c.SrgbToLinear() with { A = c.A });
        return _v.Count - 1;
    }

    /// <summary>A triangle seen from the side <paramref name="outward"/> points to (the winding is fixed to show it from there).</summary>
    public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Color colour)
    {
        bool ccw = (b - a).Cross(c - a).Dot(outward) > 0;   // counter-clockwise seen from outside: reversed, Godot's front is clockwise
        int ia = Add(a, colour), ib = Add(b, colour), ic = Add(c, colour);
        if (ccw) { _i.Add(ia); _i.Add(ic); _i.Add(ib); }
        else { _i.Add(ia); _i.Add(ib); _i.Add(ic); }
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Color colour)
    {
        Tri(a, b, c, outward, colour);
        Tri(a, c, d, outward, colour);
    }

    /// <summary>A box, optionally turned about its centre.</summary>
    public void Box(Vector3 centre, Vector3 size, Color colour, Basis? turn = null)
    {
        var t = turn ?? Basis.Identity;
        var h = size / 2;
        Vector3 P(int sx, int sy, int sz) => centre + t * new Vector3(sx * h.X, sy * h.Y, sz * h.Z);
        Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), t * Vector3.Back, colour);
        Quad(P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), t * Vector3.Forward, colour);
        Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), t * Vector3.Left, colour);
        Quad(P(1, -1, 1), P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), t * Vector3.Right, colour);
        Quad(P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), P(-1, 1, -1), t * Vector3.Up, colour);
        Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), t * Vector3.Down, colour);
    }

    /// <summary>Another mesh's triangles under a transform (a proper rotation keeps their winding).</summary>
    public void Append(RangeMesh other, Transform3D xf)
    {
        int start = _v.Count;
        for (int k = 0; k < other._v.Count; k++)
        {
            _v.Add(xf * other._v[k]);
            _c.Add(other._c[k]);
        }
        foreach (int i in other._i) _i.Add(start + i);
    }

    public ArrayMesh Build()
    {
        ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        if (_v.Count == 0) return mesh;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _v.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _c.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = _i.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}

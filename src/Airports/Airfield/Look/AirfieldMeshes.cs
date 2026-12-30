using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// An airfield's plan laid on its ground as arrays (#2607), all of it on a worker: the paint draped on the leaves' own triangles and
/// cut into cells, the lights as points, the small furniture by cell, the rest as places. Metres in the airport's frame (x east, z south).
/// </summary>
public sealed class AirfieldMeshes
{
    /// <summary>The paint's and the furniture's cells, metres; the fine lines are drawn to <see cref="FineEnd"/>, the runways' to <see cref="BroadEnd"/>.</summary>
    public const double Cell = 192;
    public const float FineEnd = 750, BroadEnd = 9000, FurnitureEnd = 450;

    /// <summary>Laid this far above the ground's own triangles: under the shader's pull toward the eye, over the lattice's rounding.</summary>
    private const double Lift = 0.02;
    /// <summary>A stretch of paint is halved until its middle is this near the ground.</summary>
    private const double Drape = 0.012;

    public readonly record struct PaintCell(RoadMeshBuilder.MeshData Data, bool Fine);
    public sealed record LightData(Vector3[] Vertices, Vector3[] Normals, Color[] Colors, Vector2[] Uvs, Vector2[] Uv2s, int[] Indices);

    public required AirportSite Site { get; init; }
    public required AirfieldPlan Plan { get; init; }
    public List<PaintCell> Paint { get; } = [];
    public LightData? Lights { get; private set; }
    /// <summary>Light fittings, PAPI boxes, approach masts: small things, by cell.</summary>
    public List<PierMeshBuilder.MeshData> Furniture { get; } = [];
    public List<(Transform3D At, PierMeshBuilder.MeshData Mesh)> Signs { get; } = [];
    public List<(Transform3D At, float Height)> Masts { get; } = [];
    public StreetLights.PoolData? Pools { get; private set; }
    public List<Vector3> Windsocks { get; } = [];
    public List<(Transform3D At, TowerPlan Plan)> Towers { get; } = [];
    /// <summary>Each tower's door at the ground (#2642): it looks along -Z, away from the wall it is in.</summary>
    public List<Transform3D> TowerDoors { get; } = [];
    public List<(Transform3D At, FireStationPlan Plan)> FireStations { get; } = [];
    /// <summary>Of the ground asked for, the share that was not there: over a little, it is built again later.</summary>
    public double Missing { get; private set; }
    public int PaintTriangles { get; private set; }
    /// <summary>The realistic styles' concrete and the rubber on it (#3366); null when made for another style.</summary>
    public (List<ApronSheet.Data> Slabs, List<ApronSheet.Data> Wear)? Surface { get; private set; }
    /// <summary>With <see cref="Surface"/>: the asphalt of taxiways and runways.</summary>
    public List<ApronSheet.Data> Asphalt { get; private set; } = [];
    /// <summary>With <see cref="Surface"/>: the aprons' floodlights in the realistic styles, the masts first.</summary>
    public List<ApronFlood> Floods { get; private set; } = [];
    public ApronSheet.Data? FloodPool { get; private set; }
    /// <summary>The ground it lies on: outdated once some of it is no longer what it was (a terminal has laid its own).</summary>
    public LeafRead? Read { get; private set; }

    /// <param name="solidOnly">Only what a body can touch: a server's bots.</param>
    /// <param name="surface">With the realistic styles' own ground.</param>
    public static AirfieldMeshes Build(AirportSite site, AirfieldPlan plan, AirfieldSurvey ground, bool solidOnly, bool surface = false)
    {
        var m = new AirfieldMeshes { Site = site, Plan = plan };
        m.Standing(ground, solidOnly);
        if (!solidOnly)
        {
            m.AddPaint(ground);
            m.AddLights(ground);
            m.AddPools(ground);
            if (surface)
            {
                m.Surface = (ApronSheet.Slabs(site, ground), ApronSheet.Wear(site, ground));
                m.Asphalt = PavementSheet.Lay(site, ground);
                m.Floods = ApronFloods.Of(m, ground);
                m.FloodPool = ApronFloods.Pool(m.Floods, ground);
            }
        }
        m.Read = ground.Read;
        m.Missing = ground.Asked == 0 ? 0 : (double)ground.Missing / ground.Asked;
        return m;
    }

    private static (int, int) CellOf(SitePoint p) => ((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Y / Cell));

    private static readonly Color White = new Color(0.90f, 0.90f, 0.87f).SrgbToLinear(), Yellow = new Color(0.96f, 0.74f, 0.08f).SrgbToLinear(),
        Red = new Color(0.80f, 0.10f, 0.08f).SrgbToLinear();

    // ---- paint ----

    private sealed class Sheet
    {
        public readonly List<Vector3> V = [];
        public readonly List<Color> C = [];
        public readonly List<Vector2> Uv = [], Uv2 = [];
        public readonly List<int> I = [];
    }

    private void AddPaint(AirfieldSurvey ground)
    {
        var sheets = new Dictionary<(int, int, bool), Sheet>();
        foreach (var line in Plan.Paint)
        {
            bool fine = line.Part is not (PaintPart.ThresholdStripe or PaintPart.ThresholdBar or PaintPart.Designator or PaintPart.CentreLine or PaintPart.SideStripe
                or PaintPart.AimingPoint or PaintPart.Touchdown or PaintPart.DisplacedArrow);
            Lay(sheets, ground, line.Points, line.Width, line.Colour, fine,
                far: line.Part is PaintPart.ThresholdStripe or PaintPart.ThresholdBar or PaintPart.Designator or PaintPart.DisplacedArrow);
        }
        foreach (var w in Plan.Windsocks.Where(w => w.Circle))   // the ring a windsock stands in, 15 m across
            Lay(sheets, ground, Enumerable.Range(0, 25).Select(i => w.At + SitePoint.Dir(i * 15) * 6.9).ToArray(), 1.2, PaintColour.White, fine: true);
        foreach (var ((_, _, fine), s) in sheets.OrderBy(s => s.Key))
        {
            Paint.Add(new(new(s.V.ToArray(), s.C.ToArray(), s.Uv.ToArray(), s.Uv2.ToArray(), s.I.ToArray()), fine));
            PaintTriangles += s.I.Count / 3;
        }
    }

    private static void Lay(Dictionary<(int, int, bool), Sheet> sheets, AirfieldSurvey ground, SitePoint[] points, double width, PaintColour paint, bool fine, bool far = false)
    {
        var colour = paint switch { PaintColour.White => White, PaintColour.Yellow => Yellow, _ => Red };
        var side = new SitePoint[points.Length];
        for (int i = 0; i < points.Length; i++) side[i] = PathLine.Side(points, i) * (width / 2);
        int strips = Math.Max(1, (int)Math.Ceiling(width / 2.4));
        double along = 0;
        for (int i = 1; i < points.Length; i++)
        {
            double length = points[i - 1].DistanceTo(points[i]);
            for (int k = 0; k < strips; k++)
            {
                double l = -1 + 2.0 * k / strips, r = -1 + 2.0 * (k + 1) / strips;
                Piece(points[i - 1] + side[i - 1] * l, points[i - 1] + side[i - 1] * r, points[i] + side[i] * l, points[i] + side[i] * r, l, r, along, length);
            }
            along += length;
        }

        void Piece(SitePoint al, SitePoint ar, SitePoint bl, SitePoint br, double l, double r, double at, double length)
        {
            // long stretches first, then halved while the ground bends away under them
            int n = Math.Max(1, (int)Math.Ceiling(length / 24));
            var (pl, pr) = (ground.At(al, Lift), ground.At(ar, Lift));
            var (sl, sr) = (al, ar);
            for (int i = 1; i <= n; i++)
            {
                double t = (double)i / n;
                var (ql, qr) = (al + (bl - al) * t, ar + (br - ar) * t);
                var (vl, vr) = (ground.At(ql, Lift), ground.At(qr, Lift));
                Split(sl, sr, ql, qr, pl, pr, vl, vr, at + length * (i - 1) / n, length / n);
                (sl, sr, pl, pr) = (ql, qr, vl, vr);
            }

            void Split(SitePoint a, SitePoint b, SitePoint c, SitePoint d, Vector3 pa, Vector3 pb, Vector3 pc, Vector3 pd, double from, double len)
            {
                if (len > 0.8)
                {
                    var (ml, mr) = ((a + c) * 0.5, (b + d) * 0.5);
                    var (gl, gr) = (ground.At(ml, Lift), ground.At(mr, Lift));
                    bool bends = Math.Abs(gl.Y - (pa.Y + pc.Y) / 2) > Drape || Math.Abs(gr.Y - (pb.Y + pd.Y) / 2) > Drape;
                    if (!bends && len > 5)
                    {
                        // a hump may hide between the ends and the middle
                        var (q1, q3) = (ground.At((a + ml) * 0.5, Lift), ground.At((ml + c) * 0.5, Lift));
                        bends = Math.Abs(q1.Y - (3 * pa.Y + pc.Y) / 4) > Drape || Math.Abs(q3.Y - (pa.Y + 3 * pc.Y) / 4) > Drape;
                    }
                    if (bends)
                    {
                        Split(a, b, ml, mr, pa, pb, gl, gr, from, len / 2);
                        Split(ml, mr, c, d, gl, gr, pc, pd, from + len / 2, len / 2);
                        return;
                    }
                }
                var (cx, cy) = CellOf((a + d) * 0.5);
                if (!sheets.TryGetValue((cx, cy, fine), out var s)) sheets[(cx, cy, fine)] = s = new();
                int v = s.V.Count;
                s.V.AddRange([pa, pb, pc, pd]);
                for (int k = 0; k < 4; k++) { s.C.Add(colour); s.Uv2.Add(new(6, 0)); }
                // the road shader dissolves a line once it is thin on the screen, by how fast v runs; what is read from an approach keeps a level v and stays
                float v0 = far ? 0 : (float)l, v1 = far ? 0 : (float)r;
                s.Uv.Add(new((float)from, v0)); s.Uv.Add(new((float)from, v1));
                s.Uv.Add(new((float)(from + len), v0)); s.Uv.Add(new((float)(from + len), v1));
                s.I.AddRange([v, v + 2, v + 3, v, v + 3, v + 1]);   // left to right, forward: seen from above
            }
        }
    }

    // ---- lights ----

    private static readonly Color[] LightColours =
        [new(1f, 0.95f, 0.85f), new(1f, 0.86f, 0.62f), new(1f, 0.62f, 0.08f), new(1f, 0.05f, 0.03f), new(0.05f, 1f, 0.35f), new(0.12f, 0.28f, 1f)];

    /// <summary>The back colour's number in the shader.</summary>
    private static int BackOf(LightColour c) => c switch { LightColour.Yellow => 1, LightColour.Red => 2, LightColour.Green => 3, _ => 0 };

    private static float ByDay(LightPart part) => part switch
    {
        LightPart.Papi => 1f, LightPart.ApproachFlash => 0.9f, LightPart.RunwayGuard => 0.7f, LightPart.StopBar => 0.6f, LightPart.Approach or LightPart.ApproachSide => 0.45f,
        LightPart.RunwayEdge or LightPart.Threshold or LightPart.WingBar or LightPart.RunwayEnd => 0.22f,
        _ => 0f,
    };

    private void AddLights(AirfieldSurvey ground)
    {
        var (v, n, c, uv, uv2, idx) = (new List<Vector3>(), new List<Vector3>(), new List<Color>(), new List<Vector2>(), new List<Vector2>(), new List<int>());
        void Point(Vector3 at, Vector3 beam, Color colour, float day, float kind, float data)
        {
            int k = v.Count;
            for (int i = 0; i < 4; i++)
            {
                v.Add(at); n.Add(beam); c.Add(colour with { A = day }); uv2.Add(new(kind, data));
                uv.Add(new(i is 0 or 3 ? -1 : 1, i < 2 ? -1 : 1));
            }
            idx.AddRange([k, k + 1, k + 2, k, k + 2, k + 3]);
        }
        static Vector3 Dir(double heading) { var d = SitePoint.Dir(heading); return new((float)d.X, 0, (float)-d.Y); }

        var small = new Dictionary<(int, int), PropBuilder>();
        PropBuilder Furnish(SitePoint p)
        {
            var key = CellOf(p);
            if (!small.TryGetValue(key, out var b)) small[key] = b = new();
            return b;
        }

        var levels = Plan.Approaches.Select(a => ground.At(a.Threshold).Y).ToArray();
        foreach (var l in Plan.Lights)
        {
            var foot = ground.At(l.At);
            float up = (float)l.Up;
            if (l.Part is LightPart.Approach or LightPart.ApproachSide or LightPart.ApproachFlash && l.Up > 0.1)
            {
                // level with the threshold where the ground falls away, on masts
                up = Math.Clamp(levels[l.Group] - foot.Y + up, up, 25);
                if (up > 0.8f)
                {
                    var b = Furnish(l.At);
                    b.Place = new(Basis.Identity, foot);
                    b.Drum(Vector3.Zero, up - 0.1f, up > 5 ? 0.12f : 0.05f, 0.04f, PropBuilder.Paint(0.85f, 0.42f, 0.12f), 5);
                }
            }
            var at = foot + Vector3.Up * (up + 0.02f);
            var colour = LightColours[(int)l.Colour];
            var beam = double.IsNaN(l.Heading) ? Vector3.Up : Dir(l.Heading);
            var (kind, data) = l.Part switch
            {
                LightPart.ApproachFlash => (3f, Run(l)),
                LightPart.RunwayGuard => (4f, l.Group),
                LightPart.StopBar => (5f, l.Group),
                _ when double.IsNaN(l.Heading) => (1f, 0f),
                _ when l.Back is { } back => (7f, BackOf(back)),
                _ => (0f, 0f),
            };
            Point(at, beam, colour, ByDay(l.Part), kind, data);
            if (l.Up is > 0.1 and < 1 && l.Part is not (LightPart.Approach or LightPart.ApproachSide or LightPart.ApproachFlash))
            {
                var b = Furnish(l.At);
                b.Place = new(Basis.Identity, foot);
                AirfieldModels.EdgeLight(b, up, colour with { A = 1 });
            }
        }
        // a flasher's place in its run, the outermost first
        float Run(AirfieldLight l)
        {
            var t = Plan.Approaches[l.Group].Threshold;
            double far = 0, near = double.MaxValue;
            foreach (var o in Plan.Lights)
                if (o.Part == LightPart.ApproachFlash && o.Group == l.Group) { double d = o.At.DistanceTo(t); far = Math.Max(far, d); near = Math.Min(near, d); }
            return far - near < 1 ? 0 : (float)((far - l.At.DistanceTo(t)) / (far - near));
        }

        foreach (var p in Plan.Papis)
        {
            // one level for the four, or the angles would differ
            float level = p.Units.Max(u => ground.At(u).Y) + 0.5f;
            for (int i = 0; i < p.Units.Length; i++)
            {
                var foot = ground.At(p.Units[i]);
                Point(foot with { Y = level }, Dir(p.Heading + 180), Colors.White, ByDay(LightPart.Papi), 2, (float)p.Settings[i]);
                var b = Furnish(p.Units[i]);
                b.Place = PropBuilder.Stand(foot with { Y = level - 0.5f }, p.Heading + 180);
                AirfieldModels.PapiUnit(b);
            }
        }
        // red lights on what stands high, the beacon on the tower
        foreach (var (at, height) in Masts) Point(at.Origin + Vector3.Up * (height + 0.3f), Vector3.Up, LightColours[(int)LightColour.Red], 0, 1, 0);
        for (int i = 0; i < Towers.Count; i++)
        {
            var (at, tower) = Towers[i];
            if (i == 0) Point(at.Origin + Vector3.Up * AirfieldModels.BeaconHeight(tower), Vector3.Up, Colors.White, 0.5f, 6, 0);
            Point(at.Origin + new Vector3(0.9f, (float)tower.CabFloor + 7.2f, 0.9f), Vector3.Up, LightColours[(int)LightColour.Red], 0, 1, 0);
        }
        foreach (var w in Windsocks) Point(w + Vector3.Up * (AirfieldModels.SockMast + 0.6f), Vector3.Up, LightColours[(int)LightColour.Red], 0, 1, 0);

        if (idx.Count > 0) Lights = new(v.ToArray(), n.ToArray(), c.ToArray(), uv.ToArray(), uv2.ToArray(), idx.ToArray());
        foreach (var (_, b) in small.OrderBy(s => s.Key)) Furniture.Add(b.Data());
    }

    // ---- what stands ----

    private void Standing(AirfieldSurvey ground, bool solidOnly)
    {
        foreach (var m in Plan.Masts) Masts.Add((PropBuilder.Stand(ground.At(m.At), m.Heading), (float)m.Height));
        foreach (var w in Plan.Windsocks) Windsocks.Add(ground.At(w.At));
        foreach (var t in Plan.Towers)
        {
            Towers.Add((PropBuilder.Stand(Foot(t.At, t.Building), t.Heading), t));
            var (door, outward) = TowerDoor(t);
            TowerDoors.Add(PropBuilder.Stand(ground.At(door), outward));
        }
        foreach (var f in Plan.FireStations) FireStations.Add((PropBuilder.Stand(f.Building < 0 ? ground.At(f.At) : Foot(f.At, f.Building), f.Heading), f));
        if (solidOnly) return;
        foreach (var s in Plan.Signs)
        {
            var b = new PropBuilder();
            AirfieldModels.Sign(b, s.Panels, (float)s.PanelHeight);
            Signs.Add((PropBuilder.Stand(ground.At(s.At), s.Heading + 180), b.Data()));
        }

        // in the back of the shaft, or in the longest free wall of the building it stands on
        (SitePoint At, double Outward) TowerDoor(TowerPlan t)
        {
            if (t.Building < 0) return (t.At - SitePoint.Dir(t.Heading) * t.Shaft, SiteGeometry.Normalize(t.Heading + 180));
            var (at, outward, _) = TerminalTowers.Door(Site, Site.Buildings[t.Building]);
            return (at, outward);
        }

        // a mapped building stands on the lowest ground round it, as its solid does
        Vector3 Foot(SitePoint at, int building)
        {
            var foot = ground.At(at);
            if (building < 0) return foot;
            var ring = Site.Buildings[building].Outline.Outer;
            return foot with { Y = ring.Min(p => ground.At(p).Y) };
        }
    }

    // ---- the floodlights' pools ----

    private const double PoolLong = 62, PoolWide = 44;
    private static readonly Color Flood = new(1f, 0.93f, 0.78f, 1f);

    /// <summary>Each mast's light on the ground before it: a disc of 8 by 8 patches laid on the ground, the shader's UV -1..1 across.</summary>
    private void AddPools(AirfieldSurvey ground)
    {
        if (Plan.Masts.Count == 0) return;
        var (v, c, uv, idx) = (new List<Vector3>(), new List<Color>(), new List<Vector2>(), new List<int>());
        const int n = 8;
        foreach (var m in Plan.Masts)
        {
            double size = m.Height / 22;
            var u = SitePoint.Dir(m.Heading);
            var right = new SitePoint(u.Y, -u.X);
            int start = v.Count;
            for (int j = 0; j <= n; j++)
                for (int i = 0; i <= n; i++)
                {
                    double x = 2.0 * i / n - 1, y = 2.0 * j / n - 1;
                    v.Add(ground.At(m.At + right * (x * PoolWide * size) + u * ((y + 0.82) * PoolLong * size), 0.05));
                    c.Add(Flood);
                    uv.Add(new((float)x, (float)y));
                }
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int a = start + j * (n + 1) + i;
                    idx.AddRange([a, a + n + 1, a + n + 2, a, a + n + 2, a + 1]);
                }
        }
        Pools = new(v.ToArray(), c.ToArray(), uv.ToArray(), idx.ToArray());
    }
}

using System.Collections.Concurrent;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Styles;

namespace UnitSport.Avatar.Fleet;

/// <summary>
/// The same aircraft in the realistic styles (#3351): from the same rows of the table, with the same nodes for <see cref="AirlinerRig"/> to
/// move, but smooth surfaces with true normals, and windows, doors, joints and colours drawn by <c>real_aircraft.gdshader</c>. The cabin one
/// walks through stays as it is, inside the skin.
/// </summary>
public sealed partial class FleetMeshBuilder
{
    /// <summary>0: the other styles' model; 1 and 2 the realistic styles'.</summary>
    private readonly int _tier;
    /// <summary>One seen from afar, or one of those there are too many of.</summary>
    private bool _far;
    /// <summary>How far inside the skin the walls of the cabin begin, m; 0: they are the skin.</summary>
    private float Under => _tier > 0 ? 0.012f : 0f;

    /// <summary>Which model the applied style wants.</summary>
    internal static int Tier => StyleKit.Applied switch { VisualStyle.RealisticHigh => 2, VisualStyle.RealisticLow => 1, _ => 0 };

    private int Sides => _far ? 14 : _tier > 1 ? 40 : 28;
    /// <summary>Of a jet engine's cowl, lip and duct, metres wide and seen from a few steps: no corners in its outline.</summary>
    private int CowlSides => _far ? Sides : 2 * Sides;

    private static readonly Color Strut = new(0.72f, 0.73f, 0.75f), Tyre = new(0.13f, 0.13f, 0.135f), Hub = new(0.62f, 0.63f, 0.65f), WingPaint = new(0.70f, 0.72f, 0.74f),
        Duct = new(0.17f, 0.175f, 0.19f), Lining = new(0.45f, 0.45f, 0.46f), Exhaust = new(0.44f, 0.41f, 0.38f), Steel = new(0.86f, 0.87f, 0.89f);

    // ---- the paint --------------------------------------------------------------------------------------

    private static readonly ConcurrentDictionary<(string, string), ShaderMaterial> Paints = new();

    /// <summary>What a mesh of these is drawn with that is one surface: the plain one's.</summary>
    public static Material FarMaterial(AircraftType type, AirlineScheme scheme) => Tier > 0 ? PaintOf(type, scheme) : HumanMeshBuilder.VehicleMaterial();

    private static ShaderMaterial PaintOf(AircraftType type, AirlineScheme scheme) => Paints.GetOrAdd((type.Code, scheme.Code), static (_, of) => new FleetMeshBuilder(of.type, of.scheme).Paint(), (type, scheme));

    /// <summary>Gives an aircraft's own surfaces their paint, over what <see cref="MeshScratch.Paint"/> gave them.</summary>
    private static void PaintAirframe(MeshInstance3D instance, AircraftType type, AirlineScheme scheme)
    {
        if (instance.Mesh is not ArrayMesh mesh) return;
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            if (mesh.SurfaceGetName(i) == AirframeMesh.Surface) instance.SetSurfaceOverrideMaterial(i, PaintOf(type, scheme));
    }

    private static readonly StringName CabinLight = "cabin_light";

    /// <summary>How much an aircraft's cabin is lit by night, on every mesh of it under <paramref name="root"/>; the other styles' shader has no such thing. On a change only.</summary>
    public static void LightCabin(Node root, float light)
    {
        if (Tier == 0) return;
        if (root is MeshInstance3D mesh) mesh.SetInstanceShaderParameter(CabinLight, light);
        for (int i = 0, n = root.GetChildCount(); i < n; i++) LightCabin(root.GetChild(i), light);
    }

    private ShaderMaterial Paint()
    {
        var m = StyleKit.Own("res://shaders/real_aircraft.gdshader");
        void Set(string name, Variant value) => m.SetShaderParameter(name, value);
        static Vector3 Linear(Color c) => c.SrgbToLinear() is var l ? new Vector3(l.R, l.G, l.B) : default;
        int belly = 0;
        while (belly < _k.H.Length - 1 && _k.H[belly] + _k.H[belly + 1] < -1.2f) belly++;
        Set("belly_colour", Linear(_belly));
        Set("belly_y", _k.Levels[belly]);
        if (_s.Line is { } line)
        {
            Set("line_colour", Linear(Rgb(line)));
            Set("line_y", new Vector2(_k.Levels[_k.LineRow], _k.Levels[_k.LineRow + 1]));
        }
        if (_s.Rear)
        {
            Set("rear_colour", Linear(_fin[0]));
            Set("rear", new Vector2(_k.NoseZ - _k.FinFront(0f), _k.FinFront(0f) - _k.FinFront(1f)));
        }
        float Middle(int row) => row < 0 ? -100f : (_k.Levels[row] + _k.Levels[row + 1]) / 2;
        Set("windows", new Vector4(Middle(_k.WindowRow), Middle(_k.UpperRow), _t.Windows.From, _t.Windows.To));
        Set("window", new Vector3(_t.WindowPitch, _t.Window.Width, _t.Window.Height));
        var nose = _k.Nose;
        Set("nose", new Vector4(nose.Radome * _k.NoseScale, _k.CentreY, _k.HalfH, nose.Panes.Max(p => p.X) * _k.NoseScale + 0.3f));
        Vector2 Pane(float x, float y) => new(x * _k.NoseScale, y * _k.HalfH);
        var panes = new Vector2[12];
        for (int i = 0; i < nose.Panes.Length; i++) panes[i] = Pane(nose.Panes[i].X, nose.Panes[i].Y);
        Set("panes", nose.Panes.Length / 4);
        Set("deck_pane", panes);
        Set("pane_look", new Vector2(nose.Round, nose.Rim));
        if (nose.Cut != Vector4.Zero)
        {
            Vector2 a = Pane(nose.Cut.X, nose.Cut.Y), b = Pane(nose.Cut.Z, nose.Cut.W);
            Set("pane_cut", new Vector4(a.X, a.Y, b.X, b.Y));
        }
        Set("bay", new Vector3(_t.NoseGear - 0.38f * _t.Width, _t.NoseGear + 0.14f * _t.Width, 0.085f * _t.Width));
        Set("hull_length", _t.Length);

        var doors = new List<(Vector4 At, Vector2 Y)>();
        var high = new Vector2(_k.Levels[_k.DoorFrom], _k.Levels[_k.DoorTo + 1]);
        foreach (var d in _t.Doors) doors.Add((new(d.FromNose, d.Side, _t.DoorWidth / 2, 1f), high));
        foreach (float exit in _t.Exits) doors.Add((new(exit, 0f, _t.DoorWidth / 2, 1f), high));
        // the holds' doors, on the right side ahead of the wing and behind it
        float first = _t.Doors.Min(d => d.FromNose), last = _t.Doors.Max(d => d.FromNose), behind = _t.WingAt + _t.RootChord, wide = Mathf.Clamp(0.23f * _t.Width, 0.5f, 1.35f);
        var hold = new Vector2(_k.CentreY - 0.74f * _k.HalfH, Mathf.Min(_k.Floor - 0.08f, _k.CentreY - 0.16f * _k.HalfH));
        if (_t.WingAt - first > 4f * wide) doors.Add((new((first + _t.WingAt) / 2 + 0.3f, -1f, wide, 0f), hold));
        if (last - behind > 4f * wide) doors.Add((new((last + behind) / 2, -1f, wide, 0f), hold));
        // the hatches over the wing
        if (_t.Width is > 3.5f and < 4.2f && _t.Exits.Length == 0 && !_t.TTail)
            foreach (float at in new[] { -0.45f, 0.45f }) doors.Add((new(_t.WingAt + 0.42f * _t.RootChord + at, 0f, 0.27f, 0f), new(_k.Floor + 0.42f, _k.Floor + 1.4f)));
        int n = Math.Min(doors.Count, 16);
        var places = new Vector4[16];
        var heights = new Vector2[16];
        for (int i = 0; i < n; i++) (places[i], heights[i]) = doors[i];
        Set("doors", n);
        Set("door", places);
        Set("door_y", heights);
        return m;
    }

    // ---- the nodes --------------------------------------------------------------------------------------

    private IEnumerable<Piece> RealPieces()
    {
        var body = new AirframeMesh();
        ArrayMesh inner = new();
        if (_t.Walkable)
        {
            var b = new MeshScratch();
            Fuselage(b);
            Cabin(b);
            inner = b.Build();
            // the skin round the cabin throws no shadow: the walls inside it do, with the sun through their windows
            var skin = new AirframeMesh();
            float front = CabinFront, rear = FleetCabin.Of(_t).Rear;
            RealSkin(skin, rear, front);
            RealSkin(body, front, _k.NoseZ);
            RealSkin(body, _k.HullEnd, rear);
            Jambs(body);
            yield return new("Skin", Transform3D.Identity, skin.AddTo(new()), false, false);
        }
        else
        {
            RealSkin(body, _k.HullEnd, _k.NoseZ);
            if (_t.OwnStairs) Entrance(body);
        }
        RealTailEnd(body);
        RealWings(body);
        RealEngines(body);
        RealTail(body);
        RealBelly(body);
        Aerials(body);
        yield return new("Body", Transform3D.Identity, body.AddTo(inner), true);
        if (Titles() is { } titles) yield return new("Titles", Transform3D.Identity, titles, false);

        foreach (int sg in new[] { 1, -1 })
        {
            string s = sg > 0 ? "L" : "R";
            yield return RealFlap($"FlapIn{s}", sg, _k.RootX + 0.1f, _k.KinkX - 0.1f);
            yield return RealFlap($"FlapOut{s}", sg, _k.KinkX + 0.1f, FlapEnd);
            yield return RealFlap($"Aileron{s}", sg, AileronFrom, AileronTo);
            yield return RealSpoilers($"Spoiler{s}", sg);
            yield return RealElevator($"Elevator{s}", sg);
            yield return RealMainGear($"GearMain{s}", sg);
        }
        for (int i = 0; i < _t.Engines.Length; i++)
            foreach (int sg in new[] { 1, -1 }) yield return RealFan($"Fan{i * 2 + (sg > 0 ? 0 : 1)}", _t.Engines[i], sg);
        yield return RealRudder();
        yield return RealNoseGear();
        if (_t.BellyWheels > 0) yield return RealBellyGear();
        if (_t.Walkable)
            for (int i = 0; i < _t.Doors.Length; i++) yield return _tier > 0 ? RealDoor(i) : DoorLeaf(i);
        else if (_t.OwnStairs) yield return DoorStairs();
    }

    private static Piece RealPiece(string name, AirframeMesh m, Vector3 pivot, Basis basis) => new(name, new Transform3D(basis, Flip(pivot)), m.AddTo(new()), false);
    private static AirframeMesh At(Vector3 pivot, Basis? basis = null) => new(new Transform3D(basis ?? Basis.Identity, Flip(pivot)));

    // ---- the fuselage -----------------------------------------------------------------------------------

    /// <summary>A place on the hull as the other styles' builder names it: the share of the half height, on a side.</summary>
    private Vector3 Outer(float z, float h, int sg) => _tier > 0 ? _k.RealOut(z, sg * Mathf.Acos(h), -Under) : _k.Out(z, h, sg);

    private float DoorTop => Mathf.Acos(_k.H[_k.DoorTo + 1]);
    private float DoorFoot => Mathf.Acos(_k.H[_k.DoorFrom]);
    /// <summary>The doors that open, by the hole each leaves in the skin.</summary>
    private int OpenDoorCount => _t.Walkable ? _t.Doors.Length : _t.OwnStairs ? 1 : 0;

    /// <summary>
    /// Metres behind the nose and up. In the nose the true height, so that doors, windows and the belly's edge run level; but where doors are holes
    /// in the skin, and at the tail, the height the same turn has on the constant part, as those are cut.
    /// </summary>
    private (Vector2, Vector2) HullUv(Vector3 p, float turn)
    {
        float behind = _k.NoseZ - p.Z, high = p.Y - _k.Lift(p.Z);
        return (new Vector2(behind, !_t.Walkable && behind < _k.NoseLength ? high : _k.CentreY + _k.HalfH * Mathf.Cos(turn)), new Vector2(p.X, high));
    }

    private void RealSkin(AirframeMesh m, float from, float to)
    {
        var zs = new List<float> { from, to };
        var edges = new List<float>();
        float half = _t.DoorWidth / 2, s = _k.NoseLength;
        bool holes = !_far;
        if (holes)
            for (int i = 0; i < OpenDoorCount; i++)
                foreach (float z in new[] { _k.Door(i).Z - half, _k.Door(i).Z + half })
                    if (z > from && z < to) edges.Add(z);
        void Add(float z)
        {
            if (z < from + 0.02f || z > to - 0.02f) return;
            foreach (float e in edges) if (Mathf.Abs(e - z) < 0.08f) return;
            zs.Add(z);
        }
        int nose = _far ? 10 : _tier > 1 ? 32 : 22, tail = _far ? 7 : 16;
        for (int i = 0; i <= nose; i++) Add(_k.NoseZ - s * i * i / (nose * nose));
        for (int i = 0; i <= tail; i++) Add(Mathf.Lerp(_k.BarrelRear, _k.HullEnd, i / (float)tail));
        float a = _k.BarrelRear, b = _k.NoseZ - s;
        int middle = Mathf.Max(1, Mathf.CeilToInt((b - a) / (_far ? 12f : 4f)));
        for (int i = 1; i < middle; i++) Add(Mathf.Lerp(a, b, i / (float)middle));
        zs.AddRange(edges);
        zs.Sort();

        var turns = new List<float> { DoorTop, DoorFoot };
        int n = _far ? 9 : _tier > 1 ? 26 : 18;
        for (int i = 0; i <= n; i++)
        {
            float t = Mathf.Pi * i / n;
            if (i == 0 || i == n || Mathf.Abs(t - DoorTop) > 0.35f / n * Mathf.Pi && Mathf.Abs(t - DoorFoot) > 0.35f / n * Mathf.Pi) turns.Add(t);
        }
        turns.Sort();
        var all = new List<float>();
        for (int i = turns.Count - 1; i > 0; i--) all.Add(-turns[i]);
        all.AddRange(turns);

        bool Open(int r, int c)
        {
            float z = (zs[r] + zs[r + 1]) / 2, t = (all[c] + all[c + 1]) / 2;
            if (Mathf.Abs(t) < DoorTop || Mathf.Abs(t) > DoorFoot) return false;
            for (int i = 0; i < OpenDoorCount; i++)
                if (_k.Door(i) is var (at, side) && Mathf.Abs(z - at) < half && t * side > 0f) return true;
            return false;
        }
        m.Grid(zs.Count, all.Count, (r, c) => _k.RealOut(zs[r], all[c]), r => new Vector3(0f, Middle(zs[r]), zs[r]), _body, Airframe.Hull,
            (r, c) => HullUv(_k.RealOut(zs[r], all[c]), all[c]), ring: true, open: holes ? Open : null, normal: (r, c) => HullNormal(zs[r], all[c]));
    }

    private float Middle(float z) => _k.RealSection(z).Cy;

    /// <summary>From the shape itself: pieces that meet have the same.</summary>
    private Vector3 HullNormal(float z, float turn)
    {
        float d = _k.NoseZ - z, step = Mathf.Clamp(d * 0.2f, 0.004f, 0.08f);
        if (d < 0.003f) return Vector3.Back;
        Vector3 along = _k.RealOut(z + step, turn) - _k.RealOut(z - step, turn), across = _k.RealOut(z, turn + 0.02f) - _k.RealOut(z, turn - 0.02f);
        var n = across.Cross(along);
        var outward = new Vector3(Mathf.Sin(turn), Mathf.Cos(turn), 0f);
        if (n.LengthSquared() < 1e-14f) return outward;
        n = n.Normalized();
        return n.Dot(outward) < 0f ? -n : n;
    }

    /// <summary>A door's outside, in one with the skin round it.</summary>
    private void RealLeaf(AirframeMesh m, int i)
    {
        var (z, sg) = _k.Door(i);
        const int rows = 4, cols = 10;
        // (a hair smaller than its hole)
        float half = _t.DoorWidth / 2 - 0.004f;
        float At(int r) => z + half * (2f * r / (rows - 1) - 1f);
        float Turn(int c) => sg * Mathf.Lerp(DoorTop + 0.002f, DoorFoot - 0.002f, c / (cols - 1f));
        // (a little proud of it: the leaf inside has its corners on the skin)
        m.Grid(rows, cols, (r, c) => _k.RealOut(At(r), Turn(c), 0.009f), r => new Vector3(0f, Middle(At(r)), At(r)), _body, Airframe.Hull,
            (r, c) => HullUv(_k.RealOut(At(r), Turn(c)), Turn(c)), normal: (r, c) => HullNormal(At(r), Turn(c)));
        // its edges, down into the leaf inside: no gap to see the cabin through at the corners
        void Edge(float za, float ta, float zb, float tb, Vector3 way) =>
            m.Face([_k.RealOut(za, ta, 0.009f), _k.RealOut(zb, tb, 0.009f), _k.RealOut(zb, tb, -Under - 0.012f), _k.RealOut(za, ta, -Under - 0.012f)], way, _body, Airframe.Paint);
        for (int c = 0; c < cols - 1; c++)
            foreach (int end in new[] { 0, rows - 1 }) Edge(At(end), Turn(c), At(end), Turn(c + 1), end == 0 ? Vector3.Forward : Vector3.Back);
        for (int r = 0; r < rows - 1; r++)
            foreach (int end in new[] { 0, cols - 1 }) Edge(At(r), Turn(end), At(r + 1), Turn(end), end == 0 ? Vector3.Up : Vector3.Down);
    }

    /// <summary>
    /// A door that opens, turning as the other styles' does (<see cref="DoorLeaf"/>): its edges follow this skin, which is narrower
    /// beside a front door than theirs; its inside is the cabin's.
    /// </summary>
    private Piece RealDoor(int i)
    {
        var (z, sg) = _k.Door(i);
        float z0 = z - _t.DoorWidth / 2, z1 = z + _t.DoorWidth / 2;
        var pivot = new Vector3(_k.Out(z1, 0f, sg).X, _k.Floor, z1);
        var part = new AircraftPart(pivot, Basis.Identity);
        int n = _k.DoorTo - _k.DoorFrom + 2;
        Vector3[] Ring(float at)
        {
            var r = new Vector3[n * 2];
            for (int j = 0; j < n; j++) (r[j], r[n * 2 - 1 - j]) = (Outer(at, _k.H[_k.DoorFrom + j], sg), _k.In(at, _k.H[_k.DoorFrom + j], sg));
            return r;
        }
        var edges = new Color[n * 2];
        for (int j = 0; j < edges.Length; j++) edges[j] = j < n ? RowColour(Mathf.Min(_k.DoorFrom + j, _k.DoorTo)) : Cream;
        part.Loft([Ring(z0), Ring(z1)], edges, _body, band: true);
        return WithLeaf(Of($"Door{i}", part, pivot, Basis.Identity), i);
    }

    /// <summary>The door made by the other styles' builder gets the skin's outside.</summary>
    private Piece WithLeaf(Piece door, int i)
    {
        if (_tier == 0) return door;
        var m = At(Flip(door.At.Origin));
        RealLeaf(m, i);
        m.AddTo(door.Mesh);
        return door;
    }

    /// <summary>The thickness of the skin round a doorway.</summary>
    private void Jambs(AirframeMesh m)
    {
        float half = _t.DoorWidth / 2;
        const int steps = 8;
        var paint = new Color(0.74f, 0.74f, 0.72f);
        for (int i = 0; i < OpenDoorCount; i++)
        {
            var (z, sg) = _k.Door(i);
            Vector3 P(float at, float turn, float off) => _k.RealOut(at, sg * turn, off);
            for (int j = 0; j < steps; j++)
            {
                float a = Mathf.Lerp(DoorTop, DoorFoot, j / (float)steps), b = Mathf.Lerp(DoorTop, DoorFoot, (j + 1f) / steps);
                foreach (int end in new[] { -1, 1 })
                    m.Face([P(z + end * half, a, 0f), P(z + end * half, b, 0f), P(z + end * half, b, -FleetShape.Skin), P(z + end * half, a, -FleetShape.Skin)], Vector3.Back * -end, paint, Airframe.Paint);
            }
            foreach (var (turn, way) in new[] { (DoorTop, Vector3.Down), (DoorFoot, Vector3.Up) })
                m.Face([P(z - half, turn, 0f), P(z + half, turn, 0f), P(z + half, turn, -FleetShape.Skin), P(z - half, turn, -FleetShape.Skin)], way, paint, Airframe.Paint);
        }
    }

    /// <summary>The dark behind a door that opens on a cabin there is not.</summary>
    private void Entrance(AirframeMesh m)
    {
        var (z, _) = _k.Door(0);
        float from = z - 1.6f, to = z + 1.1f;
        const int cols = 25;
        m.Grid(2, cols, (r, c) => _k.RealOut(r == 0 ? from : to, Mathf.Tau * c / (cols - 1) - Mathf.Pi, -FleetShape.Skin), r => new Vector3(0f, Middle(r == 0 ? from : to), r == 0 ? from : to), Dark, Airframe.Dark, ring: true, inside: true);
        foreach (var (at, way) in new[] { (from, Vector3.Back), (to, Vector3.Forward) })
        {
            var round = new Vector3[24];
            for (int i = 0; i < round.Length; i++) round[i] = _k.RealOut(at, Mathf.Tau * i / round.Length, -FleetShape.Skin);
            m.Face(round, way, Dark, Airframe.Dark);
        }
        float floor = _k.Floor + _k.Lift(z), wide = _k.HalfW * 0.85f;
        m.Face([new(-wide, floor, from), new(wide, floor, from), new(wide, floor, to), new(-wide, floor, to)], Vector3.Up, Carpet, Airframe.Dark);
        Jambs(m);
    }

    /// <summary>The exhaust of the small engine in the tail cone.</summary>
    private void RealTailEnd(AirframeMesh m)
    {
        var (a, cy, b, _) = _k.RealSection(_k.HullEnd);
        float r = Mathf.Min(a, b);
        var at = new Vector3(0f, cy, _k.HullEnd);
        m.Lathe(at, Vector3.Forward, [(-0.02f, r), (0.05f, r * 0.94f), (0.07f, r * 0.86f), (0.03f, r * 0.8f)], _far ? 8 : 20, Exhaust, Airframe.Metal);
        m.Disc(at, Vector3.Forward, r * 0.95f, _far ? 8 : 20, Dark, Airframe.Dark);
    }

    private void RealBelly(AirframeMesh m)
    {
        if (_t.Mount == EngineMount.PropHighWing) return;
        float c = _t.RootChord, rear = _k.RootTe - 0.34f * c, front = _k.RootLe + 0.32f * c;
        float low = _k.BellyY + _k.Lift(0f) - 0.045f * _k.HalfH, high = _k.RootY + 0.30f * _k.HalfH, wide = _k.HalfW * 1.035f;
        int rows = _far ? 8 : 26, cols = _far ? 13 : 41;
        // a long rounded box, drawn to nothing at both ends
        // spaced closer where it closes
        float Z(int r) => Mathf.Lerp(rear, front, 0.5f - 0.5f * Mathf.Cos(Mathf.Pi * r / (rows - 1)));
        float SizeAt(float z)
        {
            float u = Mathf.Abs(2f * (z - rear) / (front - rear) - 1f);
            return Mathf.Pow(Mathf.Max(0f, 1f - Mathf.Pow(u, 3.2f)), 0.55f);
        }
        float mid = (low + high) / 2;
        static float Squared(float v) => Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), 0.62f);
        m.Grid(rows, cols, (r, k) =>
        {
            float t = Mathf.Tau * k / (cols - 1), s = SizeAt(Z(r));
            return new Vector3(wide * (0.55f + 0.45f * s) * Mathf.Min(1f, s * 1.3f) * Squared(Mathf.Sin(t)), mid + (high - low) / 2 * s * Squared(Mathf.Cos(t)), Z(r));
        }, r => new Vector3(0f, mid, Z(r)), _belly, Airframe.Paint, ring: true);
    }

    /// <summary>The aerials on the roof and under the belly, the probes at the nose.</summary>
    private void Aerials(AirframeMesh m)
    {
        if (_far) return;
        void Blade(float d, bool above, float high, float chord)
        {
            float z = _k.Z(d);
            var (_, cy, up, down) = _k.RealSection(z);
            float foot = above ? cy + up - 0.03f : cy - down + 0.03f, way = above ? 1f : -1f;
            Sheet(m, 2, (r, f, v) => new Vector3(v * 0.018f * FleetShape.Foil(f), foot + way * r * high, z - r * 0.45f * chord + (0.5f - f) * chord * (1f - 0.4f * r)), _ => chord, r => r, 0f, 1f, 4, _body, 0f, Airframe.Paint);
        }
        Blade(0.24f * _t.Length, true, 0.30f, 0.34f);
        Blade(0.46f * _t.Length, true, 0.30f, 0.34f);
        Blade(0.30f * _t.Length, false, 0.26f, 0.34f);
        float s = _k.NoseScale;
        foreach (int sg in new[] { 1, -1 })
        {
            var p = _k.RealOut(_k.Z(1.25f * _k.Nose.Panes[4].X * s), sg * 1.72f);
            m.Tube(p, p + new Vector3(sg * 0.09f, -0.02f, 0f), 0.012f, 0.012f, 6, Steel, Airframe.Metal);
            m.Tube(p + new Vector3(sg * 0.09f, -0.02f, -0.03f), p + new Vector3(sg * 0.09f, -0.02f, 0.18f), 0.012f, 0.008f, 6, Steel, Airframe.Bright);
        }
    }

    // ---- wings and tail ---------------------------------------------------------------------------------

    /// <summary>
    /// A piece of a wing or a fin: rows along the span, an aerofoil's section between two shares of the chord, closed at the back and both ends.
    /// </summary>
    /// <param name="at">Row, share of the chord, 1 above .. −1 below.</param>
    /// <param name="side">1: has an upper and a lower side; 0: a fin.</param>
    private void Sheet(AirframeMesh m, int rows, Func<int, float, float, Vector3> at, Func<int, float> chord, Func<int, float> span, float f0, float f1, int n, Color c, float side, Airframe of = Airframe.Panel)
    {
        float F(int i) => f0 > 0f ? Mathf.Lerp(f0, f1, i / (float)n) : f1 * (i / (float)n) * (i / (float)n);
        var middle = new Vector3[rows];
        for (int r = 0; r < rows; r++) middle[r] = at(r, (f0 + f1) / 2, 0f);
        (Vector2, Vector2) Uv(int r, float f, float v) => (new Vector2(span(r), f), new Vector2(chord(r), side * v));
        if (f0 <= 0f)
        {
            (float F, float V) Col(int j) => j < n ? (F(n - j), -1f) : (F(j - n), 1f);
            m.Grid(rows, 2 * n + 1, (r, j) => at(r, Col(j).F, Col(j).V), r => middle[r], c, of, (r, j) => Uv(r, Col(j).F, Col(j).V));
        }
        else
        {
            foreach (float v in new[] { 1f, -1f }) m.Grid(rows, n + 1, (r, j) => at(r, F(j), v), r => middle[r], c, of, (r, j) => Uv(r, F(j), v));
            for (int r = 0; r + 1 < rows; r++) m.Face([at(r, f0, 1f), at(r, f0, -1f), at(r + 1, f0, -1f), at(r + 1, f0, 1f)], (at(r, f0, 0f) - at(r, f1, 0f)).Normalized(), Hull, Airframe.Paint);
        }
        for (int r = 0; r + 1 < rows; r++) m.Face([at(r, f1, 1f), at(r, f1, -1f), at(r + 1, f1, -1f), at(r + 1, f1, 1f)], (at(r, f1, 0f) - at(r, f0, 0f)).Normalized(), c, Airframe.Paint);
        foreach (var (r, way) in new[] { (0, middle[0] - middle[^1]), (rows - 1, middle[^1] - middle[0]) })
        {
            var round = new Vector3[2 * n + 2];
            for (int i = 0; i <= n; i++) (round[i], round[2 * n + 1 - i]) = (at(r, F(n - i), 1f), at(r, F(n - i), -1f));
            m.Face(round, way.Normalized(), c, Airframe.Paint);
        }
    }

    private int Chordwise => _far ? 3 : _tier > 1 ? 11 : 8;

    private void WingSheet(AirframeMesh m, int sg, float f0, float f1, params float[] xs) =>
        Sheet(m, xs.Length, (r, f, v) => _k.RealWing(sg, xs[r], f, v), r => _k.Le(xs[r]) - _k.Te(xs[r]), r => xs[r], f0, f1, f0 > 0f ? 4 : Chordwise, WingPaint, 1f);

    private void RealWings(AirframeMesh m)
    {
        float rootX = _k.RootX, kink = _k.KinkX, tip = _k.TipX;
        foreach (int sg in new[] { 1, -1 })
        {
            if (_far) WingSheet(m, sg, 0f, 1f, rootX * 0.7f, rootX, kink, tip);
            else
            {
                WingSheet(m, sg, 0f, 1f, 0f, rootX, rootX + 0.1f);
                WingSheet(m, sg, 0f, 0.72f, rootX + 0.1f, kink - 0.1f);
                WingSheet(m, sg, 0f, 1f, kink - 0.1f, kink, kink + 0.1f);
                WingSheet(m, sg, 0f, 0.72f, kink + 0.1f, FlapEnd);
                WingSheet(m, sg, 0f, 1f, FlapEnd, AileronFrom);
                WingSheet(m, sg, 0f, 0.72f, AileronFrom, AileronTo);
                WingSheet(m, sg, 0f, 1f, AileronTo, tip);
            }
            if (_t.Tip == WingTip.Winglet) RealWinglet(m, sg);
            else if (!_far)
                // a rounded end
                m.Grid(4, 11, (r, c) =>
                {
                    float t = Mathf.Pi / 2 * r / 3f, f = c / 10f;
                    var top = _k.RealWing(sg, tip, f * f, 1f);
                    var low = _k.RealWing(sg, tip, f * f, -1f);
                    return (top + low) / 2 + (top - low) / 2 * Mathf.Cos(t) + Vector3.Right * (sg * (top - low).Length() * 0.6f * Mathf.Sin(t));
                }, r => _k.RealWing(sg, tip, 0.4f, 0f), WingPaint, Airframe.Paint);
            if (!_far)
            {
                // the landing light's glass: dark by itself, the lamp (AddLights) shows in front of it when lit
                float lx = rootX + 0.5f;
                m.Box(new Vector3(sg * lx, _k.WingY(lx), _k.Le(lx)), new Vector3(0.34f, 0.15f, 0.08f), Dark, Airframe.Glass);
            }
            // the fairings of what the flaps run on
            float track = 0.105f * _t.RootChord / 7.2f;
            if (!_t.Propellers)
                foreach (float u in new[] { 0.33f, 0.47f, 0.61f, 0.72f })
                {
                    float x = tip * u, c = _k.Le(x) - _k.Te(x);
                    if (x < rootX + 0.3f) continue;
                    float from = _k.Le(x) - 0.52f * c, to = _k.Te(x) - 0.13f * c - 0.25f, y0 = _k.RealWing(sg, x, 0.55f, -1f).Y, y1 = _k.WingY(x) - track * 0.6f;
                    int rows = _far ? 4 : 12;
                    m.Grid(rows, _far ? 7 : 15, (r, k) =>
                    {
                        float a = r / (rows - 1f), t = Mathf.Tau * k / (_far ? 6 : 14), size = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.Pi * Mathf.Pow(a, 0.75f))), 0.6f);
                        return new Vector3(sg * x + track * size * Mathf.Sin(t), Mathf.Lerp(y0, y1, a) - track * 0.7f * size + 1.7f * track * size * Mathf.Cos(t), Mathf.Lerp(from, to, a));
                    }, r => new Vector3(sg * x, Mathf.Lerp(y0, y1, r / (rows - 1f)) - track * 0.7f, Mathf.Lerp(from, to, r / (rows - 1f))), WingPaint, Airframe.Paint, ring: true);
                }
        }
    }

    private void RealWinglet(AirframeMesh m, int sg)
    {
        float up = _t.TipHeight, chord = _t.TipChord;
        int rows = _far ? 3 : 9;
        // bent up out of the wing
        (float X, float Y, float Zle, float Zte, float Thick, Vector2 Way) At(int r)
        {
            float u = r / (rows - 1f), h = up * u, bend = Mathf.Min(0.22f * up, 0.4f), k = 1f - Mathf.Exp(-3f * u);
            float x = _k.TipX - 0.02f + 0.12f * h + bend * 0.35f * k, zle = _k.TipLe - 0.62f * h, zte = Mathf.Min(_k.TipTe + 0.03f - 0.22f * h, zle - 0.28f * chord);
            var way = new Vector2(-1f, 0.3f * Mathf.Exp(-6f * u) * 3f).Normalized();
            return (x, _k.WingY(_k.TipX) + h, zle, zte, Mathf.Lerp(0.12f, 0.05f, u) * chord, way);
        }
        Sheet(m, rows, (r, f, v) =>
        {
            var a = At(r);
            var off = a.Way * (v * a.Thick / 2 * FleetShape.Foil(f));
            return new Vector3(sg * (a.X + off.X), a.Y + off.Y, Mathf.Lerp(a.Zle, a.Zte, f));
        }, r => At(r).Zle - At(r).Zte, r => 0.4f, 0f, 1f, Chordwise, _tip, 0f);
    }

    private (AirframeMesh M, Vector3 Pivot, Basis Turn) Hinge(int sg, Vector3 inboard, Vector3 outboard)
    {
        Vector3 a = Flip(inboard), b = Flip(outboard), x = (sg > 0 ? a - b : b - a).Normalized();
        var y = (Vector3.Up - x * x.Dot(Vector3.Up)).Normalized();
        var basis = new Basis(x, y, x.Cross(y));
        var pivot = (inboard + outboard) * 0.5f;
        return (At(pivot, basis), pivot, basis);
    }

    private Piece RealFlap(string name, int sg, float x0, float x1)
    {
        var (m, pivot, turn) = Hinge(sg, _k.Wing(sg, x0, 0.72f, 0), _k.Wing(sg, x1, 0.72f, 0));
        WingSheet(m, sg, 0.722f, 1f, x0 + 0.012f, x1 - 0.012f);
        return RealPiece(name, m, pivot, turn);
    }

    private Piece RealSpoilers(string name, int sg)
    {
        float x0 = _k.KinkX + 0.15f, x1 = FlapEnd - 0.1f;
        Vector3 P(float x, float f, float up) => _k.RealWing(sg, x, 0.50f + 0.2f * f, 1f) + new Vector3(0f, up, 0f);
        Vector3 a = P(x0, 0f, 0.012f), b = P(x1, 0f, 0.012f);
        var (m, pivot, turn) = Hinge(sg, a, b);
        const int plates = 4;
        for (int i = 0; i < plates; i++)
        {
            float from = Mathf.Lerp(x0, x1, i / (float)plates) + 0.015f, to = Mathf.Lerp(x0, x1, (i + 1f) / plates) - 0.015f;
            foreach (int way in new[] { 1, -1 })
                m.Grid(2, 4, (r, c) => P(r == 0 ? from : to, c / 3f, way > 0 ? 0.012f : -0.012f), r => P(r == 0 ? from : to, 0.5f, -way * 3f), WingPaint, Airframe.Paint);
            m.Face([P(from, 1f, 0.012f), P(to, 1f, 0.012f), P(to, 1f, -0.012f), P(from, 1f, -0.012f)], Vector3.Forward, WingPaint, Airframe.Paint);
        }
        return RealPiece(name, m, pivot, turn);
    }

    /// <summary>The fin's cap from here up, of its height (measured on photos).</summary>
    private const float FinCapFrom = 0.86f;

    private readonly Color? _finCap;

    /// <summary>The fin's bands, and its cap over them.</summary>
    private IEnumerable<(float From, float To, Color C)> RealBands(float from, float to)
    {
        float cap = _finCap == null ? float.MaxValue : _k.FinFoot + _k.FinHeight * FinCapFrom;
        foreach (var (a, b, c) in Bands(from, Mathf.Min(to, cap))) yield return (a, b, c);
        if (_finCap is { } top && to > cap) yield return (Mathf.Max(from, cap), to, top);
    }

    private void RealTail(AirframeMesh m)
    {
        void Fin(float a, float b, float chord, Color c) => Sheet(m, 2, (r, f, v) => _k.RealFin(r == 0 ? a : b, f, v), r => _k.FinFront(r == 0 ? a : b) - _k.FinRear(r == 0 ? a : b), r => r == 0 ? a : b, 0f, chord, Chordwise, c, 0f);
        foreach (var (from, to, chord, behind) in _k.FinParts())
        {
            // what goes down into the fuselage by the cabin is cut there as it is in the other styles: the skin hides it
            if (behind < float.MaxValue) continue;
            foreach (var (a, b, c) in RealBands(from, to)) Fin(a, b, _far ? 1f : chord, c);
        }
        void Stab(int sg, float to, params float[] xs) => Sheet(m, xs.Length, (r, f, v) => _k.RealStab(sg, xs[r], f, v), r => _k.Stab(sg, xs[r], 0f, 0).Z - _k.Stab(sg, xs[r], 1f, 0).Z, r => xs[r], 0f, to, Chordwise, WingPaint, 1f);
        foreach (int sg in new[] { 1, -1 })
        {
            if (_far) { Stab(sg, 1f, 0f, _k.StabTipX); continue; }
            Stab(sg, 1f, 0f, _k.ElevatorFrom);
            Stab(sg, FleetShape.ElevatorF, _k.ElevatorFrom, _k.ElevatorTo);
            Stab(sg, 1f, _k.ElevatorTo, _k.StabTipX);
        }
    }

    private Piece RealRudder()
    {
        Vector3 p0 = _k.Fin(_k.RudderFrom, FleetShape.RudderF, 0), p1 = _k.Fin(_k.RudderTo, FleetShape.RudderF, 0), middle = (p0 + p1) * 0.5f;
        var up = (Flip(p1) - Flip(p0)).Normalized();
        var basis = new Basis(Vector3.Right, up, Vector3.Right.Cross(up));
        var m = At(middle, basis);
        foreach (var (a, b, c) in RealBands(_k.RudderFrom + 0.012f, _k.RudderTo - 0.012f))
            Sheet(m, 2, (r, f, v) => _k.RealFin(r == 0 ? a : b, f, v), r => _k.FinFront(a) - _k.FinRear(a), r => r == 0 ? a : b, FleetShape.RudderF + 0.003f, 1f, 4, c, 0f);
        return RealPiece("Rudder", m, middle, basis);
    }

    private Piece RealElevator(string name, int sg)
    {
        float a = _k.ElevatorFrom, b = _k.ElevatorTo;
        var (m, pivot, turn) = Hinge(sg, _k.Stab(sg, a, FleetShape.ElevatorF, 0), _k.Stab(sg, b, FleetShape.ElevatorF, 0));
        Sheet(m, 2, (r, f, v) => _k.RealStab(sg, r == 0 ? a + 0.012f : b - 0.012f, f, v), r => 1.5f, r => r == 0 ? a : b, FleetShape.ElevatorF + 0.003f, 1f, 4, WingPaint, 1f);
        return RealPiece(name, m, pivot, turn);
    }

    // ---- the engines ------------------------------------------------------------------------------------

    private void RealEngines(AirframeMesh m)
    {
        foreach (var e in _t.Engines)
            foreach (int sg in new[] { 1, -1 })
            {
                if (_t.Propellers) RealTurboprop(m, e, sg);
                else RealTurbofan(m, e, sg);
            }
    }

    private void RealTurbofan(AirframeMesh m, TypeEngine e, int sg)
    {
        var (at, r) = EngineAt(e, sg);
        float l = e.Length;
        var back = Vector3.Forward;   // (authored +Z is ahead: along this one goes aft)
        // an engine with its gear at the side has a flattened mouth, round again at the fan inside and at half the cowl outside
        Func<float, float>? flat = e.Flat > 0f ? u => e.Flat * (1f - Mathf.SmoothStep(0.02f, 0.5f, u / l)) : null, duct = e.Flat > 0f ? u => e.Flat * (1f - Mathf.SmoothStep(0.04f, FanBack - 0.03f, u / l)) : null;
        void Turn(Color c, Airframe of, params (float U, float R)[] row) => m.Lathe(at, back, Array.ConvertAll(row, p => (p.U * l, p.R * r)), CowlSides, c, of, l, flat);
        // the lip, polished, from inside the duct round to the cowl
        if (_far) Turn(Steel, Airframe.Bright, (0.05f, 0.86f), (0f, 0.905f), (0.05f, 0.985f));
        else Turn(Steel, Airframe.Bright, (0.05f, 0.855f), (0.025f, 0.862f), (0.008f, 0.88f), (0f, 0.908f), (0.004f, 0.935f), (0.014f, 0.956f), (0.03f, 0.973f), (0.055f, 0.987f));
        if (_far) Turn(_engine, Airframe.Cowl, (0.05f, 0.985f), (0.3f, 1f), (0.6f, 0.94f), (0.8f, 0.76f));
        else Turn(_engine, Airframe.Cowl, (0.055f, 0.987f), (0.10f, 0.997f), (0.18f, 1f), (0.28f, 1f), (0.38f, 0.993f), (0.48f, 0.976f), (0.58f, 0.945f), (0.68f, 0.893f), (0.75f, 0.835f), (0.80f, 0.775f));
        if (!_far && _t.Mount != EngineMount.Tail)
        {
            // the strake on the side of the fuselage, a thin fin
            Vector3 up = new Vector3(-sg * 0.8f, 0.6f, 0f), thin = new Vector3(0.6f, sg * 0.8f, 0f);
            Vector3 P(float u, float h) => at + back * (u * l) + up * (h * r);
            foreach (float s in new[] { 1f, -1f })
            {
                var edge = thin * (s * 0.008f);
                m.Face([P(0.2f, 0.97f) + edge, P(0.3f, 1.13f) + edge, P(0.4f, 1.16f) + edge, P(0.42f, 0.95f) + edge], thin * s, _engine, Airframe.Paint);
            }
        }
        // the duct, the fan's back wall
        m.Lathe(at, back, [(FanBack * l + 0.05f * l, 0.88f * r), (FanBack * l, 0.885f * r), (0.12f * l, 0.87f * r), (0.05f * l, 0.855f * r)], CowlSides, Lining, Airframe.Lining, l, duct);
        m.Disc(at + back * ((FanBack + 0.04f) * l), Vector3.Back, 0.9f * r, _far ? 14 : 24, Dark, Airframe.Dark);
        // the cold air's nozzle, the hot part in it, its plug
        m.Lathe(at, back, [(0.80f * l, 0.775f * r), (0.795f * l, 0.755f * r), (0.72f * l, 0.79f * r)], CowlSides, Duct, Airframe.Metal);
        m.Disc(at + back * (0.735f * l), back, 0.8f * r, _far ? 14 : 24, Dark, Airframe.Dark);
        Turn(Exhaust, Airframe.Metal, (0.72f, 0.60f), (0.80f, 0.57f), (0.88f, 0.51f), (0.955f, 0.44f), (0.957f, 0.42f), (0.90f, 0.43f));
        m.Disc(at + back * (0.915f * l), back, 0.44f * r, _far ? 10 : 20, Dark, Airframe.Dark);
        Turn(Exhaust, Airframe.Metal, (0.90f, 0.31f), (0.95f, 0.27f), (1.0f, 0.17f), (1.04f, 0.05f), (1.045f, 0f));
        if (_far) RealFanFace(m, e, sg);

        int cols = _far ? 7 : 19, n = (cols - 1) / 2, rows = _far ? 2 : 5;
        // round a slim body and back: share of the chord, side
        (float F, float V) Col(int c) => c <= n ? ((n - c) * (n - c) / (float)(n * n), -1f) : ((c - n) * (c - n) / (float)(n * n), 1f);
        float half = 0.11f * r + 0.03f;
        static float Slim(float f) => Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.Pi * Mathf.Pow(Mathf.Lerp(0f, 0.97f, f), 0.62f))), 0.7f);
        if (_t.Mount == EngineMount.Tail)
        {
            // a stub wing out from the fuselage
            m.Grid(2, cols, (row, c) =>
            {
                var (f, v) = Col(c);
                float x = row == 0 ? _k.HalfW * 0.5f : e.Out - 0.85f * r, z0 = at.Z - (row == 0 ? 0.24f : 0.3f) * l, z1 = at.Z - (row == 0 ? 0.92f : 0.78f) * l;
                return new Vector3(sg * x, at.Y + v * half * Slim(f), Mathf.Lerp(z0, z1, f));
            }, row => new Vector3(sg * (row == 0 ? _k.HalfW * 0.5f : e.Out - 0.85f * r), at.Y, at.Z - 0.5f * l), _body, Airframe.Paint);
            return;
        }
        // the pylon: from the top of the cowl up and back into the wing
        float front = at.Z - 0.16f * l, rear = Mathf.Min(at.Z - 1.0f * l, _k.Le(e.Out) - 0.42f * (_k.Le(e.Out) - _k.Te(e.Out))), foot = at.Y + 0.55f * r;
        // behind the cowl it closes up to the wing
        float Foot(float z)
        {
            // in the thickness of the cowl beside the duct and the fan, down into it only well behind them
            if (z > at.Z - 0.5f * l) return Mathf.Lerp(foot, at.Y + 0.94f * r, Mathf.SmoothStep(at.Z - 0.5f * l, at.Z - (FanBack + 0.1f) * l, z));
            return Mathf.Lerp(foot, Mathf.Max(foot, _k.WingY(e.Out) - 0.02f * _t.RootChord), Mathf.SmoothStep(at.Z - 0.62f * l, Mathf.Min(rear, at.Z - 0.9f * l) + 0.02f, z));
        }
        float Top(float z)
        {
            float le = _k.Le(e.Out), chord = le - _k.Te(e.Out);
            if (z < le - 0.02f * chord) return _k.RealWing(sg, e.Out, (le - z) / chord, 0f).Y;
            float k = Mathf.SmoothStep(0f, 1f, (front - z) / Mathf.Max(0.1f, front - (le - 0.02f * chord)));
            return Mathf.Lerp(at.Y + 0.98f * r, Mathf.Max(_k.WingY(e.Out) + 0.04f * chord, at.Y + 1.04f * r), k);
        }
        m.Grid(rows, cols, (row, c) =>
        {
            var (f, v) = Col(c);
            float z = Mathf.Lerp(front, rear, f), y = Mathf.Lerp(Foot(z), Mathf.Max(Top(z), Foot(z) + 0.01f), row / (rows - 1f));
            return new Vector3(at.X + v * half * Slim(f), y, z);
        }, row => new Vector3(at.X, Mathf.Lerp(foot, at.Y + r, row / (rows - 1f)), (front + rear) / 2), _body, Airframe.Paint);
        // its upper edge ahead of the wing
        m.Grid(cols / 2 + 1, 2, (i, side) =>
        {
            float f = i / (cols / 2f), z = Mathf.Lerp(front, rear, f * f);
            return new Vector3(at.X + (side == 0 ? -1f : 1f) * half * Slim(f * f), Top(z), z);
        }, i => new Vector3(at.X, at.Y, Mathf.Lerp(front, rear, 0.5f)), _body, Airframe.Paint);
    }

    /// <summary>How far behind the lip the fan turns, a share of the cowl: well in, so that the mouth is a dark hole.</summary>
    private const float FanBack = 0.21f;

    /// <summary>The fan and its spinner, in the duct.</summary>
    private void RealFanFace(AirframeMesh m, TypeEngine e, int sg)
    {
        var (at, r) = EngineAt(e, sg);
        var hub = at with { Z = at.Z - FanBack * e.Length };
        m.Lathe(hub, Vector3.Back, [(-0.02f * r, 0.865f * r), (0.02f * r, 0.55f * r), (0.04f * r, 0.2f * r)], Sides, Duct, Airframe.Blade, 0f);
        m.Lathe(hub, Vector3.Back, [(0f, 0.27f * r), (0.12f * r, 0.235f * r), (0.25f * r, 0.17f * r), (0.36f * r, 0.085f * r), (0.41f * r, 0.03f * r), (0.415f * r, 0f)], _far ? 8 : 24, new Color(0.24f, 0.25f, 0.27f), Airframe.Spinner, 0.415f * r);
    }

    private void RealTurboprop(AirframeMesh m, TypeEngine e, int sg)
    {
        var (at, r) = EngineAt(e, sg);
        (float U, float R, float Up)[] row = [(0.02f, 0.5f, 0f), (0.05f, 0.64f, 0f), (0.10f, 0.79f, -0.02f), (0.18f, 0.91f, -0.04f), (0.3f, 0.98f, -0.03f), (0.45f, 1f, 0f), (0.6f, 0.99f, 0.02f), (0.72f, 0.88f, 0.09f), (0.84f, 0.62f, 0.2f), (0.94f, 0.33f, 0.28f), (1f, 0.08f, 0.31f)];
        int cols = Sides + 1;
        m.Grid(row.Length, cols, (i, c) =>
        {
            float t = Mathf.Tau * c / (cols - 1);
            // deeper than it is wide
            return new Vector3(at.X + row[i].R * r * 0.92f * Mathf.Sin(t), at.Y + (row[i].Up + row[i].R * 1.04f * Mathf.Cos(t)) * r, at.Z - row[i].U * e.Length);
        }, i => new Vector3(at.X, at.Y + row[i].Up * r, at.Z - row[i].U * e.Length), _engine, Airframe.Paint, ring: true);
        m.Disc(at + Vector3.Forward * (0.025f * e.Length), Vector3.Back, 0.5f * r, 16, Dark, Airframe.Dark);
        // the intake under the spinner, a mouth with a lip; the exhaust
        var mouth = new Vector3(at.X, at.Y - 0.66f * r, at.Z - 0.045f * e.Length);
        var flat = _far ? 8 : 20;
        m.Lathe(mouth, Vector3.Forward, [(0.02f * e.Length, 0.24f * r), (0f, 0.28f * r), (0.02f * e.Length, 0.33f * r), (0.2f * e.Length, 0.3f * r)], flat, _engine, Airframe.Paint);
        m.Disc(mouth + Vector3.Forward * (0.018f * e.Length), Vector3.Back, 0.27f * r, flat, Dark, Airframe.Dark);
        Vector3 pipe = new(at.X + sg * 0.75f * r, at.Y - 0.35f * r, at.Z - 0.6f * e.Length), way = new Vector3(sg * 0.45f, -0.1f, -1f).Normalized();
        m.Lathe(pipe, way, [(0f, 0.24f * r), (0.45f * r, 0.22f * r), (0.45f * r, 0.18f * r), (0.3f * r, 0.18f * r)], flat, Exhaust, Airframe.Metal);
        m.Disc(pipe + way * (0.33f * r), way, 0.2f * r, flat, Dark, Airframe.Dark);
        if (_far) Propeller(m, e, sg);
    }

    private void Propeller(AirframeMesh m, TypeEngine e, int sg)
    {
        var (at, r) = EngineAt(e, sg);
        m.Lathe(at, Vector3.Back, [(-0.12f, 0.48f * r), (0.1f * r, 0.46f * r), (0.35f * r, 0.36f * r), (0.6f * r, 0.2f * r), (0.75f * r, 0.06f * r), (0.77f * r, 0f)], _far ? 8 : 28, _engine, Airframe.Paint);
        float tip = _t.Propeller / 2, root = 0.3f * r;
        for (int i = 0; i < _t.Blades; i++)
        {
            float a = Mathf.Tau * i / _t.Blades;
            Vector3 outward = new(Mathf.Cos(a), Mathf.Sin(a), 0f), across = new(-Mathf.Sin(a), Mathf.Cos(a), 0f);
            Vector3 P(float x, float f, float v)
            {
                float u = (x - root) / (tip - root), chord = _t.Propeller * 0.074f * Mathf.Sqrt(Mathf.Clamp(0.4f + 2f * u, 0f, 1f)) * (1f - 0.35f * u * u), pitch = Mathf.Lerp(1.05f, 0.35f, u);
                Vector3 along = across * Mathf.Cos(pitch) + Vector3.Back * Mathf.Sin(pitch), thick = Vector3.Back * Mathf.Cos(pitch) - across * Mathf.Sin(pitch);
                return at + outward * x + along * ((0.4f - f) * chord) + thick * (v * chord * Mathf.Lerp(0.11f, 0.03f, u) * FleetShape.Foil(f)) + Vector3.Back * 0.04f;
            }
            void Part(Color c, params float[] xs) => Sheet(m, xs.Length, (k, f, v) => P(xs[k], f, v), _ => 0.3f, k => xs[k], 0f, 1f, _far ? 2 : 5, c, 0f, Airframe.Paint);
            float mark = tip - 0.12f;
            Part(new Color(0.16f, 0.165f, 0.175f), root, Mathf.Lerp(root, tip, 0.25f), Mathf.Lerp(root, tip, 0.5f), Mathf.Lerp(root, tip, 0.75f), mark);
            Part(new Color(0.82f, 0.82f, 0.80f), mark, tip);
        }
    }

    private Piece RealFan(string name, TypeEngine e, int sg)
    {
        var (at, _) = EngineAt(e, sg);
        var hub = at with { Z = at.Z - (_t.Propellers ? 0f : FanBack * e.Length) };
        var m = At(hub);
        if (_t.Propellers) Propeller(m, e, sg);
        else RealFanFace(m, e, sg);
        return RealPiece(name, m, hub, Basis.Identity);
    }

    // ---- the gear ---------------------------------------------------------------------------------------

    private void Wheel(AirframeMesh m, Vector3 at, float r, float width, int outside)
    {
        float w = width / 2;
        int sides = _far ? 12 : _tier > 1 ? 32 : 24;
        if (_far)
        {
            m.Lathe(at, Vector3.Right, [(-w, 0f), (-w, 0.8f * r), (-0.6f * w, r), (0.6f * w, r), (w, 0.8f * r), (w, 0f)], sides, Tyre, Airframe.Rubber);
            return;
        }
        m.Lathe(at, Vector3.Right, [(-0.82f * w, 0.5f * r), (-0.98f * w, 0.62f * r), (-w, 0.76f * r), (-0.9f * w, 0.9f * r), (-0.66f * w, 0.975f * r), (-0.3f * w, r), (0.3f * w, r), (0.66f * w, 0.975f * r), (0.9f * w, 0.9f * r), (w, 0.76f * r), (0.98f * w, 0.62f * r), (0.82f * w, 0.5f * r)], sides, Tyre, Airframe.Rubber);
        foreach (int s in new[] { 1, -1 })
        {
            var way = Vector3.Right * s;
            m.Lathe(at, way, [(0.83f * w, 0.53f * r), (0.86f * w, 0.49f * r), (0.55f * w, 0.44f * r), (0.45f * w, 0.24f * r)], sides, Hub, Airframe.Paint);
            m.Lathe(at, way, [(0.45f * w, 0.24f * r), (s == outside ? 0.9f * w : 0.6f * w, 0.17f * r), (s == outside ? 0.95f * w : 0.62f * w, 0.12f * r), (s == outside ? 0.95f * w : 0.62f * w, 0f)], _far ? 6 : 14, Hub, Airframe.Metal);
        }
    }

    private void RealLeg(AirframeMesh m, Vector3 top, Vector3 foot, float r, int wheels, int side)
    {
        float k = r / 0.57f, spread = 0.46f * k, width = 0.42f * k;
        int sides = _far ? 6 : 16;
        var way = (top - foot).Normalized();
        float length = top.DistanceTo(foot);
        var knee = foot + way * Mathf.Max(1.35f * r, 0.27f * length);
        m.Tube(top, knee, 0.135f * k, 0.125f * k, sides, Strut, Airframe.Paint);
        m.Tube(knee, foot, 0.08f * k, 0.08f * k, sides, Steel, Airframe.Bright);
        int axles = Mathf.Max(1, wheels / 2);
        float step = 2.35f * r;
        if (axles > 1) m.Tube(foot + Vector3.Back * (step * (axles - 1) / 2 + 0.05f), foot - Vector3.Back * (step * (axles - 1) / 2 + 0.05f), 0.12f * k, 0.12f * k, sides, Strut, Airframe.Paint);
        for (int a = 0; a < axles; a++)
        {
            var at = foot + new Vector3(0f, 0f, (a - (axles - 1) * 0.5f) * step);
            if (!_far) m.Tube(at - Vector3.Right * spread, at + Vector3.Right * spread, 0.075f * k, 0.075f * k, 10, Strut, Airframe.Paint);
            foreach (int s in new[] { -1, 1 })
            {
                var w = at + Vector3.Right * (s * spread);
                Wheel(m, w, r, width, s);
                // the brake in the wheel
                if (!_far) m.Tube(w - Vector3.Right * (s * width * 0.62f), w, 0.40f * r, 0.40f * r, 16, Duct, Airframe.Metal);
            }
        }
        if (_far) return;
        // the links that keep the wheels straight, the braces, the pipes
        Vector3 hinge = knee + Vector3.Forward * (0.13f * k), low = foot + way * (0.16f * k) + Vector3.Forward * (0.1f * k), elbow = (hinge + low) / 2 + Vector3.Forward * (0.3f * k);
        foreach (int s in new[] { -1, 1 })
        {
            m.Tube(hinge + Vector3.Right * (s * 0.075f * k), elbow, 0.03f * k, 0.022f * k, 6, Strut, Airframe.Paint);
            m.Tube(low + Vector3.Right * (s * 0.075f * k), elbow, 0.03f * k, 0.022f * k, 6, Strut, Airframe.Paint);
        }
        m.Tube(foot + way * (0.6f * length), top + new Vector3(0f, -0.02f, side == 0 ? 0.75f * k : 0.55f * k), 0.045f * k, 0.045f * k, 10, Strut, Airframe.Paint);
        if (side != 0) m.Tube(foot + way * (0.5f * length), top + new Vector3(-side * 1.0f * k, -0.06f, 0f), 0.055f * k, 0.055f * k, 10, Strut, Airframe.Paint);
        m.Tube(foot + way * (0.12f * length) + Vector3.Back * (0.13f * k), foot + way * (0.95f * length) + Vector3.Back * (0.15f * k), 0.014f * k, 0.014f * k, 5, Tyre, Airframe.Rubber);
    }

    private Piece RealMainGear(string name, int sg)
    {
        var top = MainTop(sg);
        var m = At(top);
        var foot = new Vector3(sg * _t.Track / 2, _t.WheelRadius, 0f);
        RealLeg(m, top, foot, _t.WheelRadius, _t.Wheels, sg);
        // the door that hangs on the leg, outboard of it
        float k = _t.WheelRadius / 0.57f, high = top.Y - foot.Y;
        if (!_t.Propellers && high > 0.8f)
        {
            float x = 0.2f * k, y0 = foot.Y + 0.42f * high;
            foreach (int s in new[] { 1, -1 })
                m.Face([new(top.X + sg * x + sg * s * 0.012f, top.Y - 0.05f, 0.42f * k), new(top.X + sg * x + sg * s * 0.012f, top.Y - 0.05f, -0.42f * k), new(foot.X + sg * x + sg * s * 0.012f, y0, -0.34f * k), new(foot.X + sg * x + sg * s * 0.012f, y0, 0.34f * k)],
                    Vector3.Right * (sg * s), s > 0 ? _belly : Strut, Airframe.Paint);
        }
        return RealPiece(name, m, top, Basis.Identity);
    }

    private Piece RealNoseGear()
    {
        var top = NoseTop;
        var m = At(top);
        float r = NoseRadius, k = r / 0.4f;
        RealLeg(m, top, new Vector3(0f, r, _t.Wheelbase), r, 2, 0);
        // the lamps on the leg, the small doors behind them
        var (_, cy, _, down) = _k.RealSection(_t.Wheelbase);
        float belly = cy - down;
        foreach (int s in new[] { 1, -1 })
        {
            m.Lathe(new Vector3(s * 0.14f * k, Mathf.Lerp(r, belly, 0.72f), _t.Wheelbase + 0.16f * k), Vector3.Back, [(-0.09f * k, 0.02f * k), (-0.02f * k, 0.08f * k), (0.02f * k, 0.085f * k)], 14, Strut, Airframe.Paint);
            m.Disc(new Vector3(s * 0.14f * k, Mathf.Lerp(r, belly, 0.72f), _t.Wheelbase + 0.175f * k), Vector3.Back, 0.08f * k, 14, Steel, Airframe.Bright);
            float x = 0.085f * _t.Width, deep = 0.34f * k + 0.1f;
            foreach (int way in new[] { 1, -1 })
                m.Face([new(s * x + way * 0.01f, belly + 0.05f, _t.Wheelbase + 0.42f * k), new(s * x + way * 0.01f, belly + 0.05f, _t.Wheelbase - 0.42f * k), new(s * (x + 0.05f) + way * 0.01f, belly - deep, _t.Wheelbase - 0.36f * k), new(s * (x + 0.05f) + way * 0.01f, belly - deep, _t.Wheelbase + 0.36f * k)],
                    Vector3.Right * way, way == s ? _belly : Strut, Airframe.Paint);
        }
        return RealPiece("GearNose", m, top, Basis.Identity);
    }

    private Piece RealBellyGear()
    {
        var top = new Vector3(0, _k.BellyY + _k.Lift(0f) + 0.1f * _k.HalfH, -2f * _t.WheelRadius);
        var m = At(top);
        foreach (float x in _t.BellyWheels > 2 ? new[] { -0.2f * _t.Track, 0.2f * _t.Track } : new[] { 0f })
            RealLeg(m, top + Vector3.Right * x, new Vector3(x, _t.WheelRadius, top.Z), _t.WheelRadius, _t.BellyWheels, 0);
        return RealPiece("GearBelly", m, top, Basis.Identity);
    }

    // ---- the name ---------------------------------------------------------------------------------------

    private AirframeMesh RealTitles(Vector2[] word, float width, float size, float foot, float front)
    {
        var m = new AirframeMesh();
        var colour = Rgb(_s.Letters);
        float step = _far ? 0.4f : 0.13f, off = _far ? 0.05f : TitleOut;
        var piece = new List<Vector2>(8);
        foreach (int sg in new[] { 1, -1 })
        {
            float start = sg > 0 ? front : front - width * size;
            for (int i = 0; i + 2 < word.Length; i += 3)
            {
                float low = Mathf.Min(word[i].Y, Mathf.Min(word[i + 1].Y, word[i + 2].Y)) * size, high = Mathf.Max(word[i].Y, Mathf.Max(word[i + 1].Y, word[i + 2].Y)) * size;
                for (int row = Mathf.FloorToInt(low / step); row * step < high; row++)
                {
                    piece.Clear();
                    for (int j = 0; j < 3; j++) piece.Add(word[i + j] * size);
                    Cut(piece, row * step, 1f);
                    Cut(piece, (row + 1) * step, -1f);
                    if (piece.Count < 3) continue;
                    var corners = new Vector3[piece.Count];
                    var normals = new Vector3[piece.Count];
                    for (int j = 0; j < corners.Length; j++)
                    {
                        float z = start - sg * piece[j].X, turn = sg * _k.TurnAt(foot + piece[j].Y);
                        (corners[j], normals[j]) = (_k.RealOut(z, turn, off), HullNormal(z, turn));
                    }
                    m.Face(corners, normals, colour, Airframe.Paint);
                }
            }
        }
        return m;
    }

    // ---- from afar --------------------------------------------------------------------------------------

    private ArrayMesh RealFarHull()
    {
        _far = true;
        var m = new AirframeMesh();
        RealSkin(m, _k.HullEnd, _k.NoseZ);
        RealTailEnd(m);
        RealWings(m);
        RealEngines(m);
        RealTail(m);
        RealBelly(m);
        var mesh = m.AddTo(new());
        return Titles(mesh) ?? mesh;
    }

    private ArrayMesh RealFarLegs()
    {
        _far = true;
        var m = new AirframeMesh();
        foreach (int sg in new[] { 1, -1 }) RealLeg(m, MainTop(sg), new Vector3(sg * _t.Track / 2, _t.WheelRadius, 0f), _t.WheelRadius, _t.Wheels, sg);
        RealLeg(m, NoseTop, new Vector3(0f, NoseRadius, _t.Wheelbase), NoseRadius, 2, 0);
        float z = -2f * _t.WheelRadius;
        if (_t.BellyWheels > 0)
            foreach (float x in _t.BellyWheels > 2 ? new[] { -0.2f * _t.Track, 0.2f * _t.Track } : new[] { 0f })
                RealLeg(m, new Vector3(x, _k.BellyY + 0.1f, z), new Vector3(x, _t.WheelRadius, z), _t.WheelRadius, _t.BellyWheels, 0);
        return m.AddTo(new());
    }
}

using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// The realistic styles' car bodies (#310): one procedural body for the whole catalogue, from the same
/// <see cref="CarBody"/>, <see cref="Dims"/>, seat, doors and axles as the boxes, so nothing a player sits in, opens or
/// hits depends on the style. Three surfaces, each sampled as finely as a <see cref="CarDetail"/> asks:
///
/// <para>
/// the <b>skirt</b>, a wall that goes round the whole outline (<see cref="CarPlanLine"/>), nose, corner, side, tail, its section
/// changing on the way (bumper, crease, shoulder), with holes for the arches, doors, lamps and grilles; the <b>lids</b>, bonnet and
/// boot, inside the skirt's upper edge; and the <b>greenhouse</b>, a second wall from the belt to a smaller outline under the roof,
/// whose bands are the screens, pillars and side windows. What differs between two models is a <see cref="CarLook"/>.
/// </para>
/// </summary>
public static partial class CarMeshBuilder
{
    /// <summary>Whether the applied style draws cars with these bodies.</summary>
    internal static bool RealBodies => Styles.StyleKit.Applied is Styles.VisualStyle.RealisticLow or Styles.VisualStyle.RealisticHigh;

    /// <summary>The detail a car somebody can walk up to has in the applied style.</summary>
    private static CarDetail RealDetail => Styles.StyleKit.Applied == Styles.VisualStyle.RealisticHigh ? CarDetail.Full : CarDetail.Medium;

    /// <summary>The whole car for a <see cref="CarRig"/>.</summary>
    /// <remarks>Kept per car: a street of the same model shares its meshes.</remarks>
    private static CarParts Real(CarBody body, float wheelbase, CarGauges gauges)
    {
        var key = (body, wheelbase, gauges, RealDetail);
        lock (_real)
            if (_real.TryGetValue(key, out var parts)) return parts;
        // built outside the lock: traffic builds its cars off the main thread (#2746), and two at once cost a build, not a wait
        var built = BuildReal(body, wheelbase, gauges, key.RealDetail);
        lock (_real)
        {
            if (_real.TryGetValue(key, out var first)) return first;
            if (_real.Count >= 48) _real.Clear();   // the garage's colour sliders make a new body a click
            return _real[key] = built;
        }
    }

    private static readonly Dictionary<(CarBody, float, CarGauges, CarDetail), CarParts> _real = new();

    private static CarParts BuildReal(CarBody body, float wheelbase, CarGauges gauges, CarDetail detail)
    {
        var d = For(body, wheelbase);
        var car = new RealCar(body, d, detail, closed: false);
        car.Build();
        var cabin = BuildCabin(car.Shell, body, d, d.Width - 0.2f, gauges, round: detail == CarDetail.Full, real: true);
        float ax = wheelbase * 0.5f;
        var parts = new CarParts(car.Shell.Build(), car.Head.Build(), car.Tail.Build(), car.Wheel().Build(), d.WheelR, ax, -ax, d.Track * 0.5f,
            car.Doors.ToArray(), body.Drop, body.Underglow, cabin) { Real = true };
        if (body.Shape == BodyShape.Roadster)
        {
            var hinge = new Vector3(0, d.Belt, d.RgBase);
            var belt = new Vector3(0, d.Belt, 0);
            parts = parts with
            {
                Top = new HingedPart(car.Top.Build(hinge), Turned(hinge)),
                Windows = new HingedPart(car.Side.Build(belt), Turned(belt)),
            };
        }
        if (car.Pods is { } pods)
            parts = parts with { Flaps = new HingedPart(pods.Lid.Build(pods.Hinge), Turned(pods.Hinge), pods.Lamp.Build(pods.Hinge)), FlapTurn = pods.Turn };
        if (car.Neon is { } neon) parts = parts with { NeonStrip = neon.Build() };
        return parts;
    }

    /// <summary>
    /// The same car as a traffic car's mid level wants it (#2952): the body in one mesh, shut and without a cabin, its panes still glass;
    /// the pop-ups raised. Built anew at each call, any thread that may make meshes.
    /// </summary>
    internal static (ArrayMesh Body, ArrayMesh Head, ArrayMesh Tail, ArrayMesh Wheel, HingedPart? Flaps, float FlapTurn) Distant(CarBody body, float wheelbase)
    {
        var car = new RealCar(body, For(body, wheelbase), RealDetail == CarDetail.Full ? CarDetail.Distant : CarDetail.DistantLight, closed: true);
        car.Build();
        var pods = car.Pods;
        return (car.Shell.Build(), car.Head.Build(), car.Tail.Build(), car.Wheel().Build(),
            pods is { } p ? new HingedPart(p.Lid.Build(p.Hinge), Turned(p.Hinge), p.Lamp.Build(p.Hinge)) : null, pods?.Turn ?? 0f);
    }

    /// <summary>How finely a <see cref="CarDetail"/> samples: the longest step round the ends and along the side, points on an arch and across a lid…</summary>
    private readonly record struct Sampling(float End, float Side, int Arch, int Lid, int Fine, int Tyre, bool Seams, bool Recess, bool Inside)
    {
        public static Sampling Of(CarDetail d) => d switch
        {
            CarDetail.Full => new(0.08f, 0.2f, 14, 7, 3, 28, true, true, true),
            CarDetail.Medium => new(0.2f, 0.7f, 6, 3, 1, 14, true, true, true),
            CarDetail.Distant => new(0.16f, 0.6f, 8, 4, 1, 16, false, true, false),
            _ => new(0.26f, 0.9f, 6, 3, 1, 12, false, true, false),
        };
    }

    private static readonly Color PlateWhite = new(0.9f, 0.9f, 0.87f);
    private static readonly Color LampGlass = new(0.86f, 0.9f, 0.93f, 0.16f);
    private static readonly Color Slat = new(0.11f, 0.11f, 0.12f);
    /// <summary>A grille's bars and the frame round it: a matt black, as the trim.</summary>
    private static readonly Color GrilleBar = new(0.078f, 0.078f, 0.08f);
    /// <summary>A rim's bare metal, one of the shades <c>body/vehicle_real</c> takes for metal.</summary>
    private static readonly Color Alloy = new(0.72f, 0.72f, 0.74f);
    private static readonly Color CastIron = new(0.45f, 0.46f, 0.5f);

    /// <summary>One car being built, authored facing +Z like the rest, its +X half drawn and mirrored.</summary>
    private sealed class RealCar
    {
        public readonly MeshScratch Shell = new() { Smooth = true }, Head = new() { Smooth = true }, Tail = new() { Smooth = true };
        /// <summary>A roadster's cloth top and its side glass.</summary>
        public readonly MeshScratch Top, Side;
        public readonly List<CarDoor> Doors = new();
        public (MeshScratch Lid, MeshScratch Lamp, Vector3 Hinge, float Turn)? Pods;
        public MeshScratch? Neon;
        public readonly Dims D;

        private readonly CarBody _b;
        private readonly CarLook _k;
        private readonly Sampling _q;
        private readonly CarDetail _detail;
        private readonly bool _closed, _open;
        private readonly CarPlanLine _line;
        /// <summary>The catalogue's doors, and the panels drawn for them: clear of the arches.</summary>
        private readonly (float Z0, float Z1, bool Rear)[] _hinged, _spans;
        private readonly float _hl, _hw, _axle, _arch, _belt, _noseY, _tailY, _rearFoot, _rearTop, _roofPeak, _roofFall;
        private readonly Color _paint, _lower;

        private const float Roll = 0.045f, Bottom = 0.18f, Sill = 0.31f, Gap = 0.005f, Thick = 0.07f;

        // the skirt's grid: its columns by length round the outline, its rows as shares between key heights
        private float[] _s = null!;
        private (int Band, float Share, float Add)[] _rows = null!;
        private CarSheet _skirt = null!;

        public RealCar(CarBody body, Dims d, CarDetail detail, bool closed)
        {
            (_b, D, _detail, _closed) = (body, d, detail, closed);
            // a car nobody sits in keeps its top up, in the body's mesh
            Top = closed ? Shell : new MeshScratch { Smooth = true };
            Side = closed ? Shell : new MeshScratch { Smooth = true };
            _k = CarLook.For(body);
            _q = Sampling.Of(detail);
            _open = body.Shape == BodyShape.Roadster;
            _hl = d.Length * 0.5f;
            _hw = d.Width * 0.5f;
            _axle = d.Wheelbase * 0.5f;
            _arch = d.WheelR + 0.055f;
            _belt = d.Belt;
            _noseY = _k.Nose * d.Roof;
            _tailY = _k.Tail * d.Roof;
            _rearFoot = Mathf.Max(_k.RearFoot * _hl, -_hl + 0.14f);
            // the roof ends behind the driver's hair (a bun reaches 0.2 m behind the eye), and starts to fall only there
            var seat = SeatFor(d, body.LeftHandDrive);
            float eye = HumanMeshBuilder.DriverEye(seat.Hip, seat.Recline).Z;
            _rearTop = Mathf.Min(_k.RearTop * _hl, eye - 0.32f);
            _roofPeak = Mathf.Lerp(_rearTop, d.WsTop, 0.55f);
            _roofFall = Mathf.Min(_roofPeak, eye - 0.14f);
            _paint = body.Paint;
            _lower = body.Lower ?? body.Paint;
            _hinged = DoorSpans(body.Shape, d);
            float clear = _axle - _arch - 0.03f;
            _spans = _hinged.Select(x => (Mathf.Max(x.Z0, -clear), Mathf.Min(x.Z1, clear), x.Rear)).ToArray();
            // an end is never longer than what is left ahead of the arch and a little more
            _line = new CarPlanLine(Half, _hl, Mathf.Min(_k.NoseRound, _hl - _axle - 0.05f), _k.NoseSquare,
                -_hl, Mathf.Min(_k.TailRound, _hl - _axle - 0.05f), _k.TailSquare);
        }

        // ---- the shape ----

        private static float Smooth(float from, float to, float x)
        {
            float t = Mathf.Clamp((x - from) / (to - from), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        private static float Sq(float x) => x * x;

        private float Half(float z)
        {
            float taper = z > 0 ? _k.NoseTaper * Sq(Mathf.Clamp((z - _axle * 0.8f) / (_hl - _axle * 0.8f), 0f, 1f))
                : _k.TailTaper * Sq(Mathf.Clamp((-z - _axle * 0.8f) / (_hl - _axle * 0.8f), 0f, 1f));
            float between = _axle - _arch * 0.6f;
            return _hw - taper - _k.Waist * Smooth(0f, 0.5f, 1f - Mathf.Abs(z) / between);
        }

        /// <summary>The skirt's upper edge at z: the bonnet's sides, the belt, the boot's; on a low car, up over the wheels.</summary>
        private float TopAt(float z)
        {
            float top = LineAt(z), over = _arch + Roll + 0.03f;
            foreach (float ax in stackalloc[] { _axle, -_axle })
            {
                if (Mathf.Abs(z - ax) >= over) continue;
                float wing = D.WheelR + Mathf.Sqrt(over * over - Sq(z - ax));
                const float soft = 0.05f;
                top = Mathf.Max(top, wing) + Sq(Mathf.Max(soft - Mathf.Abs(top - wing), 0f)) / (4f * soft);
            }
            return top;
        }

        private float LineAt(float z)
        {
            if (z > D.WsBase)
                return _belt - (_belt - _noseY) * Mathf.Pow((z - D.WsBase) / (_hl - D.WsBase), _k.BonnetArc);
            float back = Mathf.Lerp(_belt, _tailY, Smooth(_rearFoot + 0.5f, _rearFoot - 0.02f, z));
            return back - 0.02f * Sq(Mathf.Clamp((-_hl + 0.2f - z) / 0.2f, 0f, 1f));
        }

        /// <summary>Over a wheel, the arch; elsewhere far below.</summary>
        private float Foot(float s)
        {
            float z = _line[s].At.Y;
            foreach (float ax in stackalloc[] { _axle, -_axle })
                if (Mathf.Abs(z - ax) < _arch && _line[s].Out.X is > 0.4f)
                    return D.WheelR + Mathf.Sqrt(_arch * _arch - (z - ax) * (z - ax));
            return -1f;
        }

        // the lamps' and bumpers' heights; how much of a point's section is the nose's or the tail's
        private float LampTop => _noseY - Roll - 0.004f;
        private float LampBottom => LampTop - (_k.Lamps == LampKind.PopUp ? 0.06f : _k.LampHeight);
        private float FrontBumper => Mathf.Min(_k.FrontBumper, LampBottom - 0.02f);
        private float TailTop => _tailY - 0.02f - Mathf.Max(_k.TailDown, Roll + 0.004f);
        private float TailBottom => Mathf.Max(TailTop - _k.TailHeight, 0.4f);
        private float RearBumper => Mathf.Min(_k.RearBumper, TailBottom - 0.02f);

        private (float Nose, float Tail) Ends(float z) =>
            (Smooth(_axle + _arch, Mathf.Max(_hl - _k.NoseRound * 0.7f, _axle + _arch + 0.12f), z), Smooth(-_axle - _arch, -_hl + 0.16f, z));

        /// <summary>The heights the skirt's rows hang on at <paramref name="s"/>: eight, bottom to top.</summary>
        private void Keys(float s, Span<float> y)
        {
            var (at, _) = _line[s];
            float top = TopAt(at.Y);
            var (nose, tail) = Ends(at.Y);
            float side = 1f - nose - tail;
            float crease = Mathf.Lerp(Sill, top, _k.Crease);
            Span<float> f = stackalloc float[8], m = stackalloc float[8], r = stackalloc float[8];
            float down = top - _noseY, lb = LampBottom + down, lt = LampTop + down;
            // a slanted lamp is lower at its outer end
            if (_k.Lamps is LampKind.Slant or LampKind.Almond)
            {
                float inner = Mathf.Clamp((_k.LampTo - at.X) / (_k.LampTo - _k.LampFrom), 0f, 1f);
                if (at.Y < _hl - _k.NoseRound) inner = 0f;
                lb += _k.LampHeight * (_k.Lamps == LampKind.Almond ? 0.5f * inner * inner : 0.3f * inner);
            }
            float mouthTo = Mathf.Min(_k.MouthTo, FrontBumper - 0.02f);
            f[0] = Bottom; f[1] = _k.MouthFrom; f[2] = mouthTo; f[3] = FrontBumper; f[4] = lb; f[5] = lt; f[6] = top - Roll; f[7] = top;
            m[0] = Bottom; m[1] = Sill; m[2] = 0.42f; m[3] = 0.50f; m[4] = Mathf.Max(crease, 0.56f); m[5] = Mathf.Lerp(m[4], top - Roll, 0.6f); m[6] = top - Roll; m[7] = top;
            float up = top - (_tailY - 0.02f);
            r[0] = Bottom + 0.03f; r[1] = 0.32f; r[2] = Mathf.Lerp(0.32f, RearBumper, 0.6f); r[3] = RearBumper; r[4] = TailBottom + up; r[5] = TailTop + up; r[6] = top - Roll; r[7] = top;
            for (int i = 0; i < 8; i++) y[i] = nose * f[i] + side * m[i] + tail * r[i];
            for (int i = 1; i < 8; i++) y[i] = Mathf.Max(y[i], y[i - 1] + 0.002f);
        }

        /// <summary>How far inside the outline the skin is at a height.</summary>
        private float Inset(float s, float y)
        {
            var (at, way) = _line[s];
            float top = TopAt(at.Y);
            float nose = Smooth(0.25f, 0.85f, way.Y), tail = Smooth(0.25f, 0.85f, -way.Y), side = 1f - nose - tail;
            float inset = 0f;
            if (side > 0f)
            {
                float crease = Mathf.Lerp(Sill, top, _k.Crease);
                float v = 0.05f * Sq(Mathf.Clamp((0.36f - y) / 0.18f, 0f, 1f)) + 0.035f * Sq(Mathf.Clamp((y - 0.5f) / (top - 0.5f), 0f, 1f))
                    + _k.CreaseDepth * (1f - Mathf.Exp(-Mathf.Abs(y - crease) / 0.06f));
                foreach (float ax in stackalloc[] { _axle, -_axle })
                {
                    float off = new Vector2(at.Y - ax, y - D.WheelR).Length() - _arch;
                    v -= 0.012f * Mathf.Exp(-Sq(off / 0.045f));
                }
                inset += side * v;
            }
            if (nose > 0f) inset += nose * End(y, FrontBumper, top, _k.NoseRake);
            if (tail > 0f) inset += tail * End(y, RearBumper, top, _k.TailRake);
            float q = Mathf.Clamp((y - (top - Roll)) / Roll, 0f, 1f);
            return inset + Roll * (1f - Mathf.Sqrt(1f - q * q));
        }

        private float End(float y, float bumper, float top, float rake) =>
            0.06f * Sq(Mathf.Clamp((0.36f - y) / 0.18f, 0f, 1f)) + _k.BumperOut * Smooth(bumper, bumper + 0.025f, y) + rake * Mathf.Clamp((y - bumper) / (top - bumper), 0f, 1f);

        /// <summary>The skin's point at a length round the outline and a height.</summary>
        private Vector3 Skin(float s, float y, float deeper = 0f)
        {
            var (at, way) = _line[s];
            float inset = Inset(s, y) + deeper;
            return new Vector3(Mathf.Max(at.X - way.X * inset, 0f), y, at.Y - way.Y * inset);
        }

        private Vector3 Way(float s) => new(_line[s].Out.X, 0f, _line[s].Out.Y);
        private Vector3 Edge(float s) => Skin(s, TopAt(_line[s].At.Y));

        private static Vector3 Mirrored(Vector3 p, float side) => new(p.X * side, p.Y, p.Z);

        // ---- the build ----

        public void Build()
        {
            Grid();
            Skirt();
            Lids();
            Greenhouse();
            Under();
            Face();
            Rear();
            if (_q.Seams) Trimmings();
            Aero();
            if (_closed) Mirrors();
            else Swing();
        }

        private float LampS0 => _line.NoseX(_k.LampFrom * _hw / 0.85f);
        private float LampS1 => _k.LampWrap > 0f ? _line.AtZ(_hl - _k.NoseRound * 0.7f - _k.LampWrap) : _line.NoseX(_k.LampTo * _hw / 0.85f);
        private float TailS0 => _k.Tails == TailKind.FullWidth && _k.TailFrom <= 0f ? _line.Length : _line.TailX(_k.TailFrom * _hw / 0.85f);
        private float TailS1 => _k.TailWrap > 0f ? _line.AtZ(-_hl + _k.TailRound * 0.6f + _k.TailWrap) : _line.TailX(_k.TailTo * _hw / 0.85f);
        private static readonly Color Smoke = new(0.13f, 0.035f, 0.04f);
        private static readonly float[] TailParts = { 0.52f, 0.72f, 0.88f };
        private float DoorS(float z) => _line.AtZ(z);

        /// <summary>The length's columns: every edge something ends on, the arches' own, and filled between.</summary>
        private void Grid()
        {
            var must = new List<float> { 0f, _line.SideFrom, _line.SideTo, _line.Length };
            foreach (var (z0, z1, _) in _spans)
                foreach (float z in new[] { z0, z1 })
                {
                    if (_q.Seams) { must.Add(DoorS(z) - Gap * 0.5f); must.Add(DoorS(z) + Gap * 0.5f); }
                    else must.Add(DoorS(z));
                }
            foreach (float ax in new[] { _axle, -_axle })
            {
                must.Add(_line.AtZ(ax - _arch - 0.001f));
                must.Add(_line.AtZ(ax + _arch + 0.001f));
                for (int i = -_q.Arch; i <= _q.Arch; i += 2)
                    must.Add(_line.AtZ(ax + (_arch - 0.0005f) * Mathf.Sin(i / (float)_q.Arch * Mathf.Pi * 0.5f)));
            }
            if (_k.Lamps != LampKind.PopUp) { must.Add(LampS0); must.Add(LampS1); }
            must.Add(TailS0); must.Add(TailS1);
            // where a tail lamp's colours change
            if (_q.Recess && _k.Tails is TailKind.Box or TailKind.FullWidth)
                foreach (float f in TailParts) must.Add(TailS1 + Mathf.Min(TailS0 - TailS1, 0.42f) * f);
            if (_k.Grille > 0f) must.Add(_line.NoseX(_k.Grille));
            must.Add(_line.NoseX(_k.Mouth));
            must.Add(_line.AtZ(D.WsBase - 0.02f));
            must.Add(_line.AtZ(_rearFoot + 0.02f));
            must.Sort();
            var s = new List<float>();
            foreach (float v in must)
            {
                if (s.Count > 0)
                {
                    float from = s[^1];
                    if (v - from < 0.0004f) continue;
                    float middle = (from + v) * 0.5f, step = middle < _line.SideFrom + 0.05f || middle > _line.SideTo - 0.05f ? _q.End : _q.Side;
                    int n = Mathf.CeilToInt((v - from) / step);
                    for (int i = 1; i < n; i++) s.Add(Mathf.Lerp(from, v, i / (float)n));
                }
                s.Add(v);
            }
            _s = s.ToArray();

            var rows = new List<(int, float, float)>();
            // how many steps each band takes: bottom, mouth, bumper, step, lamp, over it, the roll
            int[] steps = _detail switch
            {
                CarDetail.Full => new[] { 2, 1, 2, 2, 3, 1, 3 },
                CarDetail.Medium => new[] { 1, 1, 1, 1, 3, 1, 2 },
                CarDetail.Distant => new[] { 1, 1, 1, 1, 3, 1, 2 },
                _ => new[] { 1, 1, 1, 1, 3, 1, 1 },
            };
            for (int band = 0; band < 7; band++)
                for (int i = 0; i < steps[band]; i++)
                {
                    float f = i / (float)steps[band];
                    if (band == 6) f = Mathf.Sin(f * Mathf.Pi * 0.5f);
                    rows.Add((band, f, 0f));
                    if (i == 0 && _q.Seams && band is 1 or 3) rows.Add((band, 0f, Gap));
                }
            rows.Add((6, 1f, 0f));
            _rows = rows.ToArray();

            var heights = new float[_s.Length][];
            Span<float> keys = stackalloc float[8];
            for (int c = 0; c < _s.Length; c++)
            {
                Keys(_s[c], keys);
                float foot = Foot(_s[c]);
                var h = heights[c] = new float[_rows.Length];
                for (int r = 0; r < _rows.Length; r++)
                    h[r] = Mathf.Max(Mathf.Lerp(keys[_rows[r].Band], keys[_rows[r].Band + 1], _rows[r].Share) + _rows[r].Add, foot);
            }
            _skirt = new CarSheet(_rows.Length, _s.Length, (r, c) => Skin(_s[c], heights[c][r]), new Vector3(0, 0.6f, 0));
        }

        private float Mid(int c) => (_s[c] + _s[c + 1]) * 0.5f;
        private bool SeamRow(int r) => _rows[r + 1].Add > 0f;

        /// <summary>The door a column is in (−1 none), and whether it is one of the slits beside a door.</summary>
        private (int Door, bool Slit) DoorAt(int c)
        {
            float s = Mid(c);
            for (int i = 0; i < _spans.Length; i++)
            {
                float a = DoorS(_spans[i].Z1), b = DoorS(_spans[i].Z0);
                if (_q.Seams && (Mathf.Abs(s - a) < Gap * 0.5f || Mathf.Abs(s - b) < Gap * 0.5f)) return (-1, true);
                if (s > a && s < b) return (i, false);
            }
            return (-1, false);
        }

        private bool InLamp(int band, float s) => _k.Lamps != LampKind.PopUp && band == 4 && s > LampS0 && s < LampS1;
        private bool InTail(int band, float s) => band == 4 && s < TailS0 && s > TailS1;
        private bool InGrille(int band, float s) => _k.Grille > 0f && band == 4 && s < _line.NoseX(_k.Grille);
        private bool InMouth(int band, float s) => band == 1 && s < _line.NoseX(_k.Mouth);

        private Color SkinColour(int r, int c)
        {
            float s = Mid(c);
            int band = _rows[r].Band;
            float z = _line[s].At.Y;
            bool end = Mathf.Abs(z) > _axle + _arch;
            if (end && band == 0) return Trim;
            if (_k.RubStrip && band == 2 && !end) return Trim;
            // two-tone up to the bumpers' line, all the way round
            return band < 3 ? _lower : _paint;
        }

        private void Skirt()
        {
            _skirt.Draw(Shell, (r, c) =>
            {
                int band = _rows[r].Band;
                float s = Mid(c);
                if (InLamp(band, s) || InTail(band, s) || InGrille(band, s) || InMouth(band, s)) return null;
                if (band >= 1)
                {
                    int door = DoorAt(c).Door;
                    if (door >= 0) return band == 1 && SeamRow(r) || _closed ? SkinColour(r, c) : null;
                }
                return SkinColour(r, c);
            });
            if (_q.Seams) SkirtSeams();
            if (!_q.Inside || _closed) return;

            // the lining inside, where people sit
            _skirt.Draw(Shell, (r, c) =>
            {
                float z = _line[Mid(c)].At.Y;
                return _rows[r].Band >= 1 && DoorAt(c).Door < 0 && z < D.WsBase && z > D.RgBase ? Cabin : null;
            }, lift: -0.02f, back: true);

            foreach (var (edges, _, _, _) in Jambs())
                for (int k = 0; k < 3; k++)
                {
                    bool sill = k == 2;
                    edges[k].Draw(Shell, (_, _) => sill ? Trim : _paint, back: true, lift: 0.004f);
                }
            int first = SillRow;
            foreach (var (_, c0, c1, middle) in Jambs())
            {
                // the sill, in to the cabin's floor
                float inner = _hw - 0.14f;
                new CarSheet(3, c1 - c0 + 1, (r, k) => r == 0 ? _skirt[first, c0 + k] with { Y = Sill }
                    : new Vector3(inner, r == 1 ? Sill : FloorY - 0.02f, _skirt[first, c0 + k].Z), new Vector3(0, -9f, middle.Z)).Draw(Shell, (_, _) => Trim);
            }
        }

        /// <summary>The shut lines of the skirt: round each door, and where the bumpers meet the wings.</summary>
        private void SkirtSeams()
        {
            var line = new List<(Vector3, Vector3, Color)>();
            void End() { CarSheet.Seam(Shell, line); line.Clear(); }
            int sill = SillRow;
            for (int c = 0; c + 1 < _s.Length; c++)
                if (DoorAt(c).Slit)
                {
                    for (int r = sill; r < _rows.Length; r++) line.Add(_skirt.Between(r, c, r, c + 1, SkinColour(Mathf.Min(r, _rows.Length - 2), c)));
                    End();
                }
            for (int r = 0; r + 1 < _rows.Length; r++)
            {
                if (!SeamRow(r) || _rows[r].Band is not (1 or 3)) continue;
                for (int c = 0; c + 1 < _s.Length; c++)
                {
                    bool on = _rows[r].Band == 1 ? DoorAt(c).Door >= 0 : Mathf.Abs(_line[Mid(c)].At.Y) > _axle + _arch;
                    if (!on) { End(); continue; }
                    if (line.Count == 0) line.Add(_skirt.Between(r, c, r + 1, c, SkinColour(r, c)));
                    else line[^1] = (line[^1].Item1, line[^1].Item2, SkinColour(r, c));
                    line.Add(_skirt.Between(r, c + 1, r + 1, c + 1, SkinColour(r, c)));
                }
                End();
            }
        }

        private int SillRow => Array.FindIndex(_rows, x => x.Band == 1 && x.Add > 0f);

        /// <summary>Per door: its four edges as thick as the door (front, rear, foot, belt), its columns, and a point inside it.</summary>
        private List<(CarSheet[] Edges, int C0, int C1, Vector3 Middle)> Jambs()
        {
            int first = SillRow, rows = _rows.Length;
            var all = new List<(CarSheet[], int, int, Vector3)>();
            foreach (var (z0, z1, _) in _spans)
            {
                float a = DoorS(z1), b = DoorS(z0);
                int c0 = Array.FindIndex(_s, x => x > a), c1 = Array.FindLastIndex(_s, x => x < b);
                var middle = Skin((a + b) * 0.5f, (Sill + _belt) * 0.5f, 0.03f);
                Vector3 In(int r, int c, float deep) => _skirt[r, c] - Way(_s[c]) * deep;
                all.Add((new[]
                {
                    new CarSheet(rows - first, 2, (r, k) => In(first + r, c0, k * Thick), middle),
                    new CarSheet(rows - first, 2, (r, k) => In(first + r, c1, k * Thick), middle),
                    new CarSheet(2, c1 - c0 + 1, (r, k) => In(first, c0 + k, r * Thick), middle),
                    new CarSheet(2, c1 - c0 + 1, (r, k) => In(rows - 1, c0 + k, r * Thick), middle),
                }, c0, c1, middle));
            }
            return all;
        }

        /// <summary>The doors, once their windows are known.</summary>
        private void Swing()
        {
            var jambs = Jambs();
            for (int i = 0; i < jambs.Count; i++)
                foreach (float side in new[] { 1f, -1f })
                    Doors.Add(Door(i, side, jambs[i].Edges));
        }

        private readonly Dictionary<int, List<Action<MeshScratch, int, Vector3>>> _windows = new();

        /// <summary>A door on one side: the skirt's piece between its slits, a card inside it, and (from <see cref="Greenhouse"/>) its window.</summary>
        private CarDoor Door(int door, float side, CarSheet[] edges)
        {
            var span = _hinged[door];
            var style = span.Rear && _b.Doors is not (DoorStyle.Conventional or DoorStyle.Suicide) ? DoorStyle.Conventional : _b.Doors;
            float midY = (SillY1 + D.Belt) * 0.5f, midZ = (span.Z0 + span.Z1) * 0.5f;
            var hinge = style switch
            {
                DoorStyle.Suicide => new Vector3(side * _hw, midY, span.Z0),
                DoorStyle.GullWing => new Vector3(side * (D.Width - 0.2f) * 0.5f, D.Roof, midZ),
                _ => new Vector3(side * (_hw - 0.03f), midY, span.Z1),
            };
            var m = new MeshScratch { Smooth = true };
            int sides = side > 0 ? 1 : -1;
            Color? In(int r, int c) => _rows[r].Band >= 1 && !(SeamRow(r) && _rows[r].Band == 1) && DoorAt(c).Door == door ? SkinColour(r, c) : null;
            _skirt.Draw(m, In, sides, origin: hinge);
            _skirt.Draw(m, (r, c) => In(r, c) == null ? null : _rows[r].Band >= 5 ? Trim : Cabin, sides, lift: -Thick, back: true, origin: hinge);
            // its top, under the window, is trim: painted it shone in the driver's eye
            for (int k = 0; k < edges.Length; k++) { var colour = k == 3 ? Trim : _paint; edges[k].Draw(m, (_, _) => colour, sides, origin: hinge); }
            if (_windows.TryGetValue(door, out var draws))
                foreach (var draw in draws) draw(m, sides, hinge);
            // the handle in its dish, the armrest, the grab
            float hz = _spans[door].Z0 + 0.17f, hy = _belt - 0.13f;
            var at = Skin(_line.AtZ(hz), hy);
            var way = Way(_line.AtZ(hz));
            m.RoundedBox(Mirrored(at + way * 0.002f, side) - hinge, new Vector3(0.012f, 0.045f, 0.17f), Trim);
            m.RoundedBox(Mirrored(at + way * 0.018f, side) - hinge, new Vector3(0.018f, 0.022f, 0.15f), _b.Lower != null ? Trim : _paint);
            m.RoundedBox(new Vector3(side * (_hw - Thick - 0.075f), midY + 0.02f, midZ - 0.05f) - hinge, new Vector3(0.07f, 0.05f, (span.Z1 - span.Z0) * 0.45f), Trim);
            bool left = side > 0;
            float s = left ? -1f : 1f;
            var open = style switch
            {
                DoorStyle.Conventional => new Basis(Vector3.Up, s * 1.15f),
                DoorStyle.Suicide => new Basis(Vector3.Up, -s * 1.15f),
                DoorStyle.Scissor => new Basis(Vector3.Right, -1.25f),
                DoorStyle.Butterfly => new Basis(Vector3.Up, s * 0.6f) * new Basis(Vector3.Right, -1.05f),
                _ => new Basis(Vector3.Back, s * 1.9f),
            };
            byte bit = span.Rear ? (left ? CarRig.DoorRearLeft : CarRig.DoorRearRight) : left == _b.LeftHandDrive ? CarRig.DriverDoor : CarRig.PassengerDoor;
            return new CarDoor((span.Rear ? "DoorR" : "Door") + (left ? "L" : "R"), bit, m.Build(), Turned(hinge), open.GetRotationQuaternion(),
                Turned(new Vector3(side * _hw, midY, midZ)));
        }

        // ---- bonnet and boot ----

        private float ScreenFoot => D.WsBase + 0.10f;
        private float RearGlassFoot => Mathf.Max(_rearFoot - 0.08f, Edge(_line.Length).Z + 0.05f);

        /// <summary>A lid's middle over its edge, at a share f in from the edge.</summary>
        private float Over(float z, float f, bool front)
        {
            float rise = 1f - Sq(1f - f);
            if (!front) return 0.02f * rise;
            float back = Smooth(_hl - 0.05f, _hl - 0.7f, z);
            return _k.BonnetCrown * back * rise - _k.Wings * Mathf.Exp(-Sq((z - _axle) / 0.5f)) * Smooth(0.06f, 0.34f, f);
        }

        private float LidY(float x, float z, bool front)
        {
            float half = Mathf.Max(Edge(_line.AtZ(Mathf.Clamp(z, -_hl + 0.3f, _hl - 0.3f))).X, 0.1f);
            return TopAt(z) + Over(z, Mathf.Clamp(1f - Mathf.Abs(x) / half, 0f, 1f), front);
        }

        private CarSheet Lid(bool front, float[] f)
        {
            float end = front ? _line.AtZ(D.WsBase - 0.02f) : _line.AtZ(_rearFoot + 0.02f);
            var s = front ? _s.Where(x => x <= end + 0.0002f).ToArray() : _s.Where(x => x >= end - 0.0002f).Reverse().ToArray();
            float tip = Edge(s[0]).Z, foot = front ? ScreenFoot - 0.02f : RearGlassFoot + 0.02f, whole = Mathf.Abs(s[^1] - s[0]);
            return new CarSheet(s.Length, f.Length, (r, c) =>
            {
                var e = Edge(s[r]);
                float middle = Mathf.Lerp(tip, foot, Mathf.Pow(Mathf.Abs(s[r] - s[0]) / whole, 1.35f));
                float z = middle + (e.Z - middle) * Mathf.Pow(1f - f[c], 2.4f);
                return c == 0 ? e : new Vector3(e.X * (1f - f[c]), e.Y + (TopAt(z) - TopAt(_line[s[r]].At.Y)) + Over(z, f[c], front), z);
            }, new Vector3(0, -3f, 0));
        }

        private float[] Shares()
        {
            // the row beside the shut line stays without one: it holds the lid's rolled edge, or the bonnet looks dented
            var f = new List<float> { 0f, 0.115f };
            if (_q.Seams) f.Add(0.115f + Gap / _hw);
            for (int i = 1; i <= _q.Lid; i++)
            {
                float v = Mathf.Pow(i / (float)_q.Lid, 1.15f);
                if (f.All(x => Mathf.Abs(x - v) > 0.012f)) f.Add(v);
            }
            f.Sort();
            return f.ToArray();
        }

        private void Lids()
        {
            var f = Shares();
            bool Slit(int c) => _q.Seams && Mathf.Abs(f[c + 1] - f[c] - Gap / _hw) < 1e-4f;
            var bonnet = Lid(true, f);
            float whole = _line.AtZ(D.WsBase - 0.02f);
            bonnet.Draw(Shell, (r, c) => _k.Vents && f[c] > _k.VentFrom && f[c + 1] < _k.VentTo && r > bonnet.Rows * 0.62f && r < bonnet.Rows * 0.72f ? Trim
                : f[c] < 0.115f ? _paint : _b.Bonnet ?? _paint);
            var boot = Lid(false, f);
            bool hatch = _k.RearFoot < -0.6f;
            boot.Draw(Shell, (_, _) => _paint);
            foreach (var lid in hatch ? new[] { bonnet } : new[] { bonnet, boot })
                for (int c = 0; _q.Seams && c + 1 < f.Length; c++)
                {
                    if (!Slit(c)) continue;
                    var line = Enumerable.Range(2, lid.Rows - 2).Select(r => lid.Between(r, c, r, c + 1, _paint)).ToList();
                    // straight across the middle of the end, where the sheet's own rows run together
                    var first = line[0].P;
                    line.Insert(0, (new Vector3(0, LidY(0, first.Z, lid == bonnet), first.Z), new Vector3(0, line[0].Normal.Y, line[0].Normal.Z).Normalized(), _paint));
                    // the sheet's rows bunch up at the corner: no hook there, the line only ever turns one way
                    for (int i = 1; i + 1 < line.Count;)
                    {
                        Vector3 a = line[i].P - line[i - 1].P, b = line[i + 1].P - line[i].P, over = line[i + 1].P - line[i - 1].P;
                        float turn = (a.X * b.Z - a.Z * b.X) * (lid == bonnet ? -1f : 1f), wide = over.Length();
                        if (turn < -0.002f * wide && wide < 0.3f) { line.RemoveAt(i); i = Mathf.Max(i - 1, 1); }
                        else i++;
                    }
                    CarSheet.Seam(Shell, line);
                }
            // under the glass at either end: the scuttle and the shelf, dark
            foreach (var (lid, dir, colour) in new[] { (bonnet, -1f, Trim), (boot, 1f, Cabin) })
            {
                float to = dir < 0 ? D.WsBase - 0.12f : Mathf.Max(D.RgBase + 0.04f, _rearFoot + 0.1f);
                new CarSheet(2, f.Length, (r, c) =>
                {
                    var p = lid[lid.Rows - 1, c];
                    return r == 0 ? p : new Vector3(p.X, _belt - 0.004f, dir < 0 ? Mathf.Min(to, p.Z - 0.05f) : Mathf.Max(to, p.Z + 0.05f));
                }, new Vector3(0, -3f, 0)).Draw(Shell, (_, _) => colour);
            }
        }

        // ---- glass, pillars, roof ----

        private float RoofY(float z)
        {
            if (z <= _roofPeak && z >= _roofFall) return D.Roof;
            float to = z > _roofPeak ? D.WsTop - _roofPeak : _roofFall - _rearTop, q = Mathf.Abs(z - (z > _roofPeak ? _roofPeak : _roofFall)) / to;
            // a short roof sinks less: the same curve, not a hump (the cube: flat over the heads, falling late)
            return D.Roof - Mathf.Min(z > _roofPeak ? _k.RoofFront : _k.RoofRear, to * to / 7f) * q * q * q;
        }

        private enum Band { Screen, Pillar, Corner, Door, DoorPost, Quarter, RearPillar, RearGlass }

        private void Greenhouse()
        {
            float EdgeX(float z) => Edge(_line.AtZ(z)).X + 0.002f;
            float top0 = EdgeX((D.WsBase + D.RgBase) * 0.5f) - _k.Lean;
            float zf = D.WsTop + 0.045f, zr = _rearTop - 0.045f, mid = (zf + zr) * 0.5f, len = (zf - zr) * 0.5f;
            var foot = new CarPlanLine(EdgeX, ScreenFoot, 0.12f, 2.5f, RearGlassFoot, 0.10f, 2.8f);
            var roof = new CarPlanLine(z => top0 - 0.025f * Sq((z - mid) / len), zf, 0.09f, 2.6f, zr, 0.08f, 2.8f);

            // the bands' edges, as a length round the foot and one round the roof
            var knots = new List<(float Foot, float Roof, Band Then)> { (0f, 0f, Band.Screen) };
            knots.Add((foot.NoseX(EdgeX(D.WsBase) - 0.055f), roof.NoseX(top0 - 0.055f), Band.Pillar));
            var doors = _spans.Select((x, i) => (x.Z0, x.Z1, Door: i)).OrderByDescending(x => x.Z1).ToArray();
            float postZ = D.WsBase - 0.045f, topZ = D.WsTop - 0.02f;
            float ahead = doors[0].Z1;
            if (ahead < postZ - 0.05f)
            {
                knots.Add((foot.AtZ(postZ), roof.AtZ(topZ), Band.Corner));
                topZ -= 0.02f;
            }
            float rearLimit = _rearTop + 0.07f;
            var bandDoor = new Dictionary<int, int>();
            for (int i = 0; i < doors.Length; i++)
            {
                float z1 = Mathf.Min(doors[i].Z1, postZ), z0 = doors[i].Z0;
                // the window's rear edge upright, or as far back as the roof goes
                float t1 = i == 0 ? topZ : Mathf.Clamp(z1, rearLimit, topZ), t0 = Mathf.Clamp(z0, rearLimit, t1 - 0.2f);
                bandDoor[knots.Count] = doors[i].Door;
                knots.Add((foot.AtZ(z1), roof.AtZ(t1), Band.Door));
                if (i == doors.Length - 1)
                {
                    float back = _rearFoot + 0.16f, post = z0 - 0.06f;
                    if (post - back > 0.16f && t0 - 0.05f - rearLimit > 0.02f || post - back > 0.3f)
                    {
                        knots.Add((foot.AtZ(z0), roof.AtZ(t0), Band.DoorPost));
                        knots.Add((foot.AtZ(post), roof.AtZ(Mathf.Max(t0 - 0.05f, rearLimit)), Band.Quarter));
                        knots.Add((foot.AtZ(back), roof.AtZ(rearLimit - 0.015f), Band.RearPillar));
                    }
                    else knots.Add((foot.AtZ(z0), roof.AtZ(t0), Band.RearPillar));
                }
            }
            knots.Add((foot.TailX(EdgeX(_rearFoot) - 0.07f), roof.TailX(top0 - 0.08f), Band.RearGlass));
            knots.Add((foot.Length, roof.Length, Band.RearGlass));

            // columns: each band's, with a frame's width at both ends of a pane
            const float frame = 0.022f;
            var columns = new List<(float Foot, float Roof, int Knot, bool Frame)>();
            for (int k = 0; k + 1 < knots.Count; k++)
            {
                var (a, b) = (knots[k], knots[k + 1]);
                bool pane = a.Then is Band.Screen or Band.Door or Band.Quarter or Band.RearGlass;
                float width = b.Foot - a.Foot;
                bool ends = a.Then is Band.Screen or Band.RearGlass or Band.Pillar or Band.RearPillar;
                int n = Mathf.Max(1, Mathf.CeilToInt(width / (ends ? _q.End * 1.6f : _q.Side)));
                var at = new List<float>();
                float f = Mathf.Min(frame / width, 0.2f);
                bool framed = pane && _q.Seams;
                for (int i = 0; i < n; i++) at.Add(framed ? Mathf.Lerp(a.Then == Band.Screen ? 0f : f, a.Then == Band.RearGlass ? 1f : 1f - f, i / (float)n) : i / (float)n);
                if (framed)
                {
                    if (a.Then != Band.Screen) at.Insert(0, 0f);
                    if (a.Then != Band.RearGlass) at.Add(1f - f);
                }
                foreach (float t in at)
                {
                    bool edge = framed && (t == 0f && a.Then != Band.Screen || a.Then != Band.RearGlass && t >= 1f - f - 1e-4f);
                    columns.Add((Mathf.Lerp(a.Foot, b.Foot, t), Mathf.Lerp(a.Roof, b.Roof, t), k, edge));
                }
            }
            columns.Add((foot.Length, roof.Length, knots.Count - 2, false));

            float[] rows = _detail switch
            {
                CarDetail.Full => new[] { 0f, 0.05f, 0.3f, 0.55f, 0.8f, 0.945f, 1f },
                CarDetail.Medium => new[] { 0f, 0.05f, 0.5f, 0.945f, 1f },
                CarDetail.Distant => new[] { 0f, 0.05f, 0.5f, 0.945f, 1f },
                _ => new[] { 0f, 0.05f, 0.945f, 1f },
            };
            // the roof's edge under its middle, the rolled gutter included: along the sides, not over the screens
            float Upright(float run) => (D.Roof - _belt) / new Vector2(run, D.Roof - _belt).Length();
            float front = Mathf.Lerp(0.014f, 0.05f, Upright(ScreenFoot - D.WsTop)), rear = Mathf.Lerp(0.014f, 0.05f, Upright(_rearTop - RearGlassFoot));
            // the roof's camber, flat over the heads (hair came through a rounder one); by the place alone: by column it left a step across the roof
            float Crown(float x) => -0.004f + 0.042f * Mathf.Pow(Mathf.Min(x / (top0 - 0.05f), 1f), 12f);
            float Under(Vector2 way, float x) => Mathf.Max(Mathf.Lerp(0.08f, way.Y > 0f ? front : rear, Mathf.Abs(way.Y)), Crown(x) + 0.008f);
            Vector3 Wall(int c, float v)
            {
                var (fs, rs, _, _) = columns[c];
                var (fa, fo) = foot[fs];
                var (ra, ro) = roof[rs];
                bool front = fa.Y > 0f;
                var a = new Vector3(fa.X, Mathf.Abs(fo.Y) > 0.05f ? LidY(fa.X, fa.Y, front) - 0.004f : TopAt(fa.Y) - 0.002f, fa.Y);
                var b = new Vector3(ra.X, RoofY(ra.Y) - Under(ro, ra.X), ra.Y);
                float end = Mathf.Abs(fo.Y), bow = Mathf.Lerp(0.014f, front ? _k.ScreenBow : _k.RearBow, end);
                var way = new Vector3(fo.X, 0.55f * end, fo.Y).Normalized();
                return a.Lerp(b, v) + way * (bow * 4f * v * (1f - v));
            }
            var centre = new Vector3(0, _belt, mid);
            var wall = new CarSheet(rows.Length, columns.Count, (r, c) => Wall(c, rows[r]), centre);

            Color glass = Tinted(_b.Glass ?? Glass), cloth = Trim;
            bool Pane(int r, int c) => knots[columns[c].Knot].Then is Band.Screen or Band.Door or Band.Quarter or Band.RearGlass
                && !columns[c].Frame && r > 0 && r < rows.Length - 2;
            Band At(int c) => knots[columns[c].Knot].Then;
            Color Solid(int r, int c) => At(c) switch
            {
                Band.Screen or Band.RearGlass => Trim,
                Band.Door => r == 0 || _k.DarkFrames ? Trim : _paint,
                Band.Quarter or Band.Corner or Band.DoorPost => Trim,
                Band.RearPillar when _open => cloth,
                _ => _paint,
            };
            // a roadster's side glass has no frame: it winds down whole
            bool Wound(int c) => _open && At(c) is Band.Door or Band.Quarter or Band.Corner or Band.DoorPost;
            // who a band belongs to: a roadster's top takes everything behind its windows
            bool Of(int c, MeshScratch m) => ReferenceEquals(m,
                !_open ? Shell : At(c) switch { Band.Screen or Band.Pillar => Shell, Band.RearPillar or Band.RearGlass => Top, _ => Side });
            foreach (var m in _open && !_closed ? new[] { Shell, Top, Side } : new[] { Shell })
            {
                bool Mine(int c) => Of(c, m) && (_open || _closed || At(c) != Band.Door);
                wall.Draw(m, (r, c) => Mine(c) && !Pane(r, c) && !Wound(c) ? Solid(r, c) : null);
                if (_q.Inside && !_closed)
                    wall.Draw(m, (r, c) => Mine(c) && !Pane(r, c) && !Wound(c) ? (_open ? Cabin : Liner) : null, lift: -0.004f, back: true);
                PaneOf(m, (r, c) => Mine(c) && (Pane(r, c) || Wound(c)), 0, default);
            }
            void PaneOf(MeshScratch m, Func<int, int, bool> which, int sides, Vector3 origin)
            {
                wall.Draw(m, (r, c) => which(r, c) ? glass : null, sides, glass: true, origin: origin);
                if (_q.Inside) wall.Draw(m, (r, c) => which(r, c) ? glass : null, sides, back: true, glass: true, origin: origin);
            }
            if (!_open && !_closed)
            {
                foreach (var (knot, door) in bandDoor)
                {
                    bool Mine(int c) => columns[c].Knot == knot;
                    _windows[door] = new()
                    {
                        (m, sides, origin) => wall.Draw(m, (r, c) => Mine(c) && !Pane(r, c) ? Solid(r, c) : null, sides, origin: origin),
                        (m, sides, origin) => wall.Draw(m, (r, c) => Mine(c) && !Pane(r, c) ? Trim : null, sides, lift: -0.012f, back: true, origin: origin),
                        (m, sides, origin) => PaneOf(m, (r, c) => Mine(c) && Pane(r, c), sides, origin),
                    };
                }
            }

            // the gutter rolls over into the roof
            int last = rows.Length - 1;
            Vector3 Lip(int c, float t)
            {
                var a = wall[last, c];
                var along = (a - wall[Mathf.Max(last - 1, 0), c]).Normalized();
                var o = roof[columns[c].Roof].Out;
                var way = new Vector3(o.X, 0, o.Y);
                var b = a + along * 0.03f;
                var e = b - way * 0.05f;
                e.X = Mathf.Max(e.X, 0f);
                e.Y = RoofY(e.Z) - Crown(e.X);
                return a.Lerp(b, t).Lerp(b.Lerp(e, t), t);
            }
            int turns = _detail == CarDetail.Full ? 4 : _detail == CarDetail.Medium ? 2 : 1;
            var lip = new CarSheet(turns + 1, columns.Count, (r, c) => Lip(c, r / (float)turns), centre);
            var roofScratch = _open ? Top : Shell;
            var roofColour = _open ? cloth : _paint;
            // (at a corner its columns run into each other as the roof's do: outward all the same)
            for (int i = 0; i < lip.Normals.Length; i++)
                if (lip.Normals[i].Dot(lip.P[i] - centre) < 0f) lip.Normals[i] = -lip.Normals[i];
            lip.Draw(roofScratch, (_, _) => roofColour);
            int across = _detail == CarDetail.Medium ? 3 : Mathf.Max(_q.Lid * 2 / 3, 1);
            float zfront = lip[turns, 0].Z, zback = lip[turns, columns.Count - 1].Z;
            var cap = new CarSheet(columns.Count, across + 1, (r, c) =>
            {
                float f = Mathf.Pow(c / (float)across, 1.8f);   // closer together where it bends down: evenly, few columns cut under the curve, into the hair
                var e = lip[turns, r];
                float middle = Mathf.Lerp(zfront, zback, columns[r].Roof / roof.Length);
                float z = middle + (e.Z - middle) * Mathf.Pow(1f - f, 2.4f);
                return c == 0 ? e : new Vector3(e.X * (1f - f), RoofY(z) - Crown(e.X * (1f - f)), z);
            }, new Vector3(0, -3f, 0));
            // its normals from the shape itself: at the corners the columns run into each other, and a face's own may point down
            float High(float x, float z) => RoofY(z) - Crown(x);
            for (int i = 0; i < cap.P.Length; i++)
            {
                var (x, z) = (cap.P[i].X, cap.P[i].Z);
                const float d = 0.01f;
                cap.Normals[i] = new Vector3(x < 1e-4f ? 0f : High(x - d, z) - High(x + d, z), 2f * d, High(x, z - d) - High(x, z + d)).Normalized();
            }
            cap.Draw(roofScratch, (_, _) => roofColour);
            if (_q.Inside && !_closed)
            {
                cap.Draw(roofScratch, (_, _) => _open ? Cabin : Liner, lift: -0.012f, back: true);
                lip.Draw(roofScratch, (_, _) => _open ? Cabin : Liner, lift: -0.006f, back: true);
            }
            if (_open)
                // the screen's header stays when the top goes
                for (int c = 0; c + 1 < columns.Count && At(c) is Band.Screen or Band.Pillar; c++)
                    foreach (float side in new[] { 1f, -1f })
                        Shell.Tube(Mirrored(wall[last, c], side), Mirrored(wall[last, c + 1], side), 0.017f, _paint, 6);
        }

        /// <summary>The outside mirrors of a car without a cabin, where <see cref="BuildCabin"/> puts them.</summary>
        private void Mirrors()
        {
            foreach (float side in new[] { -1f, 1f })
            {
                var at = new Vector3(side * (_hw + 0.08f), _belt + 0.1f, D.WsBase - 0.1f);
                Shell.Tube(new Vector3(side * (_hw - 0.02f), _belt + 0.04f, D.WsBase - 0.08f), at, 0.018f, Trim, 4);
                Shell.RoundedBox(at, new Vector3(0.162f, 0.112f, 0.08f), _b.Lower != null ? Trim : _paint, null, 4, 8);
            }
        }

        // ---- below ----

        private void Under()
        {
            float tub = Tub(D);
            foreach (float ax in new[] { _axle, -_axle })
            {
                int n = _q.Arch + 1;
                Vector3 Rim(int i, float deep)
                {
                    float z = ax + (_arch - 0.0005f) * Mathf.Sin((i / (float)(n - 1) * 2f - 1f) * Mathf.Pi * 0.5f);
                    float s = _line.AtZ(z);
                    return Skin(s, Foot(s), deep);
                }
                // the edge rolled out a little round the wheel, turned in, then the liner to the inner wall, and the wall
                var hub = new Vector3(_hw, 5f, ax);
                if (_q.Seams)
                    new CarSheet(3, n, (r, i) =>
                    {
                        var p = Rim(i, 0f);
                        // it runs out toward the sills
                        float full = Smooth(0f, 0.3f, Mathf.Min(i, n - 1 - i) / (n - 1f));
                        var way = new Vector2(p.Z - ax, p.Y - D.WheelR).Normalized() * ((0.024f - 0.012f * r) * Mathf.Lerp(0.3f, 1f, full));
                        return Skin(_line.AtZ(p.Z + way.X), Mathf.Max(p.Y + way.Y, Bottom), r == 0 ? 0.001f : (r == 1 ? -0.007f : -0.005f) * full);
                    }, new Vector3(0, D.WheelR, ax)).Draw(Shell, (_, _) => _b.Lower ?? _paint);
                new CarSheet(2, n, (r, i) => Rim(i, r == 0 && _q.Seams ? -0.005f * Smooth(0f, 0.3f, Mathf.Min(i, n - 1 - i) / (n - 1f)) : r * 0.022f), hub).Draw(Shell, (_, _) => _b.Lower ?? _paint);
                new CarSheet(2, n, (r, i) => r == 0 ? Rim(i, 0.02f) : Rim(i, 0f) with { X = tub }, hub).Draw(Shell, (_, _) => Trim);
                new CarSheet(2, n, (r, i) => { var p = Rim(i, 0f); return new Vector3(tub, r == 0 ? p.Y : Bottom, p.Z); }, new Vector3(-9f, 0.4f, ax)).Draw(Shell, (_, _) => Trim);
                // its two ends, sill to axle
                foreach (int e in new[] { 0, n - 1 })
                    new CarSheet(4, 2, (r, i) =>
                    {
                        // under the skin all the way down, where it tucks in
                        var p = Rim(e, 0.01f);
                        float y = Mathf.Lerp(p.Y, Bottom, r / 3f);
                        return new Vector3(i == 0 ? Skin(_line.AtZ(p.Z), y, 0.012f).X : tub, y, p.Z);
                    },
                        new Vector3(_hw * 0.8f, 0.3f, ax + (e == 0 ? -9f : 9f))).Draw(Shell, (_, _) => Trim);
            }
            // the floor: as wide as the car but for the wheels
            var z = new List<float> { -_hl + 0.08f, -_axle - _arch - 0.001f, -_axle - _arch, -_axle + _arch, -_axle + _arch + 0.001f,
                _axle - _arch - 0.001f, _axle - _arch, _axle + _arch, _axle + _arch + 0.001f, _hl - 0.1f };
            new CarSheet(z.Count, 2, (r, c) =>
            {
                bool wheel = Mathf.Abs(Mathf.Abs(z[r]) - _axle) <= _arch + 0.0002f;
                float x = wheel ? tub : Mathf.Max(Skin(_line.AtZ(z[r]), Bottom).X - 0.02f, 0.3f);
                return new Vector3(c == 0 ? 0f : x, Bottom + 0.012f, z[r]);
            }, new Vector3(0, 5f, 0)).Draw(Shell, (_, _) => Trim);
        }

        // ---- the ends ----

        /// <summary>
        /// A hole in one band of the skirt from <paramref name="s0"/> to <paramref name="s1"/>: its floor <paramref name="depth"/> in, its four
        /// walls, and what lies in it: <paramref name="floor"/>'s colour, and the skin's own sheet again for a cover.
        /// </summary>
        private (CarSheet Cover, Vector3 Middle, Vector3 Way) Recess(int band, float s0, float s1, float depth, Color floor, Color wall, MeshScratch? floorIn = null)
        {
            int c0 = Array.FindIndex(_s, x => x >= s0 - 0.0003f), c1 = Array.FindLastIndex(_s, x => x <= s1 + 0.0003f);
            int r0 = Array.FindIndex(_rows, x => x.Band == band && x.Add == 0f), r1 = Array.FindIndex(_rows, x => x.Band == band + 1);
            int rows = r1 - r0 + 1, cols = c1 - c0 + 1;
            Vector3 P(int r, int c, float deep) => _skirt[r0 + r, c0 + c] - Way(_s[c0 + c]) * deep;
            var middle = P(rows / 2, cols / 2, 0f);
            var way = Way(_s[c0 + cols / 2]);
            var cover = new CarSheet(rows, cols, (r, c) => P(r, c, 0f), new Vector3(0, 0.5f, 0));
            if (depth > 0f)
            {
                new CarSheet(rows, cols, (r, c) => P(r, c, depth), new Vector3(0, 0.5f, 0)).Draw(floorIn ?? Shell, (_, _) => floor);
                var up = Vector3.Up * 9f;
                new CarSheet(2, cols, (r, c) => P(rows - 1, c, r * depth), middle + up).Draw(Shell, (_, _) => wall);
                new CarSheet(2, cols, (r, c) => P(0, c, r * depth), middle - up).Draw(Shell, (_, _) => wall);
                foreach (int c in new[] { 0, cols - 1 })
                    if (P(0, c, 0f).X > 0.01f)
                        new CarSheet(rows, 2, (r, k) => P(r, c, k * depth), middle + (P(0, c, 0f) - P(0, cols / 2, 0f)).Normalized() * 9f).Draw(Shell, (_, _) => wall);
            }
            return (cover, middle, way);
        }

        /// <summary>A round thing on the skin at <paramref name="at"/>, facing <paramref name="way"/>: a rim, a dished face.</summary>
        private void Round(MeshScratch m, Vector3 at, Vector3 way, float radius, float dish, Color colour)
        {
            int n = _detail == CarDetail.Full ? 16 : _closed ? 8 : 10, rings = _detail == CarDetail.Full ? 3 : 1;
            var right = Vector3.Up.Cross(way).Normalized();
            var up = way.Cross(right);
            foreach (float side in new[] { 1f, -1f })
            {
                var points = new int[(rings + 1) * n];
                var c = colour.SrgbToLinear();
                for (int r = 0; r <= rings; r++)
                    for (int i = 0; i < n; i++)
                    {
                        float a = Mathf.Tau * i / n, f = r / (float)rings;
                        var radial = right * Mathf.Cos(a) + up * Mathf.Sin(a);
                        var p = at + radial * (radius * f) + way * (dish * (1f - f * f));
                        var nrm = (way * radius + radial * (2f * dish * f)).Normalized();
                        points[r * n + i] = m.Point(Mirrored(p, side), Mirrored(nrm, side), c);
                    }
                for (int r = 0; r < rings; r++)
                    for (int i = 0; i < n; i++)
                    {
                        int a = points[r * n + i], b = points[r * n + (i + 1) % n], d = points[(r + 1) * n + i], e = points[(r + 1) * n + (i + 1) % n];
                        m.Join(a, d, e);
                        m.Join(a, e, b);
                    }
            }
        }

        private void Slats(int band, float s1, int bars, float deep, Color colour)
        {
            int c1 = Array.FindLastIndex(_s, x => x <= s1 + 0.0003f);
            Span<float> k = stackalloc float[8];
            var low = new float[c1 + 1];
            var high = new float[c1 + 1];
            for (int c = 0; c <= c1; c++)
            {
                Keys(_s[c], k);
                (low[c], high[c]) = (k[band], k[band + 1]);
            }
            for (int b = 1; b <= bars; b++)
            {
                float f = b / (bars + 1f);
                // a flat blade: its upper face and its nose
                new CarSheet(3, c1 + 1, (r, c) =>
                {
                    float y = Mathf.Lerp(low[c], high[c], f);
                    return Skin(_s[c], y, deep + (r == 0 ? 0.03f : 0f)) with { Y = y + (r == 2 ? -0.009f : 0.003f) };
                }, new Vector3(0, -1f, 0)).Draw(Shell, (_, _) => colour);
            }
        }

        /// <summary>A lens that does not light with the lamp it is part of (<c>shaders/real_car_lamp.gdshader</c>).</summary>
        private Color Unlit(Color lens) => _closed ? lens : lens with { A = 0.5f };

        /// <summary>A narrow black frame standing a little proud round an opening of the nose, out to <paramref name="s1"/>.</summary>
        private void Surround(int band, float s1)
        {
            int c1 = Array.FindLastIndex(_s, x => x <= s1 + 0.0003f);
            const float wide = 0.012f, proud = -0.003f;
            Vector3 P(int c, bool top, float more)
            {
                Span<float> k = stackalloc float[8];
                Keys(_s[c], k);
                return Skin(_s[c], top ? k[band + 1] + more : k[band] - more, proud);
            }
            foreach (bool top in new[] { true, false })
                new CarSheet(2, c1 + 1, (r, c) => P(c, top, r == 0 ? -0.002f : wide), new Vector3(0, 0.4f, 0)).Draw(Shell, (_, _) => GrilleBar);
            new CarSheet(2, 2, (r, c) =>
            {
                Span<float> k = stackalloc float[8];
                float s = s1 + (c == 0 ? -0.002f : wide);
                Keys(s, k);
                return Skin(s, r == 0 ? k[band] - wide : k[band + 1] + wide, proud);
            }, new Vector3(0, 0.4f, 0)).Draw(Shell, (_, _) => GrilleBar);
        }

        /// <summary>A post in the body's skin across an opening of the nose, <paramref name="wide"/> along it.</summary>
        private void Post(int band, float s, float wide)
        {
            new CarSheet(3, 4, (r, c) =>
            {
                Span<float> k = stackalloc float[8];
                float at = s + (c < 2 ? -0.5f : 0.5f) * wide;
                Keys(at, k);
                return Skin(at, Mathf.Lerp(k[band], k[band + 1], r * 0.5f), c is 0 or 3 ? 0.07f : 0.004f);
            }, new Vector3(0, 0.4f, 0)).Draw(Shell, (_, _) => _paint);
        }

        private void Face()
        {
            float grille = _k.Grille > 0f ? _line.NoseX(_k.Grille) : 0f, mouth = _line.NoseX(_k.Mouth);
            if (_q.Recess)
            {
                Recess(1, 0f, mouth, 0.12f, Trim, Trim);
                if (!_closed) Slats(1, mouth, _detail == CarDetail.Full ? 3 : 2, 0.06f, GrilleBar);
                if (!_closed) Surround(1, mouth);
                // a wide one is three openings: the radiator's and a duct at either end
                if (_k.Mouth >= 0.5f) Post(1, _line.NoseX(_k.Mouth * 0.66f), 0.05f);
                if (grille > 0f)
                {
                    Recess(4, 0f, grille, 0.05f, Trim, Trim);
                    if (!_closed) Slats(4, grille, _detail == CarDetail.Full ? 3 : 1, 0.014f, GrilleBar);
                    if (!_closed) Surround(4, grille);
                }
            }
            else
            {
                Flush(Shell, 1, 0f, mouth, Trim);
                if (grille > 0f) Flush(Shell, 4, 0f, grille, Trim);
            }
            if (_k.Lamps == LampKind.PopUp) PopUps();
            else if (!_q.Recess) Flush(Head, 4, LampS0, LampS1, ClearLens);
            else Headlamps();

            // indicators in the bumper under pop-ups, fog lamps, the plate
            if (_k.Fogs > 0f)
            {
                float s = _line.NoseX(_k.Fogs * _hw / 0.85f), y = Mathf.Lerp(_k.MouthFrom, Mathf.Min(_k.MouthTo, FrontBumper - 0.02f), 0.55f);
                Round(Shell, Skin(s, y) + Way(s) * 0.004f, Way(s), 0.05f, -0.012f, Trim);
                Round(_closed ? Shell : Head, Skin(s, y) + Way(s) * 0.002f, Way(s), 0.038f, 0.014f, Unlit(FogLamp));
            }
            if (_k.Lamps == LampKind.PopUp)
                On(Shell, _line.NoseX(0.55f * _hw / 0.85f), Mathf.Lerp(FrontBumper, LampTop, 0.62f), 0.2f, 0.045f, 0.006f, Amber);
            Plate(true);
        }

        /// <summary>A small rounded thing lying on the skin, both sides.</summary>
        private void On(MeshScratch m, float s, float y, float width, float height, float proud, Color colour)
        {
            var p = Skin(s, y) + Way(s) * (proud - 0.01f);
            float turn = Mathf.Atan2(Way(s).X, Way(s).Z);
            foreach (float side in new[] { 1f, -1f })
                m.RoundedBox(Mirrored(p, side), new Vector3(width, height, 0.02f), colour, new Basis(Vector3.Up, turn * side), 6, 12);
        }

        private void Plate(bool front)
        {
            float y = front ? Mathf.Lerp(_k.MouthFrom, Mathf.Min(_k.MouthTo, FrontBumper - 0.02f), 0.62f)
                : _k.PlateHigh ? Mathf.Lerp(RearBumper + 0.02f, TailTop, 0.5f) : Mathf.Lerp(0.32f, RearBumper, 0.6f);
            var p = Skin(front ? 0f : _line.Length, y);
            float way = front ? 1f : -1f;
            // it stands up straight, clear of a leaning tail
            float z = p.Z + way * (front ? 0.014f : 0.02f);
            var size = front ? new Vector3(0.3f, 0.08f, 0.008f) : new Vector3(0.5f, 0.11f, 0.008f);
            Shell.Box(new Vector3(0, y, z - way * 0.006f), size + new Vector3(0.016f, 0.016f, 0.004f), Trim);
            Shell.Box(new Vector3(0, y, z), size, PlateWhite);
            if (!_closed) Number(new Vector3(0, y, z + way * 0.0065f), way, size.X, size.Y, front);
            // from across the street: the writing's grey between the shields
            else Shell.Box(new Vector3(0, y, z + way * 0.004f), new Vector3(size.X * (front ? 0.8f : 0.6f), size.Y * 0.66f, 0.008f), PlateWhite.Lerp(Trim, 0.35f));
        }

        /// <summary>
        /// A Swiss plate's writing, stroke by stroke: the canton and a number that is the model's own, and at the back the
        /// two shields. <paramref name="at"/> is the middle of the plate's face.
        /// </summary>
        private void Number(Vector3 at, float way, float wide, float tall, bool front)
        {
            uint n = 2166136261;
            foreach (char ch in _b.Model ?? "") n = (n ^ ch) * 16777619;
            var (canton, top, foot) = (n >> 20 & 3) switch
            {
                0 => ("VD", new Color(0.92f, 0.92f, 0.9f), new Color(0.1f, 0.5f, 0.2f)),
                1 => ("ZH", new Color(0.92f, 0.92f, 0.9f), new Color(0.1f, 0.35f, 0.7f)),
                2 => ("GE", new Color(0.9f, 0.7f, 0.1f), new Color(0.75f, 0.1f, 0.1f)),
                _ => ("TG", new Color(0.92f, 0.92f, 0.9f), new Color(0.15f, 0.55f, 0.25f)),
            };
            string text = $"{canton} {10000 + n % 89999}";
            void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color colour, float proud = 0f)
            {
                // seen from outside, x to the right
                var linear = colour.SrgbToLinear();
                int P(Vector2 p) => Shell.Point(at + new Vector3(p.X * way, p.Y, proud * way), new Vector3(0, 0, way), linear);
                int i = P(a), j = P(b), k = P(c), l = P(d);
                Shell.Join(i, j, k);
                Shell.Join(i, k, l);
            }
            void Bar(float x0, float y0, float x1, float y1, Color colour, float proud) =>
                Quad(new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1), colour, proud);

            float high = tall * 0.66f, em = high * 0.46f, step = em * 1.62f, pen = high * 0.07f, left = -wide * 0.5f + tall * 0.2f, room = wide - tall * 0.4f;
            if (!front)
            {
                float w = tall * 0.56f, h = tall * 0.32f;
                foreach (float side in new[] { -1f, 1f })
                {
                    float x = side * (wide * 0.5f - w * 0.5f - tall * 0.1f);
                    Bar(x - w * 0.5f, -h, x + w * 0.5f, h, side < 0 ? new Color(0.8f, 0.08f, 0.08f) : top, 0f);
                    if (side > 0) { Bar(x - w * 0.5f, -h, x + w * 0.5f, 0f, foot, 0.0015f); continue; }
                    Bar(x - w * 0.32f, -h * 0.19f, x + w * 0.32f, h * 0.19f, PlateWhite, 0.0015f);
                    Bar(x - w * 0.11f, -h * 0.6f, x + w * 0.11f, h * 0.6f, PlateWhite, 0.0015f);
                }
                left += w + tall * 0.08f;
                room -= 2f * w + tall * 0.16f;
            }
            float all = 0f;
            foreach (char ch in text) all += ch == ' ' ? step * 0.45f : step;
            all -= step - em;
            float fit = Mathf.Min(room / all, 1f), pos = left + (room - all * fit) * 0.5f;
            foreach (char ch in text)
            {
                if (ch == ' ') { pos += step * 0.45f * fit; continue; }
                foreach (var (x0, y0, x1, y1) in Strokes(ch))
                {
                    Vector2 a = new(pos + x0 * em * fit, (y0 - 0.5f) * high), b = new(pos + x1 * em * fit, (y1 - 0.5f) * high);
                    var along = (b - a).Normalized() * (pen * Mathf.Sqrt(fit));
                    var across = new Vector2(-along.Y, along.X);
                    Quad(a - along - across, b + along - across, b + along + across, a - along + across, Trim);
                }
                pos += step * fit;
            }
        }

        /// <summary>A character as strokes in a box one wide and one tall, x to the right and y up.</summary>
        private static IEnumerable<(float X0, float Y0, float X1, float Y1)> Strokes(char ch)
        {
            // top, upper right, lower right, foot, lower left, upper left, middle: the figures of a clock's display
            string on = ch switch
            {
                '0' => "abcdef", '2' => "abged", '3' => "abgcd", '4' => "fgbc", '5' => "afgcd", '6' => "afgedc", '7' => "abc", '8' => "abcdefg", '9' => "gfabcd",
                'H' => "fegbc", 'E' => "afged", 'G' => "afedc", 'T' => "a", 'Z' => "ad", _ => "",
            };
            foreach (char s in on)
                yield return s switch
                {
                    'a' => (0f, 1f, 1f, 1f), 'b' => (1f, 1f, 1f, 0.5f), 'c' => (1f, 0.5f, 1f, 0f), 'd' => (0f, 0f, 1f, 0f), 'e' => (0f, 0f, 0f, 0.5f), 'f' => (0f, 0.5f, 0f, 1f),
                    _ => (0f, 0.5f, 1f, 0.5f),
                };
            if (ch == 'D')
            {
                yield return (0f, 0f, 0f, 1f); yield return (0f, 1f, 0.6f, 1f); yield return (0.6f, 1f, 1f, 0.7f); yield return (1f, 0.7f, 1f, 0.3f); yield return (1f, 0.3f, 0.6f, 0f); yield return (0.6f, 0f, 0f, 0f);
            }
            if (ch == 'T') yield return (0.5f, 1f, 0.5f, 0f);
            if (ch == '1') { yield return (0.55f, 0f, 0.55f, 1f); yield return (0.55f, 1f, 0.25f, 0.78f); }
            if (ch == 'Z') yield return (1f, 1f, 0f, 0f);
            if (ch == 'V') { yield return (0f, 1f, 0.5f, 0f); yield return (0.5f, 0f, 1f, 1f); }
            if (ch == 'G') yield return (0.55f, 0.5f, 1f, 0.5f);
        }

        private void Flush(MeshScratch m, int band, float s0, float s1, Color colour) => Recess(band, s0, s1, 0f, colour, colour).Cover.Draw(m, (_, _) => colour);

        private void Headlamps()
        {
            // (no glass over a distant car's: its walls bright too, or the wing has a black hole)
            var (cover, _, _) = Recess(4, LampS0, LampS1, 0.075f, Chrome, _closed ? Chrome : Slat);
            // (a distant car's panes are opaque)
            if (!_closed) cover.Draw(Shell, (_, _) => LampGlass, lift: -0.001f, glass: true);
            // the units behind the glass: one or two dishes with a lens, and the indicator at the outer end
            float s0 = LampS0, s1 = Mathf.Min(LampS1, _line.NoseX(_k.LampTo * _hw / 0.85f) + 0.05f), wide = s1 - s0;
            Span<float> k = stackalloc float[8];
            int units = wide > _k.LampHeight * 2.1f ? 2 : 1;
            for (int i = 0; i < units; i++)
            {
                float s = Mathf.Lerp(s0, s1, units == 1 ? 0.45f : 0.24f + 0.4f * i);
                Keys(s, k);
                float r = Mathf.Min((k[5] - k[4]) * 0.44f, wide / units * 0.42f), y = (k[4] + k[5]) * 0.5f;
                var at = Skin(s, y, 0.05f);
                Round(Shell, at, Way(s), r, -0.02f, Trim);
                Round(Shell, at + Way(s) * 0.006f, Way(s), r * 0.9f, -0.022f, Chrome);
                Round(Head, at - Way(s) * 0.008f, Way(s), r * 0.55f, 0.02f, ClearLens);
            }
            float a = Mathf.Lerp(s0, s1, 0.9f);
            Keys(a, k);
            var p = Skin(a, (k[4] + k[5]) * 0.5f, 0.045f);
            foreach (float side in new[] { 1f, -1f })
                Shell.RoundedBox(Mirrored(p, side), new Vector3(0.05f, (k[5] - k[4]) * 0.6f, 0.03f), Amber, new Basis(Vector3.Up, side * Mathf.Atan2(Way(a).X, Way(a).Z)), 6, 10);
        }

        /// <summary>
        /// Pop-up lamps: a lid cut from the bonnet's own surface that tips up about its rear edge, with the lamp's box under it.
        /// Shut it lies in the bonnet and the box is inside the car.
        /// </summary>
        private void PopUps()
        {
            var lid = new MeshScratch { Smooth = true };
            var lamp = new MeshScratch { Smooth = true };
            float x0 = _hw * 0.50f, x1 = _hw * 0.86f, z1 = _hl - 0.2f, z0 = z1 - 0.23f;
            // inside the bonnet's own line: a corner that is rounded away takes the lamp back a little and inward, never to the screen
            float Room() => Edge(_line.AtZ(z1)).X * 0.885f - 0.025f;
            while (Room() < x1 && z1 > _hl - 0.36f) { z1 -= 0.02f; z0 -= 0.02f; }
            float over0 = Mathf.Max(x1 - Room(), 0f);
            (x0, x1) = (x0 - over0, x1 - over0);
            Vector3 P(float u, float v, float lift)
            {
                // the square drawn in at its corners
                float a = 2f * u - 1f, b = 2f * v - 1f, k = _k.LidRound * 0.5f;
                (u, v) = (0.5f + 0.5f * a * Mathf.Sqrt(Mathf.Max(0f, 1f - k * b * b)), 0.5f + 0.5f * b * Mathf.Sqrt(Mathf.Max(0f, 1f - k * a * a)));
                float x = Mathf.Lerp(x0, x1, u), z = Mathf.Lerp(z1, z0, v);
                return new Vector3(x, LidY(x, z, true) + lift, z);
            }
            int n = _q.Fine + 2;
            var under = new Vector3((x0 + x1) * 0.5f, -3f, (z0 + z1) * 0.5f);
            if (_q.Seams)
            {
                // the hole under the lid, and the line round it
                new CarSheet(n, n, (r, c) => P(0.08f + 0.84f * c / (n - 1f), 0.1f + 0.8f * r / (n - 1f), 0.0015f), under).Draw(Shell, (_, _) => Trim);
                var ring = new List<(Vector3, Vector3, Color)>();
                int each = Mathf.Max(n - 1, 4);
                for (int i = 0; i <= each * 4; i++)
                {
                    float t = i % each / (float)each;
                    var (u, v) = (i / each % 4) switch { 0 => (t, 0f), 1 => (1f, t), 2 => (1f - t, 1f), _ => (0f, 1f - t) };
                    Vector3 Out(float a, float b) => P(-0.015f + 1.03f * a, -0.022f + 1.044f * b, 0.004f);
                    var p = Out(u, v);
                    var normal = (P(u + 0.1f, v, 0f) - P(u - 0.1f, v, 0f)).Cross(P(u, v + 0.1f, 0f) - P(u, v - 0.1f, 0f)).Normalized();
                    ring.Add((p, normal.Y < 0f ? -normal : normal, _b.Bonnet ?? _paint));
                }
                CarSheet.Seam(Shell, ring);
            }
            new CarSheet(n, n, (r, c) => P(c / (n - 1f), r / (n - 1f), 0.005f), under).Draw(lid, (_, _) => _b.Bonnet ?? _paint);
            // the box hangs under the lid, never down into the wheel's arch
            float over = D.WheelR + Mathf.Sqrt(Mathf.Max(_arch * _arch - Sq(z1 - _axle), 0f));
            float tall = Mathf.Clamp(P(0.5f, 0f, 0f).Y - (z1 - _axle < _arch ? over : 0f) - 0.02f, 0.075f, 0.13f);
            var middle = P(0.5f, 0.5f, -0.05f);
            Vector3 F(float u, float v) => P(u, 0f, -0.004f - tall * v);
            // the box: its face, its two cheeks
            new CarSheet(2, 2, (r, c) => F(c, r), middle).Draw(lid, (_, _) => Trim);
            foreach (float u in new[] { 0f, 1f })
                new CarSheet(2, 2, (r, c) => c == 0 ? F(u, r) : P(u, 1f, 0.004f), middle).Draw(lid, (_, _) => _paint);
            var forward = Vector3.Back;
            new CarSheet(2, 2, (r, c) => F(0.06f + 0.88f * c, 0.14f + 0.78f * r) + forward * 0.006f, middle).Draw(lid, (_, _) => Chrome);
            new CarSheet(2, 2, (r, c) => F(0.12f + 0.76f * c, 0.22f + 0.62f * r) + forward * 0.012f, middle).Draw(lamp, (_, _) => ClearLens);
            var hinge = new Vector3(0, LidY(0.6f * _hw, z0, true), z0);
            Pods = (lid, lamp, hinge, 0.44f);
        }

        private void Rear()
        {
            float s0 = TailS1, s1 = TailS0;
            if (!_q.Recess) { Flush(Tail, 4, s0, s1, CarMeshBuilder.Tail); return; }
            float width = s1 - s0;
            if (_k.Tails is TailKind.FourRound or TailKind.TwoRound)
            {
                Flush(Shell, 4, s0, s1, _paint);
                int n = _k.Tails == TailKind.FourRound ? 2 : 1;
                Span<float> k = stackalloc float[8];
                for (int i = 0; i < n; i++)
                {
                    // the outer one bigger, as on the Skylines
                    float s = Mathf.Lerp(s0, s1, n == 1 ? 0.5f : i == 0 ? 0.3f : 0.78f);
                    Keys(s, k);
                    float r = Mathf.Min((k[5] - k[4]) * 0.5f, width * 0.24f) * (i == 0 ? 1f : 0.88f);
                    var at = Skin(s, (k[4] + k[5]) * 0.5f);
                    var way = (Way(s) + Vector3.Up * 0.12f).Normalized();
                    Round(Shell, at + way * 0.010f, way, r, -0.004f, Trim);
                    Round(Tail, at + way * 0.010f, way, r * 0.88f, 0.012f, CarMeshBuilder.Tail);
                    Round(_closed ? Shell : Tail, at + way * 0.021f, way, r * 0.36f, 0.006f, i == 0 ? CarMeshBuilder.Tail.Darkened(0.35f) : Unlit(FogLamp));
                }
            }
            else
            {
                var (cover, _, _) = Recess(4, s0, s1, 0.02f, Trim, Trim);
                int c0 = Array.FindIndex(_s, x => x >= s0 - 0.0003f);
                // from the outer end: red, amber, white, red again across the middle of a full-width one
                int Part(int c)
                {
                    float f = (Mid(c0 + c) - s0) / Mathf.Min(width, 0.42f);
                    return _k.Tails == TailKind.Tall ? 0 : f < TailParts[0] ? 0 : f < TailParts[1] ? 1 : f < TailParts[2] ? 2 : 3;
                }
                Color? Lens(int r, int c) => _k.Tails == TailKind.Tall ? r != 1 ? CarMeshBuilder.Tail : Unlit(FogLamp) : Part(c) switch
                {
                    0 => CarMeshBuilder.Tail,
                    1 => Unlit(Amber),
                    2 => Unlit(FogLamp),
                    _ => _k.Smoked ? null : CarMeshBuilder.Tail,
                };
                // sunk in its dark housing
                const float sunk = -0.010f;
                cover.Draw(Tail, (r, c) => Lens(r, c) is { } lens && (!_closed || lens == CarMeshBuilder.Tail) ? lens : null, lift: sunk);
                if (_k.Smoked || _closed)
                    cover.Draw(Shell, (r, c) => Lens(r, c) is not { } lens ? Smoke : _closed && lens != CarMeshBuilder.Tail ? lens : null, lift: sunk);
            }
            Plate(false);
            for (int i = 0; i < _k.Pipes; i++)
                foreach (float side in _k.Pipes == 2 && i == 1 ? new[] { -1f } : new[] { 1f })
                {
                    float x = side * 0.46f, z = Skin(_line.TailX(0.46f), 0.24f).Z;
                    Shell.Ring(new Vector3(x, 0.235f, z + 0.04f), Vector3.Back, 0.036f, 0.042f, 0.17f, Steel, 18);
                    Shell.Ring(new Vector3(x, 0.235f, z + 0.10f), Vector3.Back, 0.002f, 0.037f, 0.02f, Trim, 12);
                }
        }

        // ---- trimmings ----

        private void Trimmings()
        {
            // wipers on the scuttle
            foreach (var (x0, x1) in new[] { (0.52f, -0.06f), (-0.12f, -0.62f) })
            {
                Vector3 On(float x, float up) { float z = ScreenFoot - 0.03f - 0.1f * Mathf.Pow(Mathf.Abs(x) / 0.75f, 2.5f); return new Vector3(x, LidY(x, z, true) + up, z); }
                float lean = _b.LeftHandDrive ? 1f : -1f;
                Shell.Tube(On(x0 * lean, 0.012f), On(x1 * lean, 0.022f), 0.006f, Trim, 5);
            }
            // side repeaters
            float s = _line.AtZ(Mathf.Min(_axle - _arch - 0.09f, _spans.Max(x => x.Z1) + 0.1f));
            var p = Skin(s, _belt - 0.2f) + Way(s) * 0.001f;
            foreach (float side in new[] { 1f, -1f })
                Shell.RoundedBox(Mirrored(p, side), new Vector3(0.014f, 0.022f, 0.055f), Amber, null, 6, 10);
        }

        private float DeckY(float z) => LidY(0f, z, false);

        /// <summary>A wing's blade across the car: an aerofoil, its ends turned down a little.</summary>
        private void Blade(float y, float z, float half, float chord, float thick, float drop, Color colour)
        {
            int n = _q.Lid + 1;
            var rings = new List<Vector3[]>();
            for (int i = 0; i <= n; i++)
            {
                float u = i / (float)n * 2f - 1f, d = drop * Mathf.Pow(Mathf.Abs(u), 4f);
                var ring = new Vector3[10];
                for (int k = 0; k < 10; k++)
                {
                    float a = Mathf.Tau * k / 10f;
                    // round ahead, sharp behind, tipped up at the back
                    float c = Mathf.Cos(a), t = Mathf.Sin(a) * (0.55f + 0.45f * c);
                    ring[k] = new Vector3(u * half, y - d + t * thick * 0.5f - c * chord * 0.08f, z + c * chord * 0.5f);
                }
                rings.Add(ring);
            }
            Shell.Loft(rings, Enumerable.Repeat(colour, 10).ToArray(), colour, averaged: true);
        }

        private void Aero()
        {
            float z = -_hl + 0.16f;
            switch (_b.Wing)
            {
                case WingSize.Lip:
                    Blade(DeckY(z) + 0.03f, z - 0.02f, _hw - 0.17f, 0.2f, 0.05f, 0.03f, _paint);
                    break;
                case WingSize.Small:
                    Blade(DeckY(z) + 0.16f, z, _hw - 0.16f, 0.24f, 0.045f, 0.05f, _paint);
                    Stands(0.6f, 0.13f, 0.035f, z, _paint);
                    break;
                case WingSize.Big:
                    Blade(DeckY(z) + 0.27f, z - 0.02f, _hw - 0.1f, 0.3f, 0.05f, 0.05f, _paint);
                    Stands(_hw - 0.17f, 0.26f, 0.05f, z, _paint);
                    break;
                case WingSize.Gt:
                    Blade(DeckY(z) + 0.42f, z - 0.05f, Mathf.Min(0.8f, _hw - 0.05f), 0.32f, 0.045f, 0f, Slat);
                    Stands(0.42f, 0.41f, 0.02f, z, Slat);
                    foreach (float side in new[] { -1f, 1f })
                        Shell.Box(new Vector3(side * Mathf.Min(0.8f, _hw - 0.05f), DeckY(z) + 0.41f, z - 0.05f), new Vector3(0.012f, 0.17f, 0.36f), Slat);
                    break;
            }
            void Stands(float x, float high, float wide, float at, Color colour)
            {
                foreach (float side in new[] { -1f, 1f })
                    Shell.Loft(new[] { 0f, 1f }.Select(t => Enumerable.Range(0, 8).Select(k =>
                    {
                        float a = Mathf.Tau * k / 8f;
                        float foot = LidY(x, at, false) - 0.02f;
                        return new Vector3(side * x + Mathf.Cos(a) * wide * 0.5f, foot + t * (high + DeckY(at) - foot), at - t * 0.02f + Mathf.Sin(a) * 0.09f);
                    }).ToArray()).ToList(), Enumerable.Repeat(colour, 8).ToArray(), colour, averaged: true);
            }

            if (_b.Scoop && !_k.Vents)
            {
                // its mouth over the middle of the bonnet, running out toward the screen
                float zm = Mathf.Lerp(D.WsBase, _hl, 0.52f), zb = D.WsBase + 0.2f;
                var rings = new List<Vector3[]>();
                const int n = 6, m = 12;
                for (int i = 0; i <= n; i++)
                {
                    float t = i / (float)n, zz = Mathf.Lerp(zm, zb, t), high = 0.075f * (1f - t * t) + 0.004f, half = 0.27f - 0.03f * t;
                    rings.Add(Enumerable.Range(0, m).Select(k =>
                    {
                        float a = Mathf.Tau * k / m, c = Mathf.Cos(a), sn = Mathf.Sin(a);
                        float x = half * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 0.5f);
                        return new Vector3(x, LidY(x, zz, true) + (sn > 0 ? high * Mathf.Pow(sn, 0.5f) : -0.02f), zz + (sn > 0 ? -0.03f * sn : 0f) * (1f - t));
                    }).ToArray());
                }
                var paint = _b.Bonnet ?? _paint;
                Shell.Loft(rings, Enumerable.Repeat(paint, m).ToArray(), paint, averaged: true);
                Shell.RoundedBox(new Vector3(0, LidY(0, zm, true) + 0.034f, zm - 0.008f), new Vector3(0.47f, 0.05f, 0.03f), Trim);
            }

            // the garage's parts
            if (_b.FrontAero > 0)
            {
                float outBy = _b.FrontAero == 1 ? 0.012f : 0.05f;
                var s = _s.Where(x => x < _line.AtZ(_axle + _arch + 0.02f)).ToArray();
                new CarSheet(4, s.Length, (r, c) => Skin(s[c], Bottom + 0.01f, r is 0 or 3 ? 0.12f : -outBy - 0.05f) with { Y = Bottom - (r < 2 ? 0.005f : 0.025f) },
                    new Vector3(0, Bottom - 0.015f, 0)).Draw(Shell, (_, _) => Slat);
                if (_b.FrontAero == 2)
                    foreach (float side in new[] { -1f, 1f })
                    {
                        float a = _line.AtZ(_hl - 0.26f);
                        Shell.Box(Mirrored(Skin(a, 0.4f) + Way(a) * 0.03f, side), new Vector3(0.09f, 0.008f, 0.22f), Slat, new Basis(Vector3.Right, 0.25f));
                    }
            }
            if (_b.Diffuser)
                for (int i = -2; i <= 2; i++)
                    Shell.Box(new Vector3(i * 0.24f, Bottom + 0.03f, -_hl + 0.13f), new Vector3(0.012f, 0.15f, 0.36f), Slat);
            if (_b.Skirts)
                foreach (float side in new[] { -1f, 1f })
                    Shell.RoundedBox(new Vector3(side * (Half(0f) - 0.02f), Bottom + 0.005f, 0), new Vector3(0.08f, 0.09f, D.Wheelbase - 2f * _arch - 0.02f), _lower);
            if (_b.Underglow is { } neon)
            {
                Neon = new MeshScratch();
                foreach (float side in new[] { -1f, 1f })
                    Neon.Box(new Vector3(side * (_hw - 0.12f), Bottom - 0.005f, 0), new Vector3(0.04f, 0.015f, D.Wheelbase - 2f * _arch), neon);
            }
        }

        // ---- the wheel ----

        /// <summary>One wheel about X at the origin, the same from either side: tyre, rim, spokes, disc.</summary>
        public MeshScratch Wheel()
        {
            var m = new MeshScratch { Smooth = true };
            float r = D.WheelR, w = D.TyreW * (_b.Slicks ? 1.35f : 1f), h = w * 0.5f;
            float rim = r - Mathf.Max(_k.Sidewall - 0.025f * _b.RimSize, 0.045f);
            int n = _q.Tyre;
            void Lathe(Color colour, float axis, params (float X, float R)[] half)
            {
                // a closed profile, drawn on both faces of the wheel
                var c = colour.SrgbToLinear();
                foreach (float side in new[] { 1f, -1f })
                    for (int k = 0; k + 1 < half.Length; k++)
                    {
                        var (a, b) = (half[k], half[k + 1]);
                        var points = new int[(n + 1) * 2];
                        for (int i = 0; i <= n; i++)
                        {
                            float t = Mathf.Tau * i / n;
                            var way = new Vector3(0, Mathf.Cos(t), Mathf.Sin(t));
                            for (int e = 0; e < 2; e++)
                            {
                                var p = e == 0 ? a : b;
                                Vector2 One(int q) { var (u, v) = (half[Mathf.Clamp(q, 0, half.Length - 2)], half[Mathf.Clamp(q + 1, 1, half.Length - 1)]); return new Vector2(u.R - v.R, v.X - u.X).Normalized(); }
                                var own = One(k);
                                var next = e == 0 ? One(k - 1) : One(k + 1);
                                var nn = own.Dot(next) > 0.6f ? (own + next).Normalized() : own;
                                nn *= axis;
                                points[i * 2 + e] = m.Point(new Vector3(side * p.X, 0, 0) + way * p.R, new Vector3(side * nn.X, 0, 0) + way * nn.Y, c);
                            }
                        }
                        for (int i = 0; i < n; i++) { m.Join(points[i * 2], points[i * 2 + 1], points[i * 2 + 3]); m.Join(points[i * 2], points[i * 2 + 3], points[i * 2 + 2]); }
                    }
            }
            // tread to bead, the shoulder rounded and the sidewall full
            if (_q.Seams && !_b.Slicks)
                Lathe(Rubber, 1f, (0f, r), (h * 0.40f, r - 0.0005f), (h * 0.43f, r - 0.007f), (h * 0.52f, r - 0.007f), (h * 0.55f, r - 0.001f), (h * 0.82f, r - 0.005f),
                    (h * 0.95f, r - 0.018f), (h * 1.03f, Mathf.Lerp(rim, r, 0.62f)), (h * 1.05f, Mathf.Lerp(rim, r, 0.42f)), (h * 0.99f, Mathf.Lerp(rim, r, 0.16f)), (h * 0.87f, rim));
            else
                Lathe(Rubber, 1f, (0f, r), (h * 0.8f, r - 0.003f), (h, Mathf.Lerp(rim, r, 0.6f)), (h * 0.88f, rim));
            var metal = _b.Rim is { S: < 0.1f, V: > 0.7f } ? Alloy : _b.Rim;
            // the rim's lip and barrel, then the disc behind the spokes
            Lathe(metal, 1f, (h * 0.86f, rim + 0.004f), (h * 0.9f, rim - 0.004f), (h * 0.84f, rim - 0.014f));
            Lathe(new Color(0.2f, 0.2f, 0.22f), 1f, (h * 0.84f, rim - 0.014f), (0f, rim - 0.03f));
            n = n * 2 / 3;
            // the brake disc and its hat
            if (_q.Seams) Lathe(CastIron, 1f, (h * 0.18f, rim * 0.8f), (h * 0.24f, rim * 0.8f), (h * 0.24f, rim * 0.44f), (h * 0.36f, rim * 0.42f), (h * 0.36f, 0.05f));
            else Lathe(new Color(0.2f, 0.2f, 0.22f), 1f, (h * 0.2f, rim - 0.02f), (h * 0.2f, 0f));
            Lathe(metal, 1f, (h * 0.52f, 0.062f), (h * 0.68f, 0.05f), (h * 0.7f, 0f));

            var (spokes, twin, foot, tip) = _k.Rims switch
            {
                RimKind.SixSpoke => (6, 0f, 0.034f, 0.026f),
                RimKind.EightSpoke => (8, 0f, 0.028f, 0.022f),
                RimKind.TwinSpoke => (5, 0.13f, 0.02f, 0.017f),
                RimKind.Mesh => (10, 0.1f, 0.013f, 0.011f),
                _ => (5, 0f, 0.046f, 0.03f),
            };
            foreach (float side in new[] { 1f, -1f })
                for (int i = 0; i < spokes; i++)
                    foreach (float off in twin > 0f ? new[] { -twin, twin } : new[] { 0f })
                    {
                        float a = Mathf.Tau * i / spokes;
                        int steps = _detail == CarDetail.Full ? 2 : 1;
                        var rings = new List<Vector3[]>();
                        for (int k = 0; k <= steps; k++)
                        {
                            float t = k / (float)steps, rad = Mathf.Lerp(0.04f, rim - 0.008f, t), half = Mathf.Lerp(foot, tip, t);
                            // the face dished: out at the hub, in along the spoke, out to the lip
                            float x = h * Mathf.Lerp(0.66f, 0.84f, t) - 0.012f * 4f * t * (1f - t), deep = Mathf.Lerp(0.03f, 0.022f, t);
                            float turn = a + off * Mathf.Lerp(0.35f, 1f, t);
                            Vector3 way = new(0, Mathf.Cos(turn), Mathf.Sin(turn)), across = new(0, -Mathf.Sin(turn), Mathf.Cos(turn));
                            Vector3 Q(float u, float d) => new Vector3(side * (x - d), 0, 0) + way * rad + across * u;
                            rings.Add(new[] { Q(-half, 0.008f), Q(-half * 0.7f, 0f), Q(half * 0.7f, 0f), Q(half, 0.008f), Q(half * 0.8f, deep), Q(-half * 0.8f, deep) });
                        }
                        m.Loft(rings, Enumerable.Repeat(metal, 6).ToArray(), metal, averaged: true);
                    }
            if (_detail == CarDetail.Full)
                foreach (float side in new[] { 1f, -1f })
                    for (int i = 0; i < 5; i++)
                    {
                        float a = Mathf.Tau * (i + 0.5f) / 5f;
                        var at = new Vector3(side * h * 0.6f, 0.045f * Mathf.Cos(a), 0.045f * Mathf.Sin(a));
                        m.Tube(at, at + new Vector3(side * h * 0.12f, 0, 0), 0.007f, Steel, 5);
                    }
            return m;
        }
    }
}

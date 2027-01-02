using System;
using Godot;
using UnitSport.Avatar;

namespace UnitSport.Trailer;

// Part 2 (#3150): the chain's throw and haul, the mother's hug, the order to go back in, Noé's notebook, the giant bound and
// felled, and where Kai's hands and the Collector's chest are for the chain drawn round them.
public sealed partial class FilmFigure
{
    private const float FallAt = 0.8f, HitAt = 2.2f;
    private const float PencilLength = 0.14f, PencilTip = 0.062f;   // the whole pencil, and from the fist's middle to its point

    private readonly Vector3[] _joints = new Vector3[20];
    private MeshInstance3D? _apron, _cap;
    private Node3D? _notebook, _pencil;
    private FigureSkin? _writeSkin;
    private Vector3 _hinge;

    // ---- where things are after Show(t), in the frame of this node's parent, metres ----

    /// <summary>The middle of a hand (the wrist and 7 cm on): <paramref name="left"/> the figure's own left, the sword's and the chain's.</summary>
    public Vector3 HandAt(bool left)
    {
        int w = left ? 11 : 8;
        var wrist = Flip(_joints[w]);
        var aim = left ? _aimL : _aimR;
        var along = aim != Vector3.Zero ? Flip(aim).Normalized() : (wrist - Flip(_joints[w - 1])).Normalized();
        return Transform * (_body.Transform * (wrist + along * 0.07f));
    }

    /// <summary>The chest: X the figure's right, Y up the spine, -Z out of the breast bone; unscaled (see <see cref="Size"/>).</summary>
    public Transform3D ChestTransform()
    {
        var up = (Flip(_joints[2]) - Flip(_joints[4])).Normalized();
        var right = Flip(_joints[6]) - Flip(_joints[9]);
        right = (right - up * right.Dot(up)).Normalized();
        var body = Transform * _body.Transform;
        return new Transform3D(body.Basis.Orthonormalized() * new Basis(right, up, right.Cross(up)), body * Flip(_joints[3]));
    }

    public Vector3 ChestAt() => ChestTransform().Origin;

    /// <summary>The figure's scale: the Collector's trunk is about 0.2 times this in radius.</summary>
    public float Size => _scale;

    // ---- the poses ----

    private bool Part2(Move move, float s, float time, Span<Vector3> j, ref Extra extra)
    {
        var b = Body.Stand();
        float breath = Mathf.Sin(time * 2.1f);
        switch (move)
        {
            case Move.ChainThrow:
            {
                float wind = Smooth(0f, 0.14f, s), cast = Smooth(0.14f, 0.35f, s), shake = Mathf.Sin(time * 31f) * 0.007f * cast;
                b.Hip = new(0f, Mathf.Lerp(0.95f, 0.86f, wind), 0.06f * cast);
                b.Lean = Mathf.Lerp(-0.08f * wind, 0.16f, cast); b.Twist = Mathf.Lerp(0.55f * wind, -0.40f, cast);
                b.Nod = -0.05f;
                b.FootR = new(0.17f, Ankle, 0.34f * wind); b.FootL = new(0.18f, Ankle, -0.28f * wind);
                b.KneeR = new(0.35f, 0f, 1f); b.KneeL = new(0.35f, 0f, 1f);
                b.HandL = new Vector3(0.045f, -0.50f, 0.03f).Lerp(new(0.22f, -0.06f, -0.28f), wind).Lerp(new(-0.02f + shake, 0.13f + shake, 0.50f), cast);
                b.ElbowL = new(1f, -0.6f, -0.2f);
                b.HandR = new Vector3(0.045f, -0.50f, 0.03f).Lerp(new(0.24f, -0.30f, -0.28f), cast);
                b.ElbowR = new(1f, 0f, -0.6f);
                extra = new Extra(Lift: 0.28f * cast, PalmSword: new(0f, -1f, 0f));
                break;
            }
            case Move.ChainPull:
            {
                float grip = Smooth(0f, 0.22f, s), haul = Smooth(0.6f, 1.1f, s), shake = Mathf.Sin(time * 33f) * 0.005f;
                b.Hip = new Vector3(shake, 0.82f, -0.14f).Lerp(new(shake - 0.06f, 0.72f, -0.20f), haul);
                b.Lean = Mathf.Lerp(-0.44f, -0.22f, haul) * grip;
                b.Twist = Mathf.Lerp(-0.15f, -1.05f, haul);
                b.Roll = Mathf.Lerp(0f, 0.16f, haul);
                b.Nod = 0.05f;
                b.FootR = new(0.15f, Ankle, 0.46f); b.FootL = new(0.24f, Ankle, -0.30f);
                b.KneeR = new(0.25f, 0f, 1f); b.KneeL = new(0.6f, 0f, 0.8f);
                // both fists on the chain, the sword hand ahead; then round and down to the right hip
                b.HandL = new Vector3(-0.13f, -0.14f, 0.40f).Lerp(new(-0.30f, -0.34f, 0.24f), haul);
                b.HandR = new Vector3(-0.14f, -0.22f, 0.25f).Lerp(new(0.03f, -0.40f, -0.04f), haul);
                b.ElbowL = new(1f, -0.8f, -0.2f); b.ElbowR = new(1f, -0.4f, -0.8f);
                extra = new Extra(Gaze: -0.55f * haul, Lift: 0.20f);
                break;
            }
            case Move.Hugged:
            {
                // stiff, his arms not knowing where to go, looking past her
                float stiff = Smooth(0f, 0.3f, s);
                b.Lean = -0.07f * stiff; b.Nod = -0.14f * stiff; b.Tilt = 0.17f * stiff;
                b.Hip.Y += 0.002f * breath;
                b.HandR = new(0.19f, -0.45f, 0.02f); b.HandL = new(0.19f, -0.45f, 0.02f);
                b.ElbowR = new(1f, 0f, -0.5f); b.ElbowL = new(1f, 0f, -0.5f);
                extra = new Extra(Gaze: -0.32f * stiff, Lift: 0.06f);
                break;
            }
            case Move.Hug:
                Hugging(s, time, j);
                extra = new Extra(Gaze: -0.55f * Smooth(0f, 0.4f, s));
                return true;
            case Move.ShoutBack:
            {
                float turn = Smooth(0f, 0.3f, s), fling = Smooth(0.12f, 0.42f, s), beat = Mathf.Sin(time * 9f) * 0.02f * fling;
                b.Hip = new(0f, 0.92f, 0f);
                b.Twist = 1.25f * turn; b.Lean = 0.06f * turn; b.Nod = 0.02f;
                b.FootR = new(0.14f, Ankle, 0.20f * turn); b.FootL = new(0.19f, Ankle, -0.20f * turn);
                b.HandL = b.HandL.Lerp(new(0.24f + beat, 0.04f, 0.36f + beat), fling); b.ElbowL = new(0.5f, -1f, -0.1f);
                b.HandR = new(0.08f, -0.45f, 0.16f); b.ElbowR = new(1f, 0f, -0.6f);
                // palm out, at whoever stands behind him
                extra = new Extra(Gaze: 0.75f * turn, PalmSword: new(-Mathf.Sin(1.25f), 0f, Mathf.Cos(1.25f)), Roll: fling);
                break;
            }
            case Move.StepBack:
            {
                float step = Smooth(0.05f, 0.45f, s), up = Mathf.Sin(Mathf.Pi * step), hands = Smooth(0.1f, 0.5f, s);
                b.Hip = new(0f, 0.95f - 0.03f * step, -0.14f * step);
                b.Lean = -0.07f * step; b.Tilt = 0.16f * hands; b.Nod = 0.06f * hands;
                b.FootL = new(0.12f, Ankle + 0.07f * up, -0.30f * step);
                b.HandR = b.HandR.Lerp(new(0.09f, -0.22f, 0.26f + 0.006f * breath), hands);
                b.HandL = b.HandL.Lerp(new(0.09f, -0.20f, 0.27f), hands);
                b.ElbowR = new(0.5f, -1f, -0.3f); b.ElbowL = new(0.5f, -1f, -0.3f);
                extra = new Extra(PalmPhone: new(0f, 0.1f, 1f), PalmSword: new(0f, 0.1f, 1f), Roll: hands);
                break;
            }
            case Move.Write:
                // the arms are Writing's, after the child's proportions
                b.Hip.Y += 0.003f * breath;
                b.Lean = 0.04f; b.Hunch = 0.08f;
                b.Nod = Mathf.Lerp(0.55f, -0.02f, Glance(s));
                b.FootL.Z = 0.06f; b.FootR.Z = -0.04f;
                extra = new Extra(Lift: 0.12f * Glance(s), PalmPhone: PagePalm, PalmSword: PencilPalm);
                break;
            case Move.Topple:
            {
                Pinned(ref b);
                float sway = Mathf.Sin(s * 7.0f) * (1f - Smooth(0.6f, 1.2f, s));
                b.Roll = 0.09f * sway;
                // stiff as a trunk, the chin thrown up so the skull lands on its jaw
                float fall = Smooth(FallAt, HitAt, s);
                b.Lean = Mathf.Lerp(0.14f, 0f, fall); b.Hunch = Mathf.Lerp(0.18f, 0f, fall);
                b.Nod = Mathf.Lerp(0.1f, -0.75f, fall);
                break;
            }
            case Move.Bound:
            {
                Pinned(ref b);
                float w = Mathf.Sin(time * 5.2f), jerk = Mathf.Sin(time * 17f) * 0.02f;
                b.Hip.X = 0.05f * w;
                b.Twist = 0.30f * w; b.Roll = 0.11f * w + jerk; b.Tilt = -0.14f * w;
                b.Lean = 0.16f; b.Hunch = 0.20f + 0.08f * Mathf.Abs(w); b.Nod = -0.10f;
                break;
            }
            default:
                return false;
        }
        Solve(b, j);
        return true;
    }

    // arms pressed to the sides, the legs astride as they can be
    private static void Pinned(ref Body b)
    {
        b.Hip = new(0f, 0.93f, 0f);
        b.HandR = new(0.02f, -0.51f, 0.01f); b.HandL = new(0.02f, -0.51f, 0.01f);
        b.ElbowR = new(0.2f, 0f, -1f); b.ElbowL = new(0.2f, 0f, -1f);
        b.FootR = new(0.15f, Ankle, 0f); b.FootL = new(0.15f, Ankle, 0f);
    }

    // arm at joint 'at' (6 the figure's right, 9 its left) to a wrist written in the figure's own terms (x right, y up, z ahead)
    private static void Reach(Span<Vector3> j, int at, Vector3 wrist, Vector3 hint)
    {
        float upper = j[at].DistanceTo(j[at + 1]), lower = j[at + 1].DistanceTo(j[at + 2]);
        var to = new Vector3(-wrist.X, wrist.Y, wrist.Z) - j[at];
        float reach = (upper + lower) * 0.995f;
        if (to.Length() > reach) to = to.Normalized() * reach;
        j[at + 2] = j[at] + to;
        j[at + 1] = Limb.Solve(j[at], j[at + 2], upper, lower, new Vector3(-hint.X, hint.Y, hint.Z));
    }

    // round somebody 1.75 m tall standing 0.34 m ahead: opened wide first, then closed under his arms, the head past his on her right
    private void Hugging(float s, float time, Span<Vector3> j)
    {
        float open = Smooth(0f, 0.18f, s), close = Smooth(0.16f, 0.4f, s), squeeze = Smooth(0.5f, 1.4f, s);
        var b = Body.Stand();
        b.Hip = new(0.05f * close, 0.94f + 0.003f * Mathf.Sin(time * 2.1f), 0.05f * close);
        b.Lean = 0.19f * close; b.Roll = 0.23f * close; b.Tilt = 0.12f * close; b.Nod = -0.05f;
        b.FootR = new(0.13f, Ankle, -0.06f); b.FootL = new(0.12f, Ankle, 0.06f);
        Solve(b, j);
        float z = 0.485f / _scale - 0.010f * squeeze;
        foreach (var (at, x, y) in (ReadOnlySpan<(int, float, float)>)[(6, 1f, 1.22f), (9, -1f, 1.14f)])
        {
            var rest = new Vector3(x * 0.23f, 0.84f, 0.03f);
            var wide = new Vector3(x * 0.42f, 1.22f, 0.28f);
            var round = new Vector3(x * 0.055f, y / _scale, z);
            Reach(j, at, rest.Lerp(wide, open).Lerp(round, close), new Vector3(x, -0.25f, -0.1f));
        }
    }

    // ---- the notebook (#3150) ----

    private static readonly Vector3 PagePalm = new(0.05f, 1f, -0.40f), PencilPalm = new(-0.9f, -0.45f, 0f);

    // a look up from the page every couple of seconds
    private static float Glance(float s)
    {
        float u = Mathf.PosMod(s + 0.4f, 2.3f);
        return Smooth(1.55f, 1.72f, u) * (1f - Smooth(2.1f, 2.28f, u));
    }

    private void PrepareWrite()
    {
        if (_writeSkin != null) return;
        _writeSkin = HumanMeshBuilder.FilmOneFist(_open, HumanMeshBuilder.FilmSkin(_look with { Grip = GripId.Stick }, _role));
        _body.AddChild(_notebook = NotebookNode());
        _body.AddChild(_pencil = PencilNode());
    }

    // after the proportions: the book flat on the right palm, the pencil's point on its page and the left fist solved back from it
    private void Writing(Span<Vector3> j, float s, float time, float blend)
    {
        float ease = blend * blend * (3f - 2f * blend);
        Span<Vector3> was = stackalloc Vector3[6];
        j.Slice(6, 6).CopyTo(was);
        var hip = j[5];
        Reach(j, 6, new Vector3(0.07f, hip.Y + 0.16f, hip.Z + 0.25f), new Vector3(1f, -0.8f, -0.3f));
        var (book, page) = BookAt(j);
        float glance = Glance(s), line = Mathf.PosMod(time * 0.45f, 1f);
        // the point runs along a line in small strokes, and leaves the page while he looks up
        var point = page + book.Basis.X * (-0.028f + 0.036f * line) + book.Basis.Z * (0.006f * Mathf.Sin(time * 17f) - 0.012f)
            + book.Basis.Y * (0.045f * glance);
        var hint = new Vector3(1f, -0.6f, -0.4f);   // author space: out to its left, down
        float upper = j[9].DistanceTo(j[10]), lower = j[10].DistanceTo(j[11]);
        var want = Flip(point);
        var wrist = want + new Vector3(0.09f, 0.07f, -0.09f);
        for (int i = 0; i < 6; i++)
        {
            var elbow = Limb.Solve(j[9], wrist, upper, lower, hint);
            var tip = PencilFrame(elbow, wrist) * new Vector3(0f, PencilTip, 0f);
            wrist += want - tip;
        }
        var to = wrist - j[9];
        if (to.Length() > (upper + lower) * 0.995f) wrist = j[9] + to.Normalized() * ((upper + lower) * 0.995f);
        j[10] = Limb.Solve(j[9], wrist, upper, lower, hint);
        j[11] = wrist;
        if (ease < 1f)
            for (int i = 0; i < 6; i++) j[6 + i] = was[i].Lerp(j[6 + i], ease);
    }

    // the pencil in the fist, in author space: its origin at the fingers' middle, +Y to the point (HandGrip.Stick's own axis)
    private static Transform3D PencilFrame(Vector3 elbow, Vector3 wrist)
    {
        var (thumb, along, inward, _) = HumanMeshBuilder.FilmHandFrame(elbow, wrist, 1f, new Vector3(-PencilPalm.X, PencilPalm.Y, PencilPalm.Z));
        var grip = HandGrip.Stick;
        var c = grip.Centre;
        var y = (thumb * grip.Axis.X + along * grip.Axis.Y).Normalized();
        var x = y.Cross(inward).Normalized();
        return new Transform3D(new Basis(x, y, x.Cross(y)), wrist + thumb * c.X + along * c.Y + inward * c.Z);
    }

    // the open book on the upturned right palm, in the figure's mesh space, and the middle of its page on the pencil's side
    private (Transform3D Book, Vector3 Page) BookAt(ReadOnlySpan<Vector3> j)
    {
        var (_, along, inward, _) = HumanMeshBuilder.FilmHandFrame(j[7], j[8], -1f, new Vector3(-PagePalm.X, PagePalm.Y, PagePalm.Z));
        var up = Flip(inward).Normalized();
        var right = Vector3.Right - up * up.X;
        right = right.Normalized();
        var basis = new Basis(right, up, right.Cross(up));
        var at = Flip(j[8] + along * 0.085f) + up * 0.025f;
        return (new Transform3D(basis, at), at + basis * new Vector3(-0.030f, 0.011f, 0f));
    }

    private static MeshInstance3D Slab(Vector3 size, Color colour, Vector3 at, float roll = 0f) => new()
    {
        Mesh = new BoxMesh { Size = size }, Position = at, Rotation = new Vector3(0f, 0f, roll),
        MaterialOverride = new StandardMaterial3D { AlbedoColor = colour, Roughness = 0.9f },
    };

    private static Node3D NotebookNode()
    {
        var book = new Node3D { Visible = false };
        var cover = new Color("6e1418");
        var cream = new Color("f3ead2");
        var ink = new Color("3a3340");
        foreach (float side in new[] { -1f, 1f })
        {
            const float open = 0.09f;   // each half lifted from the spine
            float x = side * 0.037f, y = Mathf.Sin(open) * 0.037f;
            book.AddChild(Slab(new Vector3(0.076f, 0.004f, 0.112f), cover, new Vector3(x, y - 0.002f, 0f), side * open));
            book.AddChild(Slab(new Vector3(0.069f, 0.006f, 0.104f), cream, new Vector3(x - side * 0.002f, y + 0.003f, 0f), side * open));
        }
        // a few lines already written on the far page
        for (int i = 0; i < 6; i++)
            book.AddChild(Slab(new Vector3(0.050f - 0.006f * (i % 3), 0.0006f, 0.0022f), ink, new Vector3(0.036f, 0.0098f, -0.036f + 0.012f * i), 0.09f));
        return book;
    }

    private static Node3D PencilNode()
    {
        var pencil = new Node3D { Visible = false };
        float r = HandGrip.Stick.HandleRadius;
        const float cone = 0.022f;
        MeshInstance3D Part(float bottom, float top, float height, float y, Color colour) => new()
        {
            Mesh = new CylinderMesh { BottomRadius = bottom, TopRadius = top, Height = height, RadialSegments = 6, Rings = 1 },
            Position = new Vector3(0f, y, 0f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = colour, Roughness = 0.7f },
        };
        float back = PencilTip - PencilLength, shaft = PencilLength - cone;
        pencil.AddChild(Part(r, r, shaft, back + shaft * 0.5f, new Color("f0b020")));
        pencil.AddChild(Part(r, 0.0016f, cone, PencilTip - cone * 0.5f, new Color("d9b48a")));
        pencil.AddChild(Part(0.0022f, 0.0002f, 0.006f, PencilTip - 0.002f, new Color("222226")));
        pencil.AddChild(Part(r * 1.02f, r * 1.02f, 0.012f, back + 0.004f, new Color("d0607a")));
        return pencil;
    }

    // ---- what each frame sets besides the bones ----

    private void ShowPart2(double t, ReadOnlySpan<Vector3> joints)
    {
        joints.CopyTo(_joints);
        var (i, at) = Effective(t);
        var move = _beats[i].Move;
        if (_notebook != null)
        {
            _notebook.Visible = _pencil!.Visible = move == Move.Write;
            if (_notebook.Visible)
            {
                _notebook.Transform = BookAt(joints).Book;
                var frame = PencilFrame(joints[10], joints[11]);
                _pencil.Transform = new Transform3D(new Basis(Flip(frame.Basis.X), Flip(frame.Basis.Y), Flip(frame.Basis.Z)), Flip(frame.Origin));
            }
        }
        if (move == Move.Topple) Fall((float)(at - _beats[i].T), joints);
    }

    // the beat whose pose is shown at t: a cut or a burn keeps the one before it
    private (int Beat, double At) Effective(double t)
    {
        int i = BeatAt(t);
        while (i > 0 && _beats[i].Move is Move.Severed or Move.Burn) t = _beats[i--].T;
        return (i, t);
    }

    // felled like a tree about its toes; nothing of it goes under the floor
    private void Fall(float s, ReadOnlySpan<Vector3> j)
    {
        float u = Mathf.Clamp((s - FallAt) / (HitAt - FallAt), 0f, 1f);
        float angle = Mathf.Pi * 0.5f * Mathf.Pow(u, 2.4f) + 0.035f * Mathf.Sin(s * 7f) * (1f - Smooth(0.5f, 1.1f, s));
        if (s > HitAt) angle -= 0.07f * Mathf.Sin(Mathf.Pi * Mathf.Clamp((s - HitAt) / 0.32f, 0f, 1f));
        var pivot = new Vector3(0f, 0f, -j[15].Z);
        var pitch = new Basis(Vector3.Right, -angle);
        var about = new Transform3D(pitch, pivot - pitch * pivot);

        // how deep the lowest of it would go: the skull and its muzzle, the trunk, the knees and feet
        var head = _figure.BoneMove(HumanMeshBuilder.BoneHead);
        float low = 0f;
        void Point(Vector3 p, float radius) => low = Mathf.Min(low, (about * p).Y - radius);
        Point(head * new Vector3(0f, 1.52f, -0.46f), 0.065f);
        Point(head * new Vector3(0f, 1.74f, -0.02f), 0.175f);
        Point(Flip(j[3]), 0.17f);
        Point(Flip(j[5]), 0.14f);
        foreach (int k in (ReadOnlySpan<int>)[7, 10, 13, 17]) Point(Flip(j[k]), 0.07f);
        Point(Flip(j[14]), 0.075f); Point(Flip(j[18]), 0.075f);
        about.Origin.Y -= low * Smooth(0f, 0.5f, angle);

        var upright = _body.Transform.Basis.Orthonormalized();
        var stood = new Transform3D(upright, _body.Position);
        var scale = Basis.FromScale(Vector3.One * _scale);
        _body.Transform = stood * new Transform3D(pitch * scale, about.Origin * _scale);
    }

    // ---- the mother's apron and cap ----

    private void BuildMother()
    {
        var parts = HumanMeshBuilder.GateApron(_role!);
        _hinge = parts.ApronHinge;
        _body.AddChild(_apron = new MeshInstance3D { Mesh = parts.Skirt, MaterialOverride = FigureFilmMaterial() });
        _body.AddChild(_cap = new MeshInstance3D { Mesh = parts.Cap, MaterialOverride = FigureFilmMaterial() });
    }

    private void ShowMother(ReadOnlySpan<Vector3> j)
    {
        _cap!.Transform = _figure.BoneMove(HumanMeshBuilder.BoneHead);
        // the panel hangs by its weight from the waist, turned with the hips, and lies on whichever thigh comes forward
        var waist = _figure.BoneMove(HumanMeshBuilder.FilmSpineBone(1f));
        var right = Flip(j[12]) - Flip(j[16]);
        float yaw = Mathf.Atan2(-right.Z, right.X);
        float thigh = 0f;
        foreach (int hip in (ReadOnlySpan<int>)[12, 16])
        {
            var d = j[hip + 1] - j[hip];
            thigh = Mathf.Max(thigh, Mathf.Atan2(d.Z, -d.Y));
        }
        var turn = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, Mathf.Min(thigh * 1.05f, 1.3f));
        _apron!.Transform = new Transform3D(turn, waist * _hinge - turn * _hinge);
    }
}

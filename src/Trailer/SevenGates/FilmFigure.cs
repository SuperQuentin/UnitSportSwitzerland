using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Styles;

namespace UnitSport.Trailer;

/// <summary>What a film figure does from a beat on. From <see cref="Drop"/> on they are the Collector's.</summary>
public enum Move
{
    Stand, Walk, Run, Flee, PhoneUp, LookUp, Cower, Shield, Hit, Kneel, KneelLookUp, SwordRise, SwordStrike, SwordAfter, HoldOut, HoldPhone,
    ChainThrow, ChainPull, Hug, Hugged, ShoutBack, Write, StepBack,
    Drop, Land, Stalk, Tilt, ClawRaise, ClawStrike, Severed, Burn, Topple, Bound,
    // parts 3 to 6, see FilmFigure.Part3.cs for each one's timing
    KneelReach, KneelFrozen, VoidWalk, RopePull, Cling, GrabScarf, GrabbedBack, ShareOut, TakeShare, PushAway, ShieldHold, HitFall, WallHold,
    HelpUp, HelpedUp, PunchGround, RubArm, Greet, Point, TakeHand, HandHeld, HoldBook, ClawSlam,
    // part 7, see FilmFigure.Part7.cs for each one's timing
    Knead, HoldLoaf, OfferLoaf, BiteLoaf, TearPage, Embrace, Writhe,
}

/// <summary>
/// At <paramref name="T"/> seconds the figure is at <paramref name="At"/> (x right, z; metres in the piece's frame, -Z ahead),
/// heading <paramref name="Heading"/> degrees (0 the piece's -Z, 90 its +X), and from then on does <paramref name="Move"/>,
/// coming into it over <paramref name="Blend"/> seconds. Position and heading run straight to the next beat's; a move travels
/// only when the next beat stands elsewhere. <paramref name="Face"/> null keeps the face. <paramref name="Lift"/> is the height
/// over the floor (a fall).
/// </summary>
public readonly record struct Beat(double T, Vector2 At, float Heading, Move Move, FaceExpression? Face = null, float Blend = 0.25f, float Lift = 0f);

/// <summary>
/// One of the Seven Gates cast, or a passer-by, moved by <see cref="Beats"/> (#3121): a skinned figure posed by joints, a pure
/// function of the shot's time. No mesh is built after the beats are set.
/// </summary>
public sealed partial class FilmFigure : Node3D, IFilmPiece
{
    private readonly int _white;
    private const float StalkCycle = 1.1f;   // rig metres of one Collector gait cycle

    private readonly HumanMeshBuilder.GateRole? _role;
    private readonly FigureLook _look;
    private readonly float _scale, _legs, _arms, _head;
    private readonly bool _collector;
    private readonly float _seed;

    private readonly Node3D _body = new();
    private readonly SkinnedFigure _figure = new();
    private FigureSkin _open = null!;
    private FigureSkin? _fist, _phoneHand;
    private MeshInstance3D? _sword, _phone;

    private Beat[] _beats = [new(0, Vector2.Zero, 0f, Move.Stand)];
    private float[] _phase = [0f], _speed = [0f];
    private FaceExpression _face = FaceExpression.Neutral;

    public Func<Vector3, float>? Floor { private get; set; }

    /// <summary>A named one of the cast: "Kai", "Mila", "Noe", "Nora", "Creditor", "Collector".</summary>
    public FilmFigure(string cast) : this(Find(cast)) { }

    /// <summary>The same with <paramref name="white"/> ninths of the hair turned white (0 to 9).</summary>
    public FilmFigure(string cast, int white) : this(Find(cast) with { White = white }) { }

    internal FilmFigure(HumanMeshBuilder.GateRole role)
        : this(new FigureLook(role.Palette), role.Scale, role) { }

    /// <summary>A passer-by of any palette.</summary>
    public FilmFigure(HumanPalette palette, float scale = 1f) : this(new FigureLook(palette), scale, null) { }

    internal FilmFigure(FigureLook look, float scale, int white = 0) : this(look, scale, null, white) { }

    private FilmFigure(FigureLook look, float scale, HumanMeshBuilder.GateRole? role, int white = 0)
    {
        _white = role?.White ?? white;
        _role = role;
        _look = look;
        _scale = scale;
        _collector = role?.Palette.Fursuit != null;
        // the children: shorter legs and arms under a larger head, the rig's bones drawn to those lengths
        (_legs, _arms, _head) = role?.Name switch
        {
            "Mila" => (0.90f, 0.94f, 1.12f),
            "Noe" => (0.83f, 0.90f, 1.20f),
            "Girl" => (0.84f, 0.90f, 1.18f),
            "Collector" => (1.05f, 1.22f, 1f),
            _ => (1f, 1f, 1f),
        };
        _seed = (uint)(role?.Name.Length * 131 ?? look.Palette.Appearance.Pack()) % 100 / 100f;

        _body.Scale = Vector3.One * scale;
        AddChild(_body);
        _open = HumanMeshBuilder.FilmSkin(look, role, _white);
        _figure.Show(_open);
        _figure.MaterialOverride = _collector ? null : FigureFilmMaterial();
        _body.AddChild(_figure);
        if (_collector) BuildCollector();
        if (role?.Name is "Mother" or "OldBaker") BuildMother();
        if (role?.Name == "OldBaker") BuildBeard();
        if (role is { Hat: not HumanMeshBuilder.GateHat.None }) BuildHat(role.Hat);
        Show(0);
    }

    private static HumanMeshBuilder.GateRole Find(string name)
    {
        foreach (var r in HumanMeshBuilder.GateCast())
            if (r.Name == name) return r;
        throw new ArgumentException($"no such film role: {name}");
    }

    private static ShaderMaterial? _material;

    // the figures' own material with the idle blink frozen (it runs on the clock, not the shot's time)
    private static ShaderMaterial FigureFilmMaterial()
    {
        if (_material == null)
        {
            _material = StyleKit.Material(MaterialRole.Figure);
            _material.SetShaderParameter("face_idle", 0f);
            _material.SetShaderParameter("face_fine", 8f);   // drawn lines, not pixels, when a face fills the frame
        }
        return _material;
    }

    /// <summary>The script, by time. Setting it builds what its moves hold (a phone, the sword), never later.</summary>
    public IReadOnlyList<Beat> Beats
    {
        get => _beats;
        set
        {
            _beats = [.. value];
            _phase = new float[_beats.Length];
            _speed = new float[_beats.Length];
            float cycles = _seed;
            for (int i = 0; i < _beats.Length; i++)
            {
                var b = _beats[i];
                _phase[i] = cycles;
                if (i + 1 < _beats.Length)
                {
                    float dt = (float)(_beats[i + 1].T - b.T);
                    float run = b.At.DistanceTo(_beats[i + 1].At) / (_scale * _legs);
                    _speed[i] = dt > 0f ? run / dt : 0f;
                    cycles += Cycles(b.Move, _speed[i], dt);
                }
                Prepare(b.Move);
            }
            Show(0);
        }
    }

    private static float Cycles(Move move, float speed, float seconds) => move switch
    {
        Move.Walk or Move.Run or Move.Flee when speed >= HumanMeshBuilder.StandingSpeed => seconds * HumanMeshBuilder.Cadence(speed) * 0.5f,
        Move.Stalk => speed * seconds / StalkCycle,
        Move.VoidWalk when speed >= 0.05f => seconds,
        Move.TakeHand or Move.HandHeld when speed >= HumanMeshBuilder.StandingSpeed => seconds * HumanMeshBuilder.Cadence(speed) * 0.5f,
        _ => 0f,
    };

    private static bool HoldsSword(Move m) => m is Move.SwordRise or Move.SwordStrike or Move.SwordAfter;
    private static bool HoldsPhone(Move m) => m is Move.PhoneUp or Move.HoldOut or Move.HoldPhone;

    private void Prepare(Move move)
    {
        if ((HoldsSword(move) || move is Move.ChainPull or Move.RopePull or Move.GrabScarf or Move.HelpUp or Move.PunchGround) && _fist == null)
            _fist = HumanMeshBuilder.FilmSkin(_look with { Grip = GripId.Sword }, _role, _white);
        PreparePart3(move);
        PreparePart7(move);
        if (move == Move.Write) PrepareWrite();
        if (HoldsSword(move) && _sword == null)
        {
            _sword = SwordNode();
            _body.AddChild(_sword);
        }
        if (HoldsPhone(move) && _phone == null)
        {
            _phoneHand = HumanMeshBuilder.FilmSkin(_look with { Grip = GripId.Microphone }, _role, _white);
            _phone = PhoneNode();
            _body.AddChild(_phone);
        }
    }

    // ---- the frame at t ----

    private int BeatAt(double t)
    {
        int i = 0;
        while (i + 1 < _beats.Length && _beats[i + 1].T <= t) i++;
        return i;
    }

    public void Show(double t)
    {
        int i = BeatAt(t);
        var b = _beats[i];
        float since = (float)(t - b.T);

        // where it stands
        var at = b.At;
        float heading = b.Heading, lift = b.Lift, run = 0f;
        if (i + 1 < _beats.Length && since > 0f)
        {
            var n = _beats[i + 1];
            float u = Mathf.Clamp(since / (float)Math.Max(1e-4, n.T - b.T), 0f, 1f);
            run = since;
            at = b.At.Lerp(n.At, u);
            heading = Mathf.RadToDeg(Mathf.LerpAngle(Mathf.DegToRad(b.Heading), Mathf.DegToRad(n.Heading), u));
            lift = Mathf.Lerp(b.Lift, n.Lift, b.Move == Move.Drop ? u * u : u);
        }
        var foot = new Vector3(at.X, 0f, at.Y);
        _body.Position = foot with { Y = (Floor?.Invoke(foot) ?? 0f) + lift };
        _body.Rotation = new Vector3(0f, -Mathf.DegToRad(heading), 0f);

        // what it does
        float phase = _phase[i] + (i + 1 < _beats.Length ? Cycles(b.Move, _speed[i], run) : 0f);
        Span<Vector3> joints = stackalloc Vector3[20];
        Evaluate(i, t, phase, joints, out var extra);
        float blend = b.Blend > 0f ? Mathf.Clamp(since / b.Blend, 0f, 1f) : 1f;
        if (i > 0 && blend < 1f && since >= 0f && b.Move is not (Move.Severed or Move.Burn))
        {
            Span<Vector3> from = stackalloc Vector3[20];
            Evaluate(i - 1, t, phase, from, out var was);
            float e = blend * blend * (3f - 2f * blend);
            Mix(from, joints, e);
            extra = new Extra(Mathf.Lerp(was.Gaze, extra.Gaze, e), Mathf.Lerp(was.Lift, extra.Lift, e), extra.Sword,
                HoldsSword(_beats[i - 1].Move) && was.Blade != Vector3.Zero ? was.Blade.Lerp(extra.Blade, e) : extra.Blade,
                extra.PalmPhone, extra.PalmSword, extra.Roll * e);
        }
        Proportion(joints);
        if (b.Move == Move.Write) Writing(joints, since, (float)t + _seed * 7f, blend);
        Hands(t, joints, ref extra);

        // which hands, then the bones
        bool sword = HoldsSword(b.Move), phone = HoldsPhone(b.Move);
        _figure.Show(sword || b.Move is Move.ChainPull or Move.RopePull ? _fist! : phone ? _phoneHand! : b.Move == Move.Write ? _writeSkin!
            : OneFist(b.Move, since) ?? _open);
        _figure.SetGaze(extra.Gaze, extra.Lift);
        // the blade's way, written in the figure's own terms, turns with its trunk
        var blade = sword ? new Vector3(-extra.Blade.X, extra.Blade.Y, extra.Blade.Z) : Vector3.Zero;
        _aimR = new Vector3(-extra.AimR.X, extra.AimR.Y, extra.AimR.Z);
        _aimL = new Vector3(-extra.AimL.X, extra.AimL.Y, extra.AimL.Z);
        var held = HumanMeshBuilder.FilmPose(_figure, joints, (float)t * 0.6f, blade, Flip(extra.PalmPhone), Flip(extra.PalmSword), extra.Roll, _aimR, _aimL);
        Hold(joints, held, sword ? extra.Sword : 0f, phone);
        ShowPart2(t, joints);

        var face = FaceExpression.Neutral;
        for (int k = 0; k <= i; k++)
            if (_beats[k].Face is { } f) face = f;
        if (face != _face && !_collector)
        {
            _face = face;
            var state = FaceExpressions.Of(face);
            // the sheet's determined face grins; Kai's keeps its eyes and shuts its mouth
            if (face == FaceExpression.Determined) (state.MouthKind, state.Smile, state.Jaw) = (FaceMouth.Flat, 0f, 0f);
            FaceAnimator.Apply(_figure, state);
        }
        if (_collector) ShowCollector(t, joints);
        if (_apron != null) ShowMother(joints);
        ShowPart3(t, joints);
        ShowPart7(t, joints);
    }

    // ---- what is in its hands ----

    private void Hold(ReadOnlySpan<Vector3> j, Transform3D held, float sword, bool phone)
    {
        if (_sword != null)
        {
            _sword.Visible = sword > 0.01f;
            if (_sword.Visible) _sword.Transform = new Transform3D(held.Basis.Scaled(Vector3.One * sword), held.Origin);
        }
        if (_phone == null) return;
        _phone.Visible = phone;
        if (!phone) return;
        // in the figure's right fist, its screen to the face
        var wrist = Flip(j[8]);
        var along = (wrist - Flip(j[7])).Normalized();
        var centre = wrist + along * 0.075f + Vector3.Up * 0.02f;
        var face = Flip(j[1].Lerp(j[0], 0.5f)) - centre;
        _phone.Transform = new Transform3D(Basis.LookingAt(-face.Normalized(), Vector3.Up), centre);
    }

    private static Vector3 Flip(Vector3 v) => new(-v.X, v.Y, -v.Z);

    private static MeshInstance3D SwordNode() => new()
    {
        Mesh = Items.ItemDefs.HandMesh(Items.ItemId.Sword),
        MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("e0141c"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        Visible = false,
    };

    private static MeshInstance3D PhoneNode()
    {
        var phone = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.082f, 0.165f, 0.014f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("14151a"), Roughness = 0.4f },
            Visible = false,
        };
        // the lit screen on the side that faces the eyes (+Z of the phone)
        phone.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(0.072f, 0.150f) }, Position = new Vector3(0f, 0f, 0.0078f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("bfe4ff"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        });
        return phone;
    }
}

using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors.Patrons;
using UnitSport.Items;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The DJ's headphones (#2342, playtest of 23 Dec 2026): on his head, and while he lets someone listen to a song, on theirs. There is one pair: who has it is the server's
/// word (<see cref="FurconService.PhonesWearer"/>), so every peer sees the same, a late joiner too. A change is a handover of about a second, seen from the outside and from
/// one's own eyes: lifted off the head, held out over the decks, and over to the other head. The pair fits any head (<see cref="HeadsetFit"/>): its band and cups are three
/// rigid nodes, placed and scaled, their meshes built once.
/// </summary>
public sealed partial class FurconPhones : Node3D
{
    /// <summary>The handover's moments, s: off the head from the first, held out from the second to the third, on the other head at the last.</summary>
    private const double Lifted = 0.12, Out = 0.42, Go = 0.5, Done = SongRules.Handover;

    private static readonly Color Shell = PropColors.Matte(FurconBrand.Teal.R, FurconBrand.Teal.G, FurconBrand.Teal.B);
    private static readonly Color Mark = PropColors.Matte(FurconBrand.Rose.R, FurconBrand.Rose.G, FurconBrand.Rose.B);
    private static readonly Color Pad = PropColors.Matte(0.13f, 0.12f, 0.15f);

    private static ArrayMesh? _bandMesh, _cupMesh;

    private readonly FurconHost? _dj;
    private readonly MeshInstance3D _band, _left, _right;
    private Transform3D _from = Transform3D.Identity;
    private HeadsetFit _fromFit, _fit;
    private double _since = double.NegativeInfinity;
    private uint _layers = OwnBody.World;
    private bool _told;

    /// <summary>Who has them: a peer (a bot's id is negative), 0 for the DJ.</summary>
    public long Wearer { get; private set; }

    /// <summary>Seconds since they last changed hands.</summary>
    public double Since => GameClock.Now - _since;

    /// <summary>Whether they have reached the head they are for, and are drawn there (checks).</summary>
    public bool Worn { get; private set; }

    /// <summary>Where they sit on their wearer's head, or null while nobody's head is there to be seen (checks).</summary>
    internal SkinnedFigure? Head => Wearer == 0 ? _dj?.Figure : FurconService.Instance?.BodyOf?.Invoke(Wearer) is { } b && IsInstanceValid(b) ? b.HeadFigure : null;

    /// <summary>How far they are from where they sit on <paramref name="figure"/>'s head, m (checks).</summary>
    internal float GapTo(SkinnedFigure figure) =>
        GlobalPosition.DistanceTo(figure.GlobalTransform * (HeadsetFit.HeadOf(figure) * HeadsetFit.Of(figure.Skin!).Centre));

    internal FurconPhones(FurconHost? dj)
    {
        Name = "Headphones";
        _dj = dj;
        ProcessPriority = 100;   // after the figures are posed
        AddChild(_band = Part("Band", _bandMesh ??= BandMesh()));
        AddChild(_left = Part("Left", _cupMesh ??= CupMesh()));
        AddChild(_right = Part("Right", _cupMesh));
        _left.RotationDegrees = new Vector3(0, 180, 0);   // MeshScratch bakes a half turn: its +X comes out at −X
        Fit(new HeadsetFit(Vector3.Zero, 0.095f, 0.12f, 0));
    }

    public FurconPhones() : this(null) { }

    private static MeshInstance3D Part(string name, ArrayMesh mesh) => new() { Name = name, Mesh = mesh, MaterialOverride = HumanMeshBuilder.FigureMaterial() };

    public override void _Ready()
    {
        if (_dj == null || Net.NetworkManager.DedicatedServer) SetProcess(false);
        else if (_dj.Figure.Skin is { } skin) PutOn(_dj.Figure, HeadsetFit.Of(skin));
    }

    /// <summary>Puts them on a posed figure's head at once; this node is a sibling or a child of the figure.</summary>
    internal void PutOn(SkinnedFigure figure, in HeadsetFit fit)
    {
        Fit(fit);
        Transform = (GetParent() == figure ? Transform3D.Identity : figure.Transform) * HeadsetFit.HeadOf(figure) * Seat(fit);
    }

    private static Transform3D Seat(in HeadsetFit f) => new(new Basis(Vector3.Right, f.Tilt), f.Centre);

    private void Fit(in HeadsetFit f)
    {
        if (f == _fit) return;
        _fit = f;
        _band.Scale = new Vector3(f.Half, f.Rise, f.Half);
        _left.Position = new Vector3(f.Half, 0, 0);
        _right.Position = new Vector3(-f.Half, 0, 0);
        _left.Scale = _right.Scale = Vector3.One * f.Size;
    }

    public override void _Process(double delta)
    {
        long wearer = FurconService.Instance?.PhonesWearer ?? 0;
        if (wearer != Wearer)
        {
            Wearer = wearer;
            Worn = false;
            _from = Transform;
            _fromFit = _fit;
            // whoever comes in while they are lent finds them lent
            _since = _told && Visible ? GameClock.Now : double.NegativeInfinity;
            if (wearer != 0 && _told) _dj!.Say(SongRules.Lend, HostMove.Idle);
        }
        _told = true;
        if (!_dj!.IsVisibleInTree()) return;
        double k = Since;
        float across = PatronPoser.Bump(k, Go, Done, double.MaxValue, double.MaxValue);
        var head = Head;
        var fit = head?.Skin is { } skin ? HeadsetFit.Of(skin) : _fromFit;
        // nobody's head to be on (not here yet, out of sight): not drawn, and the DJ has none
        bool shown = head != null || k < Done;
        if (Visible != shown) Visible = shown;
        Worn = head != null && k >= Done;
        if (!shown) return;
        var held = new Transform3D(Basis.Identity, _dj.HoldAt + Vector3.Down * 0.10f);
        var to = head == null ? held : _dj.GlobalTransform.AffineInverse() * head.GlobalTransform.Orthonormalized() * HeadsetFit.HeadOf(head) * Seat(fit);
        if (k < Done)
        {
            to = _from.InterpolateWith(held, PatronPoser.Bump(k, Lifted, Out, double.MaxValue, double.MaxValue)).InterpolateWith(to, across);
            fit = _fromFit.Lerp(fit, across);
        }
        Transform = to;
        Fit(fit);
        // in flight everyone sees them, the one they come to as well; on one's own head they are where one's own head is drawn, out of the eye's way
        uint layers = head != null && across > 0.9f ? head.Layers : OwnBody.World;
        if (layers != _layers) OwnBody.SetLayers(this, _layers = layers);
    }

    /// <summary>How much the DJ's right hand is at them now, 0..1, and where: his head, held out, or on the way between.</summary>
    internal float Hand(Vector3 atHead, Vector3 held, out Vector3 at)
    {
        double k = Since;
        if (Wearer != 0)
        {
            at = atHead.Lerp(held, PatronPoser.Bump(k, Lifted, Out, double.MaxValue, double.MaxValue));
            return PatronPoser.Bump(k, 0, Lifted, 0.6, 1.0);
        }
        at = held.Lerp(atHead, PatronPoser.Bump(k, Go, Done, double.MaxValue, double.MaxValue));
        return PatronPoser.Bump(k, 0, Out, Done, Done + 0.35);
    }

    // ---- the model -------------------------------------------------------------------------------------

    /// <summary>The band, of a head half a unit wide each way and one high: an arch in the XY plane from cup to cup.</summary>
    private static ArrayMesh BandMesh()
    {
        const int n = 18;
        var rings = new Vector3[n + 1][];
        for (int i = 0; i <= n; i++)
        {
            float a = Mathf.Pi * i / n;
            Vector2 At(float r) => new(r * MathF.CopySign(MathF.Pow(MathF.Abs(MathF.Cos(a)), 2f / HeadsetFit.Arch), MathF.Cos(a)), r * MathF.Pow(MathF.Max(0, MathF.Sin(a)), 2f / HeadsetFit.Arch));
            var (inner, outer) = (At(1f), At(1.09f));
            float w = 0.12f + 0.05f * MathF.Sin(a);
            rings[i] = [new(inner.X, inner.Y, -w), new(outer.X, outer.Y, -w), new(outer.X, outer.Y, w), new(inner.X, inner.Y, w)];
        }
        var s = new MeshScratch();
        s.Loft(rings, [Pad, Shell, Pad, Pad], Pad);
        return s.Build();
    }

    /// <summary>One cup for a plain head, out along +X from the side of the head: the soft ring, the shell and its rose button.</summary>
    private static ArrayMesh CupMesh()
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(-0.008f, 0, 0), new Vector3(0.016f, 0, 0), 0.036f, 0.043f, Pad, 14);
        s.Tube(new Vector3(0.012f, 0, 0), new Vector3(0.034f, 0, 0), 0.040f, 0.034f, Shell, 14);
        s.Tube(new Vector3(0.030f, 0, 0), new Vector3(0.047f, 0, 0), 0.018f, 0.016f, Mark, 10);
        return s.Build();
    }

    [Showcase("Furcon", "Headphones")]
    public static Node3D Demo() => new FurconPhones();

    /// <summary>On a fursuit's head with its ears, under a hat's brim and on a plain head.</summary>
    [Showcase("Furcon", "Headphones worn")]
    public static Node3D WornDemo()
    {
        var root = new Node3D { Name = "HeadphonesWorn" };
        var plain = HumanPalette.ForRider(4) with { Outfit = Outfit.Of([ItemId.PastelHoodie]) };
        HumanPalette[] looks = [plain with { Fursuit = Fursuits.Presets[0].Suit }, plain with { Outfit = Outfit.Of([ItemId.PastelHoodie, ItemId.GuideHat]) }, plain];
        for (int i = 0; i < looks.Length; i++)
        {
            var figure = new SkinnedFigure { Name = $"Figure{i}", MaterialOverride = HumanMeshBuilder.FigureMaterial(), Position = new Vector3((i - 1) * 1.1f, 0, 0), Basis = new Basis(Vector3.Up, Mathf.Pi) };
            figure.Show(new FigureLook(looks[i]));
            HumanMeshBuilder.PosePosed(figure, HumanPose.Standing);
            root.AddChild(figure);
            var phones = new FurconPhones();
            figure.AddChild(phones);
            phones.PutOn(figure, HeadsetFit.Of(figure.Skin!));
        }
        return root;
    }
}

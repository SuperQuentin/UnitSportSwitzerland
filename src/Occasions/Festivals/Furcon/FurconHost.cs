using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Interiors.Patrons;
using UnitSport.Items;
using UnitSport.Player;
using J = UnitSport.Avatar.HumanMeshBuilder.Joint;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>What a host does with their arms now.</summary>
public enum HostMove : byte { Idle, Greet, Serve, Yes, No }

/// <summary>
/// Someone behind a counter of the convention you talk to (#2342, playtest notes 5 and 9): the hotel bar's barman, a round marmot in a teal polo, and
/// the ballroom's DJ, a raccoon in a rose hoodie. They stand where a venue's staff does (<see cref="InteriorNode.StaffAt"/>) in place of the plain
/// clerk, on every peer, and are dressed and posed alike there. Each is one <see cref="SkinnedFigure"/> moved by its bones only; near a camera they
/// look at the nearest guest, greet, nod or shake their head, and say a line over their head. The barman turns to them and steps along his counter, a
/// little aside, so your own figure does not hide him; the DJ stays at his decks, a hand on each platter, and turns his head and a little shoulder. The barman hands a glass over the counter (<see cref="Serve"/>), its node made once.
/// Only for the eye: what is served or played is the server's word (<see cref="FurconService"/>). Nothing runs while no camera is near.
/// </summary>
public partial class FurconHost : Node3D
{
    /// <summary>How near the camera must be for a host to move, m.</summary>
    private const float Awake = 24f;

    /// <summary>How near a guest is looked at, m.</summary>
    private const float Notice = 5f;

    /// <summary>The counter's top over the floor, and how long a line stays, s.</summary>
    private const float Top = 1.12f, LineSeconds = 5f;

    /// <summary>How far aside of a guest the barman serves, m.</summary>
    private const float Aside = 1.5f;

    private static readonly StringName Players = FootPlayer.Group;
    private static readonly List<FurconHost> All = [];
    private static readonly Vector3[] Standing = HumanMeshBuilder.PoseJoints(HumanPose.Standing);

    public static FurconHost? Barman => All.Find(h => h.Piece.Type == FurnitureType.BarCounter);
    public static FurconHost? Dj => All.Find(h => h.Piece.Type == FurnitureType.DjBooth);

    /// <summary>Whether a piece of a convention building has a host instead of a venue's clerk.</summary>
    public static bool Hosts(FurnitureType type) => type is FurnitureType.BarCounter or FurnitureType.DjBooth;

    /// <summary>The counter they stand behind.</summary>
    public FurniturePlan Piece { get; }

    /// <summary>What they are doing (checks).</summary>
    public HostMove Now { get; private set; }

    /// <summary>The line over their head (checks), "" when silent.</summary>
    public string Line => _line.Visible ? _line.Text : "";

    /// <summary>The figure (checks: it is there, and where).</summary>
    public SkinnedFigure Figure { get; }

    /// <summary>Whether a glass stands on the counter or is in the hand (checks).</summary>
    public bool GlassOut => _glass.Visible;

    /// <summary>The DJ's headphones, on his head or lent; null for the barman.</summary>
    public FurconPhones? Phones { get; }

    /// <summary>The beat the DJ nods to: 0..1 through it, or null in silence. Set by the stage's music.</summary>
    public static Func<float?>? Beat { get; set; }

    private readonly Label3D _line;
    private readonly Node3D _glass;
    private readonly MeshInstance3D _drink;
    private readonly StandardMaterial3D _drinkColour;
    private readonly float _z, _span;
    private readonly Vector3[] _j = new Vector3[Standing.Length];
    private double _look = 1, _moveAt, _lineTill, _glassTill;
    private bool _awake;
    private float _x, _wantX, _yaw, _wantYaw, _glassX;

    private bool IsBar => Piece.Type == FurnitureType.BarCounter;

    /// <summary>A host behind each bar counter and DJ booth of a convention plan.</summary>
    public static void AddTo(Node3D interior, InteriorLayout layout)
    {
        foreach (var p in layout.Furniture)
            if (Hosts(p.Type)) interior.AddChild(At(p, layout.FloorY(p.Floor)));
    }

    /// <summary>The host of one piece, whose floor is <paramref name="floorY"/> in the interior's frame.</summary>
    internal static FurconHost At(FurniturePlan p, float floorY) =>
        new(p) { Transform = new Transform3D(new Basis(Vector3.Up, p.Turns * Mathf.Pi / 2), new Vector3(p.X, floorY + p.Lift, p.Z)) };

    private FurconHost(FurniturePlan piece)
    {
        Piece = piece;
        Name = IsBar ? "FurconBarman" : "FurconDj";
        _z = (InteriorNode.StaffAt(piece) ?? 0) + (IsBar ? 0 : Nearer);
        _span = IsBar ? Math.Max(0, piece.W / 2 - 0.7f) : 0;
        // beside the three taps in the middle of the counter, not behind them; the DJ in the middle of his decks, for good
        _x = _wantX = Math.Min(_span, 0.75f);
        Figure = new SkinnedFigure { Name = "Figure", MaterialOverride = HumanMeshBuilder.FigureMaterial() };
        Figure.Show(new FigureLook(Look(IsBar)));
        AddChild(Figure);
        _line = new Label3D
        {
            Name = "Line", FontSize = 44, PixelSize = 0.0022f, OutlineSize = 10, OutlineModulate = new Color(0.05f, 0.30f, 0.33f), Modulate = new Color(0.98f, 0.94f, 0.85f),
            Billboard = BaseMaterial3D.BillboardModeEnum.FixedY, Shaded = false, Visible = false, Width = 640, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        AddChild(_line);
        _drinkColour = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        _glass = new Node3D { Name = "Glass", Visible = false };
        _glass.AddChild(new MeshInstance3D
        {
            Name = "Cup", Mesh = new CylinderMesh { TopRadius = 0.042f, BottomRadius = 0.032f, Height = 0.15f, RadialSegments = 10, Rings = 1 }, Position = new Vector3(0, 0.075f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.85f, 0.95f, 1f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        _glass.AddChild(_drink = new MeshInstance3D
        {
            Name = "Drink", Mesh = new CylinderMesh { TopRadius = 0.036f, BottomRadius = 0.028f, Height = 0.11f, RadialSegments = 10, Rings = 1 }, Position = new Vector3(0, 0.065f, 0),
            MaterialOverride = _drinkColour, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        AddChild(_glass);
        Pose(0);
        if (!IsBar) AddChild(Phones = new FurconPhones(this));
    }

    private static HumanPalette Look(bool bar)
    {
        var suit = Fursuits.Presets.First(p => p.Name == (bar ? "Alpine marmot" : "Toonie raccoon")).Suit;
        return HumanPalette.ForRider(bar ? 11 : 23) with
        {
            Fursuit = suit,
            Outfit = Outfit.Of([bar ? ItemId.GreenPolo : ItemId.PastelHoodie]),
            TopTint = bar ? FurconBrand.Teal : FurconBrand.Rose,
        };
    }

    [Showcase("Furcon", "Barman")]
    public static Node3D BarmanDemo() => new FurconHost(new FurniturePlan { Type = FurnitureType.BarCounter, W = 2.4f, D = 2.2f, H = 2.2f });

    [Showcase("Furcon", "DJ")]
    public static Node3D DjDemo() => new FurconHost(new FurniturePlan { Type = FurnitureType.DjBooth, W = 2.4f, D = 1.3f, H = 1.3f });

    public override void _EnterTree() => All.Add(this);
    public override void _ExitTree() => All.Remove(this);

    public override void _Ready()
    {
        if (Net.NetworkManager.DedicatedServer) SetProcess(false);   // nobody looks
    }

    // ---- what they are told -------------------------------------------------------------------------

    /// <summary>Says a line, with a move of the arms.</summary>
    public void Say(string line, HostMove move = HostMove.Greet)
    {
        _line.Text = line;
        _line.Visible = line.Length > 0;
        _lineTill = GameClock.Now + LineSeconds;
        Now = move;
        _moveAt = GameClock.Now;
    }

    /// <summary>Pours drink <paramref name="kind"/> and slides it over the counter to a guest standing at <paramref name="guest"/> (the world's; null: in front).</summary>
    public void Serve(Vector3? guest, int kind, string line)
    {
        if (guest is { } g) _wantX = AsideOf(ToLocal(g).X);
        _glassX = Math.Clamp(guest is { } g2 ? ToLocal(g2).X : 0, -Piece.W / 2 + 0.2f, Piece.W / 2 - 0.2f);
        _drinkColour.AlbedoColor = ColourOf(kind);
        _glassTill = GameClock.Now + 25;
        Say(line, HostMove.Serve);
    }

    private static Color ColourOf(int kind) => kind switch
    {
        0 => new(0.75f, 0.92f, 0.62f), 1 => new(0.80f, 0.16f, 0.32f), 2 => new(0.45f, 0.80f, 0.45f),
        3 => new(0.96f, 0.62f, 0.66f), 4 => new(0.90f, 0.72f, 0.36f), _ => new(0.62f, 0.08f, 0.14f),
    };

    // ---- each frame, near a camera only --------------------------------------------------------------

    public override void _Process(double delta)
    {
        double now = GameClock.Now;
        _look += delta;
        if (_look >= 0.3)
        {
            _look = 0;
            _awake = IsVisibleInTree() && GetViewport().GetCamera3D() is { } cam && cam.GlobalPosition.DistanceSquaredTo(GlobalPosition) < Awake * Awake;
            if (_awake) LookAbout();
        }
        if (_line.Visible && now > _lineTill) _line.Visible = false;
        if (!_awake) return;
        float dt = (float)delta;
        _x = Mathf.MoveToward(_x, _wantX, dt * 1.1f);
        _yaw = Mathf.LerpAngle(_yaw, _wantYaw, 1f - MathF.Exp(-6f * dt));
        Pose(now);
    }

    /// <summary>
    /// Where along the counter to stand for a guest at <paramref name="x"/>: aside of them, on their left, where neither their own figure nor the menu at
    /// the right of their view hides him; on their right when the counter ends there.
    /// </summary>
    private float AsideOf(float x) => Math.Clamp(x - Aside >= -_span ? x - Aside : x + Aside, -_span, _span);

    /// <summary>Turns to the nearest guest, and steps to them; the same guest on every peer, their places being the replicated ones.</summary>
    private void LookAbout()
    {
        Vector3? near = null;
        float best = Notice * Notice;
        foreach (var n in GetTree().GetNodesInGroup(Players))
        {
            if (n is not Node3D body) continue;
            var p = ToLocal(body.GlobalPosition);
            if (p.Z < 0 || Math.Abs(p.Y) > 1.5f) continue;
            float d = new Vector2(p.X - _x, p.Z - _z).LengthSquared();
            if (d < best) (best, near) = (d, p);
        }
        if (near is { } at)
        {
            if (IsBar && Now != HostMove.Serve) _wantX = AsideOf(at.X);
            _wantYaw = Math.Clamp(MathF.Atan2(at.X - _x, at.Z - _z), -1.0f, 1.0f);
        }
        else _wantYaw = 0;
    }

    private void Pose(double now)
    {
        Standing.CopyTo(_j, 0);
        float t = (float)(now % 3600);
        double k = now - _moveAt;
        var chest = _j[(int)J.Chest];
        // at rest: the barman dries a glass before his chest, the DJ has a hand on each deck, both breathing with it
        float turn = t * 3.2f;
        if (IsBar)
        {
            PatronPoser.Arm(_j, true, chest + new Vector3(-0.05f + 0.025f * MathF.Cos(turn), -0.16f, 0.30f + 0.02f * MathF.Sin(turn)));
            PatronPoser.Arm(_j, false, chest + new Vector3(0.07f, -0.18f, 0.31f));
            PatronPoser.Head(_j, 0.06f, 0.03f * MathF.Sin(t * 0.7f));
        }
        else
        {
            // bent over them a little, the shoulders turned a little to a guest: the hands are laid after, so they stay where they lie
            float beat = Beat?.Invoke() is { } b ? MathF.Exp(-4f * b) : 0.4f * (0.5f + 0.5f * MathF.Sin(t * 1.7f));
            PatronPoser.Lean(_j, Bend);
            PatronPoser.Twist(_j, _yaw * Shoulder);
            PatronPoser.Arm(_j, true, OnPlatter(-1f, 0.03f * MathF.Sin(t * 0.8f)));
            PatronPoser.Arm(_j, false, OnPlatter(1f, 0.03f * MathF.Sin(t * 1.3f)));
            PatronPoser.Head(_j, -0.7f * Bend * Math.Abs(_yaw) + 0.16f * beat, 0.04f * MathF.Sin(t * 0.9f));
            Figure.SetGaze(_yaw * (1f - Shoulder));
        }
        bool held = false;
        switch (Now)
        {
            case HostMove.Greet when k < 1.8:
            {
                // a paw up beside the head, waving
                float up = PatronPoser.Bump(k, 0, 0.3, 1.4, 1.8);
                var hi = _j[(int)J.ShoulderL] + new Vector3(-0.16f + 0.07f * MathF.Sin((float)k * 13f), 0.36f, 0.16f);
                PatronPoser.Arm(_j, true, _j[(int)J.WristL].Lerp(hi, up));
                PatronPoser.Head(_j, 0, 0.12f * up);
                break;
            }
            case HostMove.Serve when k < ServeSeconds:
            {
                // up to the shelf's side and pour, then out over the counter: a bend from the hips, the glass put down and pushed across
                float reach = PatronPoser.Bump(k, 1.1, 1.7, 2.1, ServeSeconds);
                PatronPoser.Lean(_j, 0.30f * reach);
                var pour = _j[(int)J.Chest] + new Vector3(-0.10f, -0.05f + 0.05f * MathF.Sin((float)k * 7f), 0.32f);
                var give = _j[(int)J.ShoulderL] + new Vector3(0.05f, -0.24f, 0.44f);
                PatronPoser.Arm(_j, true, pour.Lerp(give, reach));
                PatronPoser.Head(_j, 0.10f, 0);
                held = k < 1.7;
                break;
            }
            case HostMove.Yes when k < 1.8:
                PatronPoser.Arm(_j, true, _j[(int)J.WristL].Lerp(_j[(int)J.ShoulderL] + new Vector3(-0.10f, 0.42f, 0.14f), PatronPoser.Bump(k, 0, 0.25, 1.4, 1.8)));
                PatronPoser.Head(_j, 0.22f * MathF.Abs(MathF.Sin((float)k * 5f)), 0);
                break;
            case HostMove.No when k < 1.6:
                PatronPoser.Head(_j, 0, 0.20f * MathF.Sin((float)k * 9f) * PatronPoser.Bump(k, 0, 0.2, 1.2, 1.6));
                break;
            default:
                Now = HostMove.Idle;
                break;
        }
        if (Phones != null)
        {
            // his headphones change heads: his right hand takes them there and back, whatever else he says
            HoldAt = _j[(int)J.ShoulderL] + new Vector3(0.08f, 0.02f, 0.47f);
            float hand = Phones.Hand(_j[(int)J.HeadBase] + new Vector3(-0.26f, 0.16f, 0.10f), HoldAt, out var there);
            HoldAt += new Vector3(0, 0, _z + 0.10f);
            if (hand > 0) PatronPoser.Arm(_j, true, OnPlatter(-1f, 0).Lerp(there, hand));
        }
        HumanMeshBuilder.PoseJoints(Figure, _j);
        // the figure is authored looking down its -Z: half a turn round, then toward the guest (the DJ's feet stay)
        var at = new Vector3(_x, 0, _z);
        Figure.Transform = new Transform3D(new Basis(Vector3.Up, (IsBar ? _yaw : 0) + Mathf.Pi), at);
        _line.Position = at + new Vector3(0, 2.3f, 0.1f);
        _glass.Visible = now < _glassTill && (Now != HostMove.Serve || k > 0.5);
        if (!_glass.Visible) return;
        var down = new Vector3(Mathf.Lerp(_x, _glassX, 0.5f), Top, Piece.D / 2 - 0.5f);
        var over = new Vector3(_glassX, Top, Piece.D / 2 - 0.12f);
        if (held)
        {
            var hand = at + new Basis(Vector3.Up, _yaw) * (_j[(int)J.WristL] + new Vector3(0.0f, 0.0f, 0.09f));
            _glass.Position = hand;
        }
        else _glass.Position = down.Lerp(over, Now == HostMove.Serve ? PatronPoser.Bump(k, 1.7, 2.3, 99, 100) : 1f);
    }

    /// <summary>How much nearer his decks the DJ stands than a venue's clerk, who lays no hand on them, m.</summary>
    internal const float Nearer = 0.07f;

    /// <summary>How far the DJ bends over his decks, rad, and the share of a look at a guest his shoulders take; the head takes the rest.</summary>
    private const float Bend = 0.24f, Shoulder = 0.15f;

    /// <summary>The wrist over a platter with the hand lying on it, in the figure's own frame: a little short of its middle, <paramref name="push"/> m along it.</summary>
    private Vector3 OnPlatter(float side, float push) => InteriorNode.PlatterAt(Piece, side) + new Vector3(-0.07f * side, HandOver, -0.10f + push - _z);

    /// <summary>Where the DJ holds his headphones out to a guest, in the piece's frame.</summary>
    internal Vector3 HoldAt { get; private set; }

    /// <summary>How high a wrist is over what its hand lies on, m.</summary>
    private const float HandOver = 0.07f;

    /// <summary>Where the wrist of the figure's own right or left hand is, in the piece's frame (checks).</summary>
    internal Vector3 WristAt(bool right) => new Vector3(_x, 0, _z) + new Basis(Vector3.Up, IsBar ? _yaw : 0) * _j[(int)(right ? J.WristL : J.WristR)];

    /// <summary>How far along his counter a host may stand from its middle, m (checks).</summary>
    internal float Span => _span;

    /// <summary>How far he looks to a side now, rad, positive to his left (checks).</summary>
    internal float LookYaw => _yaw;

    /// <summary>How long handing a drink over takes, s.</summary>
    public const double ServeSeconds = 2.8;
}

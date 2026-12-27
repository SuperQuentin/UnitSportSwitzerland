using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Build;

/// <summary>What the hammer would do right now: build a piece (valid or not, and why), or take one back.</summary>
public readonly record struct BuildAim(
    bool Valid, string Reason, long Structure, Transform3D NewAt, Piece Piece, Transform3D World, bool PickUp, Slot PickSlot,
    int Distance = -1);

/// <summary>
/// The hammer in hand (#274). Every frame it works out the piece the view points at
/// (<see cref="Aim"/>): on the structure looked at or one close by, else a new structure whose first
/// cell sits where you look; a green or red ghost shows it, with a line saying what it costs or why
/// not. Use builds it (the materials leave the pack at once and come back if the server refuses);
/// Aim + Use takes back your own piece. Aim + next item (wheel, D-pad right) picks the piece, build turn
/// (R, D-pad up) turns it, Aim + build turn the
/// material. <see cref="BuildGhost"/> explains the ghost (#2429). Take-back mode (#2434, chosen on the build wheel, or Aim held):
/// no ghost, the piece looked at is outlined (<see cref="TakeBackMarks"/>) and tagged with what comes back and what falls with it. <see cref="TryHit"/> is the weapons' side: a shot that meets a piece first damages it.
/// Docs: <c>docs/notes/build/building.md</c>.
/// </summary>
public partial class BuildTool : Node
{
    /// <summary>The key that picks the piece: the plain wheel with the hammer aimed (#1369: Alt + wheel is the hotbar's), the D-pad on a pad.</summary>
    private static string PieceKey => InputHints.Pad ? InputHints.Label(PlayerInput.NextItem) : "wheel";

    /// <summary>The key that changes the material with Aim held (#2448): R on a keyboard, the D-pad's other side on a pad (D-pad up stays turn and wheel).</summary>
    internal static string MaterialKey => InputHints.Pad ? InputHints.Label(PlayerInput.QuickWheel) : "{build_turn}";

    /// <summary>How far from the body a piece may be built (the server allows a little more).</summary>
    public const float Reach = 6.5f;
    /// <summary>A structure this close (metres from any of its pieces) takes the new piece onto its grid.</summary>
    private const float JoinDistance = 4f;

    private readonly ItemController _items;
    private BuildGhost _ghost = null!;
    private Label _hint = null!;
    private BuildWheel _wheel = null!;
    private TakeBackMarks _marks = null!;
    private bool _takeBack;
    // what the take-back tag says, and what it was last worked out for (structure, its revision, the piece, the answer)
    private (Structure? S, int Rev, Slot Slot, string Why)? _takeFor;
    private string _takeRefusal = "", _takeRefund = "", _takeFalls = "";
    private int _takeFalling;
    private float _takeLift;   // how far the tag rises to clear the pieces that fall (they sit on top of the one taken)
    private (bool Aiming, bool Valid, bool Ghost, string Reason, int Kind, BuildMaterial Mat, InputDevice Device, bool Mode)? _hintFor;
    private int _kind;
    private BuildMaterial _mat = BuildMaterial.Wood;
    private int _turn;
    private bool _busy;
    private ulong _nextMs;
    // what the support check last answered, for the slot, piece and structure (revision) it was asked about (#2429)
    private readonly (Structure? S, int Rev, Piece Piece, string? Why, int Distance)?[] _judged = new (Structure?, int, Piece, string?, int)?[4];
    private int _judgedAt;

    public BuildTool(ItemController items) => _items = items;
    public BuildTool() : this(null!) { }

    public PieceKind Kind => BuildGrid.Kinds[_kind];
    public BuildMaterial Material => _mat;
    /// <summary>Take-back mode (#2434): Use takes the piece looked at back, there is no ghost. Ends when the hammer is put away.</summary>
    public bool TakeBack => _takeBack;
    /// <summary>The outlines of take-back mode (for probes).</summary>
    public TakeBackMarks Marks => _marks;
    /// <summary>The tag's own words in take-back mode: what comes back, and what falls with it (for probes).</summary>
    public (string Refusal, string Refund, string Falls) TakeTag => (_takeRefusal, _takeRefund, _takeFalls);
    /// <summary>How many pieces would fall with the one marked (for probes).</summary>
    public int TakeFalling => _takeFalling;
    /// <summary>How many times the pieces that would fall were worked out (for probes: not while nothing changes).</summary>
    public int FallRuns { get; private set; }
    /// <summary>Quarter turns the piece has been given (for probes).</summary>
    public int Turned => _turn;
    /// <summary>The build wheel (#2414): hold the emote wheel's action with the hammer in hand.</summary>
    public BuildWheel Wheel => _wheel;
    /// <summary>The ghost and what it shows (for probes).</summary>
    public BuildGhost Ghost => _ghost;
    /// <summary>The line at the centre of the screen (for probes).</summary>
    public string Line => _hint.Text;
    /// <summary>The last aim shown (for probes).</summary>
    public BuildAim Last { get; private set; }
    /// <summary>How many times the support was worked out for the ghost (for probes: it must not run while nothing changes).</summary>
    public int SupportRuns { get; private set; }
    /// <summary>Probes: show the ghost even with the pointer free (headless has no captured mouse).</summary>
    public bool AlwaysShow { get; set; }

    public override void _Ready()
    {
        // after the body has placed its camera this frame: a ghost aimed before that trails it by a frame (#3092)
        ProcessPriority = 50;
        _ghost = new BuildGhost();
        AddChild(_ghost);
        var layer = new CanvasLayer { Layer = 4 };
        AddChild(layer);
        _hint = new Label { Visible = false, HorizontalAlignment = HorizontalAlignment.Center };
        _hint.AnchorLeft = 0f; _hint.AnchorRight = 1f; _hint.AnchorTop = 0.58f; _hint.AnchorBottom = 0.58f;
        _hint.AddThemeFontSizeOverride("font_size", 18);
        _hint.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
        _hint.AddThemeConstantOverride("outline_size", 5);
        layer.AddChild(_hint);
        _wheel = new BuildWheel(this, _items) { Name = "BuildWheel" };
        AddChild(_wheel);
        _marks = new TakeBackMarks();
        AddChild(_marks);
    }

    // ---- selection ------------------------------------------------------------------------------

    public void CyclePiece(int step)
    {
        _kind = Array.IndexOf(BuildGrid.Kinds, BuildWheelLogic.StepKind(Kind, step));   // round the wheel's ring
        _turn = 0;   // the turn is for the piece in hand: another piece starts as the place gives it
        if (!BuildGrid.Allowed(Kind, _mat)) _mat = BuildMaterial.Wood;
    }

    public void CycleMaterial()
    {
        do _mat = (BuildMaterial)(((int)_mat + 1) % BuildGrid.Materials.Length);
        while (!BuildGrid.Allowed(Kind, _mat));
    }

    /// <summary>Turns the piece; false (and nothing turns) in take-back mode, where there is no piece to turn.</summary>
    public bool Turn(int by = 1)
    {
        if (_takeBack) return false;
        _turn = (_turn + by) & 3;
        return true;
    }

    /// <summary>Whether a turn changes where or how the piece stands (a floor and a pillar ignore it).</summary>
    public bool TurnShows => Kind is not (PieceKind.Floor or PieceKind.Pillar);

    /// <summary>The build wheel's pick (#2414): the piece and material, the turn kept.</summary>
    public void Pick(PieceKind kind, BuildMaterial material, bool takeBack = false)
    {
        if (kind != Kind) _turn = 0;
        _kind = Array.IndexOf(BuildGrid.Kinds, kind);
        _mat = material;
        SetTakeBack(takeBack);
    }

    /// <summary>Turns take-back mode (#2434) on or off. The piece and material in hand are kept either way.</summary>
    public void SetTakeBack(bool on)
    {
        if (_takeBack == on) return;
        _takeBack = on;
        _takeFor = null;
        _hintFor = null;
        if (!on) { _marks.Clear(); _ghost.Hide(); }
    }

    /// <summary>For probes: picks a piece and material outright.</summary>
    public void Select(PieceKind kind, BuildMaterial material, int turn = 0)
    {
        _kind = Array.IndexOf(BuildGrid.Kinds, kind);
        _mat = material;
        _turn = turn & 3;
    }

    // ---- aiming ---------------------------------------------------------------------------------

    private static System.Numerics.Vector3 Num(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>One try at a slot: the piece there, where it would stand, why not (null if it can be built), the grid it was judged on.</summary>
    private readonly record struct Aimed(Piece Piece, Transform3D World, Transform3D NewAt, string? Why, Slot Slot,
        IReadOnlyCollection<Piece> Grid, Vector3 Q, Vector3 View, int Distance, float Yaw, int Facing);

    // ---- holding still (#3092) ------------------------------------------------------------------

    /// <summary>What the ghost holds on to: the same slot on the same structure, or the same new structure.</summary>
    private readonly record struct Held(long Structure, Slot Slot, int Dir, Transform3D NewAt)
    {
        public bool Is(in BuildAim a) => a.World != default && a.Structure == Structure && a.Piece.Slot == Slot && a.Piece.Dir == Dir
            && a.NewAt.Origin.DistanceTo(NewAt.Origin) < 0.05f && a.NewAt.Basis.IsEqualApprox(NewAt.Basis);
    }

    /// <summary>The aim must be this far (radians) past a border before the ghost leaves the held slot.</summary>
    private const float Margin = 0.022f;
    // the diagonals too: at a lattice corner both borders are crossed at once
    private static readonly Vector2[] Nudges = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1), new(1, 1), new(-1, 1), new(1, -1), new(-1, -1) };

    private Held? _held;
    private float? _heldYaw;
    private int? _heldFacing;
    // what the hold, and the ghost shown, were worked out for
    private (int Kind, BuildMaterial Mat, int Turn, int Rev, GlobalPos Origin) _heldFor, _shownFor;
    private readonly PhysicsRayQueryParameters3D _ray = new();
    private FootPlayer? _rayOf;
    // what Step was last given, for _Process
    private FootPlayer? _player;
    private bool _aiming;

    private (int, BuildMaterial, int, int, GlobalPos) Context() =>
        (_kind, _mat, _turn, Structures.Instance?.Revision ?? 0, Structures.Instance?.Origin.ToGlobal(Vector3.Zero) ?? default);

    private void Release()
    {
        _held = null;
        _heldYaw = null;
        _heldFacing = null;
    }

    private enum Rule { Gap, Level, Back }

    /// <summary>
    /// What the hammer aims at. A build aim holds on to its slot (#3092): one that differs is taken only when no ray
    /// a little to the side, above or below still gives the held one, so a border never flickers and a quick turn
    /// does not lag. A held slot that became no good is left at once.
    /// </summary>
    public BuildAim Aim(FootPlayer player, bool pickUp)
    {
        var camera = player.Camera;
        var from = camera.GlobalPosition;
        var fwd = -camera.GlobalTransform.Basis.Z;
        if (pickUp) return Evaluate(player, from, fwd, true, out _, out _);

        var context = Context();
        if (context != _heldFor) { _heldFor = context; Release(); }
        var aim = Evaluate(player, from, fwd, false, out float yaw, out int facing);
        if (_held is { } held && !held.Is(aim))
        {
            var right = camera.GlobalTransform.Basis.X;
            var up = camera.GlobalTransform.Basis.Y;
            foreach (var n in Nudges)
            {
                var near = Evaluate(player, from, (fwd + (right * n.X + up * n.Y) * Margin).Normalized(), false, out float ny, out int nf);
                if (held.Is(near) && (near.Valid || !aim.Valid)) { (aim, yaw, facing) = (near, ny, nf); break; }
            }
        }
        _held = aim.World != default ? new Held(aim.Structure, aim.Piece.Slot, aim.Piece.Dir, aim.NewAt) : null;
        if (aim.World != default)
        {
            _heldFacing = facing >= 0 ? facing : null;
            _heldYaw = aim.Structure == 0 ? yaw : null;
        }
        return aim;
    }

    /// <summary>The aim of one ray, with the held yaw and facing as they stand (it changes neither).</summary>
    private BuildAim Evaluate(FootPlayer player, Vector3 from, Vector3 fwd, bool pickUp, out float yaw, out int facing)
    {
        yaw = 0f;
        facing = -1;
        var structures = Structures.Instance;
        float reach = Reach + from.DistanceTo(player.GlobalPosition + Vector3.Up * 1.6f);
        if (_rayOf != player) { _rayOf = player; _ray.Exclude = new Godot.Collections.Array<Rid> { player.GetRid() }; }
        _ray.From = from;
        _ray.To = from + fwd * reach;
        var hit = player.GetWorld3D().DirectSpaceState.IntersectRay(_ray);
        var hitNode = hit.Count > 0 ? hit["collider"].AsGodotObject() as Node : null;
        var onPiece = Structures.PieceOf(hitNode);
        BuildAim Fail(string why) => new(false, why, 0, default, default, default, false, default, -1);

        if (structures == null) return Fail("");
        if (pickUp)
        {
            // the server's own rules (Structures.ServeRemove): yours, within reach; the piece is returned either way, to be outlined
            if (onPiece is not { } op || !structures.All.TryGetValue(op.Structure, out var os) || !os.Pieces.TryGetValue(op.Slot, out var placed))
                return Fail("Aim at a piece you built to take it back.");
            string? no = TakeBackLogic.Refusal(TakeBackLogic.Mine(placed.Owner, structures.MyName),
                structures.Centre(os, placed.Piece).DistanceTo(player.GlobalPosition) <= Structures.Reach);
            return new BuildAim(no == null, no ?? "", op.Structure, default, placed.Piece, default, true, op.Slot);
        }

        if (InteriorManagerOpen()) return Fail("Not indoors.");
        bool nothing = hit.Count == 0;
        float length = nothing ? reach : from.DistanceTo(hit["position"].AsVector3());
        var point = nothing ? from + fwd * reach : hit["position"].AsVector3();
        point -= fwd * 0.05f;   // just on this side of the surface looked at

        // which grid: the piece looked at, else a structure close by, else a new one here
        Structure? s = onPiece is { } on && structures.All.TryGetValue(on.Structure, out var sOn) ? sOn : null;
        if (s == null)
        {
            float best = JoinDistance;
            foreach (var cand in structures.All.Values)
                foreach (var p in cand.Pieces.Values)
                {
                    float d = structures.Centre(cand, p.Piece).DistanceTo(point);
                    if (d < best) { best = d; s = cand; }
                }
        }

        // standing on a floor, a piece that is no floor is offered on that storey, not on whatever lies below (#3092)
        if (onPiece == null && OnStoodStorey(structures, player, from, fwd) is var (stood, spot))
            (s, point, nothing) = (stood, spot, false);

        // The slot at the ray's end is often not the one meant (#2398): a structure holds a floor out over
        // an edge or through a gap, so floors chain in the air. Pieces that already give a valid slot keep it.
        bool floor = BuildGrid.ClassOf(Kind) == SlotClass.Floor;
        (SlotPick Pick, Structure S)? alt = floor ? BestPick(structures, player, from, fwd, length, Rule.Gap) : null;
        if (alt == null && floor && nothing) alt = BestPick(structures, player, from, fwd, length, Rule.Level);
        (SlotPick Pick, Structure S)? weak = null;   // only touches (the span's end): kept for the reason it gives
        if (alt is { Pick.Held: false }) (alt, weak) = (null, alt);
        if (alt == null && s == null && nothing)
        {
            alt = floor ? weak : BestPick(structures, player, from, fwd, length, Rule.Back);
            if (alt == null) return Fail("Look at the ground, or at something you built.");
        }

        var tried = Try(structures, player, alt?.S ?? s, point, fwd, alt?.Pick);
        if (alt == null && s != null)
        {
            // as aimed it is no good: the next floor on from the last one, or the slot the structure holds out along the view
            if (floor && tried.Grid.Any(p => p.Slot == tried.Slot))
                alt = BuildPick.Beyond(tried.Grid, tried.Slot.Y, Num(tried.Q), Num(tried.View), _mat) is { } next ? (next, s) : null;
            else if (floor && tried.Why != null) alt = weak;
            else if (!floor && nothing && tried.Why != null) alt = BestPick(structures, player, from, fwd, length, Rule.Back);
            if (alt != null) tried = Try(structures, player, alt.Value.S, point, fwd, alt.Value.Pick);
        }

        (yaw, facing) = (tried.Yaw, tried.Facing);
        string reason = tried.Why ?? Missing();
        var sId = alt?.S ?? s;
        return new BuildAim(reason.Length == 0, reason, sId?.Id ?? 0, tried.NewAt, tried.Piece, tried.World, false, default, tried.Distance);
    }

    /// <summary>The structure stood on and the spot meant on the storey stood on (<see cref="BuildPick.OnStorey"/>), or null.</summary>
    private (Structure, Vector3)? OnStoodStorey(Structures structures, FootPlayer player, Vector3 from, Vector3 fwd)
    {
        foreach (var s in structures.All.Values)
        {
            var frame = s.WorldTransform(structures.Origin);
            var local = frame.AffineInverse();
            var feet = Num(local * player.GlobalPosition);
            if (BuildPick.Standing(s.Grid, feet) is not { } level) continue;
            var sight = new Sight(Num(local * from), Num(local.Basis * fwd), Reach);
            return BuildPick.OnStorey(s.Grid, sight, feet, level, Reach, Kind, _mat) is { } p
                ? (s, frame * new Vector3(p.X, p.Y, p.Z)) : null;
        }
        return null;
    }

    /// <summary>Aims at the slot the spot <paramref name="point"/> gives on <paramref name="s"/> (null: a new structure there), or at <paramref name="forced"/>.</summary>
    private Aimed Try(Structures structures, FootPlayer player, Structure? s, Vector3 point, Vector3 fwd, SlotPick? forced)
    {
        const float S = BuildGrid.Cell;
        Transform3D frame, newAt = default;
        Vector3 q;
        float yaw = 0f;
        var cls = BuildGrid.ClassOf(Kind);
        if (s != null)
        {
            frame = s.WorldTransform(structures.Origin);
            q = frame.AffineInverse() * point;
        }
        else
        {
            // a new grid (#3092): the spot on a lattice at the ground's height there, turned in steps to face the
            // player; the first cell in front, centred on the spot (an edge piece on it)
            bool edge = cls == SlotClass.Edge;
            var spot = NewSpot(structures, point);
            var line = (spot - player.GlobalPosition) with { Y = 0 };
            if (line.Length() < BuildAimLogic.Near) line = fwd with { Y = 0 };
            // a basis turned by yaw looks along -Z at (-sin, -cos): the other way round from a heading
            yaw = BuildAimLogic.SnapAngle(Mathf.Atan2(-line.X, -line.Z), BuildAimLogic.YawStep, _heldYaw, BuildAimLogic.YawMargin);
            var basis = new Basis(Vector3.Up, yaw);
            var corner = spot - basis * new Vector3(S / 2, 0, edge ? 0 : S / 2);
            frame = newAt = new Transform3D(basis, corner);
            q = new Vector3(S / 2, 0, edge ? 0.001f : S / 2);
        }
        var view = frame.Basis.Inverse() * fwd;
        var grid = s?.Grid ?? Array.Empty<Piece>();
        var slot = BuildPick.SlotAt(Kind, _turn, Num(q), Num(view), out int dir);
        if (forced is { } f) (slot, dir) = (f.Slot, f.Dir);

        // which way it faces, from where the player stands; the turn is on top (#3092)
        int facing = -1;
        var body = frame.AffineInverse() * player.GlobalPosition;
        var look = new System.Numerics.Vector2(view.X, view.Z);
        if (cls == SlotClass.Volume)
        {
            var to = new System.Numerics.Vector2((slot.X + 0.5f) * S - body.X, (slot.Z + 0.5f) * S - body.Z);
            facing = BuildAimLogic.Facing(to, look, _heldFacing);
            dir = (facing + _turn) & 3;
        }
        else if (cls == SlotClass.Edge && forced == null)
        {
            int cx = Mathf.FloorToInt(q.X / S), cz = Mathf.FloorToInt(q.Z / S), level = slot.Y;
            var to = new System.Numerics.Vector2((cx + 0.5f) * S - body.X, (cz + 0.5f) * S - body.Z);
            bool inside = Mathf.FloorToInt(body.X / S) == cx && Mathf.FloorToInt(body.Z / S) == cz;
            int side = BuildAimLogic.EdgeSide(q.X - cx * S, q.Z - cz * S, inside, to, look, _heldFacing, out facing);
            slot = Slot.Edge(cx, level, cz, side + _turn);
            // the middle of a cell, not turned: the far edge when the near one cannot take it
            if (facing >= 0 && _turn == 0 && Judge(s, grid, new Piece(slot, Kind, 0, _mat, false), out _) != null)
            {
                var other = Slot.Edge(cx, level, cz, side + 2);
                if (Judge(s, grid, new Piece(other, Kind, 0, _mat, false), out _) == null) slot = other;
            }
        }

        var piece = new Piece(slot, Kind, dir, _mat, false);
        var world = frame * Structures.LocalTransform(piece);
        var (grounded, groundWhy) = Ground(structures, world, Kind);
        piece = piece with { Grounded = grounded };
        int distance = -1;
        string? why = groundWhy
            ?? (world.Origin.DistanceTo(player.GlobalPosition) > Reach + BuildGrid.Cell ? "Too far away." : null)
            ?? Judge(s, grid, piece, out distance);
        return new Aimed(piece, world, newAt, why, slot, grid, q, view, distance, yaw, facing);
    }

    /// <summary>
    /// Where a new structure stands: the aimed point on a fixed lattice, at the ground's height there; aimed well
    /// above or below the ground (at a thing), at the point's own height, in small steps.
    /// </summary>
    private static Vector3 NewSpot(Structures structures, Vector3 point)
    {
        var spot = new Vector3(BuildAimLogic.Snap(point.X, BuildAimLogic.Lattice), point.Y, BuildAimLogic.Snap(point.Z, BuildAimLogic.Lattice));
        if (structures.GroundAt is { } ground && ground(point) is { } under && Mathf.Abs(point.Y - under) < 0.35f && ground(spot) is { } h)
            return spot with { Y = h + 0.02f };
        return spot with { Y = BuildAimLogic.Snap(point.Y, 0.3f) };
    }

    /// <summary>
    /// <see cref="BuildGrid.Check"/>, kept while the piece and the structure (its revision, so any piece added or taken
    /// counts) are the same: the aim asks every frame and a support search is a flood fill over the whole structure.
    /// </summary>
    private string? Judge(Structure? s, IReadOnlyCollection<Piece> grid, Piece piece, out int distance)
    {
        // a few answers, not one: a frame asks about two slots when the first is no good
        int rev = s?.Rev ?? 0;
        foreach (var j in _judged)
            if (j is { } k && k.S == s && k.Rev == rev && k.Piece == piece) { distance = k.Distance; return k.Why; }
        SupportRuns++;
        var why = BuildGrid.Check(grid, piece, out distance);
        _judged[_judgedAt] = (s, rev, piece, why, distance);
        _judgedAt = (_judgedAt + 1) % _judged.Length;
        return why;
    }

    /// <summary>The best <paramref name="rule"/> pick among the structures near enough to matter, with its structure.</summary>
    private (SlotPick, Structure)? BestPick(Structures structures, FootPlayer player, Vector3 from, Vector3 fwd, float length, Rule rule)
    {
        (SlotPick, Structure)? best = null;
        foreach (var cand in structures.All.Values)
        {
            var frame = cand.WorldTransform(structures.Origin);
            if (frame.Origin.DistanceTo(from) > 200f) continue;   // a structure reaches 115 m from its corner at most
            var inv = frame.AffineInverse();
            var eye = inv * from;
            bool close = false;   // no piece within the ray's reach: skip the grid (a list per frame)
            foreach (var k in cand.Pieces.Keys)
                if (new Vector3((k.X + 0.5f) * BuildGrid.Cell, (k.Y + 0.5f) * BuildGrid.Storey, (k.Z + 0.5f) * BuildGrid.Cell).DistanceTo(eye)
                    < length + JoinDistance + 2 * BuildGrid.Cell) { close = true; break; }
            if (!close) continue;
            var sight = new Sight(Num(eye), Num(inv.Basis * fwd), length);
            var grid = cand.Grid;
            var pick = rule switch
            {
                Rule.Gap => BuildPick.Gap(grid, sight, _mat, JoinDistance),
                Rule.Level => BuildPick.Level(grid, sight, Mathf.FloorToInt(((inv * player.GlobalPosition).Y + 0.3f) / BuildGrid.Storey), Reach, _mat),
                _ => BuildPick.Back(grid, sight, Kind, _mat, _turn),
            };
            if (pick is { } p && (best is not { } b || (p.Held, p.Score).CompareTo((b.Item1.Held, b.Item1.Score)) > 0)) best = (p, cand);
        }
        return best;
    }

    private static bool InteriorManagerOpen() => Interiors.InteriorManager.Instance?.Current != null;

    /// <summary>
    /// Whether a piece stands on the terrain: its foot no more than a storey above the highest ground
    /// under it (lower down another storey would fit), not buried, and its legs no longer than
    /// <see cref="BuildGrid.StiltMax"/>. Null reason when fine; a reason when it goes into the ground.
    /// </summary>
    private static (bool Grounded, string? Why) Ground(Structures structures, Transform3D world, PieceKind kind)
    {
        var feet = StructureMeshes.Feet(kind);
        if (feet.Length == 0 || structures.GroundAt == null) return (false, null);
        float gMin = float.MaxValue, gMax = float.MinValue;
        foreach (var f in feet)
        {
            var at = world * f;
            if (structures.GroundAt(at) is not { } h) return (false, null);
            gMin = Mathf.Min(gMin, at.Y - h);
            gMax = Mathf.Max(gMax, at.Y - h);
        }
        if (gMin < -1.2f) return (false, "Into the ground: aim higher.");
        return (gMin < BuildGrid.Storey - 0.3f && gMax <= BuildGrid.StiltMax, null);
    }

    private string? Missing()
    {
        var inv = _items.Inventory;
        foreach (var (id, n) in BuildGrid.Cost(Kind, _mat))
            if (inv.CountPlain(id) < n) return $"Needs {n} {ItemDefs.Get(id)?.Name} (you have {inv.CountPlain(id)}).";
        return "";
    }

    private string CostText() => string.Join(" + ", BuildGrid.Cost(Kind, _mat).Select(c => $"{c.Count} {ItemDefs.Get(c.Id)?.Name}"));

    // ---- every frame ----------------------------------------------------------------------------

    /// <summary>Called every frame by the item controller; a null player or no hammer in hand hides everything.</summary>
    public void Step(FootPlayer? player, bool active, bool aiming)
    {
        _player = null;
        if (player == null || !active || (MouseCapture.Mode != Input.MouseModeEnum.Captured && !AlwaysShow))
        {
            Release();
            _ghost.Hide();
            _marks.Clear();
            _takeFor = null;
            _hint.Visible = false;
            _hintFor = null;
            Last = default;
            return;
        }
        (_player, _aiming) = (player, aiming);   // aimed in _Process, after the camera
    }

    public override void _Process(double delta)
    {
        if (_player is not { } player || !IsInstanceValid(player) || !player.IsInsideTree()) return;
        bool aiming = _aiming;
        // taking back (the mode, or Aim held): the piece looked at is outlined, there is no ghost
        var aim = Aim(player, pickUp: _takeBack || aiming);
        Last = aim;
        _shownFor = Context();
        if (aim.PickUp) ShowTake(player, aim);
        else
        {
            _marks.Clear();
            _takeFor = null;   // looked away: the marks are drawn again when it comes back
            ShowGhost(player, aim, aiming);
        }
        // the line is built again only when one of its inputs changed, not every frame
        var key = (aiming, aim.Valid, aim.World != default, aim.Reason, _kind, _mat, PlayerInput.HintDevice, _takeBack);
        if (_hintFor != key)
        {
            _hintFor = key;
            _hint.Text = HintText(aim, aiming);
        }
        _hint.Visible = _hint.Text.Length > 0;
    }

    private void ShowGhost(FootPlayer player, BuildAim aim, bool aiming)
    {
        if (aim.World == default) _ghost.Hide();
        else
        {
            var structures = Structures.Instance;
            var frame = aim.Structure != 0 && structures != null && structures.All.TryGetValue(aim.Structure, out var s)
                ? s.WorldTransform(structures.Origin) : aim.NewAt;
            _ghost.Show(new GhostView(Kind, _mat, aim.World, frame, aim.Piece.Slot, aim.Valid ? "" : aim.Reason, aim.Distance, !aiming),
                player.Camera);
        }
    }

    /// <summary>
    /// Outlines the piece looked at and says what taking it back does (#2434). Worked out again only when the structure (its
    /// revision), the piece or the answer changed, never every frame: what would fall is a support search over the structure.
    /// </summary>
    private void ShowTake(FootPlayer player, BuildAim aim)
    {
        var structures = Structures.Instance;
        if (structures == null || !structures.All.TryGetValue(aim.Structure, out var s) || !s.Pieces.TryGetValue(aim.PickSlot, out var placed))
        {
            _marks.Clear();
            _ghost.Hide();
            _takeFor = null;
            return;
        }
        var key = (s, s.Rev, aim.PickSlot, aim.Reason);
        if (_takeFor != key)
        {
            _takeFor = key;
            var piece = placed.Piece;
            bool refused = !aim.Valid;
            _takeRefusal = aim.Reason;
            _takeRefund = refused ? "" : TakeBackLogic.RefundText(piece.Kind, piece.Material, BuildWheel.NameOf);
            // nothing falls when it cannot be taken; otherwise the pieces it alone held up (BuildGrid's own search)
            var falling = refused ? null : TakeBackLogic.Falling(s.Grid, aim.PickSlot);
            if (falling != null) FallRuns++;
            _takeFalling = falling?.Count ?? 0;
            _takeFalls = TakeBackLogic.FallText(_takeFalling, s.Match, Mathf.RoundToInt(Structures.RubbleShare * 100f));
            var local = Structures.LocalTransform(piece);
            _marks.Set(0, piece.Kind, piece.Material, refused ? MarkLook.Refused : MarkLook.Target, local);
            int n = 1;
            float top = local.Origin.Y + BuildGhost.TagTop(piece.Kind);
            if (falling != null)
                foreach (var f in falling)
                {
                    var fl = Structures.LocalTransform(f);
                    top = Mathf.Max(top, fl.Origin.Y + BuildGhost.TagTop(f.Kind));   // above the highest of them
                    if (n >= TakeBackMarks.Max) continue;
                    _marks.Set(n++, f.Kind, f.Material, MarkLook.Falling, fl);
                }
            _takeLift = top - (local.Origin.Y + BuildGhost.TagTop(piece.Kind));
            _marks.Count(n);
        }
        var frame = s.WorldTransform(structures.Origin);
        _marks.Place(frame);
        _ghost.ShowTakeBack(frame * Structures.LocalTransform(placed.Piece), placed.Piece.Kind, _takeLift, _takeRefusal, _takeRefund, _takeFalls, player.Camera);
    }

    /// <summary>The centre line: the piece, what it costs or why not, and the keys (the build wheel is the way to pick).</summary>
    private string HintText(BuildAim aim, bool aiming)
    {
        string wheelKey = InputHints.Pad ? "hold {emote_wheel}" : "{emote_wheel}";
        if (aiming && !_takeBack && aim.PickUp)
            return "Taking back (Aim held)\n" + InputHints.Format((aim.Valid ? "{use_item}: take back the piece outlined" : "this piece cannot be taken back")
                + " · " + PieceKey + ": piece · " + MaterialKey + ": material");
        if (_takeBack)
            return "TAKE BACK MODE\n" + InputHints.Format((aim.Valid ? "{use_item}: take back the piece outlined"
                : aim.Structure == 0 ? "look at a piece you built" : "this piece cannot be taken back") + $" · {(InputHints.Pad ? wheelKey : "{interact_mount}")}: pick a material to build again");
        if (aiming && aim.Structure == 0) return "Taking back (Aim held)\n" + aim.Reason;
        string what = $"{BuildGrid.Name(Kind)} · {BuildGrid.Spec(_mat).Name}";
        string reason = BuildGhostLogic.CentreReason(aim.World != default, aim.Reason);
        if (aim.World == default) return $"{what}\n{reason}";
        // on a keyboard and mouse the wheel turns too, and E (with nothing to act on) or the middle button holds the build wheel open (#3092)
        string keys = InputHints.Pad ? "{build_turn}: turn · hold {emote_wheel}: wheel" : "scroll / {build_turn}: turn · {interact_mount}: pieces";
        return $"{what} — {CostText()}\n" + InputHints.Format("{use_item}: build · " + keys);   // the reason is on the ghost
    }

    // ---- using it -------------------------------------------------------------------------------

    /// <summary>Use (or Aim + Use: take back). The materials leave the pack now and come back on a refusal.</summary>
    public void Use(FootPlayer player, bool aiming)
    {
        if (_busy || Time.GetTicksMsec() < _nextMs || Structures.Instance is not { } structures) return;
        _nextMs = Time.GetTicksMsec() + 250;
        // what Use builds is what the ghost shows: the aim drawn last, unless the piece or a structure changed since
        bool pickUp = aiming || _takeBack;
        var aim = !pickUp && Last.World != default && !Last.PickUp && _shownFor == Context() ? Last : Aim(player, pickUp);
        if (!aim.Valid)
        {
            if (aim.Reason.Length > 0) _items.Toast(aim.Reason);
            return;
        }

        var inv = _items.Inventory;
        if (aim.PickUp)
        {
            if (!structures.All.TryGetValue(aim.Structure, out var s) || !s.Pieces.TryGetValue(aim.PickSlot, out var p)) return;
            var refund = BuildGrid.Cost(p.Piece.Kind, p.Piece.Material).ToList();
            _busy = true;
            structures.RequestRemove(aim.Structure, aim.PickSlot, refused =>
            {
                _busy = false;
                if (refused != null)
                {
                    _items.Toast($"Cannot take it: {refused}");
                    return;
                }
                foreach (var (id, n) in refund) _items.Give(new ItemStack(id, n));
            });
            return;
        }

        var cost = BuildGrid.Cost(aim.Piece.Kind, aim.Piece.Material).ToList();
        using (inv.Batch())
            foreach (var (id, n) in cost) inv.TakePlain(id, n);
        _busy = true;
        Kick(player);
        structures.RequestBuild(aim.Structure, aim.NewAt, aim.Piece, refused =>
        {
            _busy = false;
            if (refused == null) return;
            foreach (var (id, n) in cost) _items.Give(new ItemStack(id, n));
            _items.Toast($"Cannot build it: {refused}");
        });
    }

    private static void Kick(FootPlayer player)
    {
        if (player.GetNodeOrNull<HeldItemVisual>("HeldItem") is { } v) v.Kick = 1f;
    }

    /// <summary>
    /// A shot or a stab from <paramref name="eye"/> along <paramref name="aim"/>: if the first thing
    /// it meets within the weapon's range is a piece, the piece takes the damage (sent to the
    /// server). A shotgun's pellets mostly land on a wall that close, so most of them count.
    /// </summary>
    public static bool TryHit(FootPlayer shooter, Vector3 eye, Vector3 aim, WeaponDef weapon)
    {
        if (Structures.Instance is not { } structures) return false;
        var query = PhysicsRayQueryParameters3D.Create(eye, eye + aim.Normalized() * weapon.Range, uint.MaxValue,
            new Godot.Collections.Array<Rid> { shooter.GetRid() });
        var hit = shooter.GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count == 0 || Structures.PieceOf(hit["collider"].AsGodotObject() as Node) is not { } piece) return false;
        float t = eye.DistanceTo(hit["position"].AsVector3());
        float damage = Mathf.Min(weapon.DamageAt(t) * weapon.Pellets * (weapon.Pellets > 1 ? 0.8f : 1f), weapon.MaxHit);
        structures.SendHit(piece.Structure, piece.Slot, damage, weapon.Id);
        return true;
    }
}

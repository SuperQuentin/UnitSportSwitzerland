using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Build;

/// <summary>What the hammer would do right now: build a piece (valid or not, and why), or take one back.</summary>
public readonly record struct BuildAim(
    bool Valid, string Reason, long Structure, Transform3D NewAt, Piece Piece, Transform3D World, bool PickUp, Slot PickSlot);

/// <summary>
/// The hammer in hand (#274). Every frame it works out the piece the view points at
/// (<see cref="Aim"/>): on the structure looked at or one close by, else a new structure whose first
/// cell sits where you look; a green or red ghost shows it, with a line saying what it costs or why
/// not. Use builds it (the materials leave the pack at once and come back if the server refuses);
/// Aim + Use takes back your own piece. Aim + next item (wheel, D-pad right) picks the piece, build turn
/// (R, D-pad up) turns it, Aim + build turn the
/// material. <see cref="TryHit"/> is the weapons' side: a shot that meets a piece first damages it.
/// Docs: <c>docs/notes/build/building.md</c>.
/// </summary>
public partial class BuildTool : Node
{
    /// <summary>The key that picks the piece: the plain wheel with the hammer aimed (#1369: Alt + wheel is the hotbar's), the D-pad on a pad.</summary>
    private static string PieceKey => InputHints.Pad ? InputHints.Label(PlayerInput.NextItem) : "wheel";

    /// <summary>How far from the body a piece may be built (the server allows a little more).</summary>
    public const float Reach = 6.5f;
    /// <summary>A structure this close (metres from any of its pieces) takes the new piece onto its grid.</summary>
    private const float JoinDistance = 4f;

    private readonly ItemController _items;
    private MeshInstance3D _ghost = null!;
    private StandardMaterial3D _material = null!;
    private Label _hint = null!;
    private BuildWheel _wheel = null!;
    private (bool Aiming, bool Valid, bool Ghost, string Reason, int Kind, BuildMaterial Mat, InputDevice Device)? _hintFor;
    private int _kind;
    private BuildMaterial _mat = BuildMaterial.Wood;
    private int _turn;
    private bool _busy;
    private double _nextAt;   // game time, not wall time: a fast check (--fixed-fps) must not outrun the cooldown

    public BuildTool(ItemController items) => _items = items;
    public BuildTool() : this(null!) { }

    public PieceKind Kind => BuildGrid.Kinds[_kind];
    public BuildMaterial Material => _mat;
    /// <summary>Quarter turns the piece has been given (for probes).</summary>
    public int Turned => _turn;
    /// <summary>The build wheel (#2414): hold the emote wheel's action with the hammer in hand.</summary>
    public BuildWheel Wheel => _wheel;
    /// <summary>The last aim shown (for probes).</summary>
    public BuildAim Last { get; private set; }
    /// <summary>Probes: show the ghost even with the pointer free (headless has no captured mouse).</summary>
    public bool AlwaysShow { get; set; }

    public override void _Ready()
    {
        _material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            AlbedoColor = new Color(0.3f, 1f, 0.4f, 0.35f),
        };
        _ghost = new MeshInstance3D
        {
            Name = "BuildGhost", MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            TopLevel = true, Visible = false,
        };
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
    }

    // ---- selection ------------------------------------------------------------------------------

    public void CyclePiece(int step)
    {
        _kind = (_kind + step + BuildGrid.Kinds.Length) % BuildGrid.Kinds.Length;
        if (!BuildGrid.Allowed(Kind, _mat)) _mat = BuildMaterial.Wood;
    }

    public void CycleMaterial()
    {
        do _mat = (BuildMaterial)(((int)_mat + 1) % BuildGrid.Materials.Length);
        while (!BuildGrid.Allowed(Kind, _mat));
    }

    public void Turn() => _turn = (_turn + 1) & 3;

    /// <summary>The build wheel's pick (#2414): the piece and material, the turn kept.</summary>
    public void Pick(PieceKind kind, BuildMaterial material)
    {
        _kind = Array.IndexOf(BuildGrid.Kinds, kind);
        _mat = material;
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
        IReadOnlyCollection<Piece> Grid, Vector3 Q, Vector3 View);

    private enum Rule { Gap, Level, Back }

    public BuildAim Aim(FootPlayer player, bool pickUp)
    {
        var structures = Structures.Instance;
        var camera = player.Camera;
        var from = camera.GlobalPosition;
        var fwd = -camera.GlobalTransform.Basis.Z;
        float reach = Reach + from.DistanceTo(player.GlobalPosition + Vector3.Up * 1.6f);
        var query = PhysicsRayQueryParameters3D.Create(from, from + fwd * reach, uint.MaxValue, new Godot.Collections.Array<Rid> { player.GetRid() });
        var hit = player.GetWorld3D().DirectSpaceState.IntersectRay(query);
        var hitNode = hit.Count > 0 ? hit["collider"].AsGodotObject() as Node : null;
        var onPiece = Structures.PieceOf(hitNode);
        BuildAim Fail(string why) => new(false, why, 0, default, default, default, false, default);

        if (structures == null) return Fail("");
        if (pickUp)
            return onPiece is { } op && structures.All.ContainsKey(op.Structure)
                ? new BuildAim(true, "", op.Structure, default, default, default, true, op.Slot)
                : Fail("Aim at a piece you built to take it back.");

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

        string reason = tried.Why ?? Missing();
        var sId = alt?.S ?? s;
        return new BuildAim(reason.Length == 0, reason, sId?.Id ?? 0, tried.NewAt, tried.Piece, tried.World, false, default);
    }

    /// <summary>Aims at the slot the spot <paramref name="point"/> gives on <paramref name="s"/> (null: a new structure there), or at <paramref name="forced"/>.</summary>
    private Aimed Try(Structures structures, FootPlayer player, Structure? s, Vector3 point, Vector3 fwd, SlotPick? forced)
    {
        const float S = BuildGrid.Cell;
        Transform3D frame, newAt = default;
        if (s != null) frame = s.WorldTransform(structures.Origin);
        else
        {
            // a new grid squared to the view: the first cell in front, centred on the spot (an edge piece on it)
            var flat = (fwd with { Y = 0 }).Normalized();
            float yaw = Mathf.Atan2(-flat.X, -flat.Z);
            var basis = new Basis(Vector3.Up, yaw);
            bool edge = BuildGrid.ClassOf(Kind) == SlotClass.Edge;
            var corner = point - basis * new Vector3(S / 2, 0, edge ? 0 : S / 2);
            frame = newAt = new Transform3D(basis, corner);
        }
        var q = frame.AffineInverse() * point;
        var view = frame.Basis.Inverse() * fwd;
        var slot = BuildPick.SlotAt(Kind, _turn, Num(q), Num(view), out int dir);
        if (forced is { } f) (slot, dir) = (f.Slot, f.Dir);

        var grid = s?.Grid ?? Array.Empty<Piece>();
        var piece = new Piece(slot, Kind, dir, _mat, false);
        var world = frame * Structures.LocalTransform(piece);
        var (grounded, groundWhy) = Ground(structures, world, Kind);
        piece = piece with { Grounded = grounded };
        string? why = groundWhy
            ?? (world.Origin.DistanceTo(player.GlobalPosition) > Reach + BuildGrid.Cell ? "Too far away." : null)
            ?? BuildGrid.CannotPlace(grid, piece);
        return new Aimed(piece, world, newAt, why, slot, grid, q, view);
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
        if (player == null || !active || (MouseCapture.Mode != Input.MouseModeEnum.Captured && !AlwaysShow))
        {
            _ghost.Visible = false;
            _hint.Visible = false;
            _hintFor = null;
            Last = default;
            return;
        }
        var aim = Aim(player, pickUp: false);
        Last = aim;
        if (aim.World == default)
        {
            _ghost.Visible = false;
        }
        else
        {
            _ghost.Mesh = StructureMeshes.Mesh(Kind, _mat);
            _ghost.GlobalTransform = aim.World;
            _ghost.Visible = true;
            _material.AlbedoColor = aim.Valid ? new Color(0.3f, 1f, 0.4f, 0.35f) : new Color(1f, 0.25f, 0.2f, 0.35f);
        }
        // the line is built again only when one of its inputs changed, not every frame
        var key = (aiming, aim.Valid, aim.World != default, aim.Reason, _kind, _mat, PlayerInput.HintDevice);
        if (_hintFor != key)
        {
            _hintFor = key;
            _hint.Text = HintText(aim, aiming);
        }
        _hint.Visible = _hint.Text.Length > 0;
    }

    /// <summary>The centre line: the piece, what it costs or why not, and the keys (the build wheel is the way to pick).</summary>
    private string HintText(BuildAim aim, bool aiming)
    {
        string what = $"{BuildGrid.Name(Kind)} · {BuildGrid.Spec(_mat).Name}";
        if (aim.World == default) return $"{what}\n{aim.Reason}";
        string wheel = InputHints.Pad ? "hold {emote_wheel}: wheel" : "{emote_wheel}: wheel";
        return aiming
            ? $"{what}\n" + InputHints.Format(PieceKey + ": piece · {build_turn}: material · {use_item}: take back your piece")
            : aim.Valid ? $"{what} — {CostText()}\n" + InputHints.Format("{use_item}: build · {build_turn}: turn · " + wheel)
            : $"{what}\n{aim.Reason}";
    }

    // ---- using it -------------------------------------------------------------------------------

    /// <summary>Use (or Aim + Use: take back). The materials leave the pack now and come back on a refusal.</summary>
    public void Use(FootPlayer player, bool aiming)
    {
        if (_busy || GameClock.Now < _nextAt || Structures.Instance is not { } structures) return;
        _nextAt = GameClock.Now + 0.25;
        var aim = Aim(player, aiming);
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

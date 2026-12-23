using Godot;
using UnitSport.Interiors;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// What E (the pad's interact, a VR hand) may act on, and which of several (#2342, playtest notes 5 and 6), for every
/// prompt source of the game:
/// <list type="bullet">
/// <item><b>Sight</b>: a thing is only in reach if nothing solid stands between the player's eyes (a VR hand reaching
/// out: the hand) and it: a wall hides what is behind it, an open doorway does not. <see cref="SeesPiece"/> for a piece of
/// an interior's furniture (the shared picker <c>LootService.NearestOf</c>, seats, the dealers' stalls), <see cref="Sees(FootPlayer, Vector3, float)"/>
/// for a point (a doorway, a terrace seat), <see cref="Sees(FootPlayer, Outline)"/> for whatever a prompt outlines.</item>
/// <item><b>Aim</b>: of several things in reach, E takes the one the view (the camera's aim; in VR the reaching hand)
/// points at most nearly, inside a cone of <see cref="Cone"/>, the nearer of two equally aimed; when none is in the cone, the
/// order the rule always had (<see cref="Pick"/>, <see cref="Prefers"/>).</item>
/// </list>
/// A body with no eyes (a remote copy, a server-run bot: no camera) is never checked: bots use none of these pickers.
/// </summary>
public static class InteractAim
{
    /// <summary>Half the aim cone, radians (35°): a thing whose nearest edge is further off the view is not looked at.</summary>
    public const float Cone = 0.61f;

    /// <summary>What a metre of distance weighs against a radian of aim: aim first, then distance.</summary>
    private const float PerMetre = 0.05f;

    /// <summary>How far round a target a hit on it still counts as reaching it, m, for a point with no box of its own.</summary>
    public const float Near = 0.15f;

    /// <summary>
    /// A VR hand reaching out to grip (<c>XrHands</c>, #437), set around its <see cref="FootPlayer.TryInteract"/>: while set, the
    /// aim is from the head through the hand and sight is from the hand.
    /// </summary>
    public static (Vector3 At, Vector3 Dir)? Hand { get; set; }

    private static readonly Core.RayQuery Ray = new();
    private static readonly Godot.Collections.Array<Rid> Skip = new();

    /// <summary>Whether this body has eyes here: the local player's, with its camera in the tree.</summary>
    public static bool Sighted(FootPlayer p) => p.IsInsideTree() && p.CameraOrNull is { } c && c.IsInsideTree();

    /// <summary>Where sight starts: the reaching hand, else the eyes (the head in third person, never the camera behind it).</summary>
    public static Vector3 Eye(FootPlayer p) => Hand?.At ?? p.EarFrame.Origin;

    /// <summary>The aim: the reaching hand's line, else the camera's (what is in the middle of the screen).</summary>
    public static (Vector3 From, Vector3 Dir) Aim(FootPlayer p)
    {
        if (Hand is { } h) return h;
        if (p.CameraOrNull is { } c && c.IsInsideTree()) return (c.GlobalPosition, -c.GlobalBasis.Z);
        var ear = p.EarFrame;
        return (ear.Origin, -ear.Basis.Z);
    }

    // ---- sight ------------------------------------------------------------------------------------------

    /// <summary>What counts as the thing itself when the line hits it: a box (its frame's inverse and half size), or a point and a margin.</summary>
    private readonly record struct Own(Transform3D Inverse, Vector3 Half, Vector3 To, float Near, Node? Node);

    /// <summary>Nothing solid between the eyes and <paramref name="to"/>, but within <paramref name="near"/> of it.</summary>
    public static bool Sees(FootPlayer p, Vector3 to, float near = Near) => Clear(p, to, new Own(default, default, to, near, null));

    /// <summary>
    /// Nothing solid between the eyes and piece <paramref name="f"/> of interior <paramref name="node"/>: the line to its middle, at the
    /// eyes' height as far as the piece reaches, may only end in the piece's own box (it collides as one), never short of it in a wall.
    /// </summary>
    public static bool SeesPiece(FootPlayer p, InteriorLayout l, InteriorNode node, FurniturePlan f)
    {
        if (!Sighted(p)) return true;
        var frame = PieceFrame(l, node, f);
        float h = Math.Max(f.H, 0.06f), pad = Math.Min(0.1f, h / 3);
        var eye = frame.AffineInverse() * Eye(p);
        var to = frame * new Vector3(0, Mathf.Clamp(eye.Y, pad, h - pad), 0);
        var box = frame * new Transform3D(Basis.Identity, new Vector3(0, h / 2, 0));
        return Clear(p, to, new Own(box.AffineInverse(), new Vector3(f.W / 2, h / 2, f.D / 2) + Vector3.One * 0.04f, to, 0f, null));
    }

    /// <summary>A piece's frame in the world: on its floor (and lift), turned as the mesh builder turns it.</summary>
    public static Transform3D PieceFrame(InteriorLayout l, InteriorNode node, FurniturePlan f) =>
        node.GlobalTransform * new Transform3D(new Basis(Vector3.Up, f.Turns * Mathf.Pi / 2 + f.Angle), new Vector3(f.X, l.FloorY(f.Floor) + f.Lift, f.Z));

    /// <summary>
    /// Whether what <paramref name="target"/> outlines is in sight: a piece by its box, a node when the line ends on it (or near its
    /// middle); a box (a seat, a button, a facade's door) and nothing are left to their own pickers, which know their place better.
    /// </summary>
    public static bool Sees(FootPlayer p, Outline target)
    {
        if (!Sighted(p)) return true;
        switch (target.Kind)
        {
            case OutlineKind.Piece when target.Node is InteriorNode n && target.Index >= 0 && target.Index < n.Layout.Furniture.Count:
                return SeesPiece(p, n.Layout, n, n.Layout.Furniture[target.Index]);
            case OutlineKind.Node when target.Node != null && GodotObject.IsInstanceValid(target.Node) && target.Node.IsInsideTree():
            {
                // a hit on the node's own bodies, or anywhere in its drawn bounds (a stall whose collision is another node's)
                if (Drawn(target.Node, 3) is { } v && v.IsInsideTree())
                {
                    var box = v.GetAabb();
                    var frame = v.GlobalTransform * new Transform3D(Basis.Identity, box.GetCenter());
                    return Clear(p, frame.Origin, new Own(frame.AffineInverse(), box.Size / 2 + Vector3.One * 0.05f, frame.Origin, 0f, target.Node));
                }
                var at = target.Node.GlobalPosition;
                return Clear(p, at, new Own(default, default, at, 0.4f, target.Node));
            }
            default:
                return true;
        }
    }

    private static bool Clear(FootPlayer p, Vector3 to, in Own own)
    {
        if (!Sighted(p)) return true;
        var space = p.GetWorld3D().DirectSpaceState;
        var from = Eye(p);
        Skip.Clear();
        var self = p.SelfExclude;
        for (int i = 0; i < self.Count; i++) Skip.Add(self[i]);
        Ray.Forget();
        // a body (a player, a bot, a dropped item) in the way hides nothing: through it, a few times at most
        for (int i = 0; i < 6; i++)
        {
            var hit = Ray.Cast(space, from, to, p.CollisionMask, Skip);
            if (hit.Count == 0) return true;
            var at = hit["position"].AsVector3();
            var collider = hit["collider"].AsGodotObject();
            if (Mine(own, at, collider as Node)) return true;
            if (collider is CharacterBody3D or RigidBody3D)
            {
                Skip.Add(hit["rid"].AsRid());
                Ray.Forget();
                continue;
            }
            return false;
        }
        return true;
    }

    private static bool Mine(in Own own, Vector3 at, Node? collider)
    {
        if (own.Node != null && collider != null && (collider == own.Node || own.Node.IsAncestorOf(collider))) return true;
        if (own.Half != Vector3.Zero)
        {
            var local = own.Inverse * at;
            return Mathf.Abs(local.X) <= own.Half.X && Mathf.Abs(local.Y) <= own.Half.Y && Mathf.Abs(local.Z) <= own.Half.Z;
        }
        return at.DistanceTo(own.To) <= own.Near;
    }

    // ---- aim --------------------------------------------------------------------------------------------

    /// <summary>
    /// How badly the aim misses a thing at <paramref name="at"/> of radius <paramref name="radius"/>: the angle from the view to its
    /// nearest edge plus a little per metre; <see cref="float.PositiveInfinity"/> outside the cone.
    /// </summary>
    public static float Miss(FootPlayer p, Vector3 at, float radius)
    {
        var (from, dir) = Aim(p);
        var to = at - from;
        float d = to.Length();
        if (d < 1e-3f) return 0f;
        float angle = Math.Max(0f, dir.AngleTo(to) - Mathf.Atan2(radius, d));
        if (angle > Cone) return float.PositiveInfinity;
        return angle + PerMetre * Eye(p).DistanceTo(at);
    }

    /// <summary>
    /// Of the things a rule found in reach (<paramref name="hits"/>, null for none, in the rule's own order): the one the view points
    /// at most nearly inside the cone, else the first. -1 for none. <paramref name="aimed"/>: picked by the aim, not the order.
    /// </summary>
    public static int Pick(FootPlayer p, ReadOnlySpan<Interaction?> hits, out bool aimed)
    {
        int first = -1, best = -1;
        float bestMiss = float.PositiveInfinity;
        bool sighted = Sighted(p);
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i] is not { } h) continue;
            if (first < 0) first = i;
            if (!sighted || Point(h.Target) is not { } at) continue;
            float miss = Miss(p, at.At, at.Radius);
            if (miss < bestMiss) { bestMiss = miss; best = i; }
        }
        aimed = best >= 0;
        return aimed ? best : first;
    }

    /// <summary>
    /// Whether E takes thing A at <paramref name="a"/> before thing B at <paramref name="b"/> (radii as <see cref="Miss"/>): the one aimed
    /// at more nearly when either is in the cone, else <paramref name="otherwise"/> (the rule's own choice).
    /// </summary>
    public static bool Prefers(FootPlayer p, Vector3 a, float aRadius, Vector3 b, float bRadius, bool otherwise)
    {
        if (!Sighted(p)) return otherwise;
        float ma = Miss(p, a, aRadius), mb = Miss(p, b, bRadius);
        if (float.IsPositiveInfinity(ma) && float.IsPositiveInfinity(mb)) return otherwise;
        return ma < mb;
    }

    /// <summary>Where an outlined thing is and how big, for the aim: a piece's middle, a box's, a node's drawn bounds'; null for nothing.</summary>
    public static (Vector3 At, float Radius)? Point(Outline o)
    {
        switch (o.Kind)
        {
            case OutlineKind.Piece when o.Node is InteriorNode n && o.Index >= 0 && o.Index < n.Layout.Furniture.Count:
            {
                var f = n.Layout.Furniture[o.Index];
                var frame = PieceFrame(n.Layout, n, f);
                return (frame * new Vector3(0, f.H / 2, 0), Math.Min(1.2f, new Vector2(f.W, f.D).Length() / 2 * 0.8f));
            }
            case OutlineKind.Box:
            {
                var frame = o.Node != null && GodotObject.IsInstanceValid(o.Node) ? o.Node.GlobalTransform : Transform3D.Identity;
                return (frame * o.At.Origin, Math.Min(1.2f, o.Size.Length() / 2 * 0.8f));
            }
            case OutlineKind.Node when o.Node != null && GodotObject.IsInstanceValid(o.Node) && o.Node.IsInsideTree():
                return Centre(o.Node);
            default:
                return null;
        }
    }

    /// <summary>A node's middle and size: its first drawn mesh's bounds (a door's leaf hangs from its hinge), else its origin.</summary>
    private static (Vector3 At, float Radius) Centre(Node3D node)
    {
        if (Drawn(node, 3) is { } v && v.IsInsideTree())
        {
            var box = v.GetAabb();
            return (v.GlobalTransform * box.GetCenter(), Math.Min(1.2f, box.Size.Length() / 2 * 0.8f));
        }
        return (node.GlobalPosition, 0.3f);
    }

    private static VisualInstance3D? Drawn(Node node, int depth)
    {
        if (node is VisualInstance3D v) return v;
        if (depth == 0) return null;
        foreach (var child in node.GetChildren())
            if (Drawn(child, depth - 1) is { } found) return found;
        return null;
    }
}

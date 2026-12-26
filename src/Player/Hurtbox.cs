using Godot;

namespace UnitSport.Player;

/// <summary>
/// What a shot or a strike can hit, as opposed to what the body moves with.
///
/// <para>
/// Movement keeps its capsule — a plane taxiing on an 11 m box would snag every slope of a 1 m
/// terrain lattice, and a parked one starts inside the hillside (see <see cref="Plane.ParkedBox"/>).
/// But a capsule 2.2 m across is not a plane with an 11 m wingspan, a rotor 10 m across or a bike
/// 1.75 m long, and rounds through the wing went through nothing. So every drawn machine also
/// carries one of these: two boxes fitted to its mesh (<see cref="Avatar.MeshBounds.Split"/>), parented to
/// the VISUAL so it banks, pitches, flips and lands with it for free.
/// </para>
///
/// <para>
/// An <see cref="Area3D"/> on its own layer (<see cref="Layer"/>), monitorable and not monitoring:
/// it collides with nothing and nothing collides with it, so no movement anywhere changes. A ray
/// that wants it sets <c>CollideWithAreas = true</c> and includes <see cref="Layer"/> in its mask,
/// then resolves the hit to its body with <see cref="BodyOf"/>.
/// </para>
/// </summary>
public partial class Hurtbox : Area3D
{
    /// <summary>Physics layer 8, used by nothing else.</summary>
    public const uint Layer = 1u << 7;

    /// <summary>
    /// Fits a hurtbox to everything drawn under <paramref name="visual"/> and adds it there.
    /// Null when nothing is drawn yet (a headless peer builds no meshes).
    /// </summary>
    /// <param name="alike">Names what is drawn the same each time: measured once, as reading a mesh back takes tens of ms (#2645).</param>
    /// <param name="ride">What stands there, when it is measured as something else than it is drawn (<see cref="Rideable.HitBoxes"/>).</param>
    public static Hurtbox? Fit(Node3D visual, string? alike = null, Rideable? ride = null)
    {
        // the same two boxes the hull uses: body and cabin, frame and rider, wings and fuselage
        // below and above the cut — a round passing over a car's bonnet beside the cabin misses
        if (alike == null || !Known.TryGetValue(alike, out var boxes))
        {
            boxes = ride?.HitBoxes(visual, parked: true) ?? Avatar.MeshBounds.Split(visual, Cut);
            if (alike != null) Known[alike] = boxes;
        }
        return Of(visual, boxes);
    }

    /// <summary>The share of the height where the lower box ends and the upper one begins.</summary>
    public const float Cut = 0.55f;
    private static readonly System.Collections.Generic.Dictionary<string, (Aabb Lower, Aabb Upper)> Known = new();

    /// <summary>One of these boxes, for a visual measured before.</summary>
    public static Hurtbox? Of(Node3D visual, (Aabb Lower, Aabb Upper) boxes)
    {
        var (lower, upper) = boxes;
        if (lower.Size.LengthSquared() < 1e-4f && upper.Size.LengthSquared() < 1e-4f) return null;
        var h = new Hurtbox
        {
            Name = "Hurtbox",
            CollisionLayer = Layer,
            CollisionMask = 0,
            Monitoring = false,
            Monitorable = true,
        };
        foreach (var box in new[] { lower, upper })
            if (box.Size.X > 0.01f && box.Size.Y > 0.01f && box.Size.Z > 0.01f)
                h.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Position = box.GetCenter() });
        visual.AddChild(h);
        return h;
    }

    /// <summary>The body a ray hit belongs to: itself, or a hurtbox's owner.</summary>
    public static Node? BodyOf(GodotObject? hit)
    {
        if (hit is not Hurtbox h) return hit as Node;
        for (Node? n = h.GetParent(); n != null; n = n.GetParent())
            if (n is PhysicsBody3D) return n;
        return null;
    }
}

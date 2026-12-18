using Godot;

namespace UnitSport.Player;

/// <summary>
/// Two players inside each other (#203): spawned on the same spot, teleported onto one, or joined
/// at the default spawn together. Left to the physics, the owner's <c>MoveAndSlide</c> pushes its
/// body out of the remote copy every frame while the synchronizer puts that copy straight back,
/// and the shove added up to a player thrown 3.8 km sideways and 900 m up. Instead, while two
/// bodies overlap they ignore each other (a collision exception, on this body only) and the owner
/// walks its own body out at a calm pace; once clear they collide again as usual.
/// </summary>
public partial class FootPlayer
{
    /// <summary>How fast an overlapping body is eased out of another, m/s.</summary>
    private const float SeparateSpeed = 1.5f;

    /// <summary>Players further than this are not tested at all (a truck and its trailer fit inside), m.</summary>
    private const float SeparateRange = 30f;

    /// <summary>The same for two on foot, whose capsules are under a metre across and two high: in a crowd everyone had someone within 30 m (#2342), m.</summary>
    private const float WalkersRange = 4f;

    /// <summary>Players this body currently ignores because they are inside it.</summary>
    private readonly List<FootPlayer> _overlapping = new();

    private PhysicsShapeQueryParameters3D? _overlapQuery;
    private readonly List<FootPlayer> _overlapHits = new();

    /// <summary>
    /// Owner side, every physics frame before the body moves: finds the players inside this one,
    /// stops colliding with them, nudges this body apart from them, and collides with them again
    /// once clear. Each owner moves only its own body; two coincident players pick opposite ways
    /// from their names, so the pair splits without a word between them.
    /// </summary>
    private void SeparateFromPlayers(float dt)
    {
        _overlapHits.Clear();
        if (AnyPlayerNear()) CollectOverlaps();
        GiveWay();

        var push = Vector3.Zero;
        foreach (var other in _overlapHits)
        {
            if (_givingWay.Contains(other)) continue;   // walked through, not eased apart
            if (!_overlapping.Contains(other))
            {
                // walking into someone presses capsules a little into each other, and they must
                // stay solid then: only bodies set down nearly on top of each other start this
                if (!DeeplyInside(other)) continue;
                _overlapping.Add(other);
                AddCollisionExceptionWith(other);
                GD.Print($"[spawn] player {Name} is inside {other.Name}: easing apart");
            }
            var away = (GlobalPosition - other.GlobalPosition) with { Y = 0 };
            if (away.LengthSquared() < 1e-4f)
                away = string.CompareOrdinal(Name, other.Name) > 0 ? Vector3.Right : Vector3.Left;
            push += away.Normalized();
        }

        // clear of them (or gone): solid to each other again
        for (int i = _overlapping.Count - 1; i >= 0; i--)
        {
            var other = _overlapping[i];
            if (IsInstanceValid(other) && _overlapHits.Contains(other)) continue;
            if (IsInstanceValid(other) && !_givingWay.Contains(other)) RemoveCollisionExceptionWith(other);
            _overlapping.RemoveAt(i);
        }

        if (push != Vector3.Zero) GlobalPosition += push.Normalized() * SeparateSpeed * dt;
    }

    /// <summary>
    /// Server-run (or offline): this bot is on its way through a street door or inside on a visit (<see cref="Bots.BotVisit"/>): it and the other bodies
    /// walk through each other. A crowd meets at a doorway one body wide; solid, the ones coming out held the ones going in for ever (#2342).
    /// </summary>
    public bool PassingDoor { get; set; }

    /// <summary>Bodies this one walks through now: bots at a door (<see cref="GivesWay"/>).</summary>
    private readonly List<FootPlayer> _givingWay = new();

    /// <summary>Never two players: one of the pair is a bot, both on foot, and it passes a door (known where the bot runs) or stands at one (the player's own side).</summary>
    private bool GivesWay(FootPlayer other)
    {
        if (Ride != RideKind.OnFoot || other.Ride != RideKind.OnFoot) return false;
        if (!Bot && !other.Bot) return false;   // a remote copy knows it is a bot's
        if (PassingDoor || other.PassingDoor) return true;
        if (Bot && other.Bot) return false;
        return Interiors.InteriorManager.Instance?.BotGivesWay(Bot ? GlobalPosition : other.GlobalPosition) == true;
    }

    /// <summary>Takes up and drops the collision exceptions of <see cref="GivesWay"/>; still inside each other then, they are eased apart as any two.</summary>
    private void GiveWay()
    {
        const float near = 2.5f;
        if (!Npc || Bot)
            foreach (var s in PlayerSnapshot.Of(GetTree()))
            {
                if (s.Player == this || s.Pos.DistanceSquaredTo(GlobalPosition) > near * near || _givingWay.Contains(s.Player)) continue;
                if (!IsInstanceValid(s.Player) || !GivesWay(s.Player)) continue;
                _givingWay.Add(s.Player);
                AddCollisionExceptionWith(s.Player);
            }
        for (int i = _givingWay.Count - 1; i >= 0; i--)
        {
            var other = _givingWay[i];
            if (IsInstanceValid(other))
            {
                if (other.IsInsideTree() && other.GlobalPosition.DistanceSquaredTo(GlobalPosition) <= near * near && GivesWay(other)) continue;
                // solid again while still pressed into it, the next move would throw this body clear in one frame, 0.4 m aside: eased apart instead
                if (_overlapHits.Contains(other) && !_overlapping.Contains(other)) _overlapping.Add(other);
                if (!_overlapping.Contains(other)) RemoveCollisionExceptionWith(other);
            }
            _givingWay.RemoveAt(i);
        }
    }

    /// <summary>
    /// <paramref name="cargo"/> rides in or on <paramref name="carrier"/> (a car in its hold, #418; a walker
    /// on its deck): inside it on purpose. Never eased apart: the exception the carrier's guests get
    /// (<see cref="WatchGuests"/>) would be taken back once "clear", and an A320 flew into the car in its hold.
    /// </summary>
    private static bool RidesIn(FootPlayer cargo, FootPlayer carrier) => cargo.DeckOn != "" && cargo.DeckOn == carrier.Name.ToString();

    /// <summary>Carrying capsules' centres closer than half the sum of their radii.</summary>
    private bool DeeplyInside(FootPlayer other)
    {
        float reach = 0.5f * ((_capsule?.Radius ?? BodyRadius) + (other._capsule?.Radius ?? BodyRadius));
        var apart = (GlobalPosition - other.GlobalPosition) with { Y = 0 };
        return apart.LengthSquared() < reach * reach
            && Mathf.Abs(GlobalPosition.Y - other.GlobalPosition.Y) < StandHeight;
    }

    /// <summary>Cheap pre-check, so a lone player never runs a shape query.</summary>
    private bool AnyPlayerNear()
    {
        if (_overlapping.Count > 0) return true;
        var at = GlobalPosition;
        bool walks = Ride == RideKind.OnFoot;
        foreach (var s in PlayerSnapshot.Of(GetTree()))
        {
            float range = walks && s.Ride == RideKind.OnFoot ? WalkersRange : SeparateRange;
            if (s.Player != this && s.Pos.DistanceSquaredTo(at) < range * range) return true;
        }
        return false;
    }

    /// <summary>Every player one of this body's shapes is inside, into <see cref="_overlapHits"/>.</summary>
    private void CollectOverlaps()
    {
        var space = Space;
        _overlapQuery ??= new PhysicsShapeQueryParameters3D
        {
            CollideWithAreas = false,
            Exclude = new Godot.Collections.Array<Rid> { GetRid() },
        };
        _overlapQuery.CollisionMask = CollisionMask;
        foreach (var owner in GetShapeOwners())
        {
            if (ShapeOwnerGetOwner((uint)owner) is not CollisionShape3D { Disabled: false, Shape: { } shape } node) continue;
            _overlapQuery.Shape = shape;
            _overlapQuery.Transform = node.GlobalTransform;
            foreach (var hit in space.IntersectShape(_overlapQuery, 32))
                if (hit["collider"].AsGodotObject() is FootPlayer other && other != this
                    && !_overlapHits.Contains(other) && !RidesIn(this, other) && !RidesIn(other, this))
                    _overlapHits.Add(other);
        }
    }
}

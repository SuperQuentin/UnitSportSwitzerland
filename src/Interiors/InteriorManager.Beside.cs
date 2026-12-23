using System;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// A teleport to someone who is inside a building (<c>/tp &lt;bot&gt;</c>, #2342): the player ends up in that building beside them, as if they had walked in, never at a
/// point of the interiors' space 3 km down with nothing built round it. The plan comes from whoever decides the teleport (offline this game, online the server,
/// which sends it with the order), the interior is built first and the player put in it only once it is solid.
/// </summary>
public partial class InteriorManager
{
    /// <summary>The street before a building's main door, where a teleport lands that cannot go inside.</summary>
    public static GlobalPos BeforeDoor(InteriorLayout layout)
    {
        var e = layout.AllEntrances()[0];
        DoorKey.TryParse(e.Door, out var door);
        return GlobalPos.OfTile(door.Tile, e.DoorX + e.DoorOutX * 3, e.DoorY, e.DoorZ + e.DoorOutZ * 3);
    }

    /// <summary>The plan being built for a player on their way in (<see cref="EnterBeside"/>): kept though nobody is in it yet.</summary>
    private string? _awaited;

    /// <summary>
    /// This peer's player into <paramref name="layout"/>, beside <paramref name="where"/> (a point of the plan's frame, asked again once the interior stands). Until it stands
    /// the player stays where they are, on the street or in another building, free to walk. False when it could not be built in time, or they are no longer there or on
    /// foot (nothing has moved them then), or they did not stay in.
    /// </summary>
    public async Task<bool> EnterBeside(FootPlayer player, InteriorLayout layout, Func<Vector3> where)
    {
        if (_entering || Origin == null || !_presenting) return false;
        _entering = true;
        _awaited = layout.Key;
        try
        {
            ReceivePlan(layout, layout.AllEntrances()[0].Door);
            if (!_built.ContainsKey(layout.Key)) BuildInterior(layout);
            double until = RealClock.Now + 60;
            while (IsInsideTree() && IsInstanceValid(player) && RealClock.Now < until && !_failed.Contains(layout.Key) && !(_built.TryGetValue(layout.Key, out var made) && made.Solid))
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (!IsInsideTree() || !IsInstanceValid(player) || player.Ride != RideKind.OnFoot || player.Down != 0
                || !_built.TryGetValue(layout.Key, out var built) || !built.Solid) return false;

            // in one frame: the origin to the building, the player to the body's spot. The floor is there from the next physics step on
            player.LeaveLift();
            // a spawn still settling would put the body back on the ground
            foreach (var node in GetParent().GetChildren()) if (node is SpawnPoint pending) pending.QueueFree();
            var (e, n, _) = BeforeDoor(layout).Lv95;
            OriginShifter.Instance?.ShiftTo(e, n);
            var them = PlacementFor(layout, Origin) * OffTheSill(layout, where(), 1.2f);
            player.Velocity = Vector3.Zero;
            player.CrossDoor(layout.Key, them + Vector3.Up * 0.05f, 0, Basis.Identity);
            _current = layout;
            // named by the plan, which the server knows as long as a bot is in it
            if (Online) RpcId(1, MethodName.RequestCross, layout.Key, true);
            else SetPlayerSpace(MyId, layout.Key);
            Maintain();
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            if (!IsInstanceValid(player) || player.InteriorKey != layout.Key) return false;

            // the rays know the moved building now: a step aside, looking at them
            them = PlacementFor(layout, Origin) * OffTheSill(layout, where(), 1.2f);
            var at = FreeBeside(player, them, layout, built);
            if (at.DistanceTo(them) < 0.5f) GD.Print($"[enter] no free floor beside plan point {built.ToLocal(them)}");
            var look = (them - at) with { Y = 0 };
            float yaw = look.LengthSquared() > 0.01f ? Mathf.Atan2(-look.X, -look.Z) : player.Rotation.Y;
            player.Velocity = Vector3.Zero;
            player.CrossDoor(layout.Key, at, yaw - player.Rotation.Y, Basis.Identity);
            GD.Print($"[enter] {player.Name} beside someone in {layout.Key} ({layout.Type}), plan point {built.ToLocal(at)}");
            return true;
        }
        finally { _entering = false; _awaited = null; }
    }

    /// <summary>
    /// <paramref name="at"/> (the plan's frame), or the point straight in from it when it is nearer than <paramref name="deep"/> to the sill of one of the building's doors: a
    /// bot that has just walked in stands in the doorway, and a player put there is over the sill and out on the street again with their first step.
    /// </summary>
    public static Vector3 OffTheSill(InteriorLayout layout, Vector3 at, float deep)
    {
        foreach (var e in layout.AllEntrances())
        {
            if (Math.Abs(at.Y - layout.EntranceY(e)) > 1.2f) continue;
            var inward = new Vector2(e.InX, e.InZ).Normalized();
            var rel = new Vector2(at.X - e.X, at.Z - e.Z);
            float into = rel.Dot(inward), along = Math.Abs(rel.Dot(new Vector2(-inward.Y, inward.X)));
            if (into >= deep || into < -1f || along > e.Width / 2 + 0.3f) continue;
            return at + new Vector3(inward.X, 0, inward.Y) * (deep - into);
        }
        return at;
    }

    /// <summary>
    /// The nearest place beside a body where another can stand: floor at its level, room for a body, no wall between (over a table is fine: someone seated at one has
    /// little else round them). Its own spot when there is none (bodies inside each other are eased apart).
    /// </summary>
    private static Vector3 FreeBeside(FootPlayer player, Vector3 them, InteriorLayout layout, InteriorNode built)
    {
        var space = player.Space;
        var fits = new PhysicsShapeQueryParameters3D { Shape = new CapsuleShape3D { Radius = 0.3f, Height = 1.5f }, Exclude = [player.GetRid()] };
        foreach (float far in (ReadOnlySpan<float>)[1.1f, 1.6f, 2.2f, 3f])
            for (int i = 0; i < 12; i++)
            {
                var spot = them + new Vector3(Mathf.Cos(i * Mathf.Tau / 12), 0, Mathf.Sin(i * Mathf.Tau / 12)) * far;
                var local = built.ToLocal(spot);
                if (OffTheSill(layout, local, 0.8f) != local) continue;
                if (!Bots.BotRays.Clear(space, them + Vector3.Up * 1.4f, spot + Vector3.Up * 1.4f, player.GetRid())) continue;
                var floor = Bots.BotRays.Cast(space, spot + Vector3.Up * 0.5f, spot + Vector3.Down * 0.5f, player.GetRid());
                if (floor.Count == 0 || floor["collider"].AsGodotObject() is FootPlayer) continue;
                var at = floor["position"].AsVector3() + Vector3.Up * 0.05f;
                fits.Transform = new Transform3D(Basis.Identity, at + Vector3.Up * 0.95f);
                if (space.IntersectShape(fits, 1).Count == 0) return at;
            }
        return them + Vector3.Up * 0.05f;
    }

    /// <summary>Server: sends <paramref name="peer"/> into the building a bot is in, beside it (<see cref="EnterBeside"/>; at its door when their game cannot). False when the bot is in none.</summary>
    public bool SendBeside(long peer, FootPlayer bot, string name)
    {
        if (!Multiplayer.IsServer() || BotInterior(bot) is not var (layout, placement)) return false;
        string door = layout.AllEntrances()[0].Door;
        SendPlan(peer, layout, door);
        RpcId(peer, MethodName.GoBeside, door, placement.AffineInverse() * bot.GlobalPosition, name);
        return true;
    }

    /// <summary>Client: what to do with the server's order to go beside someone inside: the chat's, which knows the player and the teleporter.</summary>
    public Action<InteriorLayout, Vector3, string>? OnGoBeside { get; set; }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void GoBeside(string door, Vector3 local, string name)
    {
        if (_planKeys.TryGetValue(door, out var plan) && _cache.TryGetValue(plan, out var layout)) OnGoBeside?.Invoke(layout, local, name);
    }
}

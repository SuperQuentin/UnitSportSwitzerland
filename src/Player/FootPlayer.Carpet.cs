using Godot;
using UnitSport.World.Ropeways;

namespace UnitSport.Player;

/// <summary>
/// On a magic carpet (#3383, docs/notes/world/ski-lifts.md), on foot, skis or a snowboard: the belt takes whoever stands on it up, with
/// no key, and off past its top. Nothing holds the body: one walks or strides on it, and off it to either side, as anywhere. Nothing is
/// replicated but where the body is; a server's bot is carried the same way.
/// </summary>
public partial class FootPlayer
{
    private RopewayLine? _carpetNear;
    private float _carpetLook;

    /// <summary>Carried by a magic carpet's belt in this step.</summary>
    public bool OnCarpet { get; private set; }

    /// <summary>Slower than this on it, skis or a board stand on the belt; faster, they slide over it as over snow, m/s.</summary>
    private const float CarpetHolds = 3f;

    /// <summary>Every physics step of a player who moves by themselves: the belt's push, along the floor.</summary>
    private void RideCarpet(float dt)
    {
        OnCarpet = false;
        if (Indoors || Downed || Swim.Active || CreativeFlying || InDuel || Carrier != null || _ride != null && _ride is not SnowRide) return;
        _carpetLook -= dt;
        if (_carpetLook <= 0)
        {
            _carpetLook = 0.25f;
            // a bot loads no lifts by passing by
            _carpetNear = RopewayService.Instance?.CarpetNear(GlobalPosition, 6f, load: !Npc);
        }
        if (_carpetNear is not { } line || !IsOnFloor() || Terrain?.Origin is not { } origin) return;
        var (e, n) = origin.ToLv95(GlobalPosition);
        var (along, across, de, dn) = LiftCarpet.On(line, e, n);
        float speed = LiftCarpet.Push(line, along, across);
        // not on a bridge over it
        if (speed <= 0 || Terrain.TryGetHeight(GlobalPosition, out float ground) && GlobalPosition.Y - ground > 1f) return;
        OnCarpet = along <= line.Length;
        var normal = GetFloorNormal();
        var way = new Vector3(de, 0, -dn).Slide(normal).Normalized() * (speed * dt);
        // over the edge between two of its stretches
        if (MoveAndCollide(way) is { } hit) MoveAndCollide(hit.GetRemainder().Slide(hit.GetNormal()));
    }
}

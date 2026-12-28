using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Ramp;
using UnitSport.Avatar;
using UnitSport.Avatar.Fleet;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// The stairs at an aircraft that is not walked into (#3154). No vehicles as at the others: each peer draws them from what the aircraft shows
/// (its front door open and no bridge at it), solid where the aircraft itself is; nothing is sent.
/// </summary>
public partial class AirTraffic
{
    /// <summary>Whether they stand there now. Never put on somebody nor taken from under them, while the aircraft stands.</summary>
    private void StairsStand(Craft c)
    {
        var t = c.Dress.Type;
        if (t.Walkable || t.OwnStairs) return;
        var last = c.Track.Last;
        bool want = c.Body == null && c.Bridge == null && (last.Look & TrafficLook.FrontDoor) != 0;
        if (want == c.StairsUp) return;
        if ((last.Look & (TrafficLook.Engines | TrafficLook.Airborne)) == 0 && Someone(t, last)) return;
        c.StairsUp = want;
    }

    /// <summary>Whether a player is where its stairs stand.</summary>
    private bool Someone(AircraftType t, in AircraftSample s)
    {
        float sin = MathF.Sin(s.Heading), cos = MathF.Cos(s.Heading);
        foreach (var (x, y) in _here)
        {
            float dx = x - s.X, dy = y - s.Y;
            if (dx * dx + dy * dy > Touch * Touch) continue;
            var at = new Vector2(dx * cos - dy * sin, dx * sin + dy * cos);
            foreach (int door in RampLayout.StairsDoors(t))
                if (RampLayout.StairsRoom(t, door).Touches(new RampBox(at, Vector2.Down, 0.01f, 0.01f), 0.5f)) return true;
        }
        return false;
    }

    /// <summary>The boxes the airstairs one can drive are walked on, on the aircraft's own solid body.</summary>
    private static void SolidStairs(Craft c)
    {
        if (c.SolidStairs == null)
        {
            if (!c.StairsUp) return;
            c.SolidStairs = [];
            foreach (int door in RampLayout.StairsDoors(c.Dress.Type))
            {
                var (at, high) = FleetMeshBuilder.StairsPose(c.Dress.Type, door);
                foreach (var b in AirstairsMeshBuilder.Deck(high, atDoor: true).Boxes)
                {
                    var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = b.Size }, Transform = at * new Transform3D(b.Basis, b.Centre) };
                    c.Solid!.AddChild(shape);
                    c.SolidStairs.Add(shape);
                }
            }
        }
        if (c.SolidStairs.Count > 0 && c.SolidStairs[0].Disabled == c.StairsUp) foreach (var s in c.SolidStairs) s.Disabled = !c.StairsUp;
    }

    private void ShowStairs(Field f)
    {
        foreach (var c in f.Craft.Values)
        {
            if (c.StairsDrawn is { } had)
            {
                if (!IsInstanceValid(had)) c.StairsDrawn = null;
                else if (had.Visible != c.StairsUp) had.Visible = c.StairsUp;
                continue;
            }
            if (!c.StairsUp || _madeOne || c.Drawn is not { Seen: true } d || d.Distance > Whole || !FleetModels.StairsReady(c.Dress.Type, c.Dress.Scheme)) continue;
            _madeOne = true;
            d.Root.AddChild(c.StairsDrawn = FleetMeshBuilder.Boarding(c.Dress.Type, c.Dress.Scheme));
        }
    }

    /// <summary>The way up into one that is not walked into, in the world: the stairs at its first door, or the steps in it. Null: there is none now.</summary>
    internal static Vector3[]? StairsOf(Craft c)
    {
        if (c.StoodAt.Ground < 0 || !c.Track.Any) return null;
        var t = c.Dress.Type;
        var at = new Transform3D(c.Standing.Attitude, c.Standing.Position);
        if (!t.OwnStairs)
        {
            if (!c.StairsUp || RampLayout.StairsDoors(t) is not [var door, ..]) return null;
            var (stairs, high) = FleetMeshBuilder.StairsPose(t, door);
            return AirRamp.Up(at * stairs, high);
        }
        if ((c.Track.At(Clock).Look & TrafficLook.DoorsOpen) == 0) return null;
        return Array.ConvertAll(OwnSteps(t), q => at * q);
    }

    /// <summary>Up the steps in a low aircraft's door, in its frame: to a step inside.</summary>
    internal static Vector3[] OwnSteps(AircraftType t)
    {
        var sill = FleetShape.Of(t).Sill(0);
        float down = FleetMeshBuilder.StairsAngle(t) - MathF.PI / 2, side = -t.Doors[0].Side;
        var foot = sill + new Vector3(side * MathF.Cos(down), -MathF.Sin(down), 0) * t.DoorHeight;
        foot.Y = 0;
        return [foot + new Vector3(side * 0.4f, 0, 0), foot, sill + new Vector3(0, 0.05f, 0), sill - new Vector3(side * 0.8f, 0, 0)];
    }
}

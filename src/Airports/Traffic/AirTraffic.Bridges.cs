using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Traffic;

/// <summary>What the jet bridges ask of air traffic (#424), the same on every peer: whose door theirs was told to go to, and where that door is.</summary>
public partial class AirTraffic
{
    /// <summary>An aircraft with a bridge at its door, or one coming or going.</summary>
    public readonly record struct Served(Field Field, Craft Craft)
    {
        /// <summary>Whether it is still here with a bridge.</summary>
        public bool Holds => Craft is { Gone: false, Bridge: not null };
    }

    /// <summary>The aircraft standing on a bridge's stand that this bridge was told to go to; null when there is none.</summary>
    public Served? At(string airport, SiteBridges.Built bridge)
    {
        foreach (var f in _fields)
        {
            if (f.Code != airport) continue;
            double now = Clock;
            foreach (var c in f.Craft.Values)
            {
                if (c.Bridge == null || !c.Track.Any) continue;
                var s = c.Track.At(now);
                double h = bridge.Stand.Heading * Math.PI / 180, back = AFrame.Wheelbase * c.Card.Scale;
                double dx = bridge.Stand.At.X - Math.Sin(h) * back - s.X, dy = bridge.Stand.At.Y - Math.Cos(h) * back - s.Y;
                if (dx * dx + dy * dy < 9) return new Served(f, c);
            }
        }
        return null;
    }

    private static readonly AirFrame AFrame = AirFrame.For(Terrain.Format.Airports.AircraftCode.C);

    /// <summary>An aircraft's front door as this peer has it, in the building's frame of the bridge: where its bridge has to be here.</summary>
    public BridgeSill? DoorOf(in Served of, SiteBridges.Built bridge)
    {
        if (_ground.Origin is not { } origin || !of.Craft.Track.Any) return null;
        var (at, attitude) = Place(of.Field, of.Craft, of.Craft.Track.At(Clock), origin, 0f);
        var door = AFrame.Door;
        float k = of.Craft.Card.Scale;
        var edge = at + attitude * new Vector3(-(float)door.Side, (float)door.Sill, -(float)door.Ahead) * k;
        var from = bridge.In(origin.ToGlobal(edge).Ecef);
        var to = bridge.In(origin.ToGlobal(edge - attitude.X.Normalized() * 4f).Ecef);
        var way = new Vector2(to.X - from.X, to.Z - from.Z);
        return way.LengthSquared() < 1 ? null : new BridgeSill(new Vector2(from.X, from.Z), way.Normalized(), from.Y);
    }
}

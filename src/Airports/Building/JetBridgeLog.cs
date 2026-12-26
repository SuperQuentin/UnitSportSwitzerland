using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Traffic;
using UnitSport.Core;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// What a peer has of the jet bridges, for <c>tools/jetbridgecheck.py</c> to compare between the server and the clients (#424):
/// <c>pose</c> lines, every bridge's place at each whole second of the flights' clock, and <c>told</c> lines, each aircraft as this peer
/// first has it and every order its bridge gets from then on.
/// </summary>
internal sealed class JetBridgeLog(string log)
{
    private double _written = double.NaN;
    private readonly Dictionary<(string, byte, ushort), BridgeOrder?> _told = [];

    private static string F(FormattableString s) => FormattableString.Invariant(s);

    public void Step(IEnumerable<TerminalBuilding> buildings, WorldOrigin origin)
    {
        if (AirTraffic.Instance is not { } air) return;
        double now = Math.Floor(AirTraffic.Clock);
        if (!(now > _written) && !double.IsNaN(_written)) return;
        _written = now;
        foreach (var building in buildings)
            foreach (var b in building.Bridges.All)
            {
                var at = b.At(now);
                var e = origin.ToGlobal(building.ToGlobal(BridgeParts.At(BridgeParts.CabAt(b.Plan, at), at.Y))).Ecef;
                GD.Print(F($"{log} pose {now:F0} {b.Plan.Stand} {e.X:F3} {e.Y:F3} {e.Z:F3} {at.CabYaw:F4} {at.Door:F3} {(b.Order is { } o ? o.Out ? 1 : -1 : 0)}"));
            }
        foreach (var f in air.Fields)
            foreach (var (n, c) in f.Craft)
            {
                var key = (f.Code, f.Epoch, n);
                if (_told.TryGetValue(key, out var was) && was == c.Bridge) continue;
                _told[key] = c.Bridge;
                GD.Print(F($"{log} told {now:F0} {f.Code}/{f.Epoch}/{n} {(c.Bridge is { } o ? o.Out ? 1 : -1 : 0)} {c.Bridge?.At ?? 0:F3}"));
            }
    }
}

/// <summary><c>--server --jetbridge server</c>: the server's own lines, from the bridges its bots walk through.</summary>
public partial class JetBridgeServerLog : Node
{
    private readonly JetBridgeLog _lines = new("[jetbridge SERVER]");

    public override void _Ready() => ProcessPhysicsPriority = 20;

    public override void _PhysicsProcess(double delta)
    {
        if (AirTraffic.Instance?.OriginNow is { } origin && AirportTerminals.Instance is { } terminals) _lines.Step(terminals.Standing.Values, origin);
    }
}

using Godot;
using UnitSport.Net.Regions;
using UnitSport.Player;
using UnitSport.World;

namespace UnitSport.Bots;

/// <summary>
/// A bot at the wheel obeys the junctions (#2248): lights, give-way lines, stop signs, all-way stops and first-to-arrive junctions,
/// right on red where allowed, a left giving way on its green but not on its arrow, zebras. It is a guest of the traffic that serves
/// it (<see cref="Traffic.Guest"/>: on a server its region's host, <see cref="ServerTraffic"/>, rules only without
/// <c>--servertraffic</c>; offline the client's own traffic), which steps it through the very junction step its cars take; the
/// speed that allows caps the pilot (<see cref="AutoPilot.JunctionCap"/>). Where no traffic serves it, or it is off the lane graph
/// (a car park, a track), nothing caps it.
/// </summary>
public static class BotJunctions
{
    /// <summary>Its route is written to its guest this often (s), and this far ahead of it (m).</summary>
    private const double AheadEvery = 0.25;
    private const float AheadMetres = 250f;

    /// <summary>One step of driving under the junctions' rules: the guest written to, the pilot capped by what it allowed, the pilot's input.</summary>
    public static RideInput Drive(Bot bot, AutoPilot pilot, float dt)
    {
        pilot.JunctionCap = Cap(bot, pilot);
        return pilot.Drive(dt, true, RaceManager.Others(bot.Body));
    }

    /// <summary>The traffic whose junction rules a bot's body drives under: its region's host on a server, the client's traffic offline.</summary>
    public static Traffic? TrafficFor(FootPlayer body)
    {
        if (ServerTraffic.Instance is { } server)
        {
            var region = body.Region ?? ServerRegions.Instance?.Main;
            return region != null && server.Hosts.TryGetValue(region.Id, out var host) ? host.Sim : null;
        }
        return Traffic.Current;
    }

    /// <summary>What the junction ahead allows the bot's car now (m/s, +∞ nothing holds it), from its guest's last step.</summary>
    public static float Cap(Bot bot, AutoPilot pilot)
    {
        var body = bot.Body;
        var drive = bot.Drive;
        var traffic = TrafficFor(body);
        if (traffic is null || !GodotObject.IsInstanceValid(traffic)) { Drop(bot); return float.MaxValue; }
        if (!ReferenceEquals(traffic, drive.Rules)) { Drop(bot); drive.Rules = traffic; }
        var guest = drive.Guest = traffic.GuestOf((long)body.GetInstanceId());
        bool same = traffic.SameOrigin(body.Origin);
        var origin = body.Origin;
        if (!same && origin is null) return float.MaxValue;
        Vector3 ToSim(Vector3 p) => same ? p : traffic.ToSim(origin!.ToGlobal(p));
        var pos = body.GlobalPosition;
        guest.Position = ToSim(pos);
        guest.Velocity = same ? body.WorldVelocity : ToSim(pos + body.WorldVelocity) - guest.Position;
        double now = Core.GameClock.Now;
        if (now - drive.AheadAt >= AheadEvery || guest.Ahead.Count < 2)
        {
            drive.AheadAt = now;
            guest.Ahead.Clear();
            var route = pilot.Route;
            int from = route.NearestCentre(pos);
            float start = route.Arc[from];
            for (int i = from; i < route.Centre.Count && route.Arc[i] - start <= AheadMetres; i++) guest.Ahead.Add(ToSim(route.Centre[i]));
        }
        return guest.OnGraph ? guest.Limit : float.MaxValue;
    }

    /// <summary>Out of its guest (it got out, or another traffic serves it now).</summary>
    public static void Drop(Bot bot)
    {
        var drive = bot.Drive;
        if (drive.Rules is { } traffic && GodotObject.IsInstanceValid(traffic)) traffic.DropGuest((long)bot.Body.GetInstanceId());
        drive.Rules = null;
        drive.Guest = null;
        drive.AheadAt = double.NegativeInfinity;
        if (drive.Pilot is { } pilot) pilot.JunctionCap = float.MaxValue;
    }
}

using Godot;
using UnitSport.Bots;
using UnitSport.Core;
using UnitSport.Interiors;

namespace UnitSport.Occasions.Festivals.Furcon;

public partial class FurconBotsProbe
{
    /// <summary>A bot inside that is not at its goal and kept within <see cref="JamRadius"/> for this long is jammed, s.</summary>
    private const double JamSeconds = 60;
    private const float JamRadius = 1.5f;

    /// <summary>The programme a soak goes through, a slot each <c>--botsoak-slot</c> seconds: every one sends the crowd to other rooms of the two buildings.</summary>
    private static readonly (int Day, double Hour, string What)[] SoakSlots =
    [
        (2, 14.5, "the den"), (2, 19.0, "dinner"), (2, 22.0, "the party"), (3, 10.5, "the morning"), (3, 15.0, "the den again"), (3, 20.25, "the puppets"),
        (3, 23.5, "the campfire"), (4, 12.5, "lunch"), (4, 15.5, "the contest"), (4, 4.0, "the small hours"), (4, 22.0, "the last party"),
    ];

    private sealed class Stay
    {
        public Vector3 Anchor;
        public double At, OnWay;
        public bool Counted;
    }

    /// <summary>
    /// <c>--botsoak</c> (real tiles on this machine only, as <c>--botreal</c>; <c>--furconbotcount 30</c>): the crowd lives <c>--botsoak-seconds</c> (7200) of simulated time at the
    /// real hotel and hostel while the programme goes round, and every bot inside is watched once a second. The physics steps are the game's own 1/60 s; headless with
    /// <c>--fixed-fps 60</c> they run as fast as the machine can, so nothing is coarser than in play. Fails when a bot inside and not at its goal kept within
    /// 1.5 m for over a minute, or took over <c>--botsoak-way</c> (300) s from one goal to the next or to the street.
    /// </summary>
    private async Task Soak()
    {
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null && FurconSite.Instance is { Built: true }, 240)) { Fail("no convention on the real site"); return; }
        var svc = FurconService.Instance!;
        double length = CmdDouble("--botsoak-seconds", 7200), slot = CmdDouble("--botsoak-slot", 480), wayLimit = CmdDouble("--botsoak-way", 300);
        double t0 = BotDirector.Clock, nextSlot = 0, nextLine = 300;
        var wall = System.Diagnostics.Stopwatch.StartNew();
        var stays = new Dictionary<long, Stay>();
        var jams = new List<string>();
        double worst = 0, worstWay = 0, inside = 0, samples = 0;
        int k = 0, slow = 0;
        while (BotDirector.Clock - t0 < length)
        {
            double t = BotDirector.Clock - t0;
            if (t >= nextSlot)
            {
                nextSlot += slot;
                var (day, hour, what) = SoakSlots[k++ % SoakSlots.Length];
                await Hour(svc, new DateOnly(2027, 10, 26 + day), day, hour, what);
                GD.Print($"{Log} soak t{t:F0}: {what}");
            }
            foreach (long id in svc.BotIds)
            {
                if (BotDirector.Instance?.Get(id) is not { Brain: FurconBrain brain } bot) continue;
                var body = bot.Body;
                if (!body.Indoors || brain.VisitAtGoal || body.Sitting) { End(id, t); continue; }
                inside++;
                if (!stays.TryGetValue(id, out var stay)) stays[id] = stay = new Stay { Anchor = body.GlobalPosition, At = t, OnWay = t };
                if (stay.Anchor.DistanceTo(body.GlobalPosition) > JamRadius) (stay.Anchor, stay.At, stay.Counted) = (body.GlobalPosition, t, false);
                worst = Math.Max(worst, t - stay.At);
                worstWay = Math.Max(worstWay, t - stay.OnWay);
                if (t - stay.At <= JamSeconds || stay.Counted) continue;
                stay.Counted = true;
                string where = InteriorManager.Instance?.BotInterior(body) is var (l, p) ? $"{l.Type} plan {p.AffineInverse() * body.GlobalPosition}" : "?";
                jams.Add($"t{t:F0} {body.Name} {where} ({brain.Status})");
                GD.Print($"{Log} JAM {jams[^1]}");
            }
            foreach (long id in stays.Keys.ToList()) if (!svc.BotIds.Contains(id)) End(id, t);
            samples++;
            Fallen(svc);
            if (t >= nextLine)
            {
                nextLine += 300;
                GD.Print($"{Log} soak t{t:F0} (wall {wall.Elapsed.TotalSeconds:F0} s): {svc.BotIds.Count} bots, {stays.Count} on their way inside, {jams.Count} jams, longest still {worst:F0} s, longest way {worstWay:F0} s; {BotVisit.Rescues} let out; {Doing(svc)}");
            }
            await Seconds(1);
        }
        GD.Print($"{Log} soak of {BotDirector.Clock - t0:F0} simulated seconds in {wall.Elapsed.TotalSeconds:F0} s: {svc.BotsSpawned} bots came, {inside / Math.Max(1, samples):F1} on their way inside at a time, {BotVisit.Rescues} let out by the last resort");
        Expect(svc.MostBots >= Math.Min(28, FurconBots.Cap - 2), $"the crowd was there ({svc.MostBots} at most)");
        Expect(inside > length / 2, $"and walked about inside ({inside:F0} bot seconds)");
        Expect(jams.Count == 0, $"no bot stood jammed inside for over {JamSeconds:F0} s ({jams.Count}; the longest stood {worst:F0} s){string.Concat(jams.Take(12).Select(j => "\n  " + j))}");
        Expect(slow == 0, $"and none was over {wayLimit:F0} s on one way inside ({slow}; the longest {worstWay:F0} s)");
        Expect(_fallen.Count == 0, $"no bot fell out of the world ({string.Join(", ", _fallen)})");

        void End(long id, double t)
        {
            if (!stays.Remove(id, out var stay) || t - stay.OnWay <= wayLimit) return;
            slow++;
            GD.Print($"{Log} SLOW {id}: {t - stay.OnWay:F0} s on its way inside, till t{t:F0}");
        }
    }
}

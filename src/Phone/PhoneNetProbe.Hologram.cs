using System.Threading.Tasks;
using Godot;
using UnitSport.Core;

namespace UnitSport.Phone;

/// <summary>
/// <c>--phonenet A|B --holonet</c> (driven by <c>tools/hologramnetcheck.sh</c>, #1827): the hologram's close bands read the
/// terrain tiles through a connected client's tile source, from the server. A opens the hologram and zooms into the two
/// closest bands; it counts the tile requests, the time until each relief is built and the frame times while the tiles come.
/// B, connected too, keeps its own frame times and the round trip to the server over the same stretch: neither stalls.
/// </summary>
public partial class PhoneNetProbe
{
    private static bool Holo => CmdArgs.Has("--holonet");

    /// <summary>
    /// The budgets: a relief (the lattice's) shown within this many seconds of the zoom, the tiles' refine within the second
    /// (a cold cache over loopback), no frame longer than this (ms).
    /// </summary>
    private const double HoloBuildBudget = 2.0, HoloRefineBudget = 10.0, HoloFrameBudgetMs = 30.0;

    private async Task RunHoloA()
    {
        bool ready = false;
        for (int i = 0; i < 40 && !ready; i++)
        {
            Say("hello");
            ready = await Heard("B", "ready", 3);
        }
        if (!ready || PhoneController.Instance is not { } phone || Me is not { } me) { Fail("B never got ready, or no phone"); return; }
        // settled ground first: the terrain round the spawn streamed, so the hologram's tiles are what is measured
        await Until(() => me.IsOnFloor(), 30);
        await Seconds(4.0);
        Expect(phone.TakeOut(), "A takes the phone out");
        await Seconds(1.0);
        phone.Open(PhoneScreens.Page.Map);
        await Seconds(1.0);
        phone.ToggleHologram();
        var holo = phone.Hologram;
        Expect(await Until(() => holo.Builds > 0 && !holo.Building, 30), $"the hologram comes up ({holo.Builds} build(s))");
        // band by band in to the closest: the two close bands read the tiles
        for (int band = holo.Band + 1; band < PhoneHologram.Bands; band++)
        {
            int builds = holo.Builds, asked = holo.TileRequests;
            bool close = band >= PhoneHologram.Bands - 2;
            if (close) Say($"loading {band}");
            double from = RealClock.Now, worst = 0;
            int over = 0, frames = 0;
            int steps = 0;
            while (holo.Band < band && steps++ < 12)
            {
                holo.ZoomBy(1);
                await Seconds(0.25);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            double last = RealClock.Now;
            // the frames from the zoom until the band's relief is committed, and a second past it
            double until = double.MaxValue;
            while (RealClock.Now < until && RealClock.Now - from < 20)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                double now = RealClock.Now, ms = (now - last) * 1000;
                last = now;
                frames++;
                worst = System.Math.Max(worst, ms);
                if (ms > HoloFrameBudgetMs) over++;
                if (until == double.MaxValue && holo.Builds > builds && !holo.Building && holo.Band == band) until = now + 1.0;
            }
            int requests = holo.TileRequests - asked;
            double built = holo.FirstBuildSeconds, refined = holo.LastBuildSeconds;
            Note(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"band {band}: {requests} tile request(s), tiles in {(requests > 0 ? holo.LastTilesSeconds : 0):F2} s, a relief {built:F2} s after the ask, refined {refined:F2} s, {holo.Relief?.FineNodes ?? 0} node(s) of the tiles; frames: {frames}, worst {worst:F1} ms, {over} over {HoloFrameBudgetMs:F0} ms"));
            if (!close) continue;
            Say($"loaded {band}");
            Expect(holo.Builds > builds && holo.Band == band, $"band {band}'s relief is built");
            Expect(built <= HoloBuildBudget, $"band {band}: a relief within {HoloBuildBudget:F0} s of the ask ({built:F2} s)");
            Expect(refined <= HoloRefineBudget, $"band {band}: the tiles' relief within {HoloRefineBudget:F0} s ({refined:F2} s)");
            Expect(over == 0, $"band {band}: no frame over {HoloFrameBudgetMs:F0} ms while the tiles came (worst {worst:F1} ms)");
            var b = await HeardStarting("B", $"band {band} ", 15);
            Expect(b != null && b.Contains(" ok"), $"B kept going meanwhile ({b ?? "nothing heard"})");
        }
        Expect((holo.Relief?.FineNodes ?? 0) > 0, "the closest band has the tiles' heights over the network");
        phone.PutAway();
        await Until(() => !phone.IsOut, 4);
        Say("done");
    }

    /// <summary>
    /// B stalled: a frame or the round trip to the server past this (ms). B draws nothing of A's hologram, so its frames only
    /// show a server or network stall; a headless B on a shared PC has 20-30 ms frames anyway (its quiet worst is logged).
    /// </summary>
    private const double StallMs = 100.0;

    private static void Note(string what) => GD.Print($"[phonenet] {what}");

    private async Task RunHoloB()
    {
        if (!await Heard("A", "hello", 90)) { Fail("A never said hello"); return; }
        // B's own worst frame with nothing going on, on this machine: what a stall is told from
        double quiet = 0, at = RealClock.Now;
        for (double end = at + 4.0; RealClock.Now < end;)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            quiet = System.Math.Max(quiet, (RealClock.Now - at) * 1000);
            at = RealClock.Now;
        }
        Note(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"B quiet: worst frame {quiet:F1} ms"));
        Say("ready");
        for (int k = PhoneHologram.Bands - 2; k < PhoneHologram.Bands; k++)
        {
            string band = k.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!await Heard("A", $"loading {band}", 120)) { Fail($"A never zoomed in to band {band}"); return; }
            double worst = 0, rtt = 0, last = RealClock.Now;
            int over = 0;
            var done = Heard("A", $"loaded {band}", 30);
            while (!done.IsCompleted)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                double now = RealClock.Now, ms = (now - last) * 1000;
                last = now;
                worst = System.Math.Max(worst, ms);
                if (ms > StallMs) over++;
                rtt = System.Math.Max(rtt, Net.ClockSync.Rtt * 1000);
            }
            bool ok = over == 0 && rtt < StallMs;
            Note(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"while A loaded band {band}: worst frame {worst:F1} ms, {over} over {StallMs:F0} ms, round trip at most {rtt:F0} ms"));
            Expect(ok, $"B did not stall while A loaded band {band} (worst frame {worst:F1} ms, round trip {rtt:F0} ms)");
            Say(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"band {band} {(ok ? "ok" : "stalled")} {worst:F0}ms rtt{rtt:F0}"));
        }
        await Heard("A", "done", 30);
    }
}

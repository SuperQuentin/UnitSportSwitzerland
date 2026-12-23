using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconbotsnet A</c> with <c>--connect</c> (driven by <c>tools/furconbotsnetcheck.sh</c>, #2342 phase 6): a server on the flat fixture with
/// <c>--furconbotsroom</c> (<see cref="FurconBotsRoom"/>: a synthetic hotel round the origin, the village and the terrace 90 m out) at the dance contest's hour.
/// The one client stands on the apron: it sees the convention's bots arrive from far away as bodies of its own copy, most of them in suits, a crowd around the
/// stage and at least two other places; it signs up and dances on its turn, cheers nobody, and the server's end of the round pays it first place while a bot, though
/// it had more cheers, is not placed (the script reads the server's log: no Batzen to a bot, who left when the client went).
/// </summary>
public partial class FurconBotsNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--furconbotsnet");

    public FurconBotsNetProbe(ItemController items) : base(items, "furconbotsnet", "FB") { }
    public FurconBotsNetProbe() : this(null!) { }

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150, () => FurconService.Instance != null)) return;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        try { await Check(); }
        catch (Exception e) { Expect(false, $"threw: {e.Message}"); }
        await Finish(1.5);
    }

    private List<FootPlayer> Bodies() => GetParent().GetNodeOrNull("Players")?.GetChildren().OfType<FootPlayer>().Where(p => p.Npc || p.Bot).ToList() ?? [];

    private async Task Check()
    {
        var svc = FurconService.Instance!;
        var me = Me!;
        float ground = me.GlobalPosition.Y;
        me.GlobalPosition = new Vector3(0, ground + 0.3f, 0);
        me.Velocity = Vector3.Zero;
        Expect(await Until(() => svc.State.Now.Any(i => i.Activity == FurconActivity.DanceContest), 60), "the dance contest is on (the server's hour)");
        Expect(await Until(() => Bodies().Count >= 12, 120), $"bots arrive: {Bodies().Count} bodies of the server's crowd are here");
        Expect(Bodies().All(b => b.GlobalPosition.DistanceTo(me.GlobalPosition) > 0.1f), "they are other bodies");
        int suits = Bodies().Count(b => !string.IsNullOrEmpty(b.FursuitCode));
        Expect(suits >= Bodies().Count / 2, $"most of them are in fursuits ({suits} of {Bodies().Count}, suits reach this client)");
        Expect(await Until(() => Bodies().Count(b => b.GlobalPosition.DistanceTo(me.GlobalPosition) < 30) >= 5, 150), "a crowd gathers within thirty metres of the stage");
        Expect(await Until(() => Bodies().Count(b => b.GlobalPosition.DistanceTo(me.GlobalPosition) is > 40 and < 140) >= 1 || svc.Contest.Open, 150), "and the others are elsewhere");
        // the crowd before the stage faces it on this client too: the server turns its bots (an audience, a dancer), their copies here turn the same way
        // (playtest of 18 Dec 2026, note 4: dancers looked about at random). The stage is the synthetic hotel's, which this client plans the same.
        if (FurconBotsRoom.Plan() is { } hotel && ConPlaces.StageOf(hotel) is { } st)
        {
            var (ax, az) = st.Geo.ToPlan(0, st.Geo.Depth / 2 + 1.5f);
            var (sx, sz) = st.Geo.ToPlan(0, 0);
            var stage = new Vector3(sx - ax, 0, sz - az);
            // standing: moved under 5 cm since the last look (a copy's Velocity is not its owner's)
            var last = new Dictionary<FootPlayer, Vector3>();
            List<float> Off()
            {
                var list = new List<float>();
                foreach (var b in Bodies())
                {
                    var at = b.GlobalPosition;
                    bool still = last.TryGetValue(b, out var was) && was.DistanceTo(at) < 0.05f;
                    last[b] = at;
                    if (!still || new Vector2(at.X - stage.X, at.Z - stage.Z).Length() is <= 3f or >= 14f) continue;
                    list.Add(Mathf.RadToDeg(Mathf.Abs(Mathf.AngleDifference(b.Rotation.Y, Mathf.Atan2(-(stage.X - at.X), -(stage.Z - at.Z))))));
                }
                return list;
            }
            bool Faced() => Off() is { Count: >= 4 } off && off.Count(a => a <= 40f) >= off.Count * 3 / 4;
            Expect(await Until(Faced, 90), $"the bots standing before the stage face it here ({string.Join(" ", Off().Select(a => a.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)))} degrees off)");
        }
        // the human enters and dances; it cheers nobody
        Expect(await Until(() => svc.Contest.Phase == ContestPhase.SignUp, 150), "the contest opens for sign-ups");
        svc.AskSignUp();
        Expect(await Until(() => svc.Contest.SignedUp, 20), "the human signed up");
        int emote = 0;
        double next = 0;
        double t0 = GameClock.Now;
        bool botOnList = false;
        while (svc.Contest.Phase != ContestPhase.Results && GameClock.Now - t0 < 420)
        {
            var c = svc.Contest;
            if (c.Peers.Any(p => PlayerReplication.IsBotId(p))) botOnList = true;
            double now = GameClock.Now;
            if (c.Phase == ContestPhase.Turn && c.Cheering(FurconService.SharedNow()) && c.DancerPeer == Multiplayer.GetUniqueId())
            {
                if (now >= next) { me.DanceId = FootPlayer.EmoteDanceBase + new[] { 1, 10, 22 }[emote++ % 3]; next = now + 6; }
            }
            else me.DanceId = 0;
            await Seconds(0.5);
        }
        me.DanceId = 0;
        Expect(svc.Contest.Phase == ContestPhase.Results, "the round ended");
        Expect(botOnList, "a bot was on the list");
        // the visitor goes: wait for the server's crowd to leave (bots are freed once nobody is in sight)
        me.GlobalPosition = new Vector3(0, ground + 3, 900);
        me.Velocity = Vector3.Zero;
        Expect(await Until(() => Bodies().Count == 0, 180), $"the crowd leaves once the visitor does ({Bodies().Count} left)");
    }
}

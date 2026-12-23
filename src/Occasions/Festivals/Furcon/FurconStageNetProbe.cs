using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconstagenet A|B</c> with <c>--connect</c> and <c>--stagescene contest|show|party</c> (driven by <c>tools/furconstagenetcheck.sh</c>, #2342 phase 4): a
/// server on the flat fixture with <c>--furconstageroom</c> (<see cref="InstallRoom"/>: the dedicated server has no interior manager, so a synthetic hotel's
/// ballroom stands round the world's origin: a peer at world (x, z) is at plan point apron + (x, z), and outside the room it is nowhere). The clients hang the same
/// stage in a holder at that offset. <b>contest</b>: A and B sign up, the server fixes the order, each dances on its turn and cheers the other's once (a second
/// cheer does not count), B sees A as the dancer and dancing, the places and the rosette arrive. <b>show</b>: both watch the puppet show from the ballroom and read
/// the puppets' poses at the same shared-clock instant, which must be the same; the server stamps both at the end.
/// </summary>
public partial class FurconStageNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--furconstagenet");

    private static string Scene => CmdArgs.Value("--stagescene") ?? "contest";

    private InteriorLayout _hotel = null!;
    private StageGeo _geo;
    private int _floor, _roomIdx;
    private Node3D _holder = null!;
    private FurconStage? _stage;

    public FurconStageNetProbe(ItemController items) : base(items, "furconstagenet", "FS") { }
    public FurconStageNetProbe() : this(null!) { }

    /// <summary>The synthetic ballroom, planned the same on the server and the clients.</summary>
    private static (InteriorLayout Hotel, StageGeo Geo, int Floor, int Room)? Plan()
    {
        var hotel = FurconInsideProbe.Synthetic(Landmarks.Con[0], 50, 32, 21);
        if (hotel == null || ConPlaces.StageOf(hotel) is not { } s) return null;
        return (hotel, s.Geo, s.Floor, hotel.Floors[s.Floor].Rooms.IndexOf(s.Room));
    }

    private static (float X, float Z) ApronOf(StageGeo g) => g.ToPlan(0, g.Depth / 2 + 1.5f);

    /// <summary>Server (<c>--furconstageroom</c>): every peer stands in the ballroom at its world offset from the apron's point, or nowhere outside the room.</summary>
    public static void InstallRoom(FurconService svc)
    {
        if (Plan() is not { } p) { GD.PushWarning("[furconstage] no synthetic ballroom"); return; }
        var (hotel, geo, floor, room) = p;
        var (ax, az) = ApronOf(geo);
        var r = hotel.Floors[floor].Rooms[room];
        FurconInteriors.Override = peer =>
        {
            if (svc.BodyOf?.Invoke(peer) is not { } b || !GodotObject.IsInstanceValid(b)) return null;
            float x = b.GlobalPosition.X + ax, z = b.GlobalPosition.Z + az;
            return r.Holds(x, z) ? new InsideAt(hotel, floor, room, new Vector3(x, hotel.FloorY(floor) + 0.9f, z)) : null;
        };
        GD.Print($"[furconstage] the server's ballroom stands round the origin (apron at plan {ax:F1}, {az:F1})");
    }

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150, () => FurconService.Instance != null)) return;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        try
        {
            if (Plan() is not { } p) { Fail("no synthetic ballroom"); return; }
            (_hotel, _geo, _floor, _roomIdx) = p;
            var (ax, az) = ApronOf(_geo);
            float ground = Me!.GlobalPosition.Y;
            _holder = new Node3D { Name = "StageHolder", Position = new Vector3(-ax, ground - _hotel.FloorY(_floor), -az) };
            GetParent().AddChild(_holder);
            _stage = FurconStage.AddTo(_holder, _hotel);
            Expect(_stage != null, "the stage stands (the same plan as the server's)");
            // each client on its own spot on the apron, a metre either side
            Me.GlobalPosition = new Vector3(_role == "A" ? -1.2f : 1.2f, ground + 0.3f, 0);
            Me.Velocity = Vector3.Zero;
            if (Scene == "show") await Show();
            else if (Scene == "party") await Party();
            else await Contest();
        }
        catch (Exception e) { Expect(false, $"threw: {e.Message}"); }
        await Finish(1.5);
    }

    private FootPlayer? Other()
    {
        var own = Multiplayer.GetUniqueId().ToString();
        foreach (var child in GetParent().GetNodeOrNull("Players")?.GetChildren() ?? new Godot.Collections.Array<Node>())
            if (child is FootPlayer { Npc: false } p && p.Name != own) return p;
        return null;
    }

    private int Count(ItemId id)
    {
        int n = 0;
        for (int i = 0; i < Inventory.Size; i++) if (_items.Inventory[i].Id == id) n += _items.Inventory[i].Count;
        return n;
    }

    private async Task Contest()
    {
        var svc = FurconService.Instance!;
        var me = Me!;
        long id = Multiplayer.GetUniqueId();
        Expect(await Until(() => svc.State.Now.Any(i => i.Activity == FurconActivity.DanceContest), 60), "the dance contest is on (the server's 15:30 on day 4)");
        Expect(await Until(() => Other() != null, 120), "the other client is here");
        Say("here");
        Expect(await Heard(_role == "A" ? "B" : "A", "here", 120), "both are in the ballroom");
        // A signs up first, B after: the list takes both
        if (_role == "B") await Seconds(3);
        svc.AskSignUp();
        Expect(await Until(() => svc.Contest.SignedUp, 20), "signed up (the server's answer)");
        Expect(await Until(() => svc.Contest.Peers.Length == 2, 60), $"both are on the list ({svc.Contest.Peers.Length})");
        var cheered = new HashSet<int>();
        var heard = new HashSet<int>();
        bool sawDancing = false;
        double t0 = Time.GetTicksMsec() / 1000.0;
        while (svc.Contest.Phase != ContestPhase.Results && Time.GetTicksMsec() / 1000.0 - t0 < 300)
        {
            var c = svc.Contest;
            double now = FurconService.SharedNow();
            if (c.Phase == ContestPhase.Turn && c.Cheering(now))
            {
                if (heard.Add(c.Turn))
                    Expect(await Until(() => svc.SongId >= 0 && Math.Abs(svc.SongStart - svc.Contest.TurnStart) < 0.001, 5),
                        FormattableString.Invariant($"turn {c.Turn} has its song, from its beginning at the turn's start (CD {svc.SongId}, {svc.SongStart - c.TurnStart:F2} s off)"));
                if (c.DancerPeer == id) me.DanceId = FootPlayer.EmoteDanceBase + 1;
                else
                {
                    me.DanceId = 0;
                    if (!sawDancing && Other() is { DanceId: not 0 }) sawDancing = true;
                    if (cheered.Add(c.Turn))
                    {
                        Expect(c.DancerPeer == Other()?.Name.ToString().ToInt(), $"{_role} sees the other as the dancer on ({c.DancerPeer})");
                        Expect(await Until(() => Other() is { DanceId: not 0 }, 15), "and its copy here is dancing");
                        Expect(FurconStage.InteractionFor(me)?.Text.Contains("Cheer for") == true, "E offers a cheer");
                        svc.AskCheer();
                        Expect(await Until(() => svc.Contest.Cheered && svc.Contest.DancerCheers >= 1, 15), $"the cheer counted ({svc.Contest.DancerCheers})");
                        svc.AskCheer();
                        await Seconds(1.5);
                        Expect(Math.Abs(svc.Contest.DancerCheers - 1f) < 0.01f, $"a second cheer does not ({svc.Contest.DancerCheers})");
                    }
                }
            }
            else if (c.Phase == ContestPhase.Turn) me.DanceId = 0;
            await Seconds(0.4);
        }
        me.DanceId = 0;
        Expect(svc.Contest.Phase == ContestPhase.Results, $"the round reached its results ({svc.Contest.Phase})");
        Expect(cheered.Count == 1, $"each client cheered the other's turn once ({cheered.Count})");
        int mine = Array.IndexOf(svc.Contest.Peers, id);
        Expect(mine >= 0 && svc.Contest.Places[mine] is >= 1 and <= 2, $"both place: the cheer of the other is a vote ({string.Join(",", svc.Contest.Places)})");
        Expect(await Until(() => Count(ItemId.RosetteGold) + Count(ItemId.RosetteSilver) == 1, 20), "and a rosette reached the pack");
        Expect(await Until(() => FurconStageHud.Instance?.CardText.Contains("results") == true, 5), "the results card is up");
    }

    /// <summary>The dance party: B joins while a song plays and is told which and since when; both speakers want the same second of it.</summary>
    private async Task Party()
    {
        var svc = FurconService.Instance!;
        Expect(await Until(() => svc.SongId >= 0 && _stage!.MusicOn, 120), "the party's music is on");
        double start = svc.SongStart, into = FurconService.SharedNow() - start;
        GD.Print(FormattableString.Invariant($"[furconstagenet] the song is on: CD {svc.SongId} since {start:F3}, {into:F1} s in"));
        // against this process's own age, not a fixed 5 s: a quick start got here 5.0 s in and failed
        double age = Time.GetTicksMsec() / 1000.0;
        if (_role == "B") Expect(into > age, FormattableString.Invariant($"it was on before this client came ({into:F2} s in, this client started {age:F2} s ago)"));
        Expect(Math.Abs(_stage!.Speaker!.WantedPosition - (FurconService.SharedNow() - start)) < 0.05, "the speaker plays that second of it");
        string song = FormattableString.Invariant($"song {svc.SongId} {start:F2}");
        Expect(await Until(() => Other() != null, 200), "the other client is here");
        Say(song);
        // the same song and start on both, unless it ended in the meantime (then both have the next one)
        Expect(await Heard(_role == "A" ? "B" : "A", song, 60), $"the other hears the same ({song})");
    }

    private async Task Show()
    {
        var svc = FurconService.Instance!;
        Expect(await Until(() => svc.State.Now.Any(i => i.Activity == FurconActivity.PuppetShow), 60), "the puppet show is on (the server's 20:06 on day 3)");
        Expect(await Until(() => Other() != null, 120), "the other client is here");
        // wait for a show that has not started yet: the server starts one when a human is in the ballroom
        Expect(await Until(() => svc.ShowStart > FurconService.SharedNow() + 2, 200), "the server announces a show a few seconds ahead");
        double start = svc.ShowStart;
        Say("start");
        Expect(await Until(() => FurconService.SharedNow() >= start + 31.5, 60), "31 s into the show");
        var m = _stage!.PoseOf(Puppet.Murmel);
        var z = _stage.PoseOf(Puppet.Zottel);
        Expect(m == PuppetTimeline.Of(Puppet.Murmel, 31.5f).Pose && z == PuppetTimeline.Of(Puppet.Zottel, 31.5f).Pose, $"the poses are the timeline's ({m}, {z})");
        Expect(_stage.CurtainOpen > 0.99f, "the curtain is open");
        Say($"pose {m} {z}");
        string other = _role == "A" ? "B" : "A";
        Expect(await Heard(other, $"pose {m} {z}", 30), $"the other client saw the same: {m} and {z}");
        Expect(await Until(() => FurconStageHud.Instance?.SubtitleText.Length > 0 || _stage.VoicesPlayed > 0, 20), "a subtitle or a voice came by");
        Expect(await Until(() => FurconService.SharedNow() >= start + PuppetTimeline.Duration + 1, 90), "the show ends");
        await Seconds(2);
    }
}

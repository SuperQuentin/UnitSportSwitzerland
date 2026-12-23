using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Audio.Cd;
using UnitSport.Occasions.Festivals.Fasnacht;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconhostnet A|B --hostscene bar</c> with <c>--connect</c> (driven by <c>tools/furconhostnetcheck.sh</c>, #2342 playtest note 9): a dedicated server on the
/// flat fixture with <c>--furconhostroom bar</c> (<see cref="InstallRoom"/>: it has no interior manager, so the synthetic hotel's room stands round the world's
/// origin, the counter's front before it), and two clients with the same hosts in a holder there. What A asks of the barman, B sees: the drink handed over at A's
/// place, his line; what is A's alone (the wait, a refusal) stays A's. <c>dj</c> (note 5): the server burns two click tracks (<c>--cdfixture</c>); A forges
/// answers and is refused, then plays well and is taken; B hears the DJ, reads who asked and has the same song at the same second in its speaker, and so has
/// C, who joins while it plays. The DJ's headphones too: B sees them on A's head and not on the DJ's while A plays, and is told to wait; then B has them on as C joins, and C sees that.
/// </summary>
public partial class FurconHostNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--furconhostnet");

    private static string Scene => CmdArgs.Value("--hostscene") ?? "bar";

    public FurconHostNetProbe(ItemController items) : base(items, "furconhostnet", "FH") { }
    public FurconHostNetProbe() : this(null!) { }

    /// <summary>The hotel, the host's counter, and the plan point a metre before it that stands at the world's origin; the same on the server and the clients.</summary>
    private static (InteriorLayout Hotel, FurniturePlan Piece, Vector3 Front, int Room)? Plan(string scene)
    {
        var type = scene == "bar" ? FurnitureType.BarCounter : FurnitureType.DjBooth;
        if (FurconInsideProbe.Synthetic(Landmarks.Con[0], 50, 32, 21) is not { } hotel || hotel.Furniture.FirstOrDefault(f => f.Type == type) is not { } p) return null;
        var front = new Vector3(p.X, hotel.FloorY(p.Floor), p.Z) + new Basis(Vector3.Up, p.Turns * Mathf.Pi / 2) * new Vector3(0, 0, p.D / 2 + 1f);
        int room = InteriorNav.RoomAt(hotel.Floors[p.Floor], new Vector2(front.X, front.Z));
        return room < 0 ? null : (hotel, p, front, room);
    }

    /// <summary>Server (<c>--furconhostroom bar|dj</c>): every peer stands in the host's room at its world offset from the counter's front, or nowhere outside it.</summary>
    public static void InstallRoom(FurconService svc, string scene)
    {
        if (Plan(scene) is not { } p) { GD.PushWarning("[furconhost] no synthetic hotel"); return; }
        var r = p.Hotel.Floors[p.Piece.Floor].Rooms[p.Room];
        FurconInteriors.Override = peer =>
        {
            if (svc.BodyOf?.Invoke(peer) is not { } b || !GodotObject.IsInstanceValid(b)) return null;
            float x = b.GlobalPosition.X + p.Front.X, z = b.GlobalPosition.Z + p.Front.Z;
            return r.Holds(x, z) ? new InsideAt(p.Hotel, p.Piece.Floor, p.Room, new Vector3(x, p.Front.Y + 0.9f, z)) : null;
        };
        GD.Print($"[furconhost] the server's {scene} stands before the origin");
    }

    private Vector3 _along;
    private float _ground;

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150, () => FurconService.Instance != null)) return;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        try
        {
            if (Plan(Scene) is not { } p) { Fail("no synthetic hotel"); return; }
            _ground = Me!.GlobalPosition.Y;
            var holder = new Node3D { Name = "HostHolder", Position = new Vector3(-p.Front.X, _ground - p.Front.Y, -p.Front.Z) };
            GetParent().AddChild(holder);
            FurconHost.AddTo(holder, p.Hotel);
            if (Scene == "dj") FurconStage.AddTo(holder, p.Hotel);   // the room's speaker
            _along = new Basis(Vector3.Up, p.Piece.Turns * Mathf.Pi / 2) * Vector3.Right;
            Stand(_role == "A" ? -0.5f : 0.6f);
            if (_role != "C")
            {
                Expect(await Until(() => Other() != null, 120), "the other client is here");
                Say("here");
                Expect(await Heard(Peer, "here", 120), "both stand at the counter");
            }
            if (Scene == "bar") await Bar(); else await Dj();
        }
        catch (Exception e) { Expect(false, $"threw: {e.Message}\n{e.StackTrace}"); }
        await Finish(1.5);
    }

    /// <summary>What the room's speaker is at, a peer late or not: the server's song, its audio here and in step.</summary>
    private async Task Hears(FurconService svc, int cd)
    {
        Expect(await Until(() => svc.SongId == cd, 150), $"CD {cd} is on here ({svc.SongId})");   // the one on (140 s) plays out first
        Expect(await Until(() => svc.AskedBy(cd) == "Asker", 10), $"under the name of who asked ({svc.AskedBy(cd)})");
        var speaker = FurconStage.Instance?.Speaker;
        Expect(await Until(() => (speaker = FurconStage.Instance?.Speaker) is { On: true } s && s.LoadedCd == cd && !double.IsNaN(s.HeardPosition), 60), $"the room's speaker has it, fetched from the server ({speaker?.LoadedCd})");
        Expect(speaker != null && Math.Abs(speaker.StartedAt - svc.SongStart) < 0.001, "started when the server says");
        Expect(speaker != null && await Until(() => Math.Abs(speaker.HeardPosition - speaker.WantedPosition) < 0.3, 15), FormattableString.Invariant($"and is where the shared clock says ({speaker?.HeardPosition:F2} s, {speaker?.WantedPosition:F2})"));
    }

    private async Task Dj()
    {
        var svc = FurconService.Instance!;
        Expect(await Until(() => PartyRules.PartyOn(svc.State.Now), 60), "a dance party is on");
        var man = FurconHost.Dj;
        Expect(man is { Figure.Mesh: not null }, "the DJ stands in his booth here");
        if (man == null) return;
        int[] Songs() => CdLibrary.Instance?.All.Values.Where(FurconService.Askable).Select(c => c.Id).Where(i => i != svc.SongId).Order().ToArray() ?? [];
        Expect(await Until(() => svc.SongId >= 0 && Songs().Length > 0, 120), $"songs to ask for ({Songs().Length}, CD {svc.SongId} on)");
        if (Songs().Length == 0) return;
        // whose head the headphones are on here, near enough to be on it, and only there: there is one pair
        bool On(long wearer, SkinnedFigure? head) => svc.PhonesWearer == wearer && man.Phones is { Worn: true } p && p.Wearer == wearer && head != null && p.Head == head && p.GapTo(head) < 0.05f;
        if (_role == "C")
        {
            // B has them on since before C was here
            Expect(await Until(() => svc.PhonesWearer != 0, 30), "somebody has the DJ's headphones as one comes in");
            var b = GetParent().GetNodeOrNull($"Players/{svc.PhonesWearer}") as FootPlayer;
            Expect(await Until(() => On(svc.PhonesWearer, b?.HeadFigure), 10) && svc.PhonesWearer != Multiplayer.GetUniqueId(), $"on B's head, the DJ without ({b?.Name}, {man.Phones?.Head?.GetPath()})");
            Expect(double.IsPositiveInfinity(man.Phones!.Since), "found so, not seen handed over: the server told whoever came in");
            Say("seen");
            Expect(await Until(() => On(0, man.Figure), 60), "and later the DJ has them again");
            // late: the song has been on for a while, and it is the asked one
            await Hears(svc, svc.SongId);
            Expect(Net.ClockSync.ServerNow - svc.SongStart > 5, $"from the second it is at ({Net.ClockSync.ServerNow - svc.SongStart:F1} s), not from its beginning");
            return;
        }
        if (_role == "B")
        {
            string told = "";
            svc.DjAnswered += (who, yes, line, _) => { if (who == Multiplayer.GetUniqueId()) told = $"{yes}: {line}"; };
            long asker = long.Parse(Other()!.Name);
            Expect(await Until(() => On(asker, Other()?.HeadFigure), 150), "A has the DJ's headphones on, seen from here, and the DJ has none");
            Expect(Other()!.HeadFigure!.Layers == OwnBody.World && man.Phones!.IsVisibleInTree(), "drawn for everyone");
            svc.AskSong(Songs()[0]);
            Expect(await Until(() => told.Contains("headphones"), 15), $"B has to wait for them ({told})");
            Expect(await Until(() => man.Line.Contains("Good ears"), 150), $"the DJ tells the room ({man.Line})");
            int cd = svc.Requests.Count > 0 ? svc.Requests[^1].Cd : -1;
            Expect(cd >= 0 && svc.Requests[^1].Name == "Asker", "whose song is coming");
            Expect(await Until(() => On(0, man.Figure), 5), "the DJ has his headphones back");
            await Hears(svc, cd);
            Say("heard it");
            // C comes in: B takes the headphones now and keeps them until C has seen it
            Expect(await Until(() => GetParent().GetNodeOrNull("Players")?.GetChildren().OfType<FootPlayer>().Count(p => !p.Npc) >= 3, 120), "a third client connects");
            svc.AskSong(Songs().First(i => svc.AskedBy(i) == null));
            Expect(await Until(() => On(Multiplayer.GetUniqueId(), Me!.HeadFigure), 15), $"B has them on ({told})");
            Expect(await Heard("C", "seen", 60), "C has seen it");
            svc.SendSongTaps("");
            Expect(await Until(() => On(0, man.Figure), 5), "given up: he has them back");
            return;
        }
        // A: the real client's own calls, from the ask to the taps
        int want = Songs()[0], seed = 0;
        string said = "";
        svc.AuditionGiven += (_, s) => seed = s;
        svc.DjAnswered += (_, yes, line, _) => said = $"{yes}: {line}";
        svc.SendSongTaps("500,1000,1500");
        svc.AskSong(123456);
        Expect(await Until(() => said.Contains("don't have"), 15), $"a CD that is not there: refused ({said})");
        Stand(9f);
        await Seconds(1.5);
        said = "";
        svc.AskSong(want);
        Expect(await Until(() => said.StartsWith("False"), 15) && seed == 0, $"from across the room: refused ({said})");
        Stand(-0.5f);
        await Seconds(1.5);
        var song = await Asked();
        if (song == null) return;
        said = "";
        svc.SendSongTaps(GuggenWire.Encode(song.Due.Select((t, i) => t + (i % 3 - 1) * 0.03)));
        Expect(await Until(() => said.StartsWith("False"), 15), $"all the taps sent at once: refused ({said})");
        Expect(svc.Requests.Count == 0, "and nothing waits");
        said = "";
        svc.AskSong(want);
        Expect(await Until(() => said.Contains("ask again in"), 15), $"the wait is the server's ({said})");
        await Seconds(SongRules.WaitAfterNo + 1);
        song = await Asked();
        if (song == null) return;
        Expect(await Until(() => On(Multiplayer.GetUniqueId(), Me!.HeadFigure), 5), "his headphones are on one's own head");
        await Seconds(song.Seconds + 0.3);
        said = "";
        svc.SendSongTaps(GuggenWire.Encode(song.Due.Select((t, i) => t + (i % 3 - 1) * 0.03)));
        Expect(await Until(() => said.StartsWith("True"), 15), $"played well: taken ({said})");
        await Hears(svc, want);
        Expect(await Heard("B", "heard it", 60), "B heard it too");
        await Until(() => svc.PhonesWearer != 0, 120);   // C joins meanwhile, B with the headphones on
        await Until(() => svc.PhonesWearer == 0, 60);
        await Seconds(3);

        async Task<SongAudition?> Asked()
        {
            seed = 0;
            svc.AskSong(want);
            bool given = await Until(() => seed != 0, 15);
            Expect(given, $"the DJ listens ({said})");
            return given ? new SongAudition(seed, CdLibrary.Instance!.Find(want)!.Bpm) : null;
        }
    }

    private string Peer => _role == "A" ? "B" : "A";

    private void Stand(float along)
    {
        Me!.GlobalPosition = _along * along + Vector3.Up * (_ground + 0.3f);
        Me.Velocity = Vector3.Zero;
    }

    private FootPlayer? Other()
    {
        var own = Multiplayer.GetUniqueId().ToString();
        foreach (var child in GetParent().GetNodeOrNull("Players")?.GetChildren() ?? new Godot.Collections.Array<Node>())
            if (child is FootPlayer { Npc: false } p && p.Name != own) return p;
        return null;
    }

    private async Task Bar()
    {
        var svc = FurconService.Instance!;
        Expect(await Until(() => svc.State.Now.Any(i => i.Activity == FurconActivity.Bar), 60), "the bar is open (the server's 22:30)");
        var man = FurconHost.Barman;
        Expect(man is { Figure.Mesh: not null }, "the barman stands behind his counter here");
        if (man == null) return;
        if (_role == "A")
        {
            svc.AskDrink(1);
            Expect(await Until(() => svc.DrinksSeen == 1, 20), "the server serves the berry fizz");
            Expect(man.Now == HostMove.Serve && man.Line.Contains("berry fizz") && svc.MyDrinkWait > 1100, $"he pours it, the next one is {svc.MyDrinkWait:F0} s off ({man.Line})");
            Say("served");
            Expect(await Heard("B", "saw it", 30), "B saw it");
            svc.AskDrink(0);
            Expect(await Until(() => man.Now == HostMove.No, 20) && man.Line.StartsWith("One drink every 20 minutes"), $"a second one is refused by his own word ({man.Line})");
            Say("refused");
            Expect(await Until(() => svc.DrinksSeen == 2, 30) && man.Line.Contains("alpine spritz"), $"B's drink is seen here ({man.Line})");
        }
        else
        {
            Expect(await Until(() => svc.DrinksSeen == 1, 60), "A's drink is seen here");
            Expect(man.Now == HostMove.Serve && man.Line.Contains("berry fizz") && svc.MyDrinkWait == 0, $"handed over with his line, and B's own is not used up ({man.Line})");
            Expect(await Until(() => man.GlassOut, 5), "the glass is out");
            Say("saw it");
            Expect(await Heard("A", "refused", 40), "A asked again");
            Expect(man.Now != HostMove.No && !man.Line.StartsWith("One drink"), "A's refusal is not B's");
            svc.AskDrink(0);
            Expect(await Until(() => svc.DrinksSeen == 2 && svc.MyDrinkWait > 1100, 20), "B is served too");
        }
    }
}

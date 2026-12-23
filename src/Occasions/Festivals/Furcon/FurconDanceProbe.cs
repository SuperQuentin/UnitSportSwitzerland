using System.IO;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Concert;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furcondance</c> (#2342, playtest of 23 Dec 2026, note 3 "i can't dance when music is playing"): in the convention's hotel at a dance party, with an
/// ordinary song heard, E on the dance floor starts and stops the dance (the prompt says so, an item in the hand or not), the dance goes on when the next
/// song starts, the DJ in reach keeps E, his headphones are no music to dance to, and in a room with no dance floor an ordinary song offers and keeps no dance
/// while the chess type beat still does. <c>--furcondance speed</c>, windowed: what singing, the phone and both cost a frame. Flags as <see cref="FurconBarProbe"/>; needs the chess type beat burnt (ffmpeg), whose audio the check's songs borrow.
/// </summary>
public partial class FurconDanceProbe : FurconHotelProbe
{
    public static bool Requested => CmdArgs.Has("--furcondance");

    public FurconDanceProbe(ItemController items, Func<FootPlayer?> me) : base(items, me, "furcondance", "furcon/dance_") { }
    public FurconDanceProbe() : this(null!, () => null) { }

    private const int First = 9000001, Second = 9000002;

    /// <summary>What the prompt bar has for E now.</summary>
    private string Bar() => string.Join(" | ", GetParent<ClientWorld>().Prompts().Where(p => p.Action == PlayerInput.InteractMount).Select(p => p.Text));

    private static RadioManager.Music? Heard(FootPlayer me, bool heard = true) => RadioManager.Instance!.NearestMusic(me.GlobalPosition, RadioManager.DanceRadius, heard);

    protected override async Task Run()
    {
        var me = Me!;
        if (CdLibrary.Instance is not { } lib || !await Until(() => lib.RatBeatId >= 0 && lib.Find(lib.RatBeatId) != null, 120)) { Expect(false, "the chess type beat is burnt (ffmpeg)"); return; }
        var rat = lib.Find(lib.RatBeatId)!;
        foreach (var (id, title) in new[] { (First, "Alpine Groove"), (Second, "Bell Tower Bounce") })
        {
            File.Copy(Path.Combine(CdLibrary.Directory, $"{lib.RatBeatId}.ogg"), Path.Combine(CdLibrary.Directory, $"{id}.ogg"), true);
            lib.ListForCheck(new CdInfo(id, title, rat.Duration, 120, 0.2f, MusicStyle.Electronic, 0.6f));
        }
        Expect(await At(new DateOnly(2027, 10, 28), 2, 22) && PartyRules.PartyOn(Svc.State.Now), "a dance party on the Thursday");
        if (ConPlaces.BoothOf(Hotel) is not { } booth || ConPlaces.DanceFloorOf(Hotel) is not { } floor) { Expect(false, "a DJ booth and a dance floor in the ballroom"); return; }
        long peer = Svc.LocalPeerId;
        Expect(Svc.QueueSong(First) && Svc.QueueSong(Second), "two songs wait");
        Svc.RunEvent(peer, EventAct.SongSkip, 0);

        if (CmdArgs.Value("--furcondance") == "speed") { await Speed(me, floor); return; }

        // ---- the dance floor ------------------------------------------------------------------------------
        await Before(floor, -floor.D / 2);
        Expect(await Until(() => Svc.SongId == First && Heard(me) is { } m && m.CdId == First && !CdLibrary.IsRatBeat(m.CdId), 10), $"an ordinary song is on and heard (CD {Svc.SongId}, {Heard(me)?.CdId})");
        Expect(InteriorManager.Instance!.OnDanceFloor(me), "the player is in a room with a dance floor");
        await Seconds(0.3);
        Expect(Prompt() == "(none)" && Bar() == "Dance", $"E offers the dance ({Prompt()}, {Bar()})");
        await Picture("1_hint");
        await Press(PlayerInput.InteractMount);
        Expect(await Until(() => me.DanceId == 1 && me.DrawnDance is { Weight: > 0.95f }, 3), $"E starts it ({me.DanceId}, {me.DrawnDance?.Weight:F2})");
        Expect(Bar() == "Stop dancing", $"and offers to stop ({Bar()})");

        // ---- the next song --------------------------------------------------------------------------------
        bool kept = true;
        Svc.RunEvent(peer, EventAct.SongSkip, 0);
        bool next = await Until(() => { kept &= me.DanceId == 1; return Svc.SongId == Second && Heard(me)?.CdId == Second && me.DrawnDance is { Weight: > 0.95f }; }, 10);
        Expect(next && kept, $"the next song starts and the dance goes on (CD {Svc.SongId}, dance {me.DanceId}, never let go {kept})");
        await Picture("2_dancing");
        await Press(PlayerInput.InteractMount);
        Expect(me.DanceId == 0 && await Until(() => me.DrawnDance == null, 2), $"E stops it ({me.DanceId})");

        // ---- with something in the hand, as outdoors -------------------------------------------------------
        var inv = _items.Inventory;
        for (int i = 0; i < Inventory.HotbarSize && inv.Held.IsEmpty; i++) inv.Select(i);
        await Seconds(0.3);
        Expect(!inv.Held.IsEmpty && Bar().Contains("Dance"), $"with {inv.Held} in the hand E still offers it ({Bar()})");
        await Press(PlayerInput.InteractMount);
        Expect(me.DanceId == 1, "and dances");

        // ---- the DJ comes first ------------------------------------------------------------------------------
        await Before(booth, 0.9f);
        await Seconds(0.3);
        Expect(Prompt().Contains("Ask the DJ") && !Bar().Contains("ance"), $"at the booth E is the DJ's ({Prompt()}, {Bar()})");
        me.DanceId = 0;
        await Press(PlayerInput.InteractMount);
        Expect(me.DanceId == 0 && FurconDj.Instance!.State == FurconDj.Phase.Choosing, $"and asks him ({FurconDj.Instance!.State})");
        await Press(PlayerInput.InteractMount);
        Expect(FurconDj.Instance.Phones is { On: true } && Heard(me, false)?.Source == FurconStage.Instance!.Speaker, "his headphones play a song, the music to dance to stays the room's");
        Svc.RunEvent(peer, EventAct.SongStop, 0);
        Expect(await Until(() => FurconStage.Instance!.MusicOn == false, 3) && Heard(me, false) == null && !me.CanToggleDance, "with the room's music off the headphones start no dance");
        await Press(PlayerInput.Menu);
        await Press(PlayerInput.Menu);

        // ---- a room with no dance floor -------------------------------------------------------------------
        var lobby = Hotel.AllEntrances()[0];
        var inward = new Vector3(lobby.InX, 0, lobby.InZ).Normalized();
        me.GlobalPosition = Node.ToGlobal(new Vector3(lobby.X, Hotel.EntranceY(lobby) + 0.05f, lobby.Z) + inward * 3.5f);
        await Until(() => me.IsOnFloor(), 3);
        var speaker = new RadioSpeaker { CdId = Second, StartedAt = ClockSync.ServerNow - 5, Length = rat.Duration, On = true };
        me.AddChild(speaker);
        int cd = Second;
        double since = speaker.StartedAt;
        ConcertRig.ProbeMusic = _ => new RadioManager.Music(speaker, cd, since);
        Expect(await Until(() => Heard(me)?.CdId == Second, 10) && !InteriorManager.Instance.OnDanceFloor(me), "in the entrance, an ordinary song heard and no dance floor");
        await Seconds(0.3);
        Expect(!me.CanToggleDance && !Bar().Contains("ance"), $"E offers no dance ({Bar()})");
        await Press(PlayerInput.InteractMount);
        Expect(me.DanceId == 0, "nor starts one");
        me.DanceId = 1;
        Expect(await Until(() => me.DanceId == 0, 1), "and one brought in ends");
        speaker.CdId = cd = lib.RatBeatId;
        Expect(await Until(() => Heard(me)?.CdId == cd, 10) && me.CanToggleDance, "the chess type beat still dances anywhere");
        ConcertRig.ProbeMusic = null;
        speaker.QueueFree();
    }

    /// <summary>Medians over 400 frames, uncapped: nothing, singing (the microphone, the lips, the face mirror), the phone folded and open, and singing with it.</summary>
    private async Task Speed(FootPlayer me, FurniturePlan floor)
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        await Before(floor, -floor.D / 2);
        await Until(() => Heard(me) != null, 10);
        var phone = Phone.PhoneController.Instance!;
        for (int round = 0; round < 2; round++)
            foreach (var (name, sing, state) in new[] { ("neither", false, 0), ("sing", true, 0), ("phone folded", false, 1), ("phone open", false, 2), ("sing + folded", true, 1), ("sing + open", true, 2) })
            {
                if (state == 0) phone.PutAway();
                else if (!phone.IsOut) phone.TakeOut();
                else if (state == 1) phone.Fold();
                await Until(() => me.PhoneState == Math.Min(state, 1) || state == 2 && phone.IsOut, 4);
                if (state == 2) phone.Open();
                await Seconds(1);
                me.DanceId = sing ? FootPlayer.SingDanceId : 0;
                await Seconds(4);
                var frame = new List<double>();
                var process = new List<double>();
                long bytes = GC.GetTotalAllocatedBytes();
                int gc = GC.CollectionCount(0);
                ulong last = Time.GetTicksUsec();
                for (int i = 0; i < 400; i++)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    me.LookYaw += 0.01f;   // a view that turns, as a player's: a zoomed one picks its tiles again
                    ulong now = Time.GetTicksUsec();
                    frame.Add((now - last) / 1000.0);
                    last = now;
                    process.Add(Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000);
                }
                bytes = GC.GetTotalAllocatedBytes() - bytes;
                frame.Sort();
                process.Sort();
                GD.Print(FormattableString.Invariant($"{Log} speed {name}: frame {frame[200]:F2} ms (p95 {frame[380]:F2}), process {process[200]:F2} ms, {bytes / 400 / 1024.0:F1} KB a frame, gc0 {GC.CollectionCount(0) - gc}, dance {me.DanceId}, phone {me.PhoneState}, mirror {me.FaceMirrorUp}, zoom detail x{Styles.LodScale.Step:F2}"));
            }
    }
}

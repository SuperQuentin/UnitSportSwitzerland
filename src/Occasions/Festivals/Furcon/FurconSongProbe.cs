using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Occasions.Festivals.Fasnacht;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconsongs</c> (#2342, playtest note 5 "suggest songs with a mini game to decide if the DJ will play it or not"): at a dance party E on the DJ opens the
/// songs, the wheel picks, E asks; the paws are tapped with the real Use and jump, a good play is taken and plays next with the asker's name, a bad one is a no
/// with a wait, giving up too; and the server side alone: asking from afar, in the contest, in the puppet show, for a CD that is not there, answers no hand
/// played, a full list, a bot after the visitors. Flags as <see cref="FurconBarProbe"/>; the CDs are listed for the check only, without audio.
/// </summary>
public partial class FurconSongProbe : FurconHotelProbe
{
    public static bool Requested => CmdArgs.Has("--furconsongs");

    public FurconSongProbe(ItemController items, Func<FootPlayer?> me) : base(items, me, "furconsongs", "furcon/song_") { }
    public FurconSongProbe() : this(null!, () => null) { }

    private const int First = 9000001;
    private static readonly string[] Titles = ["Alpine Groove", "Bell Tower Bounce", "Cable Car Nights", "Marmot Shuffle", "Neon Edelweiss", "Paws on the Floor", "Snowball Disco", "Tail Wag Anthem", "Zigzag Railway"];
    private static readonly float[] Tempi = [120, 96, 174, 128, 140, 132, 110, 124, 60];

    private static FurconDj Dj => FurconDj.Instance!;
    private double _shift, _waited;

    /// <summary>The highlighted row's song, as drawn.</summary>
    private static string Row => Dj.Menu.Text.Split('\n').FirstOrDefault(l => l.StartsWith('>'))?[2..].Split("  ")[0] ?? "";

    /// <summary>The DJ's waits only, <paramref name="seconds"/> on.</summary>
    private async Task Later(double seconds)
    {
        _waited += seconds;
        await Seconds(0.3);
    }

    protected override async Task Run()
    {
        var me = Me!;
        GameSettings.Current.FursuitCode = me.FursuitCode = Fursuits.Presets[0].Suit.Encode();
        if (CdLibrary.Instance is not { } lib) { Expect(false, "a CD library"); return; }
        for (int i = 0; i < Titles.Length; i++)
            lib.ListForCheck(new CdInfo(First + i, Titles[i], 150 + i * 7, Tempi[i], 0.2f, i % 3 == 0 ? MusicStyle.Electronic : MusicStyle.Pop, 0.6f));
        FurconService.WaitNow = () => GameClock.Now + _waited;
        FurconService.SharedNow = () => Net.ClockSync.ServerNow + _shift;
        Expect(await At(new DateOnly(2027, 10, 28), 2, 22) && PartyRules.PartyOn(Svc.State.Now), $"a dance party on the Thursday ({string.Join(", ", Svc.State.Now.Select(i => i.Activity))})");
        if (ConPlaces.BoothOf(Hotel) is not { } booth) { Expect(false, "a DJ booth in the ballroom"); return; }

        // ---- the DJ and the list --------------------------------------------------------------------------
        await Before(booth, 0.9f);
        var man = FurconHost.Dj;
        Expect(man is { Figure.Mesh: not null } && Node.IsAncestorOf(man), "a DJ stands in the booth");
        if (man == null) return;
        // the ears on the body, as in the game: without the audio system the camera stands in for them, wherever it is
        if (Audio.Ears.Instance == null) AddChild(new Audio.Ears(() => Me));
        await KeepsTheirPlace(booth);
        foreach (float aside in new[] { -2.6f, 2.6f })
        {
            await Before(booth, 0.6f, aside);
            await Seconds(1.2);
            string side = aside < 0 ? "left" : "right";
            await Picture($"0_dj_{side}_front", booth, new Vector3(0.5f, 1.75f, 2.1f), new Vector3(0, 1.25f, 0));
            await Picture($"0_dj_{side}_side", booth, new Vector3(-1.7f, 1.7f, 0.5f), new Vector3(0, 1.2f, -0.1f));
            await Picture($"0_dj_{side}_above", booth, new Vector3(0.05f, 3.0f, 1.0f), new Vector3(0, 1.1f, 0));
        }
        await Before(booth, 0.9f);
        Expect(Prompt().Contains("Ask the DJ for a song"), $"E offers to ask him ({Prompt()})");
        await Press(PlayerInput.InteractMount);
        string text = Dj.Menu.Text;
        Expect(text.StartsWith("The DJ's songs") && text.Contains("Alpine Groove") && text.Contains("2:30") && text.Contains("120 beats a minute"), $"the list ({text.Replace('\n', '|')})");
        int slot = _items.Inventory.Selected;
        while (Dj.Picked?.Id != First + 3 && Dj.Menu.Selected < 20) { int was = Dj.Menu.Selected; await Wheel(MouseButton.WheelDown); if (Dj.Menu.Selected == was) break; }
        Expect(Dj.Picked?.Title == "Marmot Shuffle" && Prompt().Contains("Ask for Marmot Shuffle"), $"the wheel picks ({Prompt()})");
        Expect(_items.Inventory.Selected == slot, "and the hotbar stays");
        // the row and the words on the screen are one song, in the very frame of the notch
        for (int i = 0; i < 6; i++)
        {
            Now(new InputEventMouseButton { ButtonIndex = i % 2 == 0 ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = true });
            Expect(Row == Dj.Picked?.Title && Shown.Contains($"Ask for {Row}"), $"notch {i + 1}: the row and the prompt on the screen agree at once ({Row}, {Shown})");
            await Frames(1);
        }
        // one more CD burned meanwhile, sorted in before it: the pick stays on its song
        lib.ListForCheck(new CdInfo(First + 20, "Aare Waltz", 150, 120, 0.2f, MusicStyle.Pop, 0.6f));
        Dj.Retell();
        Expect(await Until(() => Dj.Menu.Text.Contains("Aare Waltz"), 2) && Row == "Marmot Shuffle" && Dj.Picked?.Title == Row && Shown.Contains(Row), $"a new song in the list moves no pick ({Row}, {Shown})");
        await Picture("1_list");

        // ---- the room with the door shut ----------------------------------------------------------------------
        await Press(PlayerInput.Menu);
        await BehindItsDoor(booth, "DJ", ("the DJ", man), ("the stage", FurconStage.Instance),
            ("a party light", Part("Light")));
        Expect(FurconStage.Instance?.IsAncestorOf(Part("Spot")) == true && FurconStage.Instance.IsAncestorOf(Part("PuppetBooth")), "the contest's spotlight and the puppets' booth (off now) hang on the stage, so they go with the room too");
        await Before(booth, 0.9f);
        await Press(PlayerInput.InteractMount);
        Expect(Dj.State == FurconDj.Phase.Choosing && Dj.Picked?.Title == "Marmot Shuffle", $"back at the booth, his list on the same song ({Dj.State}, {Dj.Picked?.Title})");

        // ---- the paws, played well --------------------------------------------------------------------------
        await Press(PlayerInput.InteractMount);
        Expect(Dj.State == FurconDj.Phase.Playing && !Dj.Menu.IsOpen && _items.UsablePlayer == null, $"he lets one play for it ({Dj.State})");
        Expect(Dj.Phones is { On: true, CdId: First + 3 }, "the song asked for is on the headphones");
        // ---- his headphones, handed over -----------------------------------------------------------------------
        var phones = man.Phones!;
        var room = FurconStage.Instance?.Speaker;
        if (room == null) { Expect(false, "the room has its speaker"); return; }
        var (roomCd, roomStart, roomVolume) = (room.CdId, room.StartedAt, room.Volume);
        Expect(Dj.SongTime < 0 && man.Line == SongRules.Lend, $"he takes his headphones off for one, before the first count ({Dj.SongTime:F2} s, {man.Line})");
        Expect(await Until(() => phones.Worn, 2) && Dj.SongTime < 0.1 && phones.Wearer == Svc.LocalPeerId && me.HeadFigure is { } my && phones.Head == my && phones.GapTo(my) < 0.05f,
            $"they are on the player's head as the count begins, and not on his ({Dj.SongTime:F2} s, {(me.HeadFigure is { } hf ? phones.GapTo(hf) : -1):F3} m)");
        Expect(await Until(() => Dj.Worn == 1, 1) && Dj.SongTime < Dj.Audition.Step, "over the ears within the first count");
        await Frames(2);
        Expect(Dj.Phones!.SourceDb is > -14 and < -6 && Dj.Phones.AttenuationModel == AudioStreamPlayer3D.AttenuationModelEnum.Disabled, $"the song in them at a moderate level ({Dj.Phones.SourceDb:F1} dB)");
        float away = room.GlobalPosition.DistanceTo(Audio.Ears.Of(room)!.Value);
        Expect(room.On && room.UnitSize < away && room.UnitSize > away * 0.4f && room.AttenuationFilterCutoffHz < 700 && room.AttenuationFilterDb < -50, $"the room's is still there behind them, quiet and dull ({room.UnitSize:F1} of {away:F1} m, {room.AttenuationFilterCutoffHz:F0} Hz, {room.HeardThrough})");
        Expect(room.CdId == roomCd && room.StartedAt == roomStart && room.Volume == roomVolume, "and it is the same song, at the same second and its own volume");
        float y = me.GlobalPosition.Y;
        string held = _items.Inventory.Held.ToString();
        await PlayPaws(0, "2_paws");
        Expect(await Until(() => Svc.SongsTaken == 1, 3), $"taken ({Dj.Hits} of {Dj.Audition.Due.Length} paws)");
        Expect(man.Now == HostMove.Yes && man.Line.Contains("Good ears") && man.Line.Contains("Marmot Shuffle"), $"he says so ({man.Line})");
        Expect(Svc.QueuedSongs.Contains(First + 3) && Svc.AskedBy(First + 3) != null, "it waits in the queue under the asker's name");
        Expect(Math.Abs(me.GlobalPosition.Y - y) < 0.1f, $"no jump came of it ({me.GlobalPosition.Y - y:F2} m)");
        Expect(Dj.State == FurconDj.Phase.Idle && Svc.PhonesWearer == 0, "the headphones are off");
        float most = 0, last = room.Under;
        for (double till = GameClock.Now + 1; GameClock.Now < till; last = room.Under)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            most = Math.Max(most, Math.Abs(last - room.Under));
        }
        Expect(Dj.Phones is { On: false } && room.Under == 0 && Dj.Worn == 0, "silent, and nothing over the ears");
        Expect(room.UnitSize == (room.Unit ?? 3) && room.AttenuationFilterCutoffHz > 1500 && room.AttenuationFilterDb == -24 && room.Volume == roomVolume, $"the room is loud and clear again ({room.UnitSize:F1} m, {room.AttenuationFilterCutoffHz:F0} Hz)");
        if (!Windowed) Expect(most < 0.1f, $"smoothly ({most:F2} of the way in the largest frame)");
        Expect(phones.Worn && phones.Wearer == 0 && phones.GapTo(man.Figure) < 0.05f, $"and the DJ has them on again ({phones.GapTo(man.Figure):F3} m)");
        Expect(await Until(() => _items.UsablePlayer == me, 1), "the hand has its Use back");
        Expect(_items.Inventory.Held.ToString() == held, "and the held item was not used");
        await Picture("3_yes");

        // ---- it plays next -----------------------------------------------------------------------------------
        await PlayNext(First + 3);
        Expect(Math.Abs(FurconService.SharedNow() - Svc.SongStart) < 5, $"from its beginning ({FurconService.SharedNow() - Svc.SongStart:F1} s in)");
        Expect(await Until(() => Dj.NowText.Contains("Marmot Shuffle, asked for by"), 2), $"the room reads who asked ({Dj.NowText})");
        await Picture("4_now_playing");

        // ---- too soon, then badly -----------------------------------------------------------------------------
        await Press(PlayerInput.InteractMount);
        Expect(Dj.Menu.Text.Contains("Ask again in"), "the list says when to ask again");
        await Wheel(MouseButton.WheelUp);
        await Press(PlayerInput.InteractMount);
        Expect(Dj.State == FurconDj.Phase.Choosing && Dj.Menu.Text.Contains("Give me a moment"), $"asking all the same he says wait ({man.Line})");
        await Press(PlayerInput.Menu);
        Expect(!Dj.Menu.IsOpen && Dj.State == FurconDj.Phase.Idle && MouseCapture.Mode != Input.MouseModeEnum.Visible, "Esc leaves the list");
        await Later(SongRules.WaitAfterYes + 1);
        await Press(PlayerInput.InteractMount);
        await Press(PlayerInput.InteractMount);
        Expect(Dj.State == FurconDj.Phase.Playing, $"after the wait he listens again ({Dj.State}, {man.Line})");
        await PlayPaws(0.5);
        Expect(await Until(() => Svc.SongsRefused == 1, 3) && man.Now == HostMove.No && man.Line.Contains("Not quite"), $"off the beat is a no ({man.Line})");
        await Picture("5_no");

        // ---- giving up ------------------------------------------------------------------------------------------
        await Later(SongRules.WaitAfterNo + 1);
        await Press(PlayerInput.InteractMount);
        await Press(PlayerInput.InteractMount);
        await Handover(booth);
        await Press(PlayerInput.Menu);
        Expect(Dj.State == FurconDj.Phase.Idle && Svc.SongsRefused == 2 && MouseCapture.Mode != Input.MouseModeEnum.Visible, $"Esc gives the headphones back ({man.Line})");
        await Later(SongRules.WaitAfterNo + 1);
        await Press(PlayerInput.InteractMount);
        await Press(PlayerInput.InteractMount);
        await Before(booth, 4.5f);
        Expect(await Until(() => Dj.State == FurconDj.Phase.Idle && Svc.SongsRefused == 3, 3), "so does walking off");
        Expect(await Until(() => phones.Worn && phones.Wearer == 0 && room.Under == 0, 3), "the DJ has them back, the room is clear");
        await Before(booth, 0.9f);
        await Later(SongRules.WaitAfterNo + 1);
        if (Windowed && !me.IsFirstPerson) await Press(PlayerInput.CameraToggle);
        await Press(PlayerInput.InteractMount);
        await Press(PlayerInput.InteractMount);
        if (Windowed)
            foreach (var (name, at) in new[] { ("8_first_held", -0.56), ("8_first_over", -0.36), ("8_first_near", -0.24), ("8_first_on", 0.3) })
            {
                await Until(() => Dj.SongTime >= at, 2);
                await Picture(name);
            }
        Expect(await Until(() => phones.Worn && phones.Wearer == Svc.LocalPeerId, 2), "on once more");
        me.Down = 1;   // as a knock-out sets it
        Expect(await Until(() => Dj.State == FurconDj.Phase.Idle && Svc.PhonesWearer == 0 && Svc.SongsRefused == 4, 3), $"knocked down: they go back to him ({Dj.State}, {Svc.SongsRefused})");
        me.Down = 0;
        if (Windowed && me.IsFirstPerson) await Press(PlayerInput.CameraToggle);
        await Before(booth, 4.5f);

        await Alone(booth);
    }

    /// <summary>
    /// Windowed: the headphones on their way and on the head, from an eye beside the booth and from the player's own; the audition runs meanwhile, unanswered. Headless
    /// it waits as long as it takes to have them on.
    /// </summary>
    private async Task Handover(FurniturePlan booth)
    {
        var me = Me!;
        if (Windowed)
        {
            var (eye, look) = (new Vector3(2.3f, 1.9f, 0.9f), new Vector3(0, 1.35f, 0.5f));
            foreach (var (name, at) in new[] { ("6_lifted", -0.78), ("6_held", -0.56), ("6_over", -0.33) })
            {
                await Until(() => Dj.SongTime >= at, 2);
                await Picture(name, booth, eye, look);
            }
            await Until(() => Dj.SongTime > 0.3, 3);
            await Picture("7_on_fox", booth, eye, look);
            await Picture("7_on_fox_front", booth, new Vector3(0.5f, 1.75f, 0.2f), new Vector3(0, 1.55f, booth.D / 2 + 0.9f));
            GameSettings.Current.FursuitCode = me.FursuitCode = "";
            await Seconds(0.5);
            await Picture("7_on_human", booth, new Vector3(0.5f, 1.75f, 0.2f), new Vector3(0, 1.55f, booth.D / 2 + 0.9f));
            GameSettings.Current.FursuitCode = me.FursuitCode = Fursuits.Presets[0].Suit.Encode();
            await Until(() => Dj.SongTime > 5, 3);
            await Picture("7_own_eyes");
        }
        else await Until(() => Dj.SongTime > 0.2, 3);
    }

    /// <summary>Real presses on every paw, Use and jump by turns, <paramref name="late"/> counts late, each a little off as a hand is.</summary>
    private async Task PlayPaws(double late, string? picture = null)
    {
        var song = Dj.Audition;
        var rng = new Random(4);
        for (int i = 0; i < song.Due.Length && Dj.State == FurconDj.Phase.Playing; i++)
        {
            double at = song.Due[i] + late * song.Step + (rng.NextDouble() - 0.5) * 0.06;
            while (Dj.SongTime < at && Dj.State == FurconDj.Phase.Playing) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            string key = i % 2 == 0 ? PlayerInput.UseItem : PlayerInput.Jump;
            Input.ParseInputEvent(new InputEventAction { Action = key, Pressed = true });
            for (int k = 0; k < 4; k++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Input.ParseInputEvent(new InputEventAction { Action = key, Pressed = false });
            if (picture != null && i == 5) await Picture(picture);
        }
        await Until(() => Dj.State != FurconDj.Phase.Playing, 5);
    }

    /// <summary>The shared clock past the end of the song on.</summary>
    private async Task PlayNext(int want)
    {
        for (int i = 0; i < 6 && Svc.SongId != want; i++)
        {
            _shift += Math.Max(0, Svc.SongStart + (CdLibrary.Instance!.Find(Svc.SongId)?.Duration ?? 0) - FurconService.SharedNow()) + 0.5;
            int was = Svc.SongId;
            await Until(() => Svc.SongId != was, 3);
        }
        Expect(Svc.SongId == want, $"CD {want} is on ({Svc.SongId})");
    }

    /// <summary>The authority's own door, as a forged client or a bot would knock.</summary>
    private async Task Alone(FurniturePlan booth)
    {
        long me = Svc.LocalPeerId;
        string Ask(int cd) => Svc.ServeSongAsk(me, cd) ?? "";
        await Later(SongRules.WaitAfterNo + 1);
        Expect(Ask(First).Contains("booth"), "from across the room: refused");
        await Before(booth, 0.9f);
        Expect(Ask(777).Contains("don't have") && Ask(-5).Contains("don't have"), "a CD that is not there, or somebody's own: refused");
        Expect(Ask(Svc.SongId).Contains("on already"), "the song on: refused");

        int taken = Svc.SongsTaken;
        Expect(!Svc.ServeSongTaps(me, "500,1000"), "taps without an audition: nothing");
        Expect(Ask(First) == "" && Ask(First + 1).Contains("One at a time"), "one audition at a time");
        var song = Svc.AuditionOf(me)!;
        Expect(!Svc.ServeSongTaps(me, GuggenWire.Encode(Human(song, 1))) && Svc.SongsTaken == taken, "a perfect answer before the song is through: refused");
        Expect(Ask(First).Contains("ask again"), "and it costs the wait");
        await Later(SongRules.WaitAfterNo + 1);
        Expect(Ask(First) == "" && Svc.PhonesWearer == me, "the headphones are his who plays");
        await Later(40);
        Expect(await Until(() => Svc.PhonesWearer == 0 && Svc.AuditionOf(me) == null, 3), "never answered: the server takes them back by itself");
        await Later(SongRules.WaitAfterNo + 1);
        Ask(First);
        song = Svc.AuditionOf(me)!;
        await Seconds(song.Seconds + 0.2);
        Expect(!Svc.ServeSongTaps(me, GuggenWire.Encode(song.Due)), "to the millisecond: refused");
        await Later(SongRules.WaitAfterNo + 1);
        Ask(First);
        await Seconds(1);
        Expect(!Svc.ServeSongTaps(me, "1,2,x"), "nonsense: refused");

        // the wait over, a good one: taken; a second while the first waits is not
        await Later(SongRules.WaitAfterNo + 1);
        Expect(await Good(First), "a good one through the same door: taken");
        await Later(SongRules.WaitAfterYes + 1);
        Expect(Ask(First + 1).Contains("still to come"), "one waiting song each");
        Expect(Svc.QueuedSongs.Count(c => c >= First) == 1, $"one waits ({string.Join(",", Svc.QueuedSongs)})");

        // the contest opens while someone plays: a kind no, no wait
        await PlayNext(First);
        // an admin skips it from the events page: it leaves the list with the skip, not when its time would be up
        Expect(Svc.AskedBy(First) != null, "it plays under the asker's name");
        Expect(Svc.RunEvent(me, EventAct.SongSkip, 0) is { Status: EventStatus.Done } && Svc.SongId != First && Svc.AskedBy(First) == null && Svc.Requests.Count == 0,
            $"skipped by an admin: off the list at once ({Svc.SongId}, {Svc.Requests.Count} asked)");
        Expect(Svc.RunEvent(me, EventAct.SongStop, 0) is { Status: EventStatus.Done } && Svc.SongId < 0, "an admin turns the music off");
        Expect(Ask(First + 1).Contains("music is off") && Svc.AuditionOf(me) == null, $"the DJ says so and takes no song ({Ask(First + 1)})");
        Expect(Svc.RunEvent(me, EventAct.SongPlay, 0) is { Status: EventStatus.Done } && Svc.SongId >= 0, "and on again");
        Expect(Ask(First + 1) == "", "the first one done, they may ask again");
        song = Svc.AuditionOf(me)!;
        await Seconds(song.Seconds + 0.2);
        Expect(await At(new DateOnly(2027, 10, 30), 4, 15.5) && Svc.State.Now.Any(i => i.Activity == FurconActivity.DanceContest), "Saturday 15:30: the contest");
        await Before(booth, 0.9f);
        Expect(!Svc.ServeSongTaps(me, GuggenWire.Encode(Human(song, 2))), "nothing is taken in the contest");
        Expect(Ask(First + 1).Contains("contest") && !Prompt().Contains("DJ"), $"and nobody is asked then ({Prompt()})");
        var show = FurconProgramme.Items.First(i => i.Activity == FurconActivity.PuppetShow);
        Expect(await At(new DateOnly(2027, 10, 26).AddDays(show.Day), show.Day, show.From + 0.1) && Svc.State.Now.Any(i => i.Activity == FurconActivity.PuppetShow), "the puppet show");
        Expect(Ask(First + 1).Contains("puppets") && !Prompt().Contains("DJ"), "not in the show either");
    }

    private static Node3D? Part(string name) => FurconStage.Instance?.FindChild(name, true, false) as Node3D;

    private async Task<bool> Good(int cd)
    {
        if (Svc.ServeSongAsk(Svc.LocalPeerId, cd) is { } why) { Expect(false, why); return false; }
        var song = Svc.AuditionOf(Svc.LocalPeerId)!;
        await Seconds(song.Seconds + 0.2);
        return Svc.ServeSongTaps(Svc.LocalPeerId, GuggenWire.Encode(Human(song, 3)));
    }

    private static double[] Human(SongAudition song, int seed)
    {
        var rng = new Random(seed);
        return [.. song.Due.Select(t => t + (rng.NextDouble() - 0.5) * 0.08)];
    }
}

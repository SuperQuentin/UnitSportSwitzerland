using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconcheck --festival test --date 2027-10-28 --world fixture --chunks fixture:flat --systems ui,physics,occasions,adventure</c> (quick
/// tier, #2342): offline, this client plays the server's part. The convention runs on its day 2 (Thursday 28 October 2027, inside Halloween's
/// window) at the fixture's start (the check re-sites it there, as every festival); the programme's clock ticks from the sky hour (the check
/// holds its own: the walk at 10:45, the dealers at 14:30, nothing before breakfast, last night's party after midnight on day 3, the
/// Halloween lantern walk at 22:00 and the plain one once Halloween is stopped); the place registry answers the outdoor places round the
/// site and a registered room over its default; the HUD's now / next line shows on site; the arch and the eight flags stand on the ground;
/// the Journal's Festival tab lists today's programme and its travel button jumps to the square. Offline the programme reaches the HUD by the
/// same path a client's <c>TellProgramme</c> takes (<see cref="FurconService.State"/>); the wire itself is the net tier's (later phases).
/// Its progress lives in <c>test_output/furconcheck</c>.
/// </summary>
public partial class FurconCheck : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--furconcheck");

    private readonly Func<FootPlayer?> _me;

    public FurconCheck(ItemController items, Func<FootPlayer?> me) : base(items, "furconcheck", "", "furcon_") => _me = me;
    public FurconCheck() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        Bank.Scratch = true;
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null && Me is { } me && me.IsOnFloor(), 90))
        {
            Fail($"the convention is not running (service {FurconService.Instance != null}, festivals {FestivalService.Instance?.Running.Count}, body {Me?.Global})");
            return;
        }
        var svc = FurconService.Instance!;
        var run = svc.Running!;
        var om = OccasionManager.Instance!;

        // ---- the festival ------------------------------------------------------------------------------
        Expect(run.Instance == "furcon-2027" && run.Day == 2 && run.Length == 5, $"day 2 of 5 of furcon-2027 ({run.Instance} {run.Day}/{run.Length})");
        Expect(run.Title == FurconBrand.Name, $"its title is the brand's name ({run.Title})");
        Expect(run.Site is { Relocated: false }, $"held at its site, not relocated ({run.Site?.Text})");
        Expect(FestivalCatalog.Get(FurconBrand.Id) is { Relocates: false, Show: ClosingShow.None }, "it never relocates and has no closing show of its own");
        Expect(om.IsActive(FurconBrand.Id, OccasionFacets.Games) && om.IsActive(OccasionIds.Halloween), "the convention's games and Halloween both run");
        Expect(!om.IsActive(FurconBrand.Id, OccasionFacets.Atmosphere), "the sky is never the convention's (Halloween keeps its own)");
        var site = run.Site!;

        // ---- the programme's clock ---------------------------------------------------------------------
        int changes = svc.Changes;
        svc.Hour = () => 10.75;
        svc.Tick();
        Expect(svc.State is { Day: 2, Halloween: true } && svc.State.Headline?.Activity == FurconActivity.Walk,
            $"10:45 on day 2: the walk is on ({svc.State.Headline?.Title})");
        Expect(svc.State.Now.Any(i => i.Activity == FurconActivity.LoungeHotel), "and the lounge beside it");
        Expect(svc.State.Next?.Activity == FurconActivity.Lunch && svc.State.Next.From == 12, $"lunch is next at 12:00 ({svc.State.Next?.Title})");
        Expect(svc.Changes > changes, "the programme ticked");
        svc.Hour = () => 14.5;
        svc.Tick();
        Expect(svc.State.Headline?.Activity == FurconActivity.Dealers && svc.State.Next?.Activity == FurconActivity.Pool,
            $"14:30: the dealers' den, the pool next ({svc.State.Headline?.Title}, {svc.State.Next?.Title})");
        int before = svc.Changes;
        svc.Tick();
        Expect(svc.Changes == before, "the same moment again is no change (nothing sent)");
        svc.Hour = () => 6.5;
        svc.Tick();
        Expect(svc.State.Headline == null && svc.State.Next?.Activity == FurconActivity.Breakfast, "06:30: nothing on, breakfast next");

        // ---- the place registry --------------------------------------------------------------------------
        Expect(svc.PlaceOf(FurconPlace.StationSquare) is { } sq && Math.Abs(sq.At.HorizontalDistanceTo(site.Pos) - 50.5) < 1.5,
            $"the station square stands 50 m east of the site ({svc.PlaceOf(FurconPlace.StationSquare)?.At.HorizontalDistanceTo(site.Pos):F1} m)");
        Expect(svc.PlaceOf(FurconPlace.Ballroom) is { Interior: null } b && b.At.HorizontalDistanceTo(site.Pos) < 1, "an unplaced room stands at the hotel's point");
        Expect(FurconPlace.All.All(p => svc.PlaceOf(p) != null), "every place has a spot");
        var room = site.Pos.Moved(3, -4);
        svc.RegisterPlace(FurconPlace.Ballroom, room, "test-interior");
        Expect(svc.PlaceOf(FurconPlace.Ballroom) is { Interior: "test-interior" } r && r.At.HorizontalDistanceTo(room) < 0.01, "a registered room replaces its default");
        svc.UnregisterPlace(FurconPlace.Ballroom);
        Expect(svc.PlaceOf(FurconPlace.Ballroom)?.Interior == null, "and is forgotten again");

        // ---- the HUD on site -------------------------------------------------------------------------------
        svc.Hour = () => 10.75;
        svc.Tick();
        Expect(await Until(() => FurconHud.Instance?.Text.Contains("now: Group fursuit walk") == true, 5),
            $"the HUD says what is on ({FurconHud.Instance?.Text.Replace('\n', '|')})");
        Expect(FurconHud.Instance?.Text.Contains("next 12:00: Lunch") == true, "and what is next");

        // ---- the props --------------------------------------------------------------------------------------
        Expect(await Until(() => FurconSite.Instance is { Built: true } s && s.OnGround == s.Pieces, 10),
            $"the arch and the flags stand on the ground ({FurconSite.Instance?.OnGround}/{FurconSite.Instance?.Pieces})");
        Expect(FurconSite.Instance?.Pieces == 1 + FurconPlaces.Flags, $"one arch and {FurconPlaces.Flags} flags ({FurconSite.Instance?.Pieces})");
        Expect(FurconLogo.Texture.GetWidth() == FurconLogo.Size, "the logo is drawn once into its texture");

        // ---- the Journal ------------------------------------------------------------------------------------
        var page = new FestivalPage();
        AddChild(page);
        await Seconds(0.3);
        string lines = string.Join("\n", page.Lines);
        Expect(lines.Contains("-- Programme today") && lines.Contains("now · 10:30-12:00 · Group fursuit walk to the village · station square"),
            "the tab lists today's programme with the walk now");
        Expect(lines.Contains("next · 12:00-13:30 · Lunch"), "and lunch next");
        Expect(lines.Contains("Halloween edition"), "it says the Halloween edition runs");
        page.QueueFree();
        if (DisplayServer.GetName() != "headless")
        {
            AdventureLog.Open(FestivalPage.TabId);
            await Seconds(1.5);
            GD.Print($"[furconcheck] shot {Shot("journal")}");
            GameShell.Instance?.Back();
        }

        // ---- travel to the square --------------------------------------------------------------------------
        Expect(FurconJournal.TravelRefusal(run) == null, $"offline, travel is allowed ({FurconJournal.TravelRefusal(run)})");
        Me!.GlobalPosition += new Vector3(300, 5, 0);
        await Seconds(0.5);
        FurconJournal.Travel(run);
        var square = FurconPlaces.SquareOf(site.Pos);
        Expect(await Until(() => Me is { } me && me.Global.HorizontalDistanceTo(square) < 15 && me.IsOnFloor(), 20),
            $"the travel button jumps to the square ({Me?.Global.HorizontalDistanceTo(square):F1} m)");
        if (DisplayServer.GetName() != "headless")
        {
            await Seconds(2);
            GD.Print($"[furconcheck] shot {Shot("square")}");
        }

        // ---- after midnight, and the Halloween editions ----------------------------------------------------
        om.OverrideDate(new DateOnly(2027, 10, 29));
        Expect(await Until(() => svc.Running?.Day == 3, 15), "the next day: day 3");
        svc.Hour = () => 1.0;
        svc.Tick();
        Expect(svc.State.Headline?.Activity == FurconActivity.Party && svc.State.Day == 3, $"01:00 on day 3: last night's dance party still runs ({svc.State.Headline?.Title})");
        svc.Hour = () => 22.0;
        svc.Tick();
        Expect(svc.State.Now.Any(i => i.Title == "Spooky lantern walk") && svc.State.Now.All(i => i.Title != "Night walk with torches"),
            "22:00 on day 3 with Halloween: the spooky lantern walk, not the plain one");
        om.RunCommand(["stop", OccasionIds.Halloween], isAdmin: true);
        Expect(await Until(() => !om.IsActive(OccasionIds.Halloween), 10), "Halloween stopped");
        svc.Tick();
        Expect(svc.State is { Halloween: false } && svc.State.Now.Any(i => i.Title == "Night walk with torches"), "without it, the night walk with torches");
        om.RunCommand(["auto"], isAdmin: true);

        // ---- the end ------------------------------------------------------------------------------------------
        om.OverrideDate(new DateOnly(2027, 11, 2));
        Expect(await Until(() => svc.Running == null, 15), "after Sunday the convention is over");
        svc.Tick();
        Expect(!svc.State.On, "and the programme is off");
        Expect(await Until(() => FurconHud.Instance?.Text == "", 5) && await Until(() => FurconSite.Instance?.Built == false, 5), "the HUD line and the props are gone");
        AdventureService.Instance!.SaveAll();
        SaveQueue.Flush();
        await Finish(0);
    }
}

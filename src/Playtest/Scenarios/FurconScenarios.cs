using Godot;
using UnitSport.Core;
using UnitSport.Occasions.Festivals;
using UnitSport.Occasions.Festivals.Furcon;
using UnitSport.Player;

namespace UnitSport.Playtest.Scenarios;

/// <summary>
/// The furry convention's scenarios (<c>furcon-*</c>, #2342): the whole event, judged by a person. The first four stand on the fixture with the
/// check-only festival (the site is the fixture's start: arch, flags, terrace, pool, fire, walk). The <c>furcon-real-*</c> ones need the real
/// hotel and hostel, which only the nationwide tiles hold: launch with
/// <c>--chunks X:/UnitSportSwitzerland/terrain_chunks --frame flat --at 2658804,1176024 --playtest --playtest-batch --playtest-only furcon-real</c>
/// ; each puts the player on the station square, in the open, at its day and hour, and says where to walk.
/// </summary>
public static class FurconScenarios
{
    private const string Cat = "Furcon (#2342)";

    /// <summary>The same flags as the adventure sets (one relaunch for both): the check-only festival and the adventure systems.</summary>
    private static readonly string[] Flags = Adv3.Flags;

    private static readonly string[] RealFlags = ["--frame", "flat", "--furconbotcount", "30"];

    private static readonly string[] Look = ["Cartoon, PS1 and Realistic (Settings > Style): it reads well in each, nothing z-fights, no prop floats or sinks"];

    private static string[] Checks(params string[] own) => [.. own, .. Look];

    private static string[] Covers(params string[] files) => Adv3.Dir(files);

    private static DateOnly Day(int day) => new(2027, 10, 26 + day);

    /// <summary>
    /// The scenario's start: on the station square in front of the hotel, in the open (#2342 playtest). The cable car's station
    /// (<see cref="FurconPlaces.StationOf"/>) is a shell on the real tiles: standing at its point put the player inside it. Facing the hotel
    /// (or the hostel), so the way to walk is ahead, under the arch.
    /// </summary>
    private static async Task Begin(PlaytestContext c, int day, string time, bool hostel = false)
    {
        var site = await Adv3.Festival(c, FurconBrand.Id, Day(day), time);
        var (squareE, squareN, _) = FurconPlaces.SquareOf(site.Pos).Lv95;
        var (lookE, lookN, _) = (hostel ? FurconPlaces.HostelOf(site.Pos) : site.Pos).Lv95;
        await Adv3.Stand(c, (squareE, squareN), (lookE, lookN));
    }

    private static async Task<FurconTerrace> Terrace(PlaytestContext c)
    {
        for (int i = 0; i < 900; i++)
        {
            if (FurconSite.Instance?.GetNodeOrNull<FurconTerrace>(FurconTerrace.NodeName) is { Settled: true } t) return t;
            await c.Wait(0.1);
        }
        throw new InvalidOperationException("the terrace was not built");
    }

    private static async Task Beside(PlaytestContext c, FurconTerrace t, double x, double y, double lookX, double lookY)
    {
        var at = t.ToGlobal(FurconTerrace.P(x, y, t.Top + 0.2));
        var look = t.ToGlobal(FurconTerrace.P(lookX, lookY, t.Top + 1.2));
        await c.PutPlayer(at, PlaytestContext.Facing(at, look));
    }

    // ---- the fixture set -----------------------------------------------------------------------------------

    [PlaytestScenario("furcon-site-day", "Furcon: the site by day", Cat)]
    private static PlaytestScenario SiteDay() => new()
    {
        Flags = Flags,
        Instructions = "Day 2, 11:00. You stand on the station square; the banner arch is ahead and the ring of logo flags round you. Walk through the arch, round the flags, and open the Journal (J): the festival's page lists today's programme and a Travel button.",
        Checklist = Checks(
            "The arch and the flags stand on the ground, upright, the logo readable on both sides of the arch and on the flags",
            "The event name on the arch and in the Journal is the working name, nothing else",
            "The Journal page's programme is today's and the next item is right"),
        Covers = Covers("src/Occasions/Festivals/Furcon/FurconSite.cs", "src/Occasions/Festivals/Furcon/FurconModels.cs", "src/Occasions/Festivals/Furcon/FurconLogo.cs", "src/Occasions/Festivals/Furcon/FurconJournal.cs"),
        Setup = async c => await Begin(c, 2, "11:00"),
    };

    [PlaytestScenario("furcon-terrace-evening", "Furcon: the terrace and the campfire at night", Cat)]
    private static PlaytestScenario TerraceEvening() => new()
    {
        Flags = Flags,
        Instructions = "Day 1, 21:30. You stand by the campfire ring on the hostel's terrace: the fire burns, four logs are seats (E sits), the lamp stands by the deck. Sit, stand, walk to the pool's rim, and press Tab to see a campfire is a place to cook: toast bread or a potato there if you have some.",
        Checklist = Checks(
            "The fire, its glow and the four log seats read at night, nothing floats over the deck's edge",
            "Sitting on a log faces the fire and is comfortable from the third-person and first-person views",
            "The pool's steam, the deck, the lamp and the ramp look right at night",
            "Pad: the same sit and stand; VR: grip a log (the pad's way through XrPad)"),
        Covers = Covers("src/Occasions/Festivals/Furcon/FurconTerrace.cs", "src/Occasions/Festivals/Furcon/FurconOutdoorRules.cs", "src/Crafting/CraftStations.cs"),
        Setup = async c =>
        {
            await Begin(c, 1, "21:30");
            var t = await Terrace(c);
            Adv3.Give(c, UnitSport.Items.ItemId.Bread, 2);
            await Beside(c, t, TerraceLayout.FireX + 3, TerraceLayout.FireY, TerraceLayout.FireX, TerraceLayout.FireY);
        },
    };

    [PlaytestScenario("furcon-pool", "Furcon: the heated pool and the dry-off", Cat)]
    private static PlaytestScenario Pool() => new()
    {
        Flags = Flags,
        Instructions = "Day 2, 15:30, the pool is open. Put on a fursuit first (Character menu, Fursuit), then walk to the pool's rim, step in, swim a little and climb out by the ramp. The suit soaks (a heavy, dripping look); stand by the heat lamp to dry it.",
        Checklist = Checks(
            "The water, the steam and the rim look right; the tub's glass or tiles are not black or see-through where they should not be",
            "A wet suit looks wet (darker, dripping) and is back to normal by the lamp in about a minute",
            "The swim feels right; leaving by the ramp is easy; nobody gets stuck on the rim",
            "A second player sees the soaked suit too (two clients: TO-TEST list)"),
        Covers = Covers("src/Occasions/Festivals/Furcon/FurconTerrace.cs", "src/Player/FootPlayer.Soak.cs", "src/World/WaterField.cs"),
        Setup = async c =>
        {
            await Begin(c, 2, "15:30");
            var t = await Terrace(c);
            await Beside(c, t, TerraceLayout.PoolX - 4, TerraceLayout.PoolY, TerraceLayout.PoolX, TerraceLayout.PoolY);
        },
    };

    [PlaytestScenario("furcon-walk", "Furcon: the group walk and the night walk", Cat)]
    private static PlaytestScenario Walk() => new()
    {
        Flags = Flags,
        Instructions = "Day 2, 10:45: the group fursuit walk waits at the station square, its lead's flag stands there. Press E at the flag to join, then follow the lead to the village. Afterwards `/time set 22:00` on day 3 for the night walk: the lead hands out torches (hold one in the hand).",
        Checklist = Checks(
            "The lead's flag is easy to see and E at it joins; the others follow in a loose column",
            "The stamp for the walk arrives at the end, once",
            "The torch's light on the hand and on the ground is warm and not blinding; in VR the torch is held like any item"),
        Covers = Covers("src/Occasions/Festivals/Furcon/FurconWalkLead.cs", "src/Occasions/Festivals/Furcon/FurconWalkRules.cs", "src/Occasions/Festivals/Furcon/FurconService.Outside.cs"),
        Setup = async c => await Begin(c, 2, "10:45"),
    };

    // ---- the real-size set (needs the nationwide tiles) ---------------------------------------------------------

    private static PlaytestScenario Real(string instructions, string[] checks, string[] covers, int day, string time, string[]? flags = null, bool hostel = false) => new()
    {
        Flags = flags ?? RealFlags,
        Instructions = "On the real tiles (see this file's header for the launch line). " + instructions,
        Checklist = Checks(checks),
        Covers = Covers(covers),
        Setup = async c => await Begin(c, day, time, hostel),
    };

    [PlaytestScenario("furcon-real-hotel-lobby", "Furcon, real size: arrival at the hotel and the lobby", Cat)]
    private static PlaytestScenario RealLobby() => Real(
        "Day 1, 13:00. Walk up from the station to the hotel, through its front door into the lobby: the con desk for badges (a meet) and the lounge door.",
        ["Every door on the way opens and the path is clear; nothing floats, sinks or hides behind a building", "The lobby reads as a hotel's, with the event's colours; the signs are readable"],
        ["src/Occasions/Festivals/Furcon/FurconInteriors.cs", "src/Interiors/InteriorGenerator.Con.cs", "src/Interiors/InteriorMeshBuilder.Con.cs"], 1, "13:00");

    [PlaytestScenario("furcon-real-dining", "Furcon, real size: dining hall and the fondue evening", Cat)]
    private static PlaytestScenario RealDining() => Real(
        "Day 2, 19:00, the cheese fondue evening. Go into the hotel's dining hall, sit at a table: dinner is served (a meal stamp). Put a fondue pot from your pack on a table (E): it works only on the fondue and raclette evenings.",
        ["The tables, chairs and the buffet read well and nobody is wedged in a chair", "The pot is offered at a table this evening and not at lunch", "Bots eat at the tables (30 on site)"],
        ["src/Occasions/Festivals/Furcon/FurconService.Inside.cs", "src/Adventure/Together/TogetherService.Pots.cs", "src/Interiors/PotTables.cs"], 2, "19:00");

    [PlaytestScenario("furcon-real-ballroom-party", "Furcon, real size: the ballroom on a party night", Cat)]
    private static PlaytestScenario RealParty() => Real(
        "Day 2, 22:00, the dance party. Find the ballroom on the hotel's ground floor and walk in: the room dims, the light heads sweep, the mirror ball turns, the rat beat plays. Dance (the emote wheel).",
        ["The ceiling has its bunting and truss; the dimmed room is dark enough that the beams read and light enough to see faces", "Bots dance on the floor, in their own places, and their name labels are not a pile", "The puppet booth is not on the stage"],
        ["src/Occasions/Festivals/Furcon/FurconStage.cs", "src/Occasions/Festivals/Furcon/FurconStageModels.cs", "src/Occasions/Festivals/Furcon/FurconBotRules.cs"], 2, "22:00");

    [PlaytestScenario("furcon-real-contest", "Furcon, real size: the dance contest", Cat)]
    private static PlaytestScenario RealContest() => Real(
        "Day 4, 15:30, the fursuit dance contest. Press E at the sign-up stand beside the stage's apron; when it is your turn, dance on the stage or the floor right before it; the others cheer with E.",
        ["The sign-up stand and its label are easy to find", "The turn's HUD line, the spotlight and the results card are readable and say the same as the rules (stage or the floor before it)", "Cheering with E, with a pad and in VR works; the results and the rosette come at the end"],
        ["src/Occasions/Festivals/Furcon/FurconService.Stage.cs", "src/Occasions/Festivals/Furcon/FurconStageHud.cs", "src/Occasions/Festivals/Furcon/FurconStage.cs"], 4, "15:30");

    [PlaytestScenario("furcon-real-puppets", "Furcon, real size: the puppet show", Cat)]
    private static PlaytestScenario RealPuppets() => Real(
        "Day 3, 20:15, the puppet show. Stand in the ballroom before the stage: the booth's curtain opens, the marmot and the goat talk (subtitles at the bottom).",
        ["The booth stands on the stage only for the show, the curtain and the two puppets move in step, the lines are audible and the subtitles readable", "A second player sees the same moment of the show (two clients: TO-TEST list)"],
        ["src/Occasions/Festivals/Furcon/FurconPuppets.cs", "src/Occasions/Festivals/Furcon/FurconStageModels.cs", "src/Occasions/Festivals/Furcon/FurconStageSounds.cs"], 3, "20:15");

    [PlaytestScenario("furcon-real-den", "Furcon, real size: the dealers' den", Cat)]
    private static PlaytestScenario RealDen() => Real(
        "Day 2, 14:30, the dealers' den is open. Walk into the dealers' hall: shirts, badges, prints and plushies at the stalls (E buys with Batzen); a player table can be opened with E at a free table.",
        ["The stalls and their boards are readable and nothing z-fights", "Buying and selling are clear (the price, the change in Batzen)", "Bots browse the stalls"],
        ["src/Occasions/Festivals/Furcon/FurconDen.cs", "src/Occasions/Festivals/Furcon/FurconDenModels.cs", "src/Occasions/Festivals/Furcon/FurconService.Den.cs"], 2, "14:30");

    [PlaytestScenario("furcon-real-hostel", "Furcon, real size: the hostel's common room and the terrace", Cat)]
    private static PlaytestScenario RealHostel() => Real(
        "Day 2, 12:00. Walk to the hostel, into its common room (a lounge: fans, seats), and out to the terrace behind it.",
        ["The way from the common room to the terrace is clear and its door opens", "The lounge's fans cool a hot suit; the heat line top left says so"],
        ["src/Occasions/Festivals/Furcon/FurconInside.cs", "src/Occasions/Festivals/Furcon/FurconInteriors.cs", "src/Occasions/Festivals/Furcon/FurconTerrace.cs"], 2, "12:00", hostel: true);
}

// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md).

using UnitSport.Occasions.Festivals.Furcon;

namespace UnitSport.Occasions.Festivals;

public static partial class FestivalCatalog
{
    public const string FurconId = FurconBrand.Id;

    /// <summary>Its default window: the fourth Wednesday of October and the four days after (28 Oct - 1 Nov 2026).</summary>
    public static readonly (string From, string To)[] FurconSchedule = [("10-wed#4", "+4")];

    /// <summary>The games of the convention (the later phases pay into them): ids the activities' server methods name.</summary>
    public const string FurconMealGame = "meal", FurconLoungeGame = "lounge", FurconWalkGame = "walk", FurconShowGame = "show", FurconContestGame = "contest";

    static void RegisterFurcon() => Register(Furcon());

    /// <summary>
    /// The furry convention at Hasliberg Reuti (#2342, <c>docs/plans/furcon-hasliberg.md</c>): five days from the fourth Wednesday of October,
    /// held at the hotel (its programme is <see cref="FurconProgramme"/>, its service <c>FurconService</c>). Its place is its whole point: a region
    /// without Reuti does not hold it (<c>Relocates = false</c>), no town stands in. No closing show in the def: the end party's fireworks are
    /// on the Saturday, not the last day, and come with the stage (phase 4). The games are stamps of the activities, paid by the later phases.
    /// </summary>
    public static FestivalDef Furcon()
    {
        var (e, n) = FurconPlaces.HotelLv95;
        return new FestivalDef(
            FurconBrand.Id, FurconBrand.Name,
            [new FestivalSite("the hotel at Hasliberg Reuti", e, n, FurconPlaces.RadiusM)],
            [
                new FestivalGame(FurconMealGame, "Meals together", 30),
                new FestivalGame(FurconLoungeGame, "Fursuit lounges", 20),
                new FestivalGame(FurconWalkGame, "Fursuit walks", 60),
                new FestivalGame(FurconShowGame, "The puppet show", 40),
                new FestivalGame(FurconContestGame, "Dance contest", 80),
            ],
            [
                new FestivalDay(1, [FurconMealGame, FurconLoungeGame], "Arrival: badges at the con desk, the first lounge, the welcome dinner."),
                new FestivalDay(2, [FurconWalkGame], "Lounges, the group walk to the village, the dealers' den, fondue and a dance party."),
                new FestivalDay(3, [FurconShowGame], "A hike, the marmot's puppet show and the night walk with torches."),
                new FestivalDay(4, [FurconContestGame], "The dealers' den, the dance contest and the end party."),
                new FestivalDay(5, [], "Farewell breakfast and departure."),
            ],
            ClosingShow.None,
            FurconSchedule,
            [new FestivalMilestone(300, 10, "Badge on"), new FestivalMilestone(800, 30, "Lounge regulars"), new FestivalMilestone(1500, 60, "The whole con")],
            TokenCap: 400,
            Relocates: false);
    }
}

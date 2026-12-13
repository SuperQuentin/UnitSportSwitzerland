using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Playtest.Scenarios;

/// <summary>
/// London, Ontario (#2183, P7b #2239): the slice a person judges in one game before it ships, played offline on the
/// built London region (every stage of <c>tools/build-london.sh</c> plus P7a's counts and LTC buses,
/// <c>docs/notes/tools/geo-living.md</c>). Each scenario relaunches the game at its place in London
/// (<see cref="PlaytestScenario.Flags"/>) on the real sun at 18:00 Swiss time, noon in Toronto, on a summer day without
/// occasions. Run the batch with <c>tools/playtest.sh london</c>. Online rows (bots, two clients) stay with
/// <c>tools/botlondoncheck.sh</c>: the playtest runs offline.
/// </summary>
public static class LondonScenarios
{
    private const string Category = "London, Ontario (#2183)";
    /// <summary>The built region and a chunk folder beside a <c>cube_global</c> (the globe round it): no Swiss tiles needed.</summary>
    public const string Leaves = "E:/UnitSportSwitzerland/ontario/london";
    public const string Chunks = "E:/UnitSportSwitzerland/ontario/terrain_chunks";

    /// <summary>The id prefix every London scenario shares (<c>--playtest-only london</c>).</summary>
    public const string Prefix = "london-";

    private static readonly string[] Earth = ["src/Terrain/Earth/**", "src/Terrain/Leaves/**", "!**/*Check.cs", "!**/*Probe.cs"];

    private static string[] At(string latLon, string time = "18") =>
        ["--frame", "earth", "--leaves", Leaves, "--chunks", Chunks, "--at", latLon, "--date", "2027-07-15", "--time", time,
         "--sun", "real", "--occasion", "none", "--weather", "clear"];

    private static string Key(string action) => InputHints.Label(action);

    private static async Task Here(PlaytestContext c, bool car = false)
    {
        var p = await c.OnFoot();
        if (car) await c.Drive(CollisionScenarios.Car, p.GlobalPosition, p.Rotation.Y);
    }

    [PlaytestScenario("london-1-downtown-signals", "Driving downtown through the lights", Category)]
    private static PlaytestScenario DowntownSignals() => new()
    {
        Instructions = "Downtown London at noon. Drive the car you sit in round the core for a few minutes: along Dundas St, "
            + "up Richmond St and down Wellington St, stopping at the lights as traffic does.",
        Checklist =
        [
            "The car heads stand on the far side of the junction (Ontario), facing you across it",
            "A head goes red straight to green, no red-and-amber; the amber lasts about 3 s",
            "Traffic stops at red and goes at green; nobody drives through a red",
            "The walkers' heads show WALK, then a flashing hand, then a steady hand",
        ],
        Covers = ["src/World/Traffic.Signals.cs", "src/World/Rules/PlaceRules.cs", "tools/TerrainFormat/RulesProfile.cs"],
        Flags = At("42.98490,-81.24530"),
        Setup = async c => await Here(c, car: true),
    };

    [PlaytestScenario("london-2-all-way-stop", "An all-way stop", Category)]
    private static PlaytestScenario AllWayStop() => new()
    {
        Instructions = "A residential all-way stop about 1 km north of downtown (OSM's stop=all). Drive through it a few times "
            + "from different arms, with and without cars waiting at the others; then stand on the corner and watch a minute.",
        Checklist =
        [
            "Every arm has a STOP sign and a stop bar",
            "Cars stop at the bar on every arm, then go in the order they arrived",
            "Nobody waits forever and nobody goes while another car is crossing",
        ],
        Covers = ["src/World/Traffic.cs", "src/World/Traffic.Signals.cs", "src/World/Rules/PlaceRules.cs"],
        Flags = At("42.99302,-81.24940"),
        Setup = async c => await Here(c, car: true),
    };

    [PlaytestScenario("london-3-right-on-red", "A right on red", Category)]
    private static PlaytestScenario RightOnRed() => new()
    {
        Instructions = "Downtown at a lit junction. Come up to a red light in the right-hand lane, stop, then turn right "
            + "on the red when the way is clear; then watch the traffic's cars do the same for a minute.",
        Checklist =
        [
            "A right on red is allowed: no fine, no horn, no warning",
            "The traffic's cars stop first, then turn right on red when nothing comes from the left and no one walks across",
            "Nobody turns right on red where a sign forbids it",
        ],
        Covers = ["src/World/Traffic.Signals.cs", "src/World/Rules/PlaceRules.cs", "tools/TerrainFormat/RulesProfile.cs"],
        Flags = At("42.98420,-81.24880"),
        Setup = async c => await Here(c, car: true),
    };

    [PlaytestScenario("london-4-ride-a-bus", "Riding an LTC bus", Category)]
    private static PlaytestScenario RideABus() => new()
    {
        Instructions = "At the bus stop at King St and Wellington St. Read the stop's board, wait for a bus, get on, ride two "
            + "or three stops, get off.",
        Checklist =
        [
            "The board lists lines and times in Toronto time (about 12:00)",
            "A bus in plain blue and white, with no LTC logo, comes within the time the board gives and stops at the stop",
            "Its doors open, you get on, the bus moves off and stops at the next stops on time; you get off",
            "The number and destination on its front match a real LTC line (the 2, the 6, the 94...)",
        ],
        Covers = ["src/World/Traffic.Buses.cs", "src/World/BusLinesFromTransit.cs", "src/World/TransitService.cs", "src/World/Stops/CountdownBoard.cs"],
        Flags = At("42.98437,-81.24483"),
        Setup = async c => await Here(c),
    };

    [PlaytestScenario("london-5-dundas-shop", "Walking Dundas St into a shop", Category)]
    private static PlaytestScenario DundasShop() => new()
    {
        Instructions = "Downtown Dundas St on foot. Walk a block or two looking at the shop fronts, then go into a shop "
            + "and a café or restaurant, and come back out.",
        Checklist =
        [
            "Shops along the street, as OSM maps them; no real brand names or logos",
            "The shop's door opens and its inside fits its kind (a pharmacy, a convenience store, a café...)",
            "The place search (Tab) knows London's neighbourhoods (Old East Village, Wortley Village...)",
        ],
        Covers = ["src/Interiors/RegionLiving.cs", "src/Interiors/ShopPoints.cs", "src/Interiors/Venues.cs", "src/Loot/ShopTables.cs"],
        Flags = At("42.98345,-81.25062"),
        Setup = async c => await Here(c),
    };

    [PlaytestScenario("london-6-old-east-village", "Old East Village's houses", Category)]
    private static PlaytestScenario OldEastVillage() => new()
    {
        Instructions = "Old East Village. Walk two or three residential streets off Dundas St, then fly over them "
            + $"({Key(PlayerInput.Spectator)}) at roof height.",
        Checklist =
        [
            "Mostly 1-2 storey houses with pitched roofs, porches, sheds and garages behind them",
            "The houses look like Ontario's, not Swiss chalets",
            "Each house stands on its ground: none floating, none sunk",
        ],
        Covers = [.. Earth, "src/Terrain/BuildingMeshBuilder.cs"],
        Flags = At("42.98870,-81.23160"),
        Setup = async c => await Here(c),
    };

    [PlaytestScenario("london-7-thames-bridges", "The Thames and its bridges", Category)]
    private static PlaytestScenario ThamesBridges() => new()
    {
        Instructions = "At the Forks of the Thames. Drive the car west over the Dundas St bridge and back, then south over "
            + "the South Thames on Ridout St or Wellington Rd. Get out by the river and walk the bank.",
        Checklist =
        [
            "Each bridge has its deck and railings, and no step at either end",
            "The water sits in its bed, shallow, with no sheet over the land and no step at a leaf's edge",
            "Trees on the banks stand on the ground",
        ],
        Covers = [.. Earth],
        Flags = At("42.98380,-81.25650"),
        Setup = async c => await Here(c, car: true),
    };

    [PlaytestScenario("london-8-region-edge", "The edge of the region", Category)]
    private static PlaytestScenario RegionEdge() => new()
    {
        Instructions = "North-east London, near where the built region ends. Drive the car north-east off the region "
            + "(past 43.03 N or 81.19 W), on until the ground is the coarse global fill, then back the same way. "
            + $"Then fly ({Key(PlayerInput.Spectator)}) 5 km out and look back.",
        Checklist =
        [
            "The ground hands over to the fill with no wall, step, gap or jolt, either way",
            "The roads end or carry on sensibly at the edge; the car never falls through",
            "From 5 km out the region and the fill meet without a seam you can see",
        ],
        Covers = [.. Earth],
        Flags = At("43.02000,-81.20000"),
        Setup = async c => await Here(c, car: true),
    };

    [PlaytestScenario("london-9-toronto-time", "Toronto time on the phone", Category)]
    private static PlaytestScenario TorontoTime() => new()
    {
        Instructions = $"Downtown London, launched at 18:00 Swiss time. Take the phone out ({Key(PlayerInput.Phone)}) and read "
            + "its clock; type /time; then /time set 15:00 and read the phone again.",
        Checklist =
        [
            "The phone reads about 12:00 (Toronto, summer time), not 18:00; the sun stands high",
            "/time says it is 12:xx Toronto time (18:xx Swiss time)",
            "After /time set 15:00 the phone reads 15:00",
        ],
        Covers = ["src/World/LocalHours.cs", "src/World/WorldClock.cs", "src/Phone/PhoneController.cs"],
        Flags = At("42.98490,-81.24530"),
        Setup = async c => await Here(c),
    };
}

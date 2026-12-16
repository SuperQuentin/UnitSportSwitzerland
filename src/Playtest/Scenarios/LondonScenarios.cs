using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Playtest.Scenarios;

/// <summary>
/// London, Ontario (#2183): the batch a person judges before the server deploy, each scenario a minute or two, played
/// offline on the published region (<c>D:/UnitSportSwitzerland/terrain_chunks</c>, London under its
/// <c>terrain_chunks_cube/regions/london</c>, <c>docs/notes/tools/region-publish.md</c>). Each scenario relaunches the
/// game at its place on the real sun of 2027-07-15, no occasions, clear sky; <c>--time</c> is Swiss civil time, so 18 is
/// noon in Toronto. The checklists cite the plan's Ontario rules (<c>docs/plans/ontario-london.md</c>): the Ontario
/// Traffic Manual (OTM Books 5, 11, 12, 15), TAC's MUTCDC and the Highway Traffic Act (HTA). Run the batch with
/// <c>tools/playtest.sh london</c>. Online rows (bots, two clients) stay with <c>tools/botlondoncheck.sh</c> and
/// <c>tests/TO-TEST-BY-HUMAN.md</c>: the playtest runs offline.
/// </summary>
public static class LondonScenarios
{
    private const string Category = "London, Ontario (#2183)";
    /// <summary>The published terrain: Switzerland's chunks, with London beside them in the leaf folder's regions.</summary>
    public const string Chunks = "D:/UnitSportSwitzerland/terrain_chunks";

    /// <summary>The id prefix every London scenario shares (<c>--playtest-only london</c>).</summary>
    public const string Prefix = "london-";

    private static readonly string[] Earth = ["src/Terrain/Earth/**", "src/Terrain/Leaves/**", "!**/*Check.cs", "!**/*Probe.cs"];
    private static readonly string[] Signals =
        ["src/World/Traffic.Signals.cs", "src/Terrain/SignalBuilder.Ontario.cs", "tools/TerrainFormat/SignalPlan.Ontario.cs"];

    /// <summary>Where the batch starts (<c>tools/playtest.sh london</c>): Bern, for the jump to London from the town search.</summary>
    public const string Bern = "46.94800,7.44740";

    /// <summary>A launch at a place (<c>lat,lon</c>) at a Swiss hour.</summary>
    private static string[] At(string latLon, string time = "18") =>
        ["--chunks", Chunks, "--at", latLon, "--date", "2027-07-15", "--time", time, "--sun", "real", "--occasion", "none", "--weather", "clear"];

    private static string Key(string action) => InputHints.Label(action);

    private static async Task Here(PlaytestContext c, bool car = false)
    {
        var p = await c.OnFoot();
        if (car) await c.Drive(CollisionScenarios.Car, p.GlobalPosition, p.Rotation.Y);
    }

    [PlaytestScenario("london-01-town-search", "To London from the town search", Category)]
    private static PlaytestScenario TownSearch() => new()
    {
        Instructions = $"You start in Bern. Open the map ({Key(PlayerInput.Teleport)}), press its Town search button, type "
            + "\"London\" and press Enter. Once there, open the place search again and try \"Wortley Village\" and \"Westmount\".",
        Checklist =
        [
            "London heads the list (it is the town with the most buildings); Enter takes you there",
            "You land on a London street, on the ground, among its buildings and roads, not in the fill or under the ground",
            "\"Wortley Village\" and \"Westmount\" each take you there",
        ],
        Covers = ["src/Adventure/Places/AdventureMap.cs", "src/Core/PlaceSearchUi.cs", "src/Core/Teleporter.cs"],
        Flags = At(Bern),
        Setup = async c => await Here(c),
    };

    [PlaytestScenario("london-02-dundas-drive", "Driving Dundas St downtown", Category)]
    private static PlaytestScenario DundasDrive() => new()
    {
        Instructions = "Downtown London at noon, in a car at Dundas St and Wellington St. Drive west along Dundas St to Ridout St, up Richmond St "
            + "and back down Wellington St, stopping at the lights as traffic does. Stop once at Dundas and Richmond and watch a full "
            + "cycle of its lights.",
        Checklist =
        [
            "Every street is there and joined at its junctions; one-way pairs downtown, no step at a junction or a bridge",
            "Two car heads per approach, hung over the road on the far side of the junction, none on the near poles (OTM Book 12)",
            "A head goes red straight to green, no red-and-amber; the amber lasts about 3.3 s on a 50 km/h street (OTM Book 12)",
            "The walkers' heads show WALK, then a flashing hand, then a steady hand (OTM Book 12)",
            "Traffic stops at red and goes at green; nobody runs a red",
            "Centre lines are solid yellow, one line or two, never broken yellow (OTM Book 11 s. 3.4; the user, #2441)",
            "Arrows only in turn-only lanes and odd shares: none in a through lane, nor through-and-right in the right lane or "
                + "through-and-left in the left lane (OTM Book 11 s. 3.12)",
            "No dashed guide lines across a junction but between two lanes turning the same way, and no bike markings across one "
                + "(OTM Book 11 s. 3.8, 3.9)",
            "Wellington St's bus lane between Queens Ave and King St is red, with BUS in it (#2441)",
        ],
        Covers = [.. Signals, "src/World/Rules/PlaceRules.cs", "tools/TerrainFormat/RulesProfile.cs", "tools/RoadGen/Meshing/MarkingRules.cs"],
        Flags = At("42.98490,-81.24530"),
        Setup = async c => await Here(c, car: true),
    };

    [PlaytestScenario("london-03-all-way-stop", "An all-way stop in Old North", Category)]
    private static PlaytestScenario AllWayStop() => new()
    {
        Instructions = "Colborne St and Victoria St in Old North, an all-way stop (OSM stop=all). Drive through it a few times from "
            + "different arms, with and without cars waiting at the others; then get out, stand on the corner a minute and walk a "
            + "block of the street.",
        Checklist =
        [
            "Every arm has a STOP sign (OTM Book 5, Ra-1) with an ALL-WAY tab under it, and a white stop bar (OTM Book 11)",
            "Cars stop at the bar on every arm, then go in the order they arrived; two at once: the one on the right first (HTA s. 135(3), 136(1))",
            "Nobody waits forever, and nobody goes while another car is crossing",
            "The houses round it: red-brick two-storey houses with white sash windows and porches on columns, no shutters",
        ],
        Covers = ["src/World/Rules/JunctionTurns.cs", "src/World/Traffic.cs", "src/World/Rules/PlaceRules.cs"],
        Flags = At("43.00560,-81.24964"),
        Setup = async c => await Here(c, car: true),
    };

    [PlaytestScenario("london-04-right-on-red", "A right turn on red", Category)]
    private static PlaytestScenario RightOnRed() => new()
    {
        Instructions = "Downtown at a lit junction. Come up to a red light in the right-hand lane, stop, then turn right on the red "
            + "when the way is clear; then watch the traffic's cars do the same for a minute.",
        Checklist =
        [
            "Near the red line a hint says you may turn right on red after stopping, yielding to walkers and traffic",
            "A right on red after a stop is allowed: no fine, no horn, no warning (HTA s. 144(19)(a))",
            "The traffic's cars stop first, then turn right on red when nothing comes from the left and nobody walks across",
            "Nobody turns right on red where a NO RIGHT TURN ON RED sign (OTM Book 5, Rb-79) forbids it",
        ],
        Covers = ["src/World/RedTurnHint.cs", "src/World/Traffic.RedTurnHint.cs", .. Signals, "tools/TerrainFormat/RulesProfile.cs"],
        Flags = At("42.98420,-81.24880"),
        Setup = async c => await Here(c, car: true),
    };

    [PlaytestScenario("london-05-protected-left-brt", "A protected left, and Highbury's BRT junction", Category)]
    private static PlaytestScenario ProtectedLeft() => new()
    {
        Instructions = "Richmond St and Oxford St, a big junction with left lanes on every arm. Wait in a left lane through a cycle, "
            + "then turn left on the arrow. Then /tp 43.0027 -81.2067: Highbury Ave N's BRT junction, from the northbound lanes "
            + "25 m short of the mast arm. Watch a cycle, then drive through in the left lane.",
        Checklist =
        [
            "Richmond and Oxford: the head over a left lane has a 4th section, a green left arrow under the balls (OTM Book 12)",
            "Both lefts go together first on the arrow while the through traffic holds a red (a leading dual left), then the arrow "
                + "goes dark and the lefts yield on the green ball; never a lagging left",
            "The two left lanes are kept apart across the junction by a dashed guide line (OTM Book 11 s. 3.8, #2441)",
            "Highbury: the arm carries five heads on yellow backplates: the left lane's own 3-section arrow head, the through "
                + "heads, and a pair of transit heads for the centre bus lane with a white TRANSIT SIGNAL plaque under them",
            "Highbury's left goes only on its green arrow and waits on the red arrow (protected only, the plan's BRT rule)",
            "Cars stay out of the centre bus lane",
        ],
        Covers = Signals,
        Flags = At("42.99520,-81.25318"),
        Setup = async c => await Here(c, car: true),
    };

    [PlaytestScenario("london-06-shop-fronts-radio", "English shop fronts and radio on Dundas and Richmond", Category)]
    private static PlaytestScenario ShopFronts() => new()
    {
        Instructions = "Richmond St downtown on foot. Walk to Dundas St and along it a block or two, reading the shop fronts; go into "
            + "a shop, then into a restaurant or a pub and listen to its radio; come back out.",
        Checklist =
        [
            "The fronts read English in Canadian usage (Variety, Drug Store, Jeweller, For Lease...), never French or German",
            "No real brand names or logos",
            "A shop's inside fits its kind as OSM maps it: a clothes shop sells clothes, a variety store groceries, a pharmacy medicine",
            "A restaurant plays English-language radio, not a Swiss station; its inside matches its kind (a pub still plays SRF 3: #2433)",
        ],
        Covers = ["src/Interiors/ShopFronts.cs", "src/Interiors/VenueMusic.cs", "src/Interiors/RegionLiving.cs", "src/Interiors/Venues.cs",
            "src/Loot/ShopTables.cs"],
        Flags = At("42.98345,-81.24945"),
        Setup = async c => await Here(c),
    };

    [PlaytestScenario("london-07-ltc-bus", "An LTC bus at a stop", Category)]
    private static PlaytestScenario LtcBus() => new()
    {
        Instructions = "At the bus stop at King St and Wellington St. Read the stop's board, wait for a bus, get on, ride two or three "
            + "stops, get off.",
        Checklist =
        [
            "The board lists lines and times in Toronto time (about 12:00)",
            "Buses stop here every few minutes, in a plain livery with no London Transit logo",
            "The number and destination on the front match a real LTC line (the 1, the 2, the 13...)",
            "Its doors open, you get on, it moves off and stops at the next stops on time; you get off",
        ],
        Covers = ["src/World/Traffic.Buses.cs", "src/World/BusLinesFromTransit.cs", "src/World/TransitService.cs", "src/World/Stops/CountdownBoard.cs"],
        Flags = At("42.98437,-81.24483"),
        Setup = async c => await Here(c),
    };

    [PlaytestScenario("london-08-sidewalk-walkers", "Walkers on the sidewalks", Category)]
    private static PlaytestScenario SidewalkWalkers() => new()
    {
        Instructions = "Dundas St downtown at noon. Stand a minute and watch the people, then walk a block along the sidewalk and "
            + "cross at the lights.",
        Checklist =
        [
            "Sidewalks on the sides OSM maps them, none floating or cut by a junction",
            "People walk the sidewalks, more than on a residential street, none on the carriageway except at a crossing",
            "They cross on WALK and finish on the flashing hand; nobody starts on the steady hand",
            "At a pedestrian crossover (the crossing's ladder and overhead signs), cars wait until the walker has left the roadway (HTA s. 140(1))",
        ],
        Covers = ["src/World/Traffic.Walkers.cs", "src/World/Traffic.WalkerFigures.cs", "src/World/WalkerPlaces.cs", "src/Avatar/StreetPeople.cs"],
        Flags = At("42.98445,-81.24710"),
        Setup = async c => await Here(c),
    };

    [PlaytestScenario("london-09-forks-golden-hour", "The Forks at golden hour", Category)]
    private static PlaytestScenario ForksGoldenHour() => new()
    {
        Instructions = "The Forks of the Thames at 20:27, the sun about 5 degrees up. Walk the bank, into the shallows and onto the "
            + "Dundas St bridge; look along the river into the sun and away from it.",
        Checklist =
        [
            "Warm light: walls and roofs in the shade warm, not grey-violet; long shadows on the ground",
            "The water sits in its bed, shallow (2 m at most), no sheet over the land, no step at a leaf's edge",
            "Each bridge has its deck and railings, and no step at either end; trees on the banks stand on the ground",
        ],
        Covers = [.. Earth, "src/Styles/StyleKit.cs"],
        Flags = At("42.98380,-81.25650", time: "2.45"),
        Setup = async c => await Here(c),
    };

    [PlaytestScenario("london-10-towers-from-forks", "Downtown's towers from the Forks", Category)]
    private static PlaytestScenario TowersFromForks() => new()
    {
        Instructions = $"The Forks at noon. Look east at downtown, then fly ({Key(PlayerInput.Spectator)}) towards it, past a glass "
            + "condo, and back out to 2-3 km. Then /time set 22:00 and look again.",
        Checklist =
        [
            "Towers, blocks and houses at believable heights, each with a roof from above, none floating or sunk",
            "The towers keep their look from near to 3 km: glass blue, grey, green or bronze, brick and pale-to-buff precast; "
                + "floors turn to stripes, then an even tone; no white boxes, no shimmer on the far ones",
            "Close to a glass condo: glass walls, a white slab edge at each floor, glass balconies in stacks",
            "At 22:00: lit floors near and far, lit shopfronts and office windows downtown",
        ],
        Covers = ["src/Terrain/BuildingMeshBuilder.cs", "src/Terrain/BuildingMeshBuilder.Ontario.cs", "shaders/body/building.gdshaderinc"],
        Flags = At("42.98380,-81.25650"),
        Setup = async c => await Here(c),
    };

    [PlaytestScenario("london-11-toronto-time", "Toronto time", Category)]
    private static PlaytestScenario TorontoTime() => new()
    {
        Instructions = $"Downtown London, launched at 18:00 Swiss time. Take the phone out ({Key(PlayerInput.Phone)}) and read its "
            + "clock; type /time; then /time set 15:00 and read the phone again. Last, /tp to Geneva (2500300 1117350) and read it.",
        Checklist =
        [
            "The phone reads about 12:00 (Toronto, summer time), not 18:00; the sun stands high",
            "/time says it is 12:xx Toronto time (18:xx Swiss time)",
            "After /time set 15:00 the phone reads 15:00",
            "In Geneva the phone reads Swiss time again",
        ],
        Covers = ["src/World/LocalHours.cs", "src/World/WorldClock.cs", "src/Phone/PhoneController.cs"],
        Flags = At("42.98490,-81.24530"),
        Setup = async c => await Here(c),
    };

    [PlaytestScenario("london-12-houses", "London's houses: Old East Village and White Oaks", Category)]
    private static PlaytestScenario Houses() => new()
    {
        Instructions = "Old East Village. Walk two or three streets off Dundas St, climb a porch's steps, then fly over them at roof "
            + $"height ({Key(PlayerInput.Spectator)}). Then /tp 42.932 -81.236 (White Oaks) and look round.",
        Checklist =
        [
            "Old East Village: small buff-brick and siding cottages with porches; along Dundas, brick shopfronts with cornices",
            "You can climb a porch's steps onto its deck; sheds and garages behind the houses",
            "White Oaks: low brick ranch houses with white double garage doors on their fronts",
            "Ontario houses, not Swiss chalets: no shutters; each stands on its ground, none floating or sunk",
        ],
        Covers = ["src/Terrain/OntarioHouses.cs", "src/Terrain/BuildingMeshBuilder.Ontario.cs"],
        Flags = At("42.98870,-81.23160"),
        Setup = async c => await Here(c),
    };
}

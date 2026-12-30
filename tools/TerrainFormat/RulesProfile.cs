namespace UnitSport.Terrain.Format;

// Plain C#, no Godot: the game, the preprocessor, RoadGen and the browser's RoadGen (tools/RoadGenWasm) all read it.

/// <summary>
/// Which country's rules and look a place has (#2216, Ontario P4 of #2183). The build decides it for each leaf from
/// boundaries and stores it in the leaf (<see cref="CubeLeaf.Profile"/>) and the region manifest; nothing looks it up
/// from a map at runtime. The stored byte is this value, so the numbers never change: a new profile takes the next one.
/// <see cref="Switzerland"/> is 0, so a leaf written before profiles existed reads as Swiss.
/// </summary>
public enum RulesProfileId : byte
{
    Switzerland = 0,
    Ontario = 1,
}

/// <summary>Where a signal's heads stand: before the stop line on the approach's own corner, or across the junction.</summary>
public enum SignalHeadSide : byte
{
    /// <summary>Swiss (SSV Art. 68-71): heads on the near corner, at the stop line.</summary>
    NearSide,
    /// <summary>North American (OTM Book 12): heads across the junction, a primary over the lanes and a secondary on the far-right pole.</summary>
    FarSide,
}

/// <summary>What governs a four-way of two minor roads when nothing is signed or tagged there.</summary>
public enum MinorFourWayControl : byte
{
    /// <summary>Swiss priority to the right (VRV Art. 36 Abs. 2): the driver from the right goes first.</summary>
    PriorityToRight,
    /// <summary>Ontario's uncontrolled intersection (HTA s. 135): first to arrive goes first, the one on the right on a tie.</summary>
    FirstToArrive,
}

/// <summary>The colour of the line between opposing directions.</summary>
public enum CentreLineColour : byte
{
    /// <summary>Swiss (SSV Art. 73): white.</summary>
    White,
    /// <summary>Canadian (MUTCDC, OTM Book 11): yellow.</summary>
    Yellow,
}

/// <summary>Which sign catalogue a road's signs are drawn from.</summary>
public enum SignSet : byte
{
    /// <summary>The Swiss signalisation ordinance (SSV) set the game has drawn from the start.</summary>
    SwissSsv,
    /// <summary>MUTCDC and the Ontario Traffic Manual (Books 5-6 regulatory and warning, Book 8 guide).</summary>
    OntarioOtm,
}

/// <summary>Which pavement-marking rules a road's lines follow: widths, dashes, double lines, crosswalk bars.</summary>
public enum MarkingSet : byte
{
    /// <summary>Swiss (SSV Art. 72-79, SN 640 850a): 15 cm lines, a single centre line, yellow bike lines and zebras.</summary>
    SwissSsv,
    /// <summary>
    /// Ontario (OTM Book 11, MUTCDC Part C): 10 cm lines, a double solid yellow where passing is barred, 3/9 m rural dashes,
    /// white bike lines, ladder crosswalks.
    /// </summary>
    OntarioOtm,
}

/// <summary>
/// What a street has beside its carriageway that its paint and signs do not say (#2242): the poles, lights, hydrants and
/// name blades RoadGen places along it, the grass between kerb and sidewalk, how a bike crossing at lights is marked.
/// </summary>
public enum StreetLook : byte
{
    /// <summary>Switzerland: nothing placed (lights and hydrants are not in the data), sidewalks at the kerb, red bike crossings.</summary>
    Swiss,
    /// <summary>
    /// Ontario (#2242): wooden utility poles with lines on the old grid streets, cobra-head lights, yellow hydrants, bus-stop poles,
    /// MAXIMUM and ONE WAY signs, green street-name blades (OTM Books 5, 8; London's DSRM), a grass boulevard between kerb and
    /// sidewalk on local and collector streets, crossrides (OTM Book 18) at lights.
    /// </summary>
    Ontario,
}

/// <summary>What an airport's hanging signs look like (#2608).</summary>
public enum AirportSignLook : byte
{
    /// <summary>Dark panels, white words, yellow arrows: the game's Swiss airports.</summary>
    DarkPanel,
    /// <summary>Yellow panels, black words and arrows: the game's Ontario airports.</summary>
    YellowPanel,
}

/// <summary>Which house builders and styles a place's buildings come from.</summary>
public enum HouseCatalogue : byte
{
    /// <summary>The Swiss houses, chalets and blocks the game has today (GWR uses).</summary>
    Swiss,
    /// <summary>Ontario's: brick Victorians, worker cottages, bungalows, ranch houses, strip malls (P6 of #2183).</summary>
    Ontario,
}

/// <summary>
/// The speeds that hold where nothing is posted, km/h, by kind of road; <see cref="OsmPrefix"/> names OSM's implicit
/// <c>maxspeed</c> values (<c>CH:urban</c>, <c>CA:ON:rural</c>, ...).
/// </summary>
public readonly record struct DefaultSpeeds(string OsmPrefix, int Urban, int Rural, int Trunk, int Motorway)
{
    /// <summary>The speed an implicit OSM value names (<c>CH:urban</c> 50), or null when it is not this profile's.</summary>
    public int? Implicit(string value)
    {
        if (value.Length <= OsmPrefix.Length + 1 || !value.StartsWith(OsmPrefix, StringComparison.Ordinal)
            || value[OsmPrefix.Length] != ':')
            return null;
        return value.AsSpan(OsmPrefix.Length + 1) switch
        {
            "urban" => Urban,
            "rural" => Rural,
            "trunk" => Trunk,
            "motorway" => Motorway,
            _ => null,
        };
    }
}

/// <summary>
/// The share of large flat roofs that carry a solar field (#2778): <see cref="Out"/> buildings in every <see cref="Of"/>, picked by
/// the building's index in its tile and the tile's count (the mesh builder's own pick: the same building every launch).
/// </summary>
public readonly record struct SolarRoofs(int Out, int Of)
{
    /// <summary>Whether the <paramref name="index"/>-th of a tile's <paramref name="tileCount"/> buildings carries panels on a large flat roof.</summary>
    public bool Carries(int index, int tileCount) => (uint)(index * 2654435761u + tileCount) % (uint)Of < (uint)Out;

    public double Share => (double)Out / Of;
}

/// <summary>
/// A car lane's width where the source gives no carriageway width (#2217), by the road's limit: <see cref="SlowM"/> below
/// <see cref="FastFromKmh"/>, <see cref="FastM"/> from it. Motorways and ramps keep the network stage's own lanes.
/// </summary>
public readonly record struct LaneWidths(double SlowM, double FastM, int FastFromKmh)
{
    public double At(int kmh) => kmh >= FastFromKmh ? FastM : SlowM;
}

/// <summary>
/// A one-way ramp's paved width by its lanes (#3509): <see cref="InnerM"/> left of the lanes, <see cref="OneLaneM"/> for a ramp of
/// one lane (wider for trucks), <see cref="LaneM"/> a lane on one of two or more, <see cref="ShoulderM"/> right of them. The network
/// stage takes the width only: its lanes stay <c>RoadCrossSection.LaneWidth</c> at <c>RoadCrossSection.InnerMargin</c>, as every
/// lane layout (paint, ramp planner, lane drops, lane graph) reads them from the piece alone, and the rest is right shoulder.
/// </summary>
public readonly record struct RampWidths(double InnerM, double OneLaneM, double LaneM, double ShoulderM)
{
    public float Width(int lanes) => (float)(InnerM + (lanes <= 1 ? OneLaneM : lanes * LaneM) + ShoulderM);
}

/// <summary>
/// The rules profile (#2216): every choice that differs between countries, as <b>one row per profile</b> of one table.
/// Code asks the row for a column (<c>RulesProfile.Of(leaf.Profile).CentreLine</c>), never "is this Ontario".
///
/// <para>
/// <b>Adding a column</b> (P5, P6, ...): add a positional parameter here, with its type next to the others above, and
/// fill it in each row below: the compiler refuses a row that leaves it out. Then the reader asks for it. Notes:
/// <c>docs/notes/world/rules-profile.md</c>.
/// </para>
/// </summary>
/// <param name="Id">The stored value.</param>
/// <param name="Name">The lower-case word the command line and the manifest use (<c>switzerland</c>, <c>ontario</c>).</param>
/// <param name="SignalHeads">Which side of the junction signal heads stand on (P6 draws far-side heads).</param>
/// <param name="RightTurnOnRed">Drivers may turn right on red after stopping, unless signed (P5 drives it).</param>
/// <param name="MinorFourWay">The control at an untagged four-way of two minor roads (P5).</param>
/// <param name="CentreLine">The centre line's colour (P6 paints it).</param>
/// <param name="Signs">The sign catalogue (P6).</param>
/// <param name="Markings">The pavement-marking rules (P6, RoadGen's <c>MarkingRules</c>).</param>
/// <param name="Speeds">The unposted speeds and OSM's implicit values for them.</param>
/// <param name="Zone">The civil time zone: the HUD, timetables, shop hours and errands read the hour in it.</param>
/// <param name="Houses">The house catalogue (P6).</param>
/// <param name="Lanes">
/// Lane widths for a road source with no width (OSM, #2217): a car road is its lanes × this; null keeps the class widths
/// (swissTLM3D's own, the Swiss build).
/// </param>
/// <param name="SideRoadControl">
/// What the minor arms of a main-road junction do where nothing is mapped (#2231): give way (the Wartelinie and 3.02) or stop
/// (a two-way stop, inferred).
/// </param>
/// <param name="StopBarSetbackM">A stop bar's setback from the near edge of the road it stops for (m, #2231).</param>
/// <param name="Timing">The rules signal plans are timed under (#2231): ambers, all-reds, walks, the left arrows.</param>
/// <param name="Street">What stands and grows beside a street (#2242): furniture, boulevards, crossrides.</param>
/// <param name="Speech">The language of its street writing (#2367): Switzerland by its language regions, Ontario English.</param>
/// <param name="BikesByRule">
/// Whether the network stage gives roads bike lanes and paths by rule where the source maps none (#120: swissTLM3D records none,
/// so Switzerland infers them); false lays them only where OSM tags one (<c>cycleway*</c>, <c>highway=cycleway</c>; #2439, the
/// user's London playtest: Ontario is not bike-friendly by default). False also adds no riders' lane at a lit mouth and no
/// bike box or advanced stop line (#2505: the junction layout's "at the lights" rule).
/// </param>
/// <param name="AirportSigns">The look of an airport's way signs (#2608); their words follow <paramref name="Speech"/>.</param>
/// <param name="SolarRoofs">How many large flat roofs (<c>BuildingMeshBuilder.SolarRoofArea</c> and up) carry a solar field (#2778).</param>
/// <param name="UnmarkedLanesLeaveTurns">
/// Where OSM's <c>turn:lanes</c> mark a lane for a turn, an unmarked lane (empty or <c>none</c>) does not also make that turn,
/// unless no marked lane serves it (#2183, London trailer shot 8: Adelaide St N's <c>left|||right</c> turned right from three
/// lanes, Kipps Ln's <c>left|none</c> at a T left from both). False: an unmarked lane makes every allowed move, as before.
/// </param>
/// <param name="GuessesRightPockets">
/// Whether a one-lane approach with no <c>turn:lanes</c> gets a right-turn pocket by rule (#711; at the lights whatever the speed,
/// #971). False (#2772, Ontario): a right pocket only where OSM tags one; none of 21 London approaches checked against aerials had
/// one, though 123 had it guessed. The guessed left pocket is not affected.
/// </param>
/// <param name="GuessedLeftPocketsFrom">
/// The smallest OSM <c>highway</c> class whose approach still gets a left-turn pocket by rule where OSM tags its lanes and no
/// <c>turn:lanes</c> (#2772, Ontario <c>secondary</c>: real on 7-9 of 10 sampled secondary and primary approaches, on 3 of 11
/// tertiary and residential ones); below it, OSM's lane count is the whole approach. Null: every class, as before. An approach
/// with no lanes tag, or an odd two-way count with no split, keeps the guess in every class.
/// </param>
/// <param name="MouthsAtMappedCrossings">
/// Whether a junction's mouth stops at the marked crossing OSM maps on its arm (#2930): the crosswalk stays on its node and the
/// core holds there, rather than the mouth going out as far as the turns want and taking the crosswalk with it. Ontario: London's
/// merged dual carriageways, at their real widths, grew cores that pushed crosswalks 15-40 m from their nodes. False (Switzerland):
/// the mouth goes where the turns need it, as before.
/// </param>
/// <param name="SlabGuards">
/// Whether junction cores are kept from paving a block (#3019): a bend that no longer turns at the mouths sets no mouth, and a merged
/// core paving far more than the cores it replaces is refused. Ontario: London's merged dual carriageways at their real widths made slabs of 1,000-3,000
/// m². False (Switzerland): as before.
/// </param>
/// <param name="Ramps">
/// A one-way ramp's paved width by its lanes (#3509, <see cref="RampWidths"/>). Null (Switzerland, and any OSM region without a row
/// of its own): the network stage's width as before, two lanes' worth plus the margins whatever the ramp's lanes.
/// </param>
public sealed record RulesProfile(
    RulesProfileId Id,
    string Name,
    SignalHeadSide SignalHeads,
    bool RightTurnOnRed,
    MinorFourWayControl MinorFourWay,
    CentreLineColour CentreLine,
    SignSet Signs,
    MarkingSet Markings,
    DefaultSpeeds Speeds,
    CivilZone Zone,
    HouseCatalogue Houses,
    LaneWidths? Lanes,
    ArmControl SideRoadControl,
    double StopBarSetbackM,
    SignalTiming Timing,
    StreetLook Street,
    SpeechRule Speech,
    bool BikesByRule,
    AirportSignLook AirportSigns,
    SolarRoofs SolarRoofs,
    bool UnmarkedLanesLeaveTurns = false,
    bool GuessesRightPockets = true,
    string? GuessedLeftPocketsFrom = null,
    bool MouthsAtMappedCrossings = false,
    bool SlabGuards = false,
    RampWidths? Ramps = null)
{
    // ------------------------------------------------------------------ the table: one row per profile

    /// <summary>Switzerland: every rule the game had before profiles (SSV, VRV, SVG Art. 32, Europe/Zurich).</summary>
    public static readonly RulesProfile Switzerland = new(
        Id: RulesProfileId.Switzerland,
        Name: "switzerland",
        SignalHeads: SignalHeadSide.NearSide,
        RightTurnOnRed: false,
        MinorFourWay: MinorFourWayControl.PriorityToRight,
        CentreLine: CentreLineColour.White,
        Signs: SignSet.SwissSsv,
        Markings: MarkingSet.SwissSsv,
        // VRV Art. 4a: 50 in towns, 80 outside, 100 on Autostrassen, 120 on Autobahnen
        Speeds: new DefaultSpeeds("CH", Urban: 50, Rural: 80, Trunk: 100, Motorway: 120),
        Zone: CivilZone.Zurich,
        Houses: HouseCatalogue.Swiss,
        Lanes: null,
        // SSV Art. 36, 75 al. 4: the minor road gives way at a Wartelinie; a STOP (3.01) only where mapped
        SideRoadControl: ArmControl.Yield,
        // the Wartelinie's 0.25 m (Bern handbook p. 41; junction-priority)
        StopBarSetbackM: 0.25,
        Timing: SignalTiming.Swiss,
        Street: StreetLook.Swiss,
        Speech: SpeechRule.SwissRegions,
        BikesByRule: true,
        AirportSigns: AirportSignLook.DarkPanel,
        // the mesh builder's 7 in 10 from the start: Swiss towns' flat roofs are mostly panelled (#2778 keeps it)
        SolarRoofs: new SolarRoofs(Out: 7, Of: 10));

    /// <summary>
    /// Ontario (#2183): the Highway Traffic Act's rules, MUTCDC and the Ontario Traffic Manual's devices,
    /// America/Toronto.
    /// </summary>
    public static readonly RulesProfile Ontario = new(
        Id: RulesProfileId.Ontario,
        Name: "ontario",
        SignalHeads: SignalHeadSide.FarSide,
        // HTA s. 144(19)(a): a right turn on a red signal after stopping, yielding to pedestrians and traffic
        RightTurnOnRed: true,
        MinorFourWay: MinorFourWayControl.FirstToArrive,
        CentreLine: CentreLineColour.Yellow,
        Signs: SignSet.OntarioOtm,
        Markings: MarkingSet.OntarioOtm,
        // HTA s. 128(1): 50 in a built-up area, 80 elsewhere; no statutory expressway class (posted, 80 unposted);
        // the 400-series are posted 100
        Speeds: new DefaultSpeeds("CA:ON", Urban: 50, Rural: 80, Trunk: 80, Motorway: 100),
        Zone: CivilZone.Toronto,
        Houses: HouseCatalogue.Ontario,
        // The OTM sets no lane widths (Book 11 marks lanes, it does not size them); the province's municipal guideline is
        // the City of Toronto's Lane Widths Guideline v3.0 (Nov 2025), built on TAC's Geometric Design Guide for Canadian
        // Roads: a curb lane 3.3 m at 50 km/h or less, 3.3-3.5 m from 60 km/h, 3.5 m where possible (Table 2); a through
        // lane 3.0-3.3 m at 50 km/h or less, 3.0-3.5 m from 60 (Table 5); a bus lane 3.3-3.5 m (Table 11). One width a road.
        Lanes: new LaneWidths(SlowM: 3.3, FastM: 3.5, FastFromKmh: 60),
        // the decision of 2026-12-12 (docs/plans/ontario-london.md): stop signs on the minor arms of untagged junctions
        // where a road outranks them (OTM Book 5 Ra-1; HTA s. 136(1))
        SideRoadControl: ArmControl.Stop,
        // OTM Book 11 s. 3.8 (p. 71, 79): with no crosswalk, 1.25-3 m before the projected near edge of the intersecting
        // road; 1.5 m taken
        StopBarSetbackM: 1.5,
        // OTM Book 12 (July 2024): SignalTiming.Ontario's sources
        Timing: SignalTiming.Ontario,
        // docs/notes/tools/ontario-street-sources.md (#2242)
        Street: StreetLook.Ontario,
        // street writing in English (French-language services are signs of government offices, not shop fronts)
        Speech: SpeechRule.Everywhere(StreetLanguage.English),
        // the user's London playtest (2026-12-16): no bike lane or path unless OSM tags one
        BikesByRule: false,
        AirportSigns: AirportSignLook.YellowPanel,
        // rare (#2778): no source gives an observed share of Ontario's commercial roofs with panels; the IESO's 3,081
        // solar FIT contracts of 10-500 kW, 2010-2019 (Queen's Economics WP 1514), mostly rooftop, on some 350 k roofs of
        // 250 m2 and up (London's box has 10,832, about 3 % of the province) put it under 1 %, net metering since 2019 adds
        // some; OSM maps panels on 0.09 % of London's. 1 in 20 keeps them rare but seen
        SolarRoofs: new SolarRoofs(Out: 1, Of: 20),
        // OSM's unmarked lanes go straight on beside the marked turn lanes (#2183; a lane marked for a turn is the turn's)
        UnmarkedLanesLeaveTurns: true,
        // a right-turn pocket needs OSM's turn:lanes (#2772: none of 21 London approaches had the one the rule guessed)
        GuessesRightPockets: false,
        // and a left one only on secondary roads and larger (#2772: on smaller ones the guess was wrong about 3 times in 4)
        GuessedLeftPocketsFrom: "secondary",
        // the mouth at OSM's marked crossing, not the crossing at the mouth (#2930)
        MouthsAtMappedCrossings: true,
        // no junction core paving a block (#3019)
        SlabGuards: true,
        // #3509: a one-way ramp's paved width by its lanes, from the MTO Design Supplement for TAC's Geometric Design Guide (ramps):
        // a 4.75 m lane on a one-lane ramp (heavy trucks), 3.75 m each on two or more, a 1.0 m left shoulder, a 2.5 m right one
        // (TAC; paved on two lanes or more). Read from excerpts of the Supplement as a web search showed them, partly its June
        // 2023 draft; the full text was not read. 8.25 / 11.0 / 14.75 m for 1 / 2 / 3 lanes (all London's were 8.5 m).
        Ramps: new RampWidths(InnerM: 1.0, OneLaneM: 4.75, LaneM: 3.75, ShoulderM: 2.5));

    /// <summary>
    /// The rank of an OSM <c>highway</c> class, largest first (motorway 0 ... residential 6; a <c>_link</c> as its road; anything
    /// else 7), for <see cref="GuessedLeftPocketsFrom"/>.
    /// </summary>
    public static int HighwayRank(string? highway) => (highway?.EndsWith("_link", StringComparison.Ordinal) == true ? highway[..^5] : highway) switch
    {
        "motorway" => 0, "trunk" => 1, "primary" => 2, "secondary" => 3, "tertiary" => 4, "unclassified" => 5, "residential" => 6, _ => 7,
    };

    /// <summary>
    /// Whether an approach of OSM class <paramref name="highway"/> gets a left-turn pocket by rule (#2772): always where OSM gives
    /// no usable lane count toward the junction (<paramref name="lanesTagged"/> false), else from <see cref="GuessedLeftPocketsFrom"/> up.
    /// </summary>
    public bool GuessesLeftPocket(string? highway, bool lanesTagged) =>
        GuessedLeftPocketsFrom is not { } from || !lanesTagged || HighwayRank(highway) <= HighwayRank(from);

    /// <summary>Every profile, indexed by its <see cref="Id"/>.</summary>
    public static IReadOnlyList<RulesProfile> All { get; } = [Switzerland, Ontario];

    // ------------------------------------------------------------------ lookups

    /// <summary>The row of <paramref name="id"/>; Switzerland for a value this build does not know (a newer leaf).</summary>
    public static RulesProfile Of(RulesProfileId id) => (int)id < All.Count ? All[(int)id] : Switzerland;

    /// <summary>The row of a stored byte (<see cref="Of(RulesProfileId)"/>).</summary>
    public static RulesProfile Of(byte stored) => Of((RulesProfileId)stored);

    /// <summary>A profile by its <see cref="Name"/> (case ignored), or its number.</summary>
    public static bool TryParse(string word, out RulesProfileId id)
    {
        word = word.Trim();
        foreach (var p in All)
            if (string.Equals(p.Name, word, StringComparison.OrdinalIgnoreCase))
            {
                id = p.Id;
                return true;
            }
        if (byte.TryParse(word, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out byte b)
            && b < All.Count)
        {
            id = (RulesProfileId)b;
            return true;
        }
        id = RulesProfileId.Switzerland;
        return false;
    }

    /// <summary>The speed an implicit OSM <c>maxspeed</c> value names under any profile (<c>CH:rural</c>, <c>CA:ON:urban</c>).</summary>
    public static int? ImplicitSpeed(string value)
    {
        foreach (var p in All)
            if (p.Speeds.Implicit(value) is { } kmh)
                return kmh;
        return null;
    }
}

using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Player;
using static UnitSport.Trailer.TrailerScript;
using UnitSport.Terrain.Format;
using UnitSport.Cinema;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Trailer;

/// <summary>
/// London, Ontario (#2294, the last step of #2183): the city on its cube leaves, as <c>docs/trailer/london.md</c> writes
/// it. Title cards Canada, Ontario, London; flyovers of the city, the Forks of the Thames and downtown; LTC's buses
/// and Highbury Ave N's rapid transit; a right on red and an all-way stop from the street; Old North and Old East's
/// houses. A July day in Toronto's hours, 09:00 to sunset, on the first 44 bars of the trailers' song (86 s), the
/// last four on its drop.
/// <para>
/// Written in latitudes and longitudes (<see cref="Spot.Geo"/>, the places of P0's survey), offsets in metres on
/// the ground (<see cref="Spot.Ahead"/>) and bearings from true north (<see cref="Shot.TrueNorth"/>): LV95's grid is
/// neither metres nor north this far from Bern. London's streets run on a turned grid: the "north-south" ones at
/// 160° / 340°, the "east-west" ones at 69° / 249°.
/// </para>
/// </summary>
public static class LondonScript
{
    /// <summary>The film's day (the calendar's for the whole render): mid-July, no occasion, no snow.</summary>
    public static readonly DateOnly Date = new(2027, 7, 15);

    /// <summary>The trailers' song to the end of bar 44 (86.0 s), the first four bars of its drop; the cut fades it out.</summary>
    internal static readonly Song S = Song.VoxelRevolution with { End = Song.VoxelRevolution.Bar(45) };

    /// <summary>An hour on Toronto's wall (EDT) as the world clock's (Swiss) hour, which <see cref="Shot.Hour"/> is.</summary>
    private static double Toronto(double hour) => World.ClockZone.Of(CivilZone.Toronto).ToSwiss(hour, Date);

    // ---- the places (P0's survey, #2183; OSM's streets) ----------------------------------------------

    /// <summary>The Forks of the Thames: the North Thames joins the Thames (OSM's shared node).</summary>
    private static readonly Spot Forks = Spot.Geo(42.98137, -81.25749);
    // the junctions are OSM's shared nodes (node ids in docs/trailer/london.md), so a street shot's camera stands on
    // the street's centreline or its corner, never in a block
    /// <summary>Downtown: Dundas St at Richmond St.</summary>
    private static readonly Spot Downtown = Spot.Geo(42.983707, -81.249687);
    /// <summary>Dundas St at Adelaide St N, an LTC corner east of downtown.</summary>
    private static readonly Spot DundasAdelaide = Spot.Geo(42.988828, -81.231579);
    /// <summary>Highbury Ave N at Oxford St E: the rapid transit's lanes and their arrow heads.</summary>
    private static readonly Spot Highbury = Spot.Geo(43.008264, -81.209214);
    /// <summary>Adelaide St N at Kipps Ln: a signalised T, a right on red.</summary>
    private static readonly Spot Kipps = Spot.Geo(43.017600, -81.245978);
    /// <summary>Waterloo St at Grosvenor St, Old North: an all-way stop (OSM's stop=all).</summary>
    private static readonly Spot OldNorth = Spot.Geo(43.001010, -81.250328);
    /// <summary>Lorne Ave at English St, Old East Village.</summary>
    private static readonly Spot OldEast = Spot.Geo(42.993432, -81.228047);
    /// <summary>Elgin St at Flora St: postwar storey-and-a-half houses.</summary>
    private static readonly Spot Postwar = Spot.Geo(42.981707, -81.198882);
    /// <summary>Westmount at Viscount Rd: a 1970s suburb.</summary>
    private static readonly Spot Suburb = Spot.Geo(42.95160, -81.27250);

    /// <summary>The bearings of London's turned grid, from true north.</summary>
    private const float GridN = 340f, GridS = 160f, GridE = 69f, GridW = 249f;

    /// <summary>A shot of the film: Cartoon, no occasion, bearings from true north, at a Toronto hour.</summary>
    private static Shot Make(int number, string name, int bar, int bars, double torontoHour, IReadOnlyList<Key> keys) => new()
    {
        Number = number, Name = name, FromBar = bar, Bars = bars, Song = S, Hour = Toronto(torontoHour),
        Style = "cartoon", Occasion = "none", TrueNorth = true, Traffic = 30, Keys = keys,
    };

    // ---- the street's people (#2294): the traffic spawns its cars 180 m out and its buses 300 m out, so a 4 s street shot
    // alone is nearly empty: a street shot scripts who is in it

    /// <summary>An everyday car <paramref name="ahead"/> m along <paramref name="bearing"/> from <paramref name="at"/>, in the lane
    /// <paramref name="side"/> m right of the centreline, driving that way on a light throttle.</summary>
    private static Cast Driver(Spot at, float bearing, float ahead, float side, RideKind car, float throttle, int seed) => new()
    {
        Ride = car, At = at.Ahead(bearing, ahead).Ahead(bearing + 90f, side), Heading = bearing,
        Drive = Drive.Controls, Controls = _ => Pedal(throttle), Seed = seed, Lights = true,
    };

    /// <summary>A walker on the sidewalk <paramref name="side"/> m right of the centreline, <paramref name="ahead"/> m along, walking
    /// <paramref name="facing"/> at a stroll.</summary>
    private static Cast Walker(Spot at, float bearing, float ahead, float side, float facing, float pace, int seed) => new()
    {
        At = at.Ahead(bearing, ahead).Ahead(bearing + 90f, side), Heading = facing,
        Drive = Drive.Walk, Walk = _ => (new Vector2(0f, pace), false), Seed = seed,
    };

    /// <summary>The everyday cars: the Prius, the Yaris, the older Prius and the pickup.</summary>
    private static readonly RideKind Prius = Car(29), Yaris = Car(26), OldPrius = Car(27), Pickup = Heavy(5);

    /// <summary>LTC's 2 Dundas (GTFS <c>lt-02</c>: its colours and a trip's headsign, from <c>transit_lines.json</c>).</summary>
    private static Coach Dundas2(Spot from, Spot to, float speed, float stopAt, string headsign = "2B Bonaventure via Dundas") =>
        new(from, to, "2", headsign, speed, stopAt, Colour: "#75AAAE", TextColour: "#000000");

    /// <summary>LTC's 4 to Fanshawe College (GTFS <c>lt-04</c>), up Highbury Ave N.</summary>
    private static Coach Fanshawe4(Spot from, Spot to, float speed, float stopAt) =>
        new(from, to, "4", "4B Fanshawe College via Downtown", speed, stopAt, Colour: "#A685BC", TextColour: "#000000");

    /// <summary>Held still on the handbrake alone: the brake held at a standstill selects reverse, so the brake alone backed the
    /// car away and a throttle after it drove it backwards.</summary>
    private static readonly RideInput Hold = new(0f, 0f, 0f, false, Handbrake: true);

    /// <summary>A car standing at its stop line, held on the brake, that pulls away at <paramref name="goAt"/> s after the
    /// actors start (the roll starts 2 s in), steering <paramref name="steer"/> (+ right).</summary>
    private static Cast Waiting(Spot at, float bearing, float ahead, float side, RideKind car, double goAt, float throttle,
        float steer, int seed) => new()
    {
        Ride = car, At = at.Ahead(bearing, ahead).Ahead(bearing + 90f, side), Heading = bearing, Drive = Drive.Controls,
        Controls = t => t < goAt ? Hold : Pedal(throttle, steer), Seed = seed, Lights = true,
    };

    /// <summary>A car rolling up to a queue: a light throttle until <paramref name="brakeAt"/> s, then braking.</summary>
    private static Cast Arriving(Spot at, float bearing, float ahead, float side, RideKind car, float throttle, double brakeAt,
        int seed) => new()
    {
        Ride = car, At = at.Ahead(bearing, ahead).Ahead(bearing + 90f, side), Heading = bearing, Drive = Drive.Controls,
        Controls = t => t < brakeAt ? Pedal(throttle) : Hold, Seed = seed, Lights = true,
    };

    /// <summary>A car rolling up to a stop line: a light throttle until <paramref name="brakeAt"/> s, a full stop until
    /// <paramref name="goAt"/> s, then pulling away.</summary>
    private static Cast StopAndGo(Spot at, float bearing, float ahead, float side, RideKind car, float throttle, double brakeAt,
        double goAt, int seed) => new()
    {
        Ride = car, At = at.Ahead(bearing, ahead).Ahead(bearing + 90f, side), Heading = bearing, Drive = Drive.Controls,
        Controls = t => t < brakeAt ? Pedal(throttle) : t < goAt ? Hold : Pedal(throttle), Seed = seed, Lights = true,
    };

    private static Caption Card(double t, double seconds, string text, string? sub = null) => new(t, seconds, text, sub, Title: true);

    public static readonly IReadOnlyList<Shot> Shots = new List<Shot>
    {
        // ---- intro: the title cards (bars 1-7) ---------------------------------------------------------
        Make(1, "Canada", 1, 2, 9.0,
        [
            // 450 m over the south bank, looking north and 55 degrees down onto the Forks of the Thames and downtown:
            // steep enough that the top of the frame lands about 800 m ahead, inside the built map, so neither its edge
            // nor the bare ground beyond it shows (#2294: 40 degrees from 600 m still showed it along the top; from
            // space the Earth outside the map has no lakes or land)
            new(0, Spot.Geo(42.9794, -81.2530, 450), Spot.Geo(42.9822, -81.2530, 0), 24),
            new(4.1, Spot.Geo(42.9799, -81.2530, 430), Spot.Geo(42.9826, -81.2530, 0), 24),
        ]) with { FadeIn = 1.0, Captions = [Card(0.6, 3.2, "CANADA")] },

        Make(2, "Ontario", 3, 2, 9.2,
        [
            // up the Thames from the west, the river's woods below, downtown ahead
            // inside the built leaves: from -81.295 two leaves round the eye were unbuilt
            new(0, Spot.Geo(42.9705, -81.2840, 160), Forks.Up(20), 28),
            new(3.9, Spot.Geo(42.9718, -81.2780, 150), Forks.Up(20), 28),
        ]) with { Captions = [Card(0.3, 3.4, "ONTARIO")] },

        Make(3, "London", 5, 3, 9.4,
        [
            // down toward downtown over the Forks
            new(0, Forks.Ahead(225, 650).Up(260), Downtown.Up(30), 30),
            new(5.9, Forks.Ahead(225, 250).Up(120), Downtown.Up(30), 30),
        ]) with { Captions = [Card(0.5, 5.0, "LONDON")] },

        // ---- groove A: the city at work (bars 8-24) --------------------------------------------------
        Make(4, "The Forks", 8, 2, 10.0,
        [
            // low over the water where the two branches meet
            new(0, Forks.Ahead(200, 220).Up(35), Forks.Up(2), 24),
            new(3.9, Forks.Ahead(215, 150).Up(28), Forks.Up(2), 24),
        ]) with { Supers = [new(0.3, 3.3, "THE FORKS OF THE THAMES · 10:00")] },

        Make(5, "Downtown", 10, 2, 10.3,
        [
            // Dundas St (Dundas Place) eastward from Richmond, on its centreline at a walker's eye
            new(0, Downtown.Ahead(GridE, 15).Up(1.8f), Downtown.Ahead(GridE, 220).Up(4), 28),
            new(3.9, Downtown.Ahead(GridE, 35).Up(1.8f), Downtown.Ahead(GridE, 240).Up(4), 28),
        ]) with
        {
            Supers = [new(0.3, 3.3, "DOWNTOWN · DUNDAS ST · 10:20")],
            // a car away down the eastbound lane, one coming up the westbound, walkers on both sidewalks
            Cast =
            [
                Driver(Downtown, GridE, 75, 2.5f, Prius, 0.3f, 51),
                Driver(Downtown, GridW, -190, 2.5f, Pickup, 0.35f, 52),
                Walker(Downtown, GridE, 45, -8.5f, GridE, 0.45f, 53),
                Walker(Downtown, GridE, 62, -8.8f, GridW, 0.5f, 54),
                Walker(Downtown, GridE, 38, 8.5f, GridW, 0.45f, 55),
                Walker(Downtown, GridE, 80, 8.8f, GridE, 0.4f, 56),
            ],
        },

        Make(6, "LTC", 12, 2, 10.6,
        [
            // Dundas east of Adelaide, low on the south sidewalk's kerb: the 2 comes down the far lane and passes
            // about 15 m off at the end, a quarter of the frame wide (Adelaide and Dundas are both about 14 m kerb to kerb)
            // (it starts past the corner's signal post, which filled the frame a metre east of here)
            new(0, DundasAdelaide.Ahead(GridE, 12.5f).Ahead(GridS, 7.5f).Up(1.6f), DundasAdelaide.Ahead(GridE, 40).Ahead(GridN, 2).Up(2.4f), 28),
            new(3.9, DundasAdelaide.Ahead(GridE, 13.5f).Ahead(GridS, 7.5f).Up(1.5f), DundasAdelaide.Ahead(GridE, 30).Ahead(GridN, 2).Up(2.2f), 28),
        ]) with
        {
            // 5.3 s of pre-roll: the 2 (8 m/s, braking at 1.2 m/s² from 15 m along) enters the clip braking at 4 m/s on the
            // amber and stands behind the stop line from 3.3 s; the lights are pinned so the heads in the frame turn red at
            // 2.6 s, so it brakes for the amber and stands 0.6 s on the red before the cut
            Preroll = 5.3,
            LightsAt = DundasAdelaide.Ahead(GridE, 16),
            RedAt = 2.6,
            Supers = [new(0.3, 3.3, "LONDON TRANSIT · DUNDAS ST AT ADELAIDE")],
            // the 2 westbound comes toward the camera down Dundas and stands 28 m east of Adelaide, clearly behind its stop
            // line (Dundas has a red here), so its front sign reads
            // (front three-quarter); cars eastbound, walkers at the corners
            Coaches =
            [
                Dundas2(DundasAdelaide.Ahead(GridE, 70).Ahead(GridN, 2.2f), DundasAdelaide.Ahead(GridW, 40).Ahead(GridN, 2.2f), 8f, 42f,
                    "2B Natural Science via Dundas"),
            ],
            Cast =
            [
                Driver(DundasAdelaide, GridE, -60, 2.2f, Yaris, 0.3f, 61),
                Driver(DundasAdelaide, GridE, 55, 2.2f, OldPrius, 0.25f, 62),
                Walker(DundasAdelaide, GridE, 18, -9f, GridE, 0.45f, 63),
                Walker(DundasAdelaide, GridE, 30, 9f, GridW, 0.45f, 64),
                Walker(DundasAdelaide, GridN, 20, 9f, GridS, 0.4f, 65),
            ],
        },

        Make(7, "Rapid transit", 14, 3, 11.0,
        [
            // Highbury Ave N from the south, rising to the arrow heads over its rapid-transit lanes
            new(0, Highbury.Ahead(GridS, 80).Up(5), Highbury.Up(5), 35),
            new(5.9, Highbury.Ahead(GridS, 55).Up(13), Highbury.Up(5), 35),
        ]) with
        {
            Supers = [new(0.3, 4.5, "HIGHBURY AVE N · RAPID TRANSIT")],
            // the spot is the northbound carriageway's node at Oxford (OSM: 4 lanes, left|none|none|right, bearing 340):
            // the 4 to Fanshawe College starts under the camera (it moves through the 2 s pre-roll, so it is in frame from the
            // first frame) in the second lane from the kerb and slows for the stop line 12 m short of Oxford; cars beside it
            Coaches = [Fanshawe4(Highbury.Ahead(GridS, 80).Ahead(GridE, 1.75f), Highbury.Ahead(GridS, 5).Ahead(GridE, 1.75f), 10f, 68f)],
            Cast =
            [
                Arriving(Highbury, GridN, -70, -1.75f, Prius, 0.25f, 5.0, 71),
                Arriving(Highbury, GridN, -45, 5.25f, Pickup, 0.2f, 4.0, 72),
                Arriving(Highbury, GridN, -110, -5.25f, Yaris, 0.35f, 6.0, 73),
            ],
        },

        Make(8, "Right on red", 17, 2, 11.5,
        [
            // Adelaide at Kipps from across the junction: the T has no west leg, so the camera stands on Adelaide's west
            // sidewalk, 3 m up and clear of the signal poles, looking east into the mouth of Kipps Lane (the T's east leg)
            // on a long lens (100 mm, 14° high): at 30 mm the waiting car was a 60 px figure beyond Adelaide's lanes; the cross traffic passes
            // big in the foreground, the turning car leaves by the frame's left
            new(0, Kipps.Ahead(GridW, 15).Ahead(GridS, 6).Up(3f), Kipps.Ahead(GridE, 13.7f).Ahead(GridN, 2.8f).Up(1f), 100),
            new(3.9, Kipps.Ahead(GridW, 15).Ahead(GridS, 4).Up(3f), Kipps.Ahead(GridE, 13.7f).Ahead(GridN, 4.8f).Up(1f), 100),
        ]) with
        {
            // the lights run on the simulated clock since the start (load times vary), so no plan time is picked for the shot and no
            // head's colour is claimed: the car stops, then turns
            Supers = [new(0.3, 3.3, "RIGHT TURN ON RED, AFTER A STOP")],
            // OSM: Adelaide 6 lanes south of the T (4 northbound, left|||right), Kipps 3 (2 westbound, left|none).
            // A car stands at Kipps' line in the right lane while Adelaide's cross traffic passes in front of it, then
            // turns right on full lock 0.8 s into the roll (0.35 throttle barely moved it on full lock): a 5.5 m turn from 3.5 m north of Kipps' centreline lands it
            // in Adelaide's kerb lane, 8.75 m east of hers, driving out of the frame's left.
            Cast =
            [
                Waiting(Kipps, GridW, -14, 3.5f, Prius, 2.8, 0.7f, 1f, 81),
                Driver(Kipps, GridS, -40, 5.25f, Yaris, 0.35f, 82),
                Driver(Kipps, GridN, -35, 1.75f, Pickup, 0.35f, 83),
            ],
        },

        Make(9, "All-way stop", 19, 2, 12.5,
        [
            // Waterloo at Grosvenor, Old North (OSM: highway=stop, stop=all on the node; crosswalks 10 m out on every leg).
            // From the west sidewalk of the south leg on a long lens (68 mm, 20° high), aimed from the stills (the sign stood
            // 28° right of the old aim at 36 mm): the northbound STOP + ALL-WAY sign a third in from the frame's right, the car at its line
            // left of it
            new(0, OldNorth.Ahead(GridS, 28).Ahead(GridW, 6).Up(1.6f), OldNorth.Ahead(GridS, 4.45f).Ahead(GridE, 12.9f).Up(2f), 68),
            new(3.9, OldNorth.Ahead(GridS, 26).Ahead(GridW, 6).Up(1.6f), OldNorth.Ahead(GridS, 2.45f).Ahead(GridE, 12.9f).Up(2f), 68),
        ]) with
        {
            Supers = [new(0.3, 3.3, "ALL-WAY STOP · OLD NORTH · 12:30")],
            // a car rolls up the south leg past the camera, stops fully at the line beside the sign, then goes; the one facing
            // it from the north has gone first; the one at the west line waits its turn
            Cast =
            [
                StopAndGo(OldNorth, GridN, -27, 1.75f, Prius, 0.25f, 3.5, 5.0, 166), // 166: a bob; 93 drew a mohawk through the roof
                Waiting(OldNorth, GridE, -14, 1.75f, Yaris, 5.4, 0.3f, 0f, 92),
                Waiting(OldNorth, GridS, -13, 1.75f, Pickup, 2.4, 0.3f, 0f, 94),
            ],
        },

        Make(10, "Old North", 21, 2, 13.0,
        [
            // up Waterloo St past brick houses and porches, looking west at them
            new(0, OldNorth.Ahead(GridN, 70).Up(2.2f), OldNorth.Ahead(GridN, 70).Ahead(GridW, 30).Up(4), 28),
            new(3.9, OldNorth.Ahead(GridN, 105).Up(2.2f), OldNorth.Ahead(GridN, 105).Ahead(GridW, 30).Up(4), 28),
        ]) with { Supers = [new(0.3, 3.3, "OLD NORTH")] },

        Make(11, "Old East", 23, 2, 13.5,
        [
            // along Lorne Ave, Old East Village's cottages on its north side
            new(0, OldEast.Ahead(GridE, 40).Up(2.2f), OldEast.Ahead(GridE, 40).Ahead(GridN, 28).Up(3.5f), 28),
            new(3.9, OldEast.Ahead(GridE, 5).Up(2.2f), OldEast.Ahead(GridE, 5).Ahead(GridN, 28).Up(3.5f), 28),
        ]) with { Supers = [new(0.3, 3.3, "OLD EAST VILLAGE")] },

        // ---- section B: the neighbourhoods from above (bars 25-30) ----------------------------------
        Make(12, "Postwar", 25, 2, 15.0,
        [
            new(0, Postwar.Ahead(GridS, 140).Up(70), Postwar.Up(3), 30),
            new(3.9, Postwar.Ahead(GridS + 25, 140).Up(70), Postwar.Up(3), 30),
        ]),

        Make(13, "The suburbs", 27, 2, 15.5,
        [
            new(0, Suburb.Ahead(200, 300).Up(140), Suburb.Up(5), 28),
            new(3.9, Suburb.Ahead(180, 260).Up(130), Suburb.Up(5), 28),
        ]),

        Make(14, "The North Thames", 29, 2, 16.0,
        [
            // up the North Thames from the Forks, its banks wooded
            new(0, Forks.Ahead(340, 500).Up(70), Forks.Ahead(345, 1400).Up(10), 26),
            new(3.9, Forks.Ahead(340, 700).Up(70), Forks.Ahead(345, 1600).Up(10), 26),
        ]),

        // ---- breakdown: the day goes down (bars 31-40) ----------------------------------------------
        Make(15, "Downtown rising", 31, 4, 18.0,
        [
            // from the water at the Forks up over downtown's towers
            new(0, Forks.Ahead(250, 120).Up(50), Downtown.Up(40), 26),   // at 15 m and 30 m a bank tree filled the right of the frame
            new(7.8, Forks.Ahead(250, 220).Up(180), Downtown.Up(40), 26),
        ]) with { Supers = [new(0.5, 3.5, "DOWNTOWN FROM THE FORKS · 18:00")] },

        Make(16, "Dundas at evening", 35, 3, 19.6,
        [
            // high on Richmond, down Dundas to the east
            new(0, Downtown.Ahead(GridW, 30).Up(28), Downtown.Ahead(GridE, 400).Up(2), 30),
            new(5.9, Downtown.Ahead(GridW, 10).Up(34), Downtown.Ahead(GridE, 420).Up(2), 30),
        ]),

        Make(17, "Golden hour", 38, 3, 20.45,   // the sun 4-5° up: London sets about 21:05 EDT on Jul 15 (19:48 had it 11° up, flat)
        [
            // from the east into the low sun, the whole city below
            new(0, Downtown.Ahead(75, 3200).Up(380), Downtown.Up(30), 24),
            new(5.9, Downtown.Ahead(75, 2800).Up(350), Downtown.Up(30), 24),
        ]),

        // ---- the drop: the end card (bars 41-44) -------------------------------------------------------
        Make(18, "London, Ontario", 41, 4, 20.6,
        [
            new(0, Downtown.Ahead(200, 250).Up(120), Downtown.Up(20), 28),
            new(7.8, Downtown.Ahead(200, 700).Up(420), Downtown.Up(20), 28),
        ]) with
        {
            FadeOut = 1.5,
            Captions = [Card(0.8, 6.5, "LONDON, ONTARIO", "Canadian open data and OpenStreetMap, on the game's Earth")],
        },

        // ---- TAKE (#2294, not in the film): shot 1 at 40 degrees from 600 m, the nicer view. Filmed on Dec 25 it showed
        // bare ground beyond the edge between two of London's store bundles, the city past it not drawn; once that is fixed
        // it replaces shot 1. Film it with --rings 8 --trailer-settle-rings 6 --trailer-settle-hold 10
        Make(19, "Canada 40", 1, 2, 9.0,
        [
            new(0, Spot.Geo(42.9758, -81.2530, 600), Spot.Geo(42.9822, -81.2530, 0), 24),
            new(4.1, Spot.Geo(42.9764, -81.2530, 580), Spot.Geo(42.9828, -81.2530, 0), 24),
        ]) with { Take = true, FadeIn = 1.0, Captions = [Card(0.6, 3.2, "CANADA")] },
    };
}

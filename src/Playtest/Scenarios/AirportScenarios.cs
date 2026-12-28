using UnitSport.Core;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Terminal;
using UnitSport.Items;

namespace UnitSport.Playtest.Scenarios;

/// <summary>
/// The guided airport playtest (#3137), in the order one walks an airport, at Geneva. Two batches in one game each (<c>tools/playtest.sh airport</c>):
/// <c>airport1-</c>, the way of a passenger in about a quarter of an hour, and <c>airport2-</c>, all the rest. Every line of a checklist is one
/// question. The numbers go up in tens: a new step takes one between. <see cref="AirportStage"/> finds the places and the flights.
/// The rows for pad, VR and two players stay in <c>tests/TO-TEST-BY-HUMAN.md</c>.
/// </summary>
public static class AirportScenarios
{
    private const string Category = "Airport (#3137)";

    private static string Key(string action) => InputHints.Label(action);
    private static string Use => Key(PlayerInput.InteractMount);

    /// <summary>
    /// The same for all: one launch, no relaunch between scenarios. Where the map is belongs to the machine and is the launcher's
    /// (<c>tools/playtest.sh</c>), so no scenario names a folder.
    /// </summary>
    private static readonly string[] Launch = ["--at", "46.2352,6.1075", "--date", "2027-07-15", "--occasion", "none", "--airtraffic", "1"];

    private static PlaytestScenario Step(string what, string[] questions, string[] covers, Func<PlaytestContext, AirportStage, Task> setup) => new()
    {
        Instructions = what, Checklist = questions, Flags = Launch,
        Covers = [.. covers, "!**/*Check.cs", "!**/*Probe.cs", "!**/*Shots.cs"],
        Setup = async c => await setup(c, await AirportStage.Begin(c)),
    };

    // ---- the short way: a passenger, about a quarter of an hour --------------------------------------------------------------------

    [PlaytestScenario("airport1-10-road", "Drive in by the signs, park at P2", Category)]
    private static PlaytestScenario Road() => Step(
        "You are in a car on the road to the airport. Do not open the map: follow the signs with the aircraft, then the blue P boards for P2, and park there. "
        + "(Known and not yours to note: the tops of the railway tunnels stick out of P2's ground, issue #3090.)",
        ["Could you read every sign in time, at the speed you drove?",
         "Did you find P2 without guessing?"],
        ["src/Airports/Landside/**"], (_, s) => s.OnTheRoadTo("P2"));

    [PlaytestScenario("airport1-20-walk", "From the car park to the check-in hall", Category)]
    private static PlaytestScenario Walk() => Step(
        "You stand in car park P2. Follow the yellow lines and the fingerposts on foot into the check-in hall. Inside, turn round and look for the way back to P2.",
        ["Did the lines and the fingerposts lead you to the hall without guessing?",
         "Does the way feel like one a real airport would send you on?"],
        ["src/Airports/Landside/**", "src/Airports/Info/**"], (_, s) => s.InThePark("P2"));

    [PlaytestScenario("airport1-30-check-in", "Ticket, seat, bag, security", Category)]
    private static PlaytestScenario CheckIn() => Step(
        $"You are just inside the terminal's street door with a bag on your back. Follow the signs to the check-in. Pick a flight on the big board that leaves in one to two hours. Go to its desk and use it ({Use}): buy the ticket, check in, "
        + "try another seat, drop the bag. Then follow the words on the screen through security.",
        ["Is the board easy to read from where you would stop?",
         "Was it always clear what to do next?",
         "Do the people in the hall look natural: walking, queueing, stepping round you?",
         "Does the escalator carry you smoothly?"],
        ["src/Airports/Passenger/**", "src/Airports/People/**", "src/Airports/Info/**", "src/Airports/Building/**"], async (_, s) => { await s.ToTheHall(); s.Pack(); });

    [PlaytestScenario("airport1-40-to-the-gate", "Shops, passports, the way to the gate", Category)]
    private static PlaytestScenario ToTheGate() => Step(
        "You are just behind security. Look at a board, choose any flight that shows a gate, and walk there by the signs alone, past the shops and, if the signs say so, the passports.",
        ["Did the signs take you to the gate without guessing?",
         "Were the minutes on the signs about right?",
         "Do the shops look like a place you would stop at?",
         "Could you hear the announcements without them being too loud?"],
        ["src/Airports/Info/**", "src/Airports/Terminal/**", "src/Airports/Building/**"], (_, s) => s.AtSecurity(through: true));

    [PlaytestScenario("airport1-50-boarding", "Boarding, the seat, the button", Category)]
    private static PlaytestScenario Boarding() => Step(
        $"You have a ticket and a seat, and your flight is boarding here. Have the pass read ({Use}), walk through the bridge to your seat and sit down. Look round, then press {Key(PlayerInput.RequestStop)} and read "
        + "the question. Answer that you go: this map has no other airport, so you come down near the city or are brought back, with a message.",
        ["Is the walk through the bridge into the cabin smooth, without a step or a snag?",
         "Does the cabin with its passengers look right?",
         "Is the question clear about what will happen?"],
        ["src/Airports/Passenger/**", "src/Airports/Building/**", "src/Avatar/Fleet/**"], (_, s) => s.AtTheGate(f => s.BridgeOf(f) != null, 6));

    [PlaytestScenario("airport1-60-arrival", "Arrival: border, bag, the way out", Category)]
    private static PlaytestScenario Arrival() => Step(
        "You have just landed from abroad and stand inside the gate, with a bag in the hold. Follow the signs and the words on the screen: border, belt, customs, street.",
        ["Did you find the border and the belt without guessing?",
         "Does your bag come after a wait that feels right, and is it easy to take?",
         "Do the other passengers at the belt look natural?",
         "Did you find the way out to the street?"],
        ["src/Airports/Passenger/**", "src/Airports/People/**", "src/Airports/Info/**"], (_, s) => s.Landed());

    // ---- the long one: everything else -------------------------------------------------------------------------------------------

    [PlaytestScenario("airport2-010-footbridge", "The far car park and the footbridge", Category)]
    private static PlaytestScenario Footbridge() => Step(
        "You are in car park P1, \"Parking des Ailes\", about ten minutes from the terminal. Walk the marked way over the footbridge to the check-in hall.",
        ["Is the marked way clear all along, the footbridge included?",
         "Is anything in your way, or floating, or missing?"],
        ["src/Airports/Landside/**"], (_, s) => s.InThePark("P1"));

    [PlaytestScenario("airport2-020-rental", "A rental car", Category)]
    private static PlaytestScenario Rental() => Step(
        $"You stand at a car rental counter. Rent a car ({Use}), find it with the key alone, and drive it a little way.",
        ["Did the key lead you to the car?",
         "Does the key look right in your hand?"],
        ["src/Airports/Rental/**"], (_, s) => s.At(AnchorKind.RentalDesk, 1));

    [PlaytestScenario("airport2-030-guard", "Security with a pistol", Category)]
    private static PlaytestScenario Guard() => Step(
        "You stand before security with a pistol in your bag and no ticket. Take the pistol in your hand and wait for the guard, then put it away. Then walk through security without a ticket, and follow the guard who comes.",
        ["Is the guard polite, and does the talk make sense?",
         "Does the guard walk naturally and keep out of your way?",
         "Were you led to the street in a sensible way?"],
        ["src/Airports/Guards/**", "src/Airports/Passenger/**"], async (c, s) => { await s.AtSecurity(through: false); Adv3.Give(c, ItemId.Pistol, 1); });

    [PlaytestScenario("airport2-040-french-sector", "The French sector", Category)]
    private static PlaytestScenario FrenchSector() => Step(
        "You are just inside the terminal's street door. Pick a flight to Paris or Nice on the board and follow the signs: they go through the door marked France to its own desks and security. Behind it, walk through the open border door to the Swiss side and back.",
        ["Did you find the French desks without guessing?",
         "Is it always clear which country's side you are on?",
         "In the French lounge, are the announcements French first, then English?"],
        ["src/Airports/Terminal/**", "src/Airports/Info/**"], (_, s) => s.ToTheHall());

    [PlaytestScenario("airport2-050-moving", "Lift, escalator, moving walkway", Category)]
    private static PlaytestScenario Moving() => Step(
        "You are just inside the terminal's street door. Ride an escalator up and one down standing still, then walking. Ride a lift. Behind security, if you like, step on a moving walkway and off its side end.",
        ["Is every ride smooth, without a jolt at its ends?",
         "Do the lift's doors and sounds fit what you see?"],
        ["src/Airports/Building/**"], (_, s) => s.ToTheHall());

    [PlaytestScenario("airport2-060-cabin", "The cabin to gates B and C", Category)]
    private static PlaytestScenario Cabin() => Step(
        "You are behind security. Follow the signs to a gate B or C: through the passports, then the cabin. Ride it once standing still, once walking about.",
        ["Did the signs lead you to the cabin and the gate?",
         "Did you notice a hop, a flash or a turn of the view on the ride?",
         "Do the doors, the chime and the ride sound right, neither too loud nor lost in the hall?"],
        ["src/Airports/Building/**", "src/Airports/Info/**"], (_, s) => s.AtSecurity(through: true));

    [PlaytestScenario("airport2-070-bus", "Boarding by bus", Category)]
    private static PlaytestScenario Bus() => Step(
        $"Your flight leaves from a stand far out, and this is its gate. Have the pass read ({Use}), wait inside, go out when the bus stands there, ride, and go up to your seat. Walk about in the bus while it turns.",
        ["Did each message come in time and say where to go?",
         "Are you carried by the bus without sliding or going through a wall?",
         "Do the other passengers walk sensibly between door, bus and stairs?"],
        ["src/Airports/Ramp/**", "src/Airports/Passenger/**"], (_, s) => s.AtABusGate());

    [PlaytestScenario("airport2-075-on-foot", "On foot to the aircraft", Category)]
    private static PlaytestScenario OnFoot() => Step(
        $"This gate has no bridge: one walks to the aircraft. Have the pass read ({Use}), go out by the glass doors, walk with the others to the stairs and up to your seat.",
        ["Is it clear where to walk?",
         "Do the other passengers walk sensibly round the aircraft and up the stairs?"],
        ["src/Airports/People/**", "src/Airports/Building/**"], (_, s) => s.AtAGateOnFoot());

    [PlaytestScenario("airport2-080-bridge-leaves", "In the bridge as it leaves", Category)]
    private static PlaytestScenario BridgeLeaves() => Step(
        $"Your flight closes in a few minutes. Have the pass read ({Use}), walk into the bridge, and stay in it instead of boarding until it drives back. In a hurry: \"/speed 4\", then \"/speed 1\". Then stand in its doorway as it wants to go.",
        ["Do you move with the bridge without the picture shaking?",
         "Does walking in it feel normal meanwhile?",
         "Were you led back inside kindly rather than thrown out?"],
        ["src/Airports/Building/JetBridge*.cs"], (_, s) => s.AtTheGate(f => s.BridgeOf(f) != null, 4, late: true));

    [PlaytestScenario("airport2-090-take-off", "Aboard for the take-off", Category)]
    private static PlaytestScenario TakeOff() => Step(
        $"Your flight closes in a few minutes. Have the pass read ({Use}), sit down at a window and stay for the push-back, the taxi and the take-off. Up in the cruise look out, then stand in the aisle. \"/speed 4\" makes the wait shorter. {Key(PlayerInput.RequestStop)} ends the flight.",
        ["Did you ride along without shaking or sliding?",
         "Do the ground and the clouds look right through the window?",
         "Is standing and walking in the cruise like on the ground?"],
        ["src/Airports/Passenger/**", "src/Airports/Traffic/**"], (_, s) => s.AtTheGate(f => s.BridgeOf(f) != null, 5, late: true));

    [PlaytestScenario("airport2-100-ramp", "The ramp at work", Category)]
    private static PlaytestScenario Ramp() => Step(
        "You stand beside a stand; its aircraft comes in within a few minutes. Watch it come, the bridge dock and the vehicles do their work. Walk in front of a baggage train. \"/speed 4\" makes the wait until the push-back shorter.",
        ["Do the vehicles and people come and go in an order that makes sense?",
         "Did the baggage train stop short of you, and go on when you left?",
         "Does the bridge look like a real one as it docks?",
         "Did anything jump, float or go through something else?"],
        ["src/Airports/Ramp/**", "src/Airports/Building/JetBridge*.cs"], (_, s) => s.BesideAnArrival(3));

    [PlaytestScenario("airport2-110-aircraft", "The airlines' aircraft", Category)]
    private static PlaytestScenario Aircraft() => Step(
        "You stand on the apron, and an aircraft comes in soon. Walk along the stands and look at the aircraft. Pick one, walk away from it to about 500 m and come back, looking at it.",
        ["Do the airlines you know look right at a glance: tail, body, engines, name?",
         "Could you see the moment an aircraft changes to its simple model?"],
        ["src/Avatar/Fleet/**", "src/Airports/Fleet/**"], (_, s) => s.BesideAnArrival(2));

    [PlaytestScenario("airport2-120-runway", "Beside the runway", Category)]
    private static PlaytestScenario Runway() => Step(
        "You stand in the grass beside the runway. Wait for a landing and a take-off with the sound on.",
        ["Does the sound come from the aircraft, swell as it passes and fade?",
         "Do a propeller aircraft and a jet sound different, if both come?",
         "Do landing and take-off look like the real thing?"],
        ["src/Airports/Traffic/**", "src/Avatar/Fleet/**"], (_, s) => s.BesideTheRunway());

    [PlaytestScenario("airport2-130-taxiway", "Standing on a taxiway", Category)]
    private static PlaytestScenario Taxiway() => Step(
        "You stand beside a taxiway. Step on to it before an aircraft that taxis, and stay. After about a minute a yellow car should come. Do as its driver says the first time; then step on again and stay for good.",
        ["Does the aircraft brake in time, and go on when you leave?",
         "Is the driver of the yellow car polite and easy to understand?",
         "When you stay, does the way it ends seem sensible?"],
        ["src/Airports/Ramp/**", "src/Airports/Traffic/**"], async (_, s) => await s.ByATaxiway(30));

    [PlaytestScenario("airport2-140-fire", "A car burns on the taxiway", Category)]
    private static PlaytestScenario Fire() => Step(
        "A wrecked car burns on the taxiway before you. Wait for the fire engines, watch them and follow them home. Walk round in the open fire station and into an engine.",
        ["Do the engines come, spray and leave in a believable way?",
         "Is the siren fine, both near and far?",
         "Is everything in the station solid, without trapping you?"],
        ["src/Airports/Ramp/**"], async (_, s) =>
        {
            var at = await s.ByATaxiway(35);
            if (!AirCalls.Instance!.Wreck(s.Site.Code, at)) throw new InvalidOperationException("no car to wreck");
        });

    [PlaytestScenario("airport2-150-tower", "The tower and its radio", Category)]
    private static PlaytestScenario Tower() => Step(
        $"You stand before the door marked TOWER. Go up ({Use}). Listen, and follow one landing and one departure by ear and by the words on the screen. {Key(PlayerInput.RadioNext)} changes the frequency, {Key(PlayerInput.AirRadioPanel)} opens the list.",
        ["Does it sound like a radio, and can you tell the pilot from the controller?",
         "Does each call fit what the aircraft does just then?",
         "Is the volume right?"],
        ["src/Airports/Radio/**", "src/Airports/Airfield/Look/TowerCabs.cs"], (_, s) => s.AtTheTower());

    [PlaytestScenario("airport2-160-cockpit", "Asking the tower from a light aeroplane", Category)]
    private static PlaytestScenario Cockpit() => Step(
        $"You sit in a light aeroplane on its stand. Ask with {Key(PlayerInput.AirRadioAsk)} for start-up, then taxi, then take-off, and go when you are cleared. Fly round, ask to land and come back.",
        ["Do you hear the radio over the engine, with the words clear of the instruments?",
         "Did you get a gap between the airliners, and did they wait for you?",
         "Do the signs and lines on the taxiways take you to the runway?",
         "On the way in, do the four lights beside the runway tell high from low (more white: high, more red: low)?"],
        ["src/Airports/Radio/**", "src/Airports/Airfield/**"], (_, s) => s.InALightAeroplane());

    [PlaytestScenario("airport2-170-night", "The airport at night", Category)]
    private static PlaytestScenario Night() => Step(
        "It is 23:00 in the sky (the flights go on by day). You stand beside the runway. Watch a landing, then walk towards the terminal and look at its halls from outside.",
        ["Can you read the runway and the taxiways from their lights?",
         "Do the aircraft's own lights look right?",
         "Do the lit halls look good from outside, without flicker?"],
        ["src/Airports/Airfield/**", "src/Airports/Building/**", "src/Airports/Traffic/**"], async (c, s) =>
        {
            await s.BesideTheRunway();
            Adv3.OnClear(c, () => c.Command("/time set 11:00"));
            c.Command("/time set 23:00");
        });

    [PlaytestScenario("airport2-180-de-icing", "De-icing in the snow", Category)]
    private static PlaytestScenario DeIcing() => Step(
        "It snows all day. You stand beside an aircraft that leaves in about 20 minutes; the de-icing lorries should come before the push-back. \"/speed 4\" makes the wait shorter, \"/speed 1\" is normal again.",
        ["Do the lorries come to both sides, with their baskets up at the wings?",
         "Are they gone before the aircraft is pushed back?"],
        ["src/Airports/Ramp/**"], async (_, s) => { s.Winter(); await s.BesideADeparture(20); });

    [PlaytestScenario("airport2-190-ploughs", "Snow ploughs on the runway", Category)]
    private static PlaytestScenario Ploughs() => Step(
        "It snows all day. You stand beside the runway. Wait for the row of snow ploughs; \"/speed 4\" makes the wait shorter.",
        ["Do the ploughs drive in a slanted row, with their lamps on and the snow flying to the side?",
         "Is no aircraft near them, and are they all gone before the next one lands?"],
        ["src/Airports/Ramp/**", "src/Airports/Traffic/**"], async (_, s) => { s.Winter(); await s.BesideTheRunway(); });
}

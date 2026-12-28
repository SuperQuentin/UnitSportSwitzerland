# Riding an airport's apron buses (#3010)

A flight on a stand without a bridge is boarded and left by its own buses. Nothing is sent: a bus is a function of the clock on every peer
(`ApronBuses`, `world/airport-ramp`), its doors, its deck and its people too.

- **Where it stops**: before the gate's own door. `BusDoors.Of(site)` takes the doors (`DoorKind.Apron`) from the terminals' plans, so sign, pass and bus
  agree. A door in a corner no bus gets into is served from the nearest stop of the same building within 120 m (`ApronBuses.Round`).
- **The door is where a bus gets to** (#3082): `BusWalls.Of(site)` tries the mapped bus gates, then the walls near them; a place counts when a bus stands there and
  drives to stands all over the airport and back (`BusReach`: four, far apart). The plan puts its bus doors at those places (`TerminalInput.BusWalls`), has no more
  doors than they serve (one lounge for many stands), and a building with none leaves the remote stands to those that have one (`TerminalPlace.Homes`). Everything
  that names the gate asks `TerminalPlace.BusGates`, so board, pass, sign, door, bus and bot follow.
- **The walls are searched once for a network's content in a process** (#3107), on a worker, for up to a third of the cores: every system that loads the airports has
  its own copy of them. Zurich takes 4 to 5 s on a busy PC, Geneva 2 to 3 s, up to 12 s while a client starts beside its server (three searches, 40 s, before). Whoever only lays ground asks `TerminalPlace.Streets`, never `TerminalPlace.Of`: while a
  network is read (`AirportSites.WithLevels`) everybody waits for it. Half the time was a hopeless place asked first for a way across the whole airport.
- **A stop near the door says nothing about a bus**: with every door 6 m from a stop, no bus drove at all, for the buses' park had no way out. Count
  the flights with a bus (`RampPoolTests.ABusComesToTheDoorOfEveryFlightARoadLeadsTo`). The park is where the drives to the stands are shortest.
- **When its doors are open**: `BusTrip` (one bus with a flight's people): `In`, `Out` (s of the clock), `Open(t)` the side (1 right, −1 left),
  `Aboard(t)` how many are in it. A bus somebody holds up keeps its own clock (`ApronBusHost.Clock`), its doors go by that.
- **Walked into**: `ApronBusHost` is an `IDeckHost` (as a tram's section), key `t:bus_<ICAO>_<flight>_<when its run begins>`, so a rider's deck place is
  drawn in the same bus elsewhere. The model is hollow (`RampModels.BusShell`, `BusCabin`); from afar the plain one-piece body of the fleet.
  Its solid box comes at 45 m and goes at 57 m: `DeckHulls` may only be excepted once it is there, and the deck is ready only then.
- **Nobody is lost**: a day planned anew waits (`AirRamp.Next`) while somebody this copy moves is in a bus; a bus with somebody in it keeps its key,
  and in its park it opens its doors.
- **The gate's door** (`BusGate`, `DoorKind.Apron`): two leaves; from inside while a flight of its stands boards (boarding to off blocks) or 50 min after a
  landing, from outside always. Open to everybody then, as a jet bridge's; the guards see to who has no pass.
- **No mast before a bus door**: a floodlight mast keeps `AirfieldLights.BusRoom` (14 m) from the walls of a building with bus gates. One 4 m out sent
  the stop 50 m along the wall; at 8 to 11 m the bus stopped and could not turn away. Of every building that may have buses (`TerminalPlace.BusBuildings`):
  which have them in the end hangs on where a bus gets to, and that on the masts.
- **A stop further off** (over 20 m from the gate's door, where walls leave no room): the words name it, "outside gate F65, 45 m from gate C59" (`BusWords.StopOf`).
- **They make room for players** (`BusRoom`): the drawn passengers are nothing solid, so who stands in the bus steps 0.55 m aside and who walks to it goes
  round, on each peer by where it sees the players; else one looks out from inside of them. The check measures it (`room round the eye`).
- **A bot walks straight to a bus before the door**, by `MoveTo` only to one further off: in the 1.7 m between wall and bus `MoveTo` saw no way, went
  round the whole bus and shoved a player along with it.
- **Words** (`BusWords`, engine-free; `AirPassengers.Bus.cs`): the bus comes in N min, stands outside, the last has left (then on foot, with the
  stand and how far), this bus is another flight's, get out here. Told, never enforced.
- **The crowd**: who stands in a bus is `BusCabin.People`; those between bus and door or stairs are `BusCrowd` (still copies in four strides, batches,
  no collision), where the door is within 40 m of the stop. At the aircraft they go on up
  its stairs or come down them (`BusRides.AtStairs`, #3102), also before the bus stands there and after it has left. All of a bus are at the foot the same time
  before or after their moment at its door, whichever door it is, so the file on the stairs never closes up.
- **Server**: plans the buses only once one of its bots asks (`AirRamp.BusesOf`), without a model (`ServiceView.Begin(bare: true)`).
- **Bots**: `BotBusTrip`, from the reader to the seat.
- **Up the stairs by `StairsWalk.Goal`** (#3183, bots and checks), never straight for the door: who is pushed aside at the foot slides along the truck and ends
  under the aircraft, on the ground (a bot was lost that way after 240 s). The truck itself is closed all round (`StairsWalkTests` walks round its boxes).
- **No bus**: stands beyond a runway (Zurich's W: no service vehicle crosses one), so flights get them only when every other is taken (`BusWalls.Cut`,
  `StandSpot.Cut`: 47 flights a day before, about 10 since); and corners without room (Geneva's PC2, PC3).
- **Not there**: seats in the bus (one stands), a driver one can talk to, a stop on request.

- **Comparing two peers' places in a bus** (`RideTrack`): riders stagger at up to 1 m/s and are seen late, by seconds where a busy PC's games stand still. Compare
  by the bus's clock where the rider had stood still for 2 s, then to 0.1 m; one moment in mid ride was off by 0.55 m with nothing wrong. A moment in
  which either game itself stood still (a gap of 0.5 s in its track) does not count: two clients beside other jobs halted 22 times in one ride, for up to 11 s.

Checks: `BusTripTests`, `StairsWalkTests`, `RideTrackTests`; `tools/apronbuscheck.sh` (a server, two riders who must see each other in the bus, a bot; `SOLO=1 SHOTS=<dir>` for pictures).

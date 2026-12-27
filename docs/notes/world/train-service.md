# Driving a timetabled trip (#76 T3)

A player or bot in a driven train (#71) standing at a platform of a train line (#76 T2) takes the next trip leaving it and
drives it: the trip's route through every switch, a stop at each board, rated per stop, a sheet at the end.

## Taking a trip

- `Traffic.TrainServiceOffers(head, now, into)` (`World/Traffic.Trains.Service.cs`): every mapped stop board within 60 m of the
  head, not the line's last stop, the next departure of each trip within 15 min (`BusClock` = `SimNow`, the buses' rule), in
  its service hours, not taken; soonest first. The cab refreshes them once a second while standing (`PlayerTrainTrips.Offers`, `player.Trips`).
- **Engine switch** (Z / D-pad ↑ / the VR desk's service poke, `XrCabControls`): standing in the cab's seat, takes the soonest
  offer; in service, pressed twice within 3 s ends the trip early. The action was free in a train; the plan's "interact"
  key (E) is already getting out at a stand (#2135).
- `TrainService` (`World/TrainService.cs`, a node beside `TransitService`): the server owns which trip is driven
  (`Take(peer, driver, line, trip)`, one per driver, freed on leaving or disconnect) and sends the record to every peer
  (`IsTaken`); each client's traffic drops its AI copy of a taken trip at once ("taken by a driver") and never spawns it while
  taken (`TakenByADriver` in `StepLines`).
- On the grant the driving peer builds `TrainServicePlan` (`Traffic.TrainServicePlanOf`): the map's legs as track pieces
  (`LaneGraphTracks.PieceId`, one piece per lane edge), each stop's board, the platform beyond it (`BusMap.PlatformBeyond`),
  the trip's arrivals and departures, names and tracks. `TrackPath.SetFollow(plan.Follow)` makes the path take the trip's
  next leg at every switch (the #71 switch choice is ignored while it does; the HUD says "route: the service's").

- **Relief cards hold a trip** (#2394, `adventure/relief-driver`): `TrainService.Reserve` / `Unreserve` (server, replicated);
  `IsTaken` counts a held trip (no AI copy, no other driver), `Take` refuses all but the holder, the holder's cab offers it
  first at the card's stop (`TrainServiceOffer.Relief`, past its departure while held), the plan ends at the card's stop; a
  hold not taken by the departure + 90 s lapses. The server raises `TrainService.Driven` per sheet (`ServiceSheet.LineIndex`).

## Driving and rating (the driving peer)

- `PlayerTrainTrips.Step` each tick: where the head is along the plan (`Along`, NaN off it: "off the route"), the distance
  to the next board, the peak service braking (emergency not counted).
- Arrival: standing within 120 m short of the board. Overrun: moving past the board + the platform beyond + 1 m = missed.
  The doors must open and shut (#71's door action) for the stop to count: a stop without a door cycle is missed. Departure:
  moving again after the cycle; the next board is then the target. The terminus: doors open = the trip complete.
- `TrainServiceRating` (pure, `TrainServiceRatingTests`): punctuality -30..+60 s good (-60..+120 s fair), the head within 2 m
  good / 5 m fair, peak braking 1.2 m/s² good / 1.8 fair; a stop's score half punctuality, a third accuracy, a sixth
  smoothness; the first stop has no arrival, the last no departure.
- The sheet (`ServiceSheet`) at the terminus or on ending early: shown to the driver, `LastSheet`, and sent to the server
  (`TrainService.Submit`), kept per driver (`PlayerIds`, 50 each) in `user://trains/service.json`.
- The HUD: one line in the train HUD, rebuilt four times a second, relative times only ("dep. in 1:20", "+0:45 late"),
  "board 230 m", "open the doors" / "shut the doors".

## Bots

`TrainDriver.Service(me)` (`RideControls`): the cab's target, capped by a 0.6 m/s² braking curve to the board, doors opened at
a stand, shut at the departure time after at least 15 s, off when shut. A **server-run** bot driver waits for #2187's server
rail graph: a dedicated server builds no `Traffic`, so no rail network or mapped lines; the server only owns the record.

## Checks

- `--trainservicecheck [stops]` (`Player/TrainServiceCheck.cs`) on the real tiles with the train lines (`--transit-dir`,
  `--systems terrain,traffic,trains,physics,network`, `--seat foot` for a local body): the nearest board with `stops` mapped
  stops on and a trip within 15 min, the train's head put there (`FootPlayer.PutNextAt`, the check's seam: the nearest track
  may be the next platform's), the soonest trip taken, its AI copy gone, `TrainDriver.Service` drives; RESULT ok when every
  stop is rated with the head within 2 m and not late. About 25 min wall at Lausanne (an 8 min wait for the departure).
- Online the timetable's phase is the server's wall clock: the check takes, within 3 km of `--at`, the board whose trip
  leaves soonest (up to an hour) and waits on the platform until it is 10 min away (the cab lists 15 min).
- A driven train is 8 m in the interest rules (`Net/Interest.SizeOf`): seen from about 4 km, not the walker's 1 km.
- `tools/trainservicenetcheck.sh` (`TRAINSERVICE_TRANSIT=` a dir with T1's `transit_lines.json`): server + A (the check) + B
  (`--trainservicenet B`, `TrainServiceNetCheck`): the record arrives and goes, no AI copy runs while taken, A's train seen
  standing at three boards. The last board ends the trip the moment the doors open: B looks on for 8 s after the record
  is free, and A stays until B has left.
- A direct `--trainservicecheck` run takes about 3.6 GB: run it inside `guard_lock` (`tools/lib/guard.sh`), or other
  workers' two-client checks die on the RAM floor; the net check takes the lock itself (`twoclient.sh`).
- Short prints sit in the log's buffer until the game exits: a quiet log is not a hung game.
- `timeout` around a direct console-exe run kills only the wrapper: the game runs on with its output cut. Stop the tree by
  PID.

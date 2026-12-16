# Relief driver errands (Aushilfe, #2394): trains first

Plan: `docs/plans/main-story.md` 4.7 "Relief driver". A station master's driver is ill: the card names one real timetabled
train trip leaving that station soon, the player drives it, the pay follows the punctuality rating. Built on the errands
(`errands`) and the timetabled trip a player drives (`world/train-service`, #76 T3).

## The card

- **Pure rules**: `Adventure/Errands/Relief.cs` (tier 0 `ReliefDriverTests`). `Relief.CardOf(giver, day, now, lines)`: a
  `StationMaster` only; the soonest trip leaving a platform within 500 m of the giver (`ReachM`) between 4 and 15 min from
  now (`LeadMinS`, `LeadMaxS`), in service, neither driven nor held. One card per station master at a time, worked out again
  every 5 s (`PostkarteSource.ReliefCard`, cached per giver), listed with the giver's daily cards (`ErrandService.CardsOf`), so
  the dialogue, the glyph and a bot's `Offers` show it with no new UI.
- **The trip**: from the stop it leaves (`From`) to the last stop it reaches within 30 min of the departure, the next one at
  least (`Relief.UntilOf`, `MaxDriveS`): an errand, not a shift; the regular driver takes it back there.
- **Its id** names everything: `pk:<day>:R.<line>.<run key>.<from>.<until>:<giver id>` (`Relief.IdOf` / `TryParse`). It is a
  Postkarte (`pk:` prefix): `Accept`, `Sweep`, `CardDone`, reputation work as for every card; `PostkarteSource.Find` and
  `Postkarte.DayOf` know the form; `Postkarte.TryParse` rejects it (not a lottery slot). `CardTemplate.ReliefDriver` = 9.
- **Text**: "Relief driver: the R3 to Vevey"; the blurb names the platform ("Lausanne, track 3"), the stop it is handed
  back at and the minutes driven; the dialogue adds "The R3 to Vevey leaves in 6 min" (`Relief.LeavesIn`, read when it
  opens). **No wall-clock time**: the timetable's clock (`Traffic.BusClock`) runs at the real pace while the sky's day is
  compressed (60x at the default 24-min day, `TimeCommand.DayFactor`), so the sky's hour at a departure 10 min ahead is 10
  hours ahead; departures are relative only, like the cab's countdown. The reward line: "Up to CHF 120 by punctuality, +3 VD".
- **The timetable** (`World/ReliefTimetable`, `IReliefTimetable`): the traffic's `Traffic.TrainLines` where the client has
  them, else `transit_lines.json` read once per chunk dir the same way (a dedicated server maps no train line); a line is its
  index in that list on every peer, as `TrainService`'s. Every run of a trip in the window is a candidate. A run before the
  timetable's origin has a negative key (`BusRun.FromKey` decodes it by floor; the id carries the sign, never a `+`).

## Taking it: the hold

- `ErrandService.Take` (the dialogue's `Accept`): one relief card running at a time; the departure at least 1 min ahead
  (`AcceptMinS`); **the id checked** (`Relief.Offered`): an id names any trip, so the server takes only one this giver
  offers now (in its `Leaving` window from 1 to 15 min, within 500 m, not held, handed back at the card's own `UntilOf`
  stop, the id's own spelling); then `TrainService.Reserve(peer, holder, card, line, trip, from, until, heldUntil)` before
  the quest starts (undone if `StartGiven` refuses). Not shareable and not joinable (one train, one driver). **Bots are
  refused** (`ErrandService.IsBot`): a bot drives no train yet and would hold the trip, and drop its AI copy, for nothing.
- **The hold** (`TrainService.Reservation`, server-owned, `Reserved` / `Unreserved` RPCs to every peer, in `RequestAll`):
  `IsTaken` is true for a held trip, so every peer's traffic drops the AI copy at once and never spawns it, and no other
  driver's cab offers it; `Take` refuses anyone but the holder.
- **The cab**: the holder's cab lists the held trip first at the card's stop alone (`TrainServiceOffer.Relief`), even past its
  departure while the hold lasts; the engine switch (Z / D-pad up / the VR desk's service poke) takes it as any trip.
  `ServiceAnswered` ends the plan at the card's stop (`plan.Last`, the last mapped board up to `Until`); a route loaded
  short of it is announced ("the relief card will not pay").
- **A take racing the lapse**: a take arriving after the holder's own hold lapsed is refused (`ReliefLapses`, kept by
  `TrainService` for 31.5 min): the substitute drives, not an unpaid holder whose card the next sweep gives up.
- **The tracker** points to the platform (`ReliefDriveStep.Target`, an `AreaTarget` at the stop's GTFS point, 40 m).

## The end

- **Driven**: the sheet reaches the server (`TrainService.Keep`, `ServiceSheet.LineIndex`, `EndStop`) and raises the static
  `TrainService.Driven` before the hold ends; `ErrandService.OnDriven` settles it with `Relief.Settle`: the sheet is the
  client's word, so it pays only for this peer's own **taken** hold on this card, a service that **ended at the card's stop**
  (`EndStop == Until`: a route loaded short of it, or a trip ended early, pays nothing) and a sheet no sooner than the
  timetable's arrival there less 5 min (`EarlyS`). The pay: the base (30 + 3 CHF a minute, rounded up to 5, 40-180) times
  the score, rounded to 5. It tells the player and raises `TrainTripDriven(peer, key, line, trip, score, reached)`, which
  completes `ReliefDriveStep` only when settled (+3 reputation in the giver's canton). Then the hold ends.
- **Lapse**: the hold ends when the departure + 90 s grace passes untaken (`TrainService._Process`, `GraceS`; the late start
  counts against the first stop's punctuality), the holder leaves the game, leaves the cab without a sheet or ends the trip
  early. `ErrandService.Sweep` (1 Hz) abandons a running relief card whose hold is gone, unpaid ("a substitute drives it"),
  and the AI copy runs again. A restart drops every hold, so the card lapses on the next sweep.

## Not built here (later rows of the plan)

- **The train waiting at the platform** with its doors open and its driver stepping out: the player brings the cab (the train
  ride put on the platform's track, as for any #76 T3 trip) and the AI copy is gone while held. Turning the AI train into
  the player's own is its own piece.
- The steamer's human captain, the bus or Postauto (#75), plane charters.
- **Bots**: refused a relief card for now. A server-run bot driver waits for the server rail graph (`world/train-service`),
  and a server bot's train peer (1) is not its adventure peer, so it could hold a trip but never take it. Once bots drive,
  the path is `ErrandService.Offers` + `Accept` and `FootPlayer.TakeService`, with the hold matched by the bot's train peer.

## Checks

- Tier 0: `ReliefDriverTests` (the card, its id, `Offered`, `Settle`, `ReliefLapses`, the hold's window, the pay).
- `--trainservicecheck --relief` (offline, real tiles with train lines): a card whose own last stop is on the loaded piece,
  taken, driven to that stop, stamped and paid.
- `tools/reliefnetcheck.sh` (net): server + A (takes a card from the station master at Lausanne, `--reliefnet A`) + B
  (`--reliefnet B`): the hold reaches B, B's traffic runs no AI copy of the held trip, the card given up frees it for both.

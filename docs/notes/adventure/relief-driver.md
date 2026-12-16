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
- **Text**: "Relief driver: the 14:32 R3 to Vevey"; the blurb names the platform ("Lausanne, track 3"), the stop it is handed
  back at and the minutes. The clock is the sky's hour at the departure (`Traffic.BusSkyHourAt`, `Relief.ClockOf`). The
  reward line: "Up to CHF 120 by punctuality, +3 VD".
- **The timetable** (`World/ReliefTimetable`, `IReliefTimetable`): the traffic's `Traffic.TrainLines` where the client has
  them, else `transit_lines.json` read once the same way (a dedicated server maps no train line); a line is its index in that
  list on every peer, as `TrainService`'s.

## Taking it: the hold

- `ErrandService.Take` (the dialogue's `Accept`, a bot's too): one relief card running at a time; the departure at least
  1 min ahead (`AcceptMinS`); `TrainService.Reserve(peer, holder, card, line, trip, from, until, heldUntil)` before the quest
  starts (undone if `StartGiven` refuses). Not shareable and not joinable (one train, one driver).
- **The hold** (`TrainService.Reservation`, server-owned, `Reserved` / `Unreserved` RPCs to every peer, in `RequestAll`):
  `IsTaken` is true for a held trip, so every peer's traffic drops the AI copy at once and never spawns it, and no other
  driver's cab offers it; `Take` refuses anyone but the holder.
- **The cab**: the holder's cab lists the held trip first at the card's stop alone (`TrainServiceOffer.Relief`), even past its
  departure while the hold lasts; the engine switch (Z / D-pad up / the VR desk's service poke) takes it as any trip.
  `ServiceAnswered` ends the plan at the card's stop (`plan.Last`, the last mapped board up to `Until`).
- **The tracker** points to the platform (`ReliefDriveStep.Target`, an `AreaTarget` at the stop's GTFS point, 40 m).

## The end

- **Driven**: the sheet reaches the server (`TrainService.Keep`, `ServiceSheet.LineIndex`) and raises the static
  `TrainService.Driven`; `ErrandService.OnDriven` pays `Relief.Pay(base, score, completed)` (the base: 30 + 3 CHF a minute,
  rounded up to 5, 40-180; times the score, rounded to 5; nothing for a trip ended early), tells the player, and raises
  `TrainTripDriven(peer, key, line, trip, score, completed)`, which completes `ReliefDriveStep` when completed (+3 reputation
  in the giver's canton). Then the hold ends.
- **Lapse**: the hold ends when the departure + 90 s grace passes untaken (`TrainService._Process`, `GraceS`; the late start
  counts against the first stop's punctuality), the holder leaves the game, leaves the cab without a sheet or ends the trip
  early. `ErrandService.Sweep` (1 Hz) abandons a running relief card whose hold is gone, unpaid ("a substitute drives it"),
  and the AI copy runs again. A restart drops every hold, so the card lapses on the next sweep.

## Not built here (later rows of the plan)

- **The train waiting at the platform** with its doors open and its driver stepping out: the player brings the cab (the train
  ride put on the platform's track, as for any #76 T3 trip) and the AI copy is gone while held. Turning the AI train into
  the player's own is its own piece.
- The steamer's human captain, the bus or Postauto (#75), plane charters.
- **Bots**: the server path is `ErrandService.Offers` + `Accept` and `FootPlayer.TakeService`; a server-run bot driver still
  waits for the server rail graph (`world/train-service`). A server bot's train peer (1) is not its adventure peer: the hold
  is matched by peer.

## Checks

- Tier 0: `ReliefDriverTests`.
- `tools/reliefnetcheck.sh` (net): server + A (takes a card from the station master at Lausanne, `--reliefnet A`) + B
  (`--reliefnet B`): the hold reaches B, B's traffic runs no AI copy of the held trip, the card given up frees it for both.

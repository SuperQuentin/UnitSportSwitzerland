# Only an admin conjures vehicles online

- **Only an admin conjures vehicles online** (issue #32): the server keeps the vehicles each peer
  has claimed and not yet parked, by kind (`VehicleLedger`, a truck's trailer its own entry); a park of anything else is a vehicle
  spawned from the travel menu and is allowed only if `MayPark` says so — wired in `ServerWorld` to
  "a wreck, an admin, or a vehicle a race put you on". A race with a vehicle mount credits one park
  per entrant to whoever **simulates** it (`RaceManager.TakeIssued`, keyed by `SimOf`): race NPCs
  are run by an ordinary client, and their wrecks and throw-offs park through that client. Wrecks
  always pass: they cannot be driven and burn out in 90 s. A refusal is `ParkRefused` -> `VehicleManager.Refused` -> a toast; the vehicle is simply
  not left. Verified on loopback with `--econcheck` (the items `commands` note).
- **Every way in goes through `VehicleManager.GiveUp`** (#2677): `RequestPark`, a host that got out with
  passengers (`HostLeft`), a wheel handed over (`HandedOver`), a host that disconnected. Before, `HostLeft` spawned
  whatever state any peer sent. Refused there, the riders are put off and nobody gets the vehicle; granted, the next
  host is on the book (`HandDriving`). On a disconnect `ServerWorld` calls `PassengerService.PeerLeft` before
  `ReportDisconnect`, which forgets who was an admin.
- **A driver who drops out alone leaves the vehicle where it was** (#3226, `VehicleManager.StaysBehind`), as if parked, where the containers keep
  vehicles: one on the book only, so nothing conjured; not a train, nor an aircraft over 3 m up. Under the name it had (`VehicleLedger.NameOf`).
- **What a client asks for must be near it** (#2677, `Net/ServerReach`): claims, drops, pick-ups and door crossings,
  measured between `GlobalPos` (regions, other bodies), the client's own reach + 5 m + one second of its speed and its
  carrier's (`FootPlayer.CarriedSpeed`). A claim is measured to a sphere round the whole vehicle. Refusals are logged
  (`may not take`, `may not pick up`, `refused`). It is no movement check: the position is still the client's own.

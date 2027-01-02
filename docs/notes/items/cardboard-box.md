# Cardboard box (#3294)

`ItemId.CardboardBox` 680, `ItemUse.Box`, recipe 2 cloth + 1 rope. Use gets under it, Use again or Jump comes out;
another slot, holstering or the phone take it off too.

- **Nothing new on the wire but one value**: the owner publishes `PoseKind` 12 (`FootPlayer.PoseBox`), with the walk
  speed and step phase in `Anim` as for the stride. `FootPlayer.InBox` / `BoxMoving` are what every peer and the
  server read. Protocol 133.
- `FootPlayer.CardboardBox.cs`: `EnterBox` / `LeaveBox` / `ToggleBox` (the intent a bot would call), the body
  1.10 m tall (headroom test to stand up again), anything that takes the body (mount, seat, swim, downed) drops it.
  `PlayerWalk` caps the walk at 0.9 m/s and spends the Jump press that takes it off.
- `CardboardBoxVisual` (a child of every player, not on a dedicated server): box and shoes are nodes of meshes built
  once (`CardboardBoxMesh`), moved by transforms. The walker figure and held item are hidden.
- **"!"**: each viewer works it out for the watchers it sees (`CardboardBoxRules.InView`, 15 m, 120 degrees, a
  ray): only while the box moves, once per watcher per 4 s, sting `CardboardBoxSounds.Spotted`. Nothing is sent.
- Still: no name tag or bot tag, off the Battle Royale radar, and a bot only notices it within 3 m (`BotSenses`).
- **Parcel post** (`TravelNetwork.IsParcel`): boxed (`PlacesBody.Boxed`, the server's read of the pose), from a
  station sign to a station, half the fare; the pose survives the trip.
- **Two under one box**: E at a standing box. `PassengerService.ShareBox` seats the second player as the host's one
  passenger (seat 1); it publishes `PoseKind` 12 too and draws only its shoes, the host's box grows by node scale.
  It leaves with Jump or E, or when the host comes out. The first one walks.
- In the hand: folded flat and pinched as the boarding pass is (`PassMesh.Pinched`), so `--gripcheck Cardboard` passes.
- Checks: `--boxcheck [shots]` (quick), `tools/boxnetcheck.sh` (net; `SHOTS=1`), `CardboardBoxTests`; the parcel trip is in
  `--travelcheck` (which adds a second rail station to the fixture places for itself). Offline pictures need the
  default systems (`--systems ui,physics` leaves the fixture ground black): `shots --time 13 --weather clear`.

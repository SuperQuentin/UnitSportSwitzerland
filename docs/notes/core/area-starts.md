# Game areas start themselves (#2812)

## Rule

- A game area (a service, its HUD, its games, its checks) starts on the client from one static class beside its own code,
  `<Area>Client.Start(ClientContext w, ...)`: `Adventure/AdventureClient` and, called from it in order, `PlacesClient`,
  `RewardsClient`, `FestivalsClient`, `NavigationClient`, `TogetherClient`, `AlcoholClient`, `ErrandsClient`, `StoryClient`.
  Beside it `BirthdaysClient`, `VersteckisClient` and `FarmingClient` (two starts: its sales come before the gathering, its fields after).
  `ClientWorld` holds one line per area and its `Systems.On` condition.
- **A new festival is one row in `Occasions/Festivals/FestivalsClient.Rows`**: its own nodes, its check, its two-client probe.
  A game that takes the use key is added to `FestivalsClient.TakesUse`.
- An area takes what it needs from `ClientContext` (`w`), never from `ClientWorld`'s private fields. What is made late or
  replaced is a function there. `w.Player` is this machine's player whatever it does; `w.ActivePlayer` is null on the fly
  camera and in a replay. `w.GroundAt` answers on either world. `w.Items` exists once the items were made: areas start after.
- Nodes keep their name and go in with `w.Add`, straight under the world: RPCs route by path, and `ServerWorld` makes the
  same ones. A check goes in with `w.Add(X.Requested, () => new X(...))`, so it is only made when asked for.
- **The order is explicit**: no reflection, no registration at load. Services that others look up by name come first.
- `ProbeContext` is a `ClientContext` with what only the tools need (the tile cache, the manifest, the mode switches).

## Still in `ClientWorld`

Loot, birds and concerts: a few lines each, spread between others that need them in that order. And all of `ServerWorld`.

## Why

`ClientWorld._Ready` was 1,100 lines that every feature branch edited: 16 open PRs at once when this was done, each a likely
conflict. The parts already split off (`ClientWorld.Story.cs`...) were partial classes that still read its private fields.

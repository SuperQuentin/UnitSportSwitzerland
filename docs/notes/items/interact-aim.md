# What E may reach, and which of several: sight and aim (#2342)

Playtest notes 5 and 6 of the furcon session: the bar took an order through a wall, and a door won over
the chair beside it that the player looked at. One rule for every prompt source, in `Items.InteractAim`.

- **Sight.** A thing is only in reach when nothing solid stands between the eyes (`FootPlayer.EarFrame`:
  the head, also in third person, never the camera behind it; a VR hand reaching out: the hand) and it. Rays on
  `p.CollisionMask` from one static `RayQuery`, the player's own bodies skipped; a body (a player, a bot, a thrown
  item) hides nothing and is stepped through.
  - `SeesPiece(p, layout, node, piece)`: the line to the piece's middle, at the eyes' height as far as the
    piece goes, may end only in the piece's own box (`PieceFrame`: floor, lift, turns + angle, as the mesh
    builder). Walls between rooms are two faces about 0.12 m apart (`WallInset`), so a ray never slips between.
    Used by the shared picker `LootService.NearestOf` (bar, con desk, shop counters, vending, bank, cupboards,
    bowling, cinema booths, church radio, pinball, table games, arcade, craft stations), `ChairSeats.At`
    indoors and `FurconDen.Locate` (stalls and player tables). A hidden nearer piece leaves the next one in sight.
  - `Sees(p, point, near)`: a doorway 0.25 m into the room at 1.2 m (`ExitAt`), a facade's door 0.25 m out of
    it (`OutsideEntry`), a terrace seat (`ChairSeats.At` outdoors).
  - `Sees(p, Outline)`: the gate on every source of `InteriorManager.Interacting`'s two lists (pieces and nodes;
    boxes are left to their own pickers).
  - An open leaf collides with nothing, a shut one is a wall: E opens a door seen through its doorway only.
- **Aim.** `InteriorManager.Interact.cs` holds two lists, `Inside` (lifts and flat doors … the way out,
  then counter, seat, cupboard) and `Outside` (the farms', adventure's and festivals' things), each a
  `Reachable(prompt, act)` pair. `Interacting` (the prompt and outline) and `TryIndoors` / `TryOutdoors`
  (E, from `FootPlayer.TryInteract`) pick from the same list with `InteractAim.Pick`: the thing whose nearest
  edge is least off the view (the camera's aim; a VR hand's head-to-hand line) inside a cone of 35°
  (`Cone`, 0.61 rad), +0.05 rad a metre; when none is in the cone, the list's own order, as before.
  E acts on what the prompt names; when that was aimed at, nothing else with a prompt acts (sources with
  none still run: a panel of theirs to close). Indoors, at the way out only the door, the dance and what is
  before it in the list act, unless the chair or counter beside it is looked at. Outdoors a facade's door
  vs a seat: `InteractAim.Prefers`, the nearer one when neither is in the cone.
- **Pad and VR.** The pad aims with the camera as the mouse does. `XrHands.ReachingOut` sets
  `InteractAim.Hand` around its `TryInteract(byHand: true)`: aim and sight from the hand. Bots and remote copies
  have no camera (`Sighted`) and are never checked: no bot uses these client pickers (`bots/bot-capability-map`).
- **Cost.** At the prompt's cadence (0.15 s) and on E only: one to three rays a candidate, only for a candidate
  that beats the best so far; no allocation (static arrays, the exclude array refilled).
- **Check**: `--aimcheck` (`InteractAimProbe`, fixture con hotel): a bar counter and con desks from the room
  behind their wall (the picker, the prompt and the bar's own prompt off) and from in front (on); sight through
  an arch and not through the wall beside it; a chair beside the way out: looked at, E names and sits on it;
  the door looked at, or neither, E is the door.

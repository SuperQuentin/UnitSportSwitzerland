# Doors between rooms, and drawing only the rooms in sight (#2342)

Playtest of 22 Dec 2026, note 7: "add doors to rooms to hide the content of rooms and optimize it". An interior was one mesh for all its floors plus its props,
always drawn whole, and every player and bot in the building with it.

**Where**: `InteriorGenerator.HasRoomDoors(layout)`, the convention's **hotel only**. The mechanism knows nothing of the convention: another building type is one
more word there (and its rules version, `ConRules` for the hotel: 9). `--roomdoors off` is the hotel as it was (to measure against), `--roomdoors all` every building (the checks,
on fixtures with no hotel); either is part of the plan's fingerprint, so a stored plan never crosses over.

- **Plan** (`InteriorGenerator.RoomDoors.cs`): after the furniture, every `OpeningKind.Door` between two rooms without a leaf gets an `InnerDoorPlan` of the room's side
  (never swinging into a corridor). Arches (lobby, stairs, passages between wings) and the kitchen's hatch stay open. Nothing moves: a doorway's clearance (1.1 m) holds the
  swing, and the validator fails on a piece in it (`InTheSwing`). A public toilet's leaf that would hit a fitting hangs on the wall's other side.
- **Leaf** (`DoorLeaf.CreateRoom`, `InteriorMeshBuilder.RoomLeaf`, viewer: Furcon, "Room doors"): one leaf, or a pair in a doorway over 1.3 m. It hangs on the room's face of the
  wall and laps the jambs 4 cm: a leaf between the jambs left a chink onto a room that is not drawn. 1 cm over the lintel only, the exit signs stand there.
- **State**: the flats' inner doors (`InteriorManager.InnerDoors.cs`), same RPCs, same E / Y / grip. `SetInnerDoor` now goes to **every** peer and a joining one gets the open ones with
  the street doors' table (`SendTableTo`): it went only to those inside, and who came back in had the state of when they left.
- **Shutting** (`InteriorManager.RoomDoors.cs`, server, 5 Hz): 2.5 s after the last body left the doorway; someone standing by it keeps it four times as long, no longer (an idler would hold
  the room in sight for ever); never on somebody **in** the doorway, not even when asked, and a body found in a shut one opens it. Leaves are solid only when fully shut.
- **Sight** (`RoomSight`, one per built interior; the search is `RoomGraph`, unit-tested): each room's stretch of the mesh (`MeshData.Parts`) and what stands in it hang under one
  `Room<n>` node. Shown: every room reached from the eyes without crossing a shut door. Eyes: the viewport's current camera (any mode), the local player's own head, and the street through an open
  street door (portal cameras). A camera in the building but in no room shows all. No view cone: a mirror or a turned head never finds a room missing.
  A door counts as open from the server's word until its leaf is fully shut, so no room pops in or out behind a moving leaf.
- **Figures**: `FootPlayer` asks `InteriorManager.RoomShown`; behind a shut door a remote copy (or a bot run here) is not drawn and **not posed**. Its collision, its place and its sounds go on.
- **Adding something to an interior**: a node hung in `InteriorNode.Create` is sorted by where it is placed (a holder at the origin by its children; the stage by the plan). One hung later stays
  under the node itself and is always drawn: hang it before `RoomSight.AddTo`, or under `ContentOf`.
- **Sound**: `Hearing`'s rays meet the shut leaf: muffled, eased, never cut.

Not hidden: loose items on the floor and nameplates' own rules; the phone's lens counts as the player's head (it is within arm's reach), a film camera only when it is the viewport's.

**Checks**: `--roomdoorcheck --roomdoors all --bots 1 --world fixture --chunks fixture:town` (quick), `tools/roomdoornetcheck.sh` (net, the second client joins late), `RoomGraphTests`,
`--furconinside [--real]` (the plan). `--roomdoorshots` on the real tiles: pictures and the times below.

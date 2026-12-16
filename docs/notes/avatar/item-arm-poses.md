# Held items pose the arms (third person) and the held mesh follows the hand

- **Held items pose the arms, and the held mesh follows the hand** (#79). `ItemArmPose` (None, Hold,
  ShoulderAim, TwoHandEye, Mouth, Plant, TwoHandReady) is an arm-override layer in `HumanMeshBuilder.ApplyArms`: it
  blends the wrist targets (chest/neck/head relative, so they follow torso lean) from the gait's arms to
  the pose's and re-solves the elbows with `Limb.Solve`. Legs and gait are untouched. The item hand is
  the rig's -X wrist (the figure's right once the mesh faces -Z); pass `arm` + `armBlend` to
  `BuildStride` / `MountsFor` / `BuildPosed` / `MountsForPose`.
- **VR hands (#439)** override every arm pose on foot while striding (not dancing): the figure's
  wrists go to `FootPlayer.VrHands` (each hand from the eyes, body frame, replicated in `NetPose`),
  measured from `HeadBase + (0, 0.1, 0.08)` and pulled back to arm's reach; elbows re-solved with
  `Limb.Solve`; the item hand is the right hand. Keyed to 2 cm in `FootPoseKey`. `--xrsim --xrhands`
  poses them (right hand raised ahead) for a screenshot with `--vrmonitor third`.
- Nothing else arm-related is sent. Every peer derives the pose from `HeldItemId` (kind via `ItemDefs`) plus
  ONE replicated int, `FootPlayer.ItemAction` (0 idle, 1 aim, 2 use, 3 throw wind-up, 4 throw release: `throw-drop`), which the owner's
  `ItemController` writes (today: aim = 1). Idle held item = `Hold`; aim: `Shoot` -> `ShoulderAim`,
  `Optic`/`Photo` -> `TwoHandEye`; use: `Consume` -> `Mouth`, `Place` -> `Plant`.
- Blend eases in/out over ~0.18 s per peer (`StepArmPose`: out of the old pose, then into the new). A
  remote copy snaps to its first received state instead of ramping, or `--synccheck`'s fresh-frame hand
  error is not 0.
- ShoulderAim (#100): trigger hand at the cheek (neck height, 0.29 m ahead of the chest, butt in the shoulder pocket), support hand under the fore-end, crown tipped 4 cm forward onto the stock. `FootPlayer.BodyJolt` rocks the walker mesh about the hips on a Shot event.
- Plant (#111): both hands on an upright pole in front (item hand low, support hand 0.3 m above, `HandDir` up), cloth seen edge-on from the side; held for the whole plant / pull-up stroke (`flag-plant`).
- No view pitch is replicated, so aim poses follow body yaw only (barrel level); add a replicated pitch
  to tilt them.
- `GaitMounts.HandBasis` / `FootPlayer.HandLocal` (a full transform) carry the item direction: the pose's
  direction blended from the forearm; `HeldItemVisual` in-hand mode uses it instead of identity.
- The owner aiming an optic, a camera or a scoped rifle gets the forced eye view (`ScopeView`), its own body
  hidden; an unscoped gun is aimed over the shoulder camera with the body shown (#460, `shotgun-feel`).
- Check: `--synccheck` (fresh hand error must stay < 0.02); loopback `--server --generated-world` + two
  clients, one `--hold Shotgun --aim`, the other `--shot` at the holder (the remote copy shoulders it).
- Use poses (#108): `ItemAction` 2 is set by `ItemController` for the length of an eat/drink/put-on-hat one-shot;
  `Consume` and `Wear` both map to `Mouth`. `FootPlayer.DrawnArmPose` is what a peer actually draws (used by `--useanim B`).

- **`TwoHandReady`** (#2408): the base pose (legs, torso) while the paint marker is up; its hands are overridden by `GripArms` (`HumanMeshBuilder.ApplyGrip`, last in the chain, optional on `PoseStride`, `PosePosed`, `MountsFor`, `MountsForPose`): each fist (`HandGrip.Centre`) is solved onto a socket given in the figure's frame, so any item with two sockets can have both hands on it at any aim. Used only by the paint marker (`FootPlayer.PaintGripArms`).

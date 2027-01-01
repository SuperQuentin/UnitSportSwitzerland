# Hands and objects: the rules for holding, using and touching things (#2546)

They apply to every interaction between a figure and an object: an item in the hand, a tool on a rack, a door handle, a
button, a rope, a rail, another player's hand. The Sing microphone went through an open, flat hand because it was
aimed at the mouth and nobody asked where the fingers were; these rules are there so that it does not happen again.

## The rules

1. **Choose the grip before the pose.** Ask how a person holds the real thing, from at least two pictures of it in
   use, and write what you saw in the feature's note (no copied picture in the repo). Pick a row of the table below.
2. **One description, two users.** The object declares its grip (kind, where the hand goes, the axis, the radius or
   thickness there). The fingers are built from it **and** the object is placed from it. Never place the object by one
   formula and the hand by another.
3. **The object is the hand's child.** Once held, it moves only with the hand. If it must reach something (the mouth, the
   eye, a target), work backwards: where the object must be, then the wrist that puts it there, then the elbow.
   Never turn the object inside a hand that stays still.
4. **Touching, not crossing.** Fingers and palm touch the surface: at most 5 mm of gap, at most 2 mm inside. At least
   the thumb and two fingers are in contact, on opposite sides, or the object lies on the palm.
5. **The hand takes the shape of the thing.** An open hand never carries a handle. The fingers close as far as the
   radius asks, and open again when it goes.
6. **The working part stays free.** No finger on a microphone's grille, a lens, a blade, a screen, a muzzle or a
   spout, and it points where it is used.
7. **The arm stays human.** Wrist: 70 degrees of flexion or extension at most, 20 towards the thumb, 35 towards the little
   finger; half of that for anything held for long. The elbow hangs down unless the action lifts it. Neither the object nor the
   forearm goes through the body, the head, the hair or the clothes.
8. **Weight shows.** Over about 2 kg or longer than the forearm: two hands, or against the body. The second hand has
   its own declared grip and follows rule 4.
9. **It comes from somewhere and goes somewhere.** Reach, close, lift; then lower, open, let go. The object changes
   owner (pocket, rack, table, other hand) at the moment the hand is closed on it, never in mid-air.
10. **Touch without holding** (button, door, rail, shoulder): the contact point is on the object, the hand goes
    to it, stops at the surface and stays there while the action lasts.
11. **Everywhere the same.** Cartoon and PS1, every build and glove, fursuit paws (they mitten round it: the same axis, a wider
    radius), first person, the mirror, VR, bots and the other players' view. Nothing new on the wire: derive it from what
    is already replicated.

## Which grip

| Grip | Hand | For |
|---|---|---|
| **Wrap** | four fingers round the handle, the thumb closing over them | sword, hammer, pole, rope, handlebar, drumstick |
| **Wrap, thumb along** | the same, the thumb lying along or beside the handle towards the working end | microphone, torch, spray can, brush, guitar neck |
| **Trigger** | three fingers wrap, the index on or beside the trigger | gun, drill, water pistol |
| **Pinch** | thumb against index and middle pads | card, key, pen, food, dart |
| **Cup** | fingers round a wide thing, thumb opposite, not closed | mug, bottle, ball |
| **Flat** | lies on the palm or the fingers, thumb on the edge | phone, book, tray, map |
| **Hook** | fingers curled under, arm hanging, thumb free | bag, case, bucket |
| **Press** | fingertip or palm on a surface | button, door, rail, shoulder |

This is a short form of the 33 grasps of the GRASP taxonomy (Feix et al. 2016), which sorts them by power or precision, the
direction of the force and the thumb's place.

## The microphone, worked through

- **Seen**: the hand wraps the middle of the handle, never the grille (a stray finger already dulls the
  sound); the head 3 to 8 cm from the lips, a little to the side, the handle about 45 degrees down; a relaxed arm.
  A common stage microphone is 162 mm long and 51 mm across its head.
- **Grip**: wrap, thumb along. Fingers on the handle below the collar.
- **Solved backwards**: the head's place at the mouth gives the handle, the handle the wrist, the wrist the elbow.
- **Between phrases** the whole hand lowers with the microphone; the grip does not change.

## Before you finish

- [ ] The object declares its grip; nothing else places it.
- [ ] `--gripcheck` passes for it. Its list of known gaps holds only things older than this rule and may only shrink.
- [ ] Looked at close, from the front, the thumb's side and behind, in Cartoon and PS1: no finger through it, no gap.
- [ ] Looked at while it moves: taken out, used, put away, and while walking, jumping and dancing.

## In the code

- **The microphone in the rig's right hand** (#3058, a tracked singer): `GripId.MicrophoneOther`, the same `HandGrip.Microphone` mirrored by
  `HandMap`; `MicArms(other:)`, `MicNodeAt(m, other)`.
- **`HandGrip`** (`src/Avatar/HandGrip.cs`, plain C#, no Godot): a grip is a value. `GripKind` (`Wrap`, `WrapThumbAlong`), the handle's radius, the
  axis' angle across the palm, `AtHandle` (where on the object the fingers sit, from its origin along the axis) and the thumb. Everything is in
  the hand's own coordinates (thumb side, along the forearm, towards the palm); `RingPoints` and `ThumbPoints` are the fist's fingers and thumb.
  `HandGrip.Sword`, `HandGrip.Microphone`, `HandGrip.Guitar` (the fretting hand on the neck) and `HandGrip.Stick` (the drummer's sticks)
  are the four declared so far; `GripId` names them (`None`, `Sword`, `Microphone`, `Guitar`, `Stick`) and travels in
  `FigureLook.Grip`, `Rig.Grip` and `FootPoseKey`.
- A street walker's carried bag (#2693: handbag, shopping bags) uses `HandGrip.Case` too: its handles are a bar along the fist's axis, the
  bag hung under it on a bone of its own (it hangs by its weight: rule 3's exception), checked by `--skincheck bags`.
- `HandGrip.Case` (a suitcase's pulled handle, the item hand) and `HandGrip.Cart` (a trolley's bar, both hands) are the airport travellers' (#2609): `HumanMeshBuilder.PoseLuggage` solves the arm to the handle and gives the thing's frame.
- A name board in an arrivals hall (#3251, `LuggageKind.BoardA` on) is held by two uprights with `HandGrip.Cart` too, where the trolley's are, before the chest
  (chosen without looking at pictures of it, so rule 1 is still open). The name stands over the hands, no finger before it (`--gripcheck`, group "name board").
- `HandGrip.Wand` (both fists) is an airport marshaller's lit wand (#2818): `HumanMeshBuilder.PoseWands` gives both nodes through `RodNodeAt`, which
  also places the drumsticks: use it for any rod in one fist.
- **The fist is part of the look**, not of the pose: `FigureLook.Grip` builds the closed hand when the look is built (a figure rebuilt when WHAT is
  held changes, never per frame); the pose only moves the hand's bone. Paws get `PawFist` (fur, wider rings), gloves close with the hand.
- **The object is placed from the hand**: `HumanMeshBuilder.GripFrame(grip, wrist, bone, side)` gives its frame, `MicNodeAt` /
  `SwordBlade.NodeFor` / `GuitarNodeAt` / `StickNodeAt` put the node. Nothing aims an object at a target; the arm is solved to the object
  instead (`MicArms`, `MicWrist`, `GuitarArms`, `InstrumentWrist`, `DrumWrist`). The `side` parameter matters: the fist's own map
  (`HandMap(bone, side)` = `(bone.X, bone.Y, -side * bone.Z)`) is a **mirror** for the rig's right hand (side +1), whose bone basis has
  its Z column flipped against the palm's inward normal, so mapping grip-local points through the raw bone basis displaces the grip
  origin off the fist (it did: the guitar neck floated 6.9 cm out of the fretting fist before this was fixed).
- **Ski poles** (`GripId.SkiPoles`, `HandGrip.SkiPole`, #3383): a wrap in both hands. Waiting in a queue the poles stand upright beside the
  skier, the hand on the grip between hip and chest; sliding along they trail back. `--gripcheck ski`.
- **To declare a grip**: add a `GripId`, a `static readonly HandGrip` with the numbers measured on the object, a row in `HandGrip.Of` and
  `Closes` (which hand), set `FigureLook.Grip` where it is held, place the node with `GripFrame`, add its row to `--gripcheck`.
- **To add a kind**: a `GripKind` value, its fingers and thumb in `HandGrip` (`RingPoints`, `ThumbPoints`), its parts in `FistGrip`, a unit test in
  `HandGripTests` (the Theory over `Grips`), and `--gripcheck` cases for it.
- **`--gripcheck`** (`HumanMeshBuilder.GripCheck.cs`, windowless, builds no world, about a minute): builds the real skinned look, deforms it with the
  rig and measures the hand's surface against the object's: gap at most 5 mm, penetration at most 2 mm, thumb and two fingers on opposite sides,
  nothing on the working part (5 mm), wrist flexion and side bend, the object and forearm clear of the head and trunk (2 mm). The microphone over
  every move Sing allows, raised and lowered, in the air, taken out and put away, every build, every paw, gloves, Cartoon and PS1; the sword over
  every move; every `ItemDefs` item in its idle pose; the concert guitar (both holds, every beat of the strum, the fretting hand on the
  neck — no object-vs-trunk check, rule 8 lets a guitar rest against the body) and the drummer's sticks (both hands, every beat of the
  snare and hi-hat pattern). A group of the OLD microphone placement runs too and **must fail**: the check proves it
  catches the bug. The microphone is measured as its exact body of revolution (`MicModel.Profile`), other things on their meshes.
- **`tests/grip-known-gaps.txt`**: one line per held item that breaks a rule today, worst first. It may only shrink: an item that now passes must
  leave it, a new item that fails must be fixed instead of joining it. `--gripcheck update` rewrites it. Fix them in their own changes.
- **Rule 7's wrist numbers are NOT measured**: the hand is rigid with the forearm (the rig has no wrist joint), so flexion and side bend are 0 by
  construction. That is not a pass, and the check says so in its output ("not measured (rigid hand)"). They start to count the day a wrist joint exists.
- **The head the grille is held to is the head drawn** (`HumanMeshBuilder.MicAt.cs`): the lips are the front of the skin's head-bone triangles at the
  human mouth's height (a suit's muzzle, a Larve's nose, a helmet are in front of it), and the grille's aim is the human default
  (`MicAtMouth`) moved out from the drawn surface until it is 20 mm clear, from those lips, not from a per-species table. Worked out once per look
  (`MicAtFor(skin)`), carried in `DanceParams.MicAt`, turned with the head's own frame (shoulder line and its up). `--gripcheck` measures the grille
  and handle against the posed head triangles, the lips as a point of the posed skin, 30 to 80 mm from the grille's surface. `--gripcheck noaim`
  runs the check with the human aim on every head: it fails for every suit (grille 41 to 93 mm inside the head).
- **Measured limits, not hidden** (`limit` rows in `--gripcheck`, counts may not grow): the suit with the biggest head and longest muzzle
  (`Big head, long muzzle`) holds the handle 65 degrees off the lips (rule: 60) in 2 of 26 poses, and a Larve Waggis (a full-head mask with a
  nose 13 cm in front of the mouth) misses in 3 of 26 (up to 84 degrees, grille 123 mm from the lips): the torso leans forward in Twerk and
  Orange Justice and the arm is at full stretch. The shoulder lean is not a Sing move any more for the same reason (its head lies over the item
  shoulder).
- **Taken out and put away** (rules 5 and 9): one eased value (`DanceParams.Mic`, 0 to 1, about 0.5 s, from the local `_mic`, nothing on the wire).
  Below 0.5 (`MicInHand`) the hand is open and goes down to the back of the hip (`MicPocket`); from 0.5 the fist is closed on the microphone at full
  size (never scaled; `MicDrawn` is `_mic >= MicInHand`) and the hand comes up to the mouth swinging out from the hip. Position is continuous in the
  value, so turning round half way never jumps. The check sweeps 0 to 1 in 51 steps: wrist step at most 40 mm, the swap at least 50 mm behind the
  hip, the forearm, hand and microphone clear of the trunk.
- **What it does not measure**: items
  are measured in their idle `Hold` pose only (aim and use poses are not); penetration is the hand's surface sampled inside the object (an
  approximation, clamped at 20 mm for meshed objects).

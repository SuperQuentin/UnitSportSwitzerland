# On foot

- **On foot** (`src/Player/PlayerWalk.cs`, `player.Walk`: `Step` is the last of `FootPlayer.PhysicsStep`): WASD + Shift at 1.6 / 4.6 m/s, Space to jump, plus
  two momentum moves — **slide** (Ctrl, run only, launches at 7 m/s, gains speed downhill, ends
  keeping horizontal speed if you Space out of it) and **wall jump** (Space in the air against
  a surface past ~70°, twice per airtime, never twice on the same face). Both launches decay
  back to `RunSpeed` through `AirDrag`, so neither raises the top speed on flat ground; the
  air branch *steers without braking* above running pace, because the ordinary `MoveToward`
  air control kills a launch in half a second and makes both moves pointless. Sliding shrinks
  the capsule to 0.9 m, so it fits where standing does not.
- **Speed up along the way walked, never per axis** (#2871): easing `velocity.X` and `velocity.Z` each on its own starts from rest along the
  world's diagonal. Pressed against a wall the walk starts from rest every step, so at a wall slanted to the world's axes it pushed straight
  in and stood there (15 of 35 walks; none with `flat.MoveToward`). Check: the last part of `--stairscheck fleet`.
- **`WallMinSlideAngle` is 0 on foot** (#2871; a ride keeps the 15°): Godot's default stops a grounded body dead that walks within 15° of straight at a wall. Easing per axis
  had hidden it wherever a wall lies along the world's axes; without that, a walk down a 737's aisle ended at the galley's edge.

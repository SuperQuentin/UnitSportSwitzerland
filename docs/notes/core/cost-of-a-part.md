# What one part of a scene costs, on a busy PC

Two launches, with and without a feature, compare the PC's load as much as the feature: with other sessions running, the same view
gave +2 ms by one pair and -3 ms by the next (#3236). So take the part away and bring it back **in one launch, in the same view**, in
a `--shot-queue` (`Core/ShotRunner`):

```
at 2500205,1118560
0,g1.8,0,-2,180,4,E:/out/p1.png
measure 3 p1 all
hide VenueTerraces,VenueSigns
measure 3 p1 without
hide none
measure 3 p1 all
quit
```

- **`hide <patterns>`** hides every visible `Node3D` of that name, or `Parent/Class` and `Parent/Name` (a trailing `*` for any ending);
  a next `hide` first shows what the last one hid, `hide none` only shows it. It logs how many nodes it hid: **0 is a wrong pattern**, not a
  free part. Children added twice under one name get names like `@Label3D@55`: name those by class (`VenueTerraces/Label3D`).
- **`measure <s> <label>`** logs GPU ms (its lowest and highest fifth), frame ms, draw calls and triangles.
- Go back and forth several times and compare each `without` with the `all` just before and after it, then take the median of the differences.
  Draw calls and triangles do not depend on the load: one pair is enough for them, with `--walkers 0 --traffic 0`, or who walks by counts too.
- What it does not show: work a part does in scripts goes on while it is hidden, its memory stays, and what stands there **instead** when the feature is
  off (an empty shop for a restaurant) is missing. For those, two launches (`--no-venues` and the like), draw calls first.

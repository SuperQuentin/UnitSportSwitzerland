# Fass 90 (SIG SG 550): two versions, nine colours (#2489)

The Swiss army rifle as a procedural held model, 18 items from one table.

- **The table**: `src/Items/Fass90.cs` (pure C#, linked into the unit tests). `Fass90.All` = nine normal then nine precision.
  Colours: olive green (the standard), black, blue (blue receiver, black furniture), desert (pale sand), coyote (brown tan),
  orange, bright green, pink, polar white. `FassVariant` carries name, furniture and receiver colour, muzzle reach, blurb.
- **Ids**: the olive normal one IS `ItemId.Rifle` (54, renamed "Fass 90 (olive green)", stats and loot untouched). The other 17 are
  appended: normal `Fass90Black`..`Fass90White` 554-561, precision `Fass90PrecisionOlive`..`White` 562-570. Never reorder.
  No protocol bump: item ids are plain ints on the wire and appended ids never bumped it before (birthday items 551-553).
- **Stats**: `Weapons.All` copies the `Rifle` row for every normal one and the `HuntingRifle` row for every precision one
  (`with { Id }`), so balance and match loot cannot drift; `Fass90Tests` pins both rows.
- **Family helper**: `Fass90.Family(id)` gives `Rifle` / `HuntingRifle` for any variant and the id itself otherwise. Recoil and punch,
  bot hearing and the range's `Fits` ask it; scope view needs nothing (it is `AimFov < 20`, a stat). Never list the 18 ids by hand.
  Recipes never craft them (`Recipes.NeverCrafted`), the dropped-item size comes from the mesh box.
- **Ammo**: `Ammo75` keeps its id and is "Rifle rounds" (the real rifle fires 5.6 mm, no calibre in any text).
- **Mesh**: `Fass90Mesh.Append(MeshScratch, FassVariant)`, real metres, origin at the grip. Normal 0.998 m with a 0.528 m barrel;
  precision about 1.13 m, 0.650 m heavy barrel, scope, cheek rest, heavier bipod. Openings are real gaps between solids (stock
  triangle, handguard slots, ejection port). Cached per item by `ItemDefs.HandMesh`.
- **Aim pose**: the normal one has its own `ViewPose.Aim` in `HeldItemVisual.PoseTransform`: the diopter ring and the front sight
  on the screen centre (`Fass90Mesh.SightHeight`). The precision one looks through the scope view like the hunting rifle.
- **Muzzle**: `ItemEvents.MuzzleOf(player, dir, weaponId)` uses `MuzzleReach` (mesh muzzle + 0.03 m); `Deliver` recomputes it from
  the event's weapon id.
- **Ranges**: `RangeBook.Lent(d)` is the olive Fass 90 from `LentFassFrom` = 100 m, the hunting rifle at 50 m, the pistol at 25 m.
- **Icons**: `ItemIcons` has one grid per version, recoloured per colour through `Map`.
- **Catalogue**: names start "Fass 90 (colour)" and "Fass 90 precision (colour)", so a category lists the nine normal ones then the
  nine precision ones and the search for "Fass 90", a colour or "precision" finds them.
- **Differs from the real rifle**: no folding of the stock, no rail on the normal receiver, the safety/selector and the drum are
  simplified shapes, the magazine is one smoky box with the rounds as a strip, the bipod is a folded two-leg stand.
- **Rifle scope view** (#2489): a scoped gun (`AimFov < 20`: the hunting rifle and the nine precision ones) shows one round scope picture with a
  duplex crosshair, not the binoculars' two circles. It is the binoculars' own overlay shader with a `rifle` uniform (`InventoryUi.RifleScope`,
  set by `ItemController` from `scoped`, pushed to the shader on change only): a circle of 88 % of the height (never wider than the screen,
  round at any aspect), a soft dark edge, the reticle black with a light halo, dead on the screen centre (no sway, which only the binoculars
  have). The hip crosshair is already off while an overlay shows. View only: FOV, spread, damage and look scale are unchanged.
  VR keeps what it had (the 2D overlay is not the view there; scoped guns look down the barrel). A shooting range's own sight view
  (`RangeSession`, `Scope = null`) is left as it is.

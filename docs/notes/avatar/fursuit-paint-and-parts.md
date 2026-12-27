# Fursuit parts and paint (#2178 slice 2)

- Fur vertices carry finish 16 (alpha) and, in CUSTOM0.w, `2 + part + 32*colourSlot`; `MeshScratch.Furring(region, suit)` tags a scope, cloth inside a suit stays untagged (slot matched by colour).
- Meshes are shared by `Fursuit.ShapeKey()` (colours and layers cleared); the look comes from a per-suit material variant, `FursuitPaint.MaterialFor(suit)` (cached) / `Create` / `Update(material, suit)`. Layers live in an 8x4 float data texture (`fur_paint`), so editing a layer never rebuilds a mesh. `HumanMeshBuilder.Material()` stays untouched.
- Apply a suit: `SkinnedFigure.Show(new FigureLook(palette with { Fursuit = suit }))` swaps the material itself; static meshes use `MaterialOverride = FursuitPaint.MaterialFor(suit)`.
- Tail: 5 extra bones after the skirt bones (`TailBones`, part 13), sway from `TailSway` (walk phase, idle, turn lean), neutral by default so `--skincheck` sees the rest pose.
- Presets: `Fursuits.Presets` (10) and `Fursuits.ForSeed(n)`.
- Polish: region HeadTop (18, skull above the eyes, appended); white suits and markings are warm off-white (#EAE4D8 to #EEE2CC), pure white blows out under the toon light; Tabby is wide, soft and low-contrast (cat: Back + HeadTop + Tail only); inner ears are a rounded teardrop inset. Viewer: yaw 0 is the BACK for every figure, use `--modelsyaw 180` for faces.
- #3123: `Marmot` ears, muzzle (two untagged teeth) and tail; `Fursuits.Murmel` + `MurmelOutfit` is the explainer host (viewer: Fursuits / Murmel). Belly paint has an arched top. On a suit, glasses sit on the face band's own eyes and collars follow the head's underside (the neck is inside the head); bare figures are unchanged.

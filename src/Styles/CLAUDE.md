# Visual styles: style kit, material roles, tree LOD (`src/Styles/`)

Cartoon (the default), PS1, Realistic− and Realistic+ looks: every world material comes from `StyleKit` by role,
through a fallback chain down to Cartoon, the base: a new visual is built in Cartoon first (#849). Plan and prototype results: `docs/plans/visual-styles.md`; matching real photos (#2728): `docs/plans/realistic-look.md`.

Index only: one line per note in `docs/notes/styles/<name>.md`. Read a note only when the task
touches its topic; search with `grep -ril <word> docs/notes/styles`.

## Architecture

- `generated-surfaces` — **Read before generating a texture, a pattern or a skin of triangles**: 21 rules, from choosing the carrier to the pictures that end the work
- `style-kit` — `VisualStyle` (client-only), `MaterialRole`, `StyleKit.Material(role)`, Cartoon the default and the base of the fallback chain (#849), `--style-report`, per-style looks (MeshDetail, finest stride, sun, environment), live `Restyle` + `RebuildVisuals`, `/style`; never load a `ps1_*` shader directly
- `role-bodies` — shaders/body/ role bodies + thin per-style wrappers, shaders/common/ (world, retro, sightline, style), the `retro` uniform the kit turns off outside PS1, the STYLE_LIT path
- `realistic-water` — #2792: the realistic styles' water: absorption by body, waves.png and its import, currents in the mesh (`WaterCurrents`), channels are drawn from their underside, underwater passes, the bench's lessons, the shore out of the picture (land map + panorama)
- `facet-normals-and-aa` — #768: facet normals from view-space `VERTEX` (`facet_normal`, world-space derivatives fuzzed faces the sun grazes), the main view's anti-aliasing setting (FXAA default, off in PS1, MSAA sparkles distant ground; #1987: the terrain reads colour and smoothed normal `flat` where a pixel spans a cell, `facet_m` the mesh's cell), `--aa`
- `tree-lod` — 3D trees near, ray-traced billboards far (17 plane tests per pixel), complementary dither crossfade, per-tile range from the AABB incl. height, `world_cam_pos`, NearTrees (per-tree culling of heavy trees), Cartoon's traced shapes
- `zoom-lod` — #1433: every distance LOD by size on screen: `ZoomRule`/`LodScale` (68° = x1, steps of x1.25, at most x1100: `MaxZoom`, #1813), `world_lod_scale` in the tree shaders, `NearTrees` cone, sun shadow distance, `ZoomRanges` (track every new `VisibilityRangeEnd`), terrain rings by ring / zoom in the cone, `--zoom-lod off`
- `realistic` — Realistic−: real_* wrappers, textures tinting the cover colours, eight tree species through ModelCatalog, impostors lit like them, the Realistic finish, night
- `realistic-plus` — Realistic+: Effects/Photos look items, the Forward+ relaunch (settings, boot, guard flag), its trial ("Keep Realistic+?", the way back after a crash), what is known about "renders nothing", its effects and their settings (shadows, SSAO/SSIL, why no SDFGI, clouds, SSR, air), testing gotcha
- `realistic-options` — #2791: Low/Medium/High/Ultra presets and single options (`GraphicsPresets`, `RealisticScreen`), the preset by graphics card, what each costs in ms, adding one, `/graphics`, `measure`
- `realistic-halls` — #3349: airport terminals lit: the hall shader and its table of lamps and windows, surface numbers in the vertex alpha, people lit by the hall (`HallLight`, layer 9), what the photos say
- `realistic-ground` — #2732: the ground's materials in two arrays, cover colour → materials, 9,600 m rule for every size, rock by region, how to add a material
- `realistic-grass` — #2732: grass, flowers and stones near the eye (`GroundScatter`, `GroundMask`), the growth table, its options
- `realistic-ground-cost` — the near leaves in fewer triangles in Cartoon and the realistic styles (`GroundErrorPx`, `LeafSimplify`), their own light shadow mesh; no cracks, PS1 and a phone's Cartoon whole
- `realistic-plants` — #2885: the realistic styles' vine rows (three details, no edge at 62 m), hedges, garden trees, terrace walls and steps: `RealPlants`, `RealGeo`, `real_plant`, `real_masonry`, `tools/trees/plants.py`
- `photos-on-leaves` — #2732: SWISSIMAGE on the earth frame, what exists and what is missing
- `look-lab` — #2729: `/style reload [checkout]`, `/look env.x v`, `tools/realistic/lab.sh` + `ask.py` (one open game, dozens of pictures beside their photos), `import.sh` in the small slot
- `swissimage` — SWISSIMAGE: TerrainPreprocessor --photos (WMS, © swisstopo), PhotoLayer's Texture2DArray + photo_slot instance uniform, the blend, client-local
- `assets` — Git LFS, assets/ASSETS.md, texture import settings (edited by hand), regenerating trees and impostors, ModelCatalog
- `cartoon` — Cartoon: lit wrappers, cel light (shadow faded at the terminator against acne, hard shadows), grade, sky/haze/sun, who casts shadows, toon figures, smooth figures (`MeshScratch.Smooth`, #311), settings entry

- `shader-compile-check` — #3367: `tools/shadercheck.sh`, every shader in both renderers; 32 varyings at most, the engine's own counted
- `adreno-building-shader` — #2159: Cartoon's full building shader does not link on an Adreno 630 (PSEUDOIMUL32); Godot's error on the worker thread entered C# during a Mono GC and hung the game: a phone uses `<shader>_mobile.gdshader` (`StyleKit.Configure`), `cartoon_building_mobile` = the Quest Very Low build (STANDALONE, NO_DISCARD)

## Commands

- `commands` — --style, /style, --style-report, --tree-lod, --tree-near, tools/style-shots.sh (Windows, pixel checks, when to discard a run), chat lines in --shot-queue

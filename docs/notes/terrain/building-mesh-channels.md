# Building mesh channels: what each vertex array carries

The building mesh (`BuildingMeshBuilder.MeshData` → `ChunkNode`, decoded in `vertex()` of
`shaders/body/building.gdshaderinc`) packs many meanings into few arrays. **Before adding data to it, read this
table and find a free place; never reuse a channel without checking every row.**

| Channel | Format | Walls | Roofs (`CUSTOM0.w` > 0) | Other parts |
|---|---|---|---|---|
| `COLOR.rgb` | colour | the plaster / facade colour | the roof colour | |
| `COLOR.a` | colour | 1 plain; below 1 a regional look (`regional_look`), a castle's shutter paint, the ontology code (`floor(a * 32)`) | 254/255 marks a special roof | |
| `UV` | vec2 | `facade_in`: metres along the wall, metres up | `x` metres along the eave | |
| `UV2.x` | float | the storey count; its fraction carries the ground's depth under the floor (`StoreyFoot.Carry`) | metres across the roof (roof frame) | a balcony railing's kind; a flower box's palette |
| `UV2.y` | float | the wall flag (`garage_flag`): garage, footing (-1), blank, blind ground, semi-basement (0.05), dressed foot and stone flags; wall ends in steps of 0.005 | the roof's length | |
| `CUSTOM0.xyz` | RgbaFloat | the wall's frame: its direction (x, z) and a hash seed in z | 1 pitched: the up-slope vector; 2 flat with solar: extent along, across, the across angle | |
| `CUSTOM0.w` | RgbaFloat | 0 a wall; **negative**: a dressed town wall, minus (dress × 1000 + run length) (#2459, `TownBlocks.DressFrame`; #3258 adds blinds into it) | the roof kind, 1 pitched, 2 flat with solar | |
| `CUSTOM1`, `CUSTOM2` | RgbaFloat | **taken on Earth leaves**: `LeafPattern.Into` writes the pattern points (cube-face u, v of both faces and the weight, #1512) on every building surface of a leaf; free in the flat world only, so free nowhere | same | same |
| `CUSTOM3.x` | RFloat | the building's night windows (#3284, `NightWindows.Code`: the use whole, the seed in the fraction); read as `wall_frame.w`; 0 the old rule | same | same |

## The trap

`CUSTOM1` looks free in the flat world, and a probe there shows nothing wrong. On an Earth leaf,
`LeafPattern.Into` overwrites it after the builder: #3284 first put its code there, and every lit window showed
white speckle (the pattern's metres read as a use code). Test new channel data on the leaves (`--frame earth`).

## Cost

`CUSTOM3` as one `RFloat` is 4 bytes per building vertex. Around Servette (Geneva, 2.9 by 3.1 km, 22 leaves) the leaves hold 1,507 buildings of 418k triangles: about 1.25 million mesh vertices as a triangle soup (more with the dress), so **about 5 MB** of vertex buffer (measured Dec 28 2026 from the leaves' building triangles, a scratch probe; the mesh's own count is a little higher). No free bits were found that hold the code: `CUSTOM0.w` already carries the dress (#2459) and #3258's blinds in a float's 24 bits, and `UV2` both its halves.

## Free room

- `CUSTOM3.yzw` would be free if `CUSTOM3` were widened to `RgbaFloat` (12 bytes more per vertex): prefer packing a
  new value into its x as #3284 does (an integer part and a fraction), or into the spare range of `UV2.y`.
- Varyings: the Realistic build is at 32; `wall_frame.w` shows how to carry a value inside an existing varying.

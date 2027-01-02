# Generating a surface or a texture: the rules

Read before a feature draws a new surface: a texture (image, data texture, atlas), a pattern in a shader, or a skin of
triangles (body, hair, cloth, hull). Each rule cost a second pass somewhere; the note in brackets has the details.

## Before drawing

1. **Look at the real thing first**: three pictures, near, at playing distance and from behind. Write down what makes it
   readable in one line; build that and leave the rest.
2. **Choose the cheapest carrier that can do it**, in this order: vertex colour, a pattern in the role's shader, a small data
   texture read by a shared shader, an image file. One material for all, what differs goes in vertex data or an instance
   uniform; a material per object only when nothing else can carry it (`fursuit-paint-and-parts`).
3. **Cartoon first**, through `StyleKit` and a `MaterialRole`, then look at PS1 and Realistic: each style either inherits it or is
   left exactly as it was, and the PR says which (`style-kit`).
4. **Write the budget down**: triangles, texture size, varyings (32 with the engine's own, `shader-compile-check`), draw calls.
   Measure before and after.

## Textures and patterns

5. **Size in metres, never in UV stretch**: the same brick is as big on a shed as on a tower. Ground patterns repeat in a divisor
   of 9,600 m, or neighbouring leaves show a seam (`realistic-ground`).
6. **Same seed, same picture**, on every machine and every run. Never seed a hash from an interpolated varying: make it `flat` or
   round it, or whole tiles flicker (`general/zfight`). Decode packed numbers with `round` (`procedural-faces`).
7. **Detail fades before it is smaller than a pixel**: mipmaps on an image, `fwidth` on a pattern. Lines and joints fade to
   the mean colour, not to one of the two.
8. **Hide the repeat**: shift or mix patches, vary the tint a little. Turning a normal map turns its light too (`realistic-ground`).
9. **Import settings by hand**: VRAM compressed, mipmaps, normal maps flagged. A headless import writes the wrong ones (`assets`).
   A source and licence row in `assets/ASSETS.md`.
10. **A texture is made once and kept**, by what it looks like, and never in a per-frame path.

## Skins of triangles

11. **One continuous skin beats parts pushed into each other.** Where two parts must meet, the second starts inside the first, and
    both have the same width there. Shelves, gaps and creases are all joints of different widths (`avatar/body-shape`).
12. **Smooth outlines do not overshoot**: a monotone curve through the key sizes, computed once per shape. A plain spline bulges.
13. **Same-facing surfaces are 9.5 mm apart or more**, or the lower one is cut away. The check's limit is 8 mm and a curved surface loses a
    millimetre or two across its facets. Two ends never share a plane: stop one short (`general/zfight`).
14. **What is covered is not drawn.** Cut hair at the hat's band and skin under the cloth; do not count on the cover being
    a little bigger. Every new cover (hat, hood, helmet) says what it covers.
15. **Loose things hang by gravity**: hair and cloth fall down the back, they do not follow the head's slope outwards.
16. **Distant versions are looked at too**: thinning welds layers together that are fine up close. Their z-fight numbers swing several
    times over with a 2 % change of the weld, so judge the shape on the near model and the flicker by eye.

## Before calling it done

17. **Pictures before numbers.** A passing check does not see hair through a hat. Compare with `main` from the front, side, back and three
    quarters, near and at playing distance, in every style, with the same camera and light.
18. **Every combination, as one grid**: every style against every cover, every build, standing and leaning. Most faults are in the pair
    nobody opened.
19. **"It was already there" needs a picture of `main`**, not of the last commit of the branch.
20. **In the model viewer** with `[Showcase]`, its z-fight line in the same PR. Then `--zfightcheck <name>`, `--meshcheck`,
    `tools/shadercheck.sh` for a shader, `--flicker` for a fine pattern, and the `quick` tier on the last commit.
21. **A limit or baseline is raised only when the owner says so**, with the numbers of both sides in the PR.

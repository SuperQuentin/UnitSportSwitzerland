// The realistic styles' unpaved paths (#2732), called by body/road_real after common/real_surface: greyer gravel over
// trodden earth, darker and damp along the middle, its edge ragged and grown over instead of cut with a knife.
// surf.y is -1..1 across, width the ribbon's in metres (0: unknown, a junction's cap: no edge there). The width comes from
// derivatives and changes from triangle to triangle: it only says whether there is an edge, nothing is measured with it.

// The ground beside the path (Terrain/Earth/PathBeside, COLOR.a) and the world's height, written by body/road's vertex():
// x 0 stones, 0.3 woods, 0.55 turf, 0.8 meadow, 1 unknown.
#include "res://shaders/common/real_land.gdshaderinc"
#define REAL_BESIDE
varying vec2 real_beside;

// Not common/real_surface's noise: at the pattern points' thousands of metres its cells no longer met, and straight cuts
// ran across the path. `cell` divides 9600.
float path_noise(vec2 p, float cell) {
    return rg_noise(p, cell, 61.0);
}

// 1 on a mountain's stones, 0 in the valleys and where plants grow beside it.
float real_path_high() {
    return (1.0 - smoothstep(0.05, 0.3, real_beside.x > 0.9 ? 0.0 : real_beside.x)) * smoothstep(1700.0, 2200.0, real_beside.y);
}

// How far past its ragged edge a point is, 0..1. Painted as the ground beside it, never discarded: the drawn ground lies
// 0.35 m under every road (docs/notes/terrain/earth-world.md), a hole there is a trench.
float real_path_past(vec2 p, vec2 surf, float has_edge) {
    float in_ = 1.0 - abs(surf.y);
    float bite = path_noise(p, 1.0) * 0.24 + path_noise(p, 0.25) * 0.18;
    // high among the stones it is a track one walker wide, whatever breadth the map's class gives it
    bite += 0.30 * real_path_high();
    float soft = max(fwidth(surf.y), 0.03);
    return has_edge * (1.0 - smoothstep(-soft, soft, in_ - bite));
}

vec3 real_path(vec3 col, vec2 p, vec2 surf, float width, inout RealSurf s) {
    float n1 = path_noise(p, 5.0), n2 = path_noise(p, 1.0);
    // the baked sand, brought to a mountain path's grey
    vec3 grit = mix(col * vec3(0.66, 0.68, 0.72), vec3(0.235, 0.215, 0.185), 0.65);
    grit = mix(grit, vec3(0.165, 0.150, 0.128), real_path_high() * 0.8);   // the rock's own grit, no sand
    float stony = smoothstep(0.42, 0.66, n1 * 0.6 + n2 * 0.4);
    RealSurf other = s;
    vec3 dirt = real_lay(T_DIRT, p, 2.4, grit * vec3(0.86, 0.82, 0.76), 0.5, 1.0, s);
    vec3 stones = real_lay(T_GRAVEL, p, 1.7, grit, 0.5, 1.0, other);
    float grain = clamp(dot(stones, vec3(0.333)) / dot(grit, vec3(0.333)), 0.5, 1.5);
    // the pictures' holes and leaves came back every few metres
    vec3 c = max(mix(dirt, stones, stony), grit * 0.78);
    s.tilt = mix(s.tilt, other.tilt, stony);
    s.rough = mix(s.rough, other.rough, stony);
    s.ao = mix(s.ao, other.ao, stony);
    float has_edge = step(0.001, width) * (1.0 - smoothstep(5.0, 7.0, width));
    // where feet go it is trodden down and holds the water; by the place, not the length along: that starts anew each segment
    float trodden = exp(-pow(surf.y / 0.45, 2.0)) * smoothstep(0.35, 0.7, path_noise(p, 5.0)) * has_edge;
    c *= mix(1.0, 0.68, trodden);
    s.tilt *= 1.0 - 0.4 * trodden;
    c *= mix(0.85, 1.10, n1);

    // what the ground beside it is. Unknown: as unmapped ground is coloured, a meadow, then turf, then stones (Earth/PathBeside)
    float height = real_beside.y;
    float beside = real_beside.x > 0.9 ? (height < 2600.0 ? mix(0.8, 0.55, smoothstep(1700.0, 2100.0, height)) : 0.0) : real_beside.x;
    float pixel = max(length(s.dx), length(s.dy));
    float blades = mix(1.0, mix(0.55, 1.35, path_noise(p * vec2(1.0, 0.5), 0.02) * 0.6 + path_noise(p, 0.1) * 0.4), 1.0 - smoothstep(0.01, 0.05, pixel));
    // The strip's outer edge is the mesh's, a ruler's line: it goes unseen only where the strip has the very colour of the
    // ground there. So the ground's own rules (body/terrain_real), on its own noise: the cover's palette, then the land's tones
    vec2 q = vec2(p.x, -p.y);
    float g1 = rg_noise(q, 5.0, 3.0), g2 = rg_noise(q, 32.0, 4.0), g3 = rg_noise(q, 160.0, 5.0);
    float is_meadow = smoothstep(0.6, 0.75, beside), is_wood = 1.0 - smoothstep(0.35, 0.5, beside);
    vec3 plants = mix(vec3(0.078, 0.119, 0.040), mix(vec3(0.098, 0.188, 0.042), vec3(0.155, 0.188, 0.059), smoothstep(900.0, 1700.0, height)), is_meadow);
    plants = rg_land_colour(plants, 1.0, 1.0, 0.0, rg_parcel(q, 1.0, height) * is_meadow, g1, g2, g3);
    plants = rg_alpine(plants, height, g1, g2, g3);
    // measured beside the drawn ground: what its pictures' own colours make of the cover's
    plants *= mix(vec3(0.97, 1.05, 0.83), vec3(0.90, 0.83, 0.74), smoothstep(900.0, 1700.0, height));
    vec3 under_trees = vec3(1.42, 1.31, 0.80) * rg_land_colour(vec3(0.022, 0.068, 0.020), 1.0, 0.0, 1.0, vec2(0.0), g1, g2, g3);
    float open = smoothstep(0.45, 0.7, g1 * 0.4 + g2 * 0.6 + clamp((height - 1300.0) / 4000.0, 0.0, 0.15));   // grass under larches
    open = max(open, smoothstep(0.62, 0.8, g1));   // moss
    vec3 loose = mix(c, vec3(0.19, 0.175, 0.15) * grain, 0.85);              // the scree's own grey (body/terrain_real)
    vec3 litter = mix(vec3(0.060, 0.044, 0.027) * mix(0.7, 1.3, path_noise(p, 0.05)), under_trees * blades, open);   // needles and leaves
    float woods = smoothstep(0.05, 0.25, beside) * (1.0 - smoothstep(0.35, 0.5, beside));
    float green = smoothstep(0.35, 0.55, beside);
    // thin growth has bare places between
    green *= mix(smoothstep(0.35, 0.60, n2 * 0.5 + n1 * 0.5), 1.0, smoothstep(0.6, 0.8, beside));
    vec3 ground = mix(mix(loose, litter, woods), plants * blades, green);

    // it comes in from the sides, then takes over
    float grown = has_edge * smoothstep(0.55, 0.95, abs(surf.y) + (n2 - 0.5) * 0.4) * max(green, woods);
    c = mix(c, ground * 0.8, grown * 0.6);
    s.rough = max(s.rough, 0.9);
    return mix(c, ground, real_path_past(p, surf, has_edge));
}

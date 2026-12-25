// The realistic styles' unpaved paths (#2732), called by body/road_real after common/real_surface: greyer gravel over
// trodden earth, darker and damp along the middle, its edge ragged and grown over instead of cut with a knife.
// surf.y is -1..1 across, width the ribbon's in metres (0: unknown, a junction's cap: no edge there).

// How far past its ragged edge a point is, 0..1. Painted as grass, never discarded: the drawn ground lies 0.35 m under
// every road (docs/notes/terrain/earth-world.md), a hole there is a trench.
float real_path_past(vec2 p, vec2 surf, float width, float pixel) {
    if (width <= 0.0 || width > 5.0) return 0.0;
    float edge = (1.0 - abs(surf.y)) * width * 0.5;
    float bite = (real_noise(p / 0.9) * 0.55 + real_noise(p / 0.27) * 0.45) * min(0.55, width * 0.2);
    return 1.0 - smoothstep(-0.03 - pixel, 0.03 + pixel, edge - bite);
}

vec3 real_path(vec3 col, vec2 p, vec2 surf, float width, inout RealSurf s) {
    float n1 = real_noise(p / 4.7), n2 = real_noise(p / 1.1);
    // the baked sand, brought to a mountain path's grey
    vec3 grit = mix(col * vec3(0.66, 0.68, 0.72), vec3(0.235, 0.215, 0.185), 0.65);
    float stony = smoothstep(0.42, 0.66, n1 * 0.6 + n2 * 0.4);
    RealSurf other = s;
    vec3 dirt = real_lay(T_DIRT, p, 2.4, grit * vec3(0.86, 0.82, 0.76), 0.5, 1.0, s);
    vec3 stones = real_lay(T_GRAVEL, p, 1.7, grit, 0.5, 1.0, other);
    // the pictures' holes and leaves came back every few metres
    vec3 c = max(mix(dirt, stones, stony), grit * 0.6);
    s.tilt = mix(s.tilt, other.tilt, stony);
    s.rough = mix(s.rough, other.rough, stony);
    s.ao = mix(s.ao, other.ao, stony);
    float known = width > 0.0 ? 1.0 : 0.0;
    // where feet go it is trodden down and holds the water
    float trodden = exp(-pow(surf.y / 0.45, 2.0)) * smoothstep(0.35, 0.7, real_noise(vec2(surf.x / 6.0, surf.y * 1.5)));
    c *= mix(1.0, 0.68, trodden * known);
    s.tilt *= 1.0 - 0.4 * trodden * known;
    // grass and moss come in from the sides
    float edge = (1.0 - abs(surf.y)) * width * 0.5;
    float grown = known * (1.0 - smoothstep(0.10, 0.55, edge + (n2 - 0.5) * 0.5));
    c = mix(c, vec3(0.070, 0.088, 0.030) * mix(0.7, 1.3, real_noise(p / 0.07)), grown * 0.75);
    s.rough = max(s.rough, 0.9);
    c *= mix(0.85, 1.10, n1);
    // the meadow's own colour (common/real_land), blade by blade as far as one sees them
    float pixel = max(length(s.dx), length(s.dy));
    float blades = mix(1.0, mix(0.55, 1.35, real_noise(p / vec2(0.02, 0.06)) * 0.6 + real_noise(p / 0.11) * 0.4), 1.0 - smoothstep(0.01, 0.05, pixel));
    return mix(c, vec3(0.105, 0.125, 0.034) * blades, real_path_past(p, surf, width, pixel));
}

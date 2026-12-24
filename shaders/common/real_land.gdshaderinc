// What the realistic ground and the grass on it share (#2732): the noise that varies the land, and the cover's colour as
// a photo shows it. The grass takes its colour from here, so a meadow's blades and the meadow under them are one.
#ifndef COMMON_REAL_LAND
#define COMMON_REAL_LAND

float rg_hash(vec2 p) {
    vec3 q = fract(vec3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
}

// Value noise 0..1 on cells of `cell` metres (a divisor of 9600: pattern points repeat there).
float rg_noise(vec2 p, float cell, float seed) {
    p /= cell;
    float n = floor(9600.0 / cell + 0.5);
    vec2 i = floor(p), f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    vec4 k = mod(vec4(i, i + 1.0), n) + seed;
    return mix(mix(rg_hash(k.xy), rg_hash(k.zy), f.x), mix(rg_hash(k.xw), rg_hash(k.zw), f.x), f.y);
}

// The cover's colour (linear) from a game's palette to a photo's: a meadow is olive and darker than the palette's green
// (sunlit grass about sRGB 138,144,63), drier and lusher by the tens and the hundreds of metres.
// green: how much of it is plants; meadow: how much is grass. n1, n2, n3: rg_noise at 5, 32 and 160 m.
vec3 rg_land_colour(vec3 col, float green, float meadow, float forest, float n1, float n2, float n3) {
    float leaf = green * max(col.g - max(col.r, col.b), 0.0);
    col += vec3(0.62, -0.10, -0.10) * leaf * (1.0 - forest * 0.3);
    col.b *= 1.0 - 0.25 * meadow;
    float lush = n2 * 0.45 + n3 * 0.55 - 0.5;
    col *= mix(vec3(1.0), vec3(1.0 - lush * 0.55, 1.0 - lush * 0.22, 1.0 - lush * 0.35), meadow);
    return col;
}
#endif

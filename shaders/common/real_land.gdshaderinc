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

// Farm meadows are parcels, each mown on its own day: x how pale (-1 uncut and deep .. 1 fresh cut), y its mowing stripes
// (-1..1). Only on the gentle ground of the valleys and the pastures: `up` is the ground's up, y its height.
vec2 rg_parcel(vec2 p, float up, float y) {
    float farmed = smoothstep(0.90, 0.97, up) * (1.0 - smoothstep(1300.0, 1700.0, y));
    // rows of parcels 60 m deep, bent a little; every row starts elsewhere. Both sizes divide 9600
    p += (vec2(rg_noise(p, 192.0, 31.0), rg_noise(p, 192.0, 32.0)) - 0.5) * 50.0;
    float row = mod(floor(p.y / 60.0), 160.0);
    float x = p.x + rg_hash(vec2(row, 33.0)) * 120.0;
    vec2 cell = vec2(mod(floor(x / 120.0), 80.0), row);
    float own = rg_hash(cell + 35.0), kind = rg_hash(cell + 77.0);
    float tone = own < 0.28 ? 1.0 : own < 0.5 ? 0.35 : own < 0.78 ? -0.35 : -1.0;
    // a hedge's breadth of longer grass between two of them
    vec2 e = min(vec2(fract(x / 120.0), fract(p.y / 60.0)), 1.0 - vec2(fract(x / 120.0), fract(p.y / 60.0))) * vec2(120.0, 60.0);
    float inside = smoothstep(0.4, 2.0, min(e.x, e.y));
    float swath = sin((kind < 0.5 ? p.x : p.y) * 6.2831853 / 6.0);
    return vec2(mix(-0.6, tone, inside), smoothstep(-0.4, 0.4, swath) * 2.0 - 1.0) * vec2(farmed, farmed * inside * step(0.3, tone));
}

// The cover's colour (linear) from a game's palette to a photo's: a meadow is olive and darker than the palette's green
// (sunlit grass about sRGB 138,144,63), drier and lusher by the tens and the hundreds of metres.
// parcel: rg_parcel. green: how much of it is plants; meadow: how much is grass. n1, n2, n3: rg_noise at 5, 32 and 160 m.
vec3 rg_land_colour(vec3 col, float green, float meadow, float forest, vec2 parcel, float n1, float n2, float n3) {
    float leaf = green * max(col.g - max(col.r, col.b), 0.0);
    col += vec3(0.76, -0.18, -0.08) * leaf * (1.0 - forest * 0.3);
    col.b *= 1.0 - 0.25 * meadow;
    float lush = n2 * 0.45 + n3 * 0.55 - 0.5;
    col *= mix(vec3(1.0), vec3(1.0 - lush * 0.55, 1.0 - lush * 0.22, 1.0 - lush * 0.35), meadow);
    // cut grass is pale and yellow, uncut deep and full of leaf
    vec3 cut = parcel.x > 0.0 ? mix(vec3(1.0), vec3(1.13, 1.06, 1.18), parcel.x) : mix(vec3(1.0), vec3(0.80, 0.88, 0.82), -parcel.x);
    col *= mix(vec3(1.0), cut * (1.0 + parcel.y * 0.03), meadow);
    // a photo's meadow is less pure than the palette's, and a middle green with some straw: under the game's light it was lemon
    return mix(col, vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))), mix(0.12, 0.09, meadow) * green) * mix(vec3(1.0), vec3(0.70, 0.86, 0.88), meadow);
}

// The low country's grass, gardens and parks among it: the palette's green there is purer than the mountains', and beside a photo
// of a town it was lime. A little darker and greyer, back to the palette's by the height of the mountain pastures.
vec3 rg_lowland(vec3 col, float y) {
    float low = 1.0 - smoothstep(750.0, 1150.0, y);
    return mix(col, mix(col, vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))), 0.20) * 0.88, low);
}

// What a wood's floor is at a place, 0..1 each: x conifer needles (else leaves), y moss, z grass, where light gets in.
// `light`: how much more of it than a closed wood has. n0: rg_noise at 1.5 m.
vec3 rg_wood_floor(float y, float light, float n0, float n1, float n2, float n3) {
    return vec3(smoothstep(0.35, 0.6, n3 * 0.6 + n2 * 0.4 + clamp((y - 650.0) / 500.0, -0.3, 0.6)),
                smoothstep(0.55, 0.75, n1 * 0.7 + n0 * 0.3),
                smoothstep(0.42, 0.62, n1 * 0.4 + n2 * 0.6 + clamp((y - 1300.0) / 4000.0, 0.0, 0.15) + 0.22 * light));
}

const vec3 WOOD_GRASS = vec3(0.080, 0.110, 0.038);

// Its colour: grey-brown needles and leaves, moss, shaded grass.
vec3 rg_wood_floor_colour(vec3 is, float n2) {
    vec3 c = mix(vec3(0.098, 0.087, 0.061), vec3(0.082, 0.074, 0.057), is.x) * (1.0 + (n2 - 0.5) * 0.35);
    c = mix(c, vec3(0.066, 0.084, 0.034), is.y * 0.7);
    return mix(c, WOOD_GRASS, is.z * 0.9);
}

// Above the mown pastures no slope is one green: dwarf shrubs, dark, between dry straw-coloured grass and grey-green turf.
vec3 rg_alpine(vec3 col, float y, float n1, float n2, float n3) {
    float high = smoothstep(1950.0, 2100.0, y + (n3 - 0.5) * 100.0);
    float shrub = smoothstep(0.50, 0.66, n1 * 0.35 + n2 * 0.45 + n3 * 0.20);
    float straw = smoothstep(0.52, 0.72, (1.0 - n1) * 0.5 + (1.0 - n2) * 0.5);
    vec3 c = mix(col, vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))) * vec3(1.05, 1.0, 0.72), 0.55) * 0.88;
    c = mix(c, vec3(0.120, 0.104, 0.058), straw * 0.55);
    c = mix(c, vec3(0.036, 0.044, 0.023), shrub * 0.8);
    return mix(col, c, high);
}
#endif

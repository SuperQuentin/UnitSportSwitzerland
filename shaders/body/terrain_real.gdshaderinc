// The realistic styles' ground (#2732, docs/notes/styles/realistic.md): included by body/terrain under STYLE_REAL only.
// The baked cover colour says what the ground is (Terrain/CoverPalette) and its hue from afar; the packed material sets
// (assets/realistic/materials, Styles/RealGround) give the colour, height, normal and roughness up close.
// Two texture arrays, so any number of materials costs two samplers (the Mobile renderer's limit).

#include "res://shaders/common/real_land.gdshaderinc"

uniform sampler2DArray ground_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable; // colour, height
uniform sampler2DArray ground_nr : filter_linear_mipmap_anisotropic, repeat_enable;               // normal x, y, roughness
uniform float ground_scale = 1.0;        // over every material's own size
uniform float ground_own_colour = 1.0;   // over how much of a material's own colour shows, near
uniform float ground_relief = 1.0;       // over every material's normal strength
uniform float ground_gain = 1.0;         // the ground's albedo
uniform vec3 rock_limestone : source_color = vec3(0.54, 0.52, 0.485);
uniform vec3 rock_gneiss : source_color = vec3(0.425, 0.405, 0.375);
uniform float rock_region = 0.7;         // 0 limestone, 1 gneiss: where rock_map does not reach
uniform sampler2D rock_map : filter_linear, repeat_disable, hint_default_black; // Styles/RockRegions: x the kind, y 1 where it is known
global uniform vec3 real_rock_x;         // world x, z, 1 to the map's u
global uniform vec3 real_rock_y;         // and its v

// a glacier's own relief in metres, x along its flow (moraines), y the rest (crevasses): Terrain/Earth/IceRelief. The earth's leaves
// carry it, no other mesh does: their UVs are something else
uniform bool ice_baked = false;
varying vec2 ice_relief;

// the arrays' layers: the order of Styles/RealGround.Layers
const int G_MEADOW = 0;
const int G_PASTURE = 1;
const int G_ALPINE = 2;
const int G_NEEDLES = 3;
const int G_LITTER = 4;
const int G_SOIL = 5;
const int G_DIRT = 6;
const int G_SCREE = 7;
const int G_GRAVEL = 8;
const int G_PEBBLES = 9;
const int G_SNOW = 10;
const int G_ICE = 11;
const int G_LIMESTONE = 12;
const int G_GNEISS = 13;
const int G_ROCKFACE = 14;
const int G_ROCKFAR = 15;
const int G_MOSS = 16;
const int G_ASPHALT = 17;
const int G_SLABS = 18;
const int G_COUNT = 19;

// Pattern points repeat every 9.6 km and two neighbouring leaves may differ by a whole period (Terrain/Earth/LeafPattern):
// every size here, and every noise's cell, goes a whole number of times into 9600 m, or a seam would show there.
// metres a repeat; how much of the material's own colour shows near the eye; how strong its normal is
const float G_SIZE[19] = { 2.4, 2.5, 9.6, 1.6, 2.4, 3.2, 2.5, 2.0, 2.4, 2.4, 4.0, 7.5, 7.5, 7.5, 9.6, 64.0, 2.5, 3.0, 1.2 };
const float G_OWN[19] = { 0.28, 0.4, 0.22, 0.25, 0.16, 0.35, 0.65, 0.4, 0.45, 0.6, 0.15, 0.4, 0.3, 0.3, 0.3, 0.2, 0.35, 0.35, 0.3 };
// the material's own colour, brought to the light the others are taken in
const float G_GAIN[19] = { 0.95, 0.9, 0.8, 1.6, 0.50, 1.0, 1.0, 0.95, 0.75, 0.9, 1.0, 2.0, 1.0, 1.0, 1.0, 1.0, 0.9, 1.0, 1.0 };
const float G_BUMP[19] = { 0.8, 0.8, 0.9, 0.9, 0.9, 1.1, 0.8, 1.2, 0.8, 0.9, 0.35, 0.6, 1.2, 1.2, 1.2, 1.0, 0.9, 0.5, 0.35 };

float rg_line(float x, float seed) {
    float i = floor(x), f = fract(x);
    f = f * f * (3.0 - 2.0 * f);
    return mix(rg_hash(vec2(i, seed)), rg_hash(vec2(i + 1.0, seed)), f);
}

vec3 rg_srgb(vec3 c) {
    c = clamp(c, 0.0, 1.0);
    return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}

float rg_lum(vec3 c) {
    return dot(c, vec3(0.2126, 0.7152, 0.0722));
}

vec3 rg_mean(int layer) {
    return max(textureLod(ground_ah, vec3(0.5, 0.5, float(layer)), 12.0).rgb, vec3(0.015));
}

// One material at `at` (metres, `size` a repeat), its repeats hidden: patches a few repeats wide each take the picture from another place, blended
// where they meet by the pictures' heights. An offset, not a turn, so the normals stay right.
void rg_tap(int layer, vec2 at, float size, vec2 dx, vec2 dy, out vec4 ah, out vec3 nr) {
    vec2 uv = at / size;
    dx /= size;
    dy /= size;
    float k = rg_noise(at, size * 2.5, float(layer) * 7.0) * 7.0;
    float i = floor(k), f = fract(k);
    float l = float(layer);
    vec2 a = uv + sin(vec2(3.1, 7.3) * i), b = uv + sin(vec2(3.1, 7.3) * (i + 1.0));
    if (f < 0.3 || f > 0.7) {
        vec3 one = vec3(f < 0.3 ? a : b, l);
        ah = textureGrad(ground_ah, one, dx, dy);
        nr = textureGrad(ground_nr, one, dx, dy).rgb;
    } else {
        vec4 ca = textureGrad(ground_ah, vec3(a, l), dx, dy), cb = textureGrad(ground_ah, vec3(b, l), dx, dy);
        float w = smoothstep(0.3, 0.7, f);
        w = clamp((w - 0.5) * 2.0 + (cb.a - ca.a) * 1.5 * (1.0 - abs(w - 0.5) * 2.0) + 0.5, 0.0, 1.0);
        ah = mix(ca, cb, w);
        nr = mix(textureGrad(ground_nr, vec3(a, l), dx, dy).rgb, textureGrad(ground_nr, vec3(b, l), dx, dy).rgb, w);
    }
}

// A material on the ground seen from above: colour (its own and the cover's, by distance), height, normal x and z, roughness.
void rg_layer(int layer, vec2 p, vec2 px, vec2 py, vec3 cover, float near, out vec4 ah, out vec3 nr) {
    float size = G_SIZE[layer] * ground_scale;
    rg_tap(layer, p, size, px, py, ah, nr);
    vec3 mean = rg_mean(layer);
    bool laid = layer >= G_ASPHALT;
    // from a little way off, the same picture ten times the size keeps patches in it where the near one has gone flat
    float big = size * 10.0;
    // its place wanders, and it fades where many repeats come into view: on a slope 2 km off they made ripples
    vec2 stray = vec2(rg_noise(p, 192.0, 41.0), rg_noise(p, 192.0, 42.0)) * 90.0;
    float patches = laid ? 1.0 : rg_lum(textureGrad(ground_ah, vec3((p + stray) / big, float(layer)), px / big, py / big).rgb) / rg_lum(mean);
    float wide = 1.0 - smoothstep(big * 0.004, big * 0.03, max(length(px), length(py)));
    patches = mix(1.0, patches, mix(0.7, 0.3, near) * wide);
    float own = clamp(G_OWN[layer] * ground_own_colour, 0.0, 1.0) * mix(0.45, 1.0, near);
    // the cover's hue takes the picture's light and dark only: its colours over another hue came out violet
    float grain = rg_lum(ah.rgb) / rg_lum(mean);
    if (layer == G_SNOW) {
        // clean snow: the picture's grit and thaw holes stay out of it
        grain = clamp(mix(1.0, grain, 0.35), 0.93, 1.05);
        own = 0.0;
        patches = clamp(patches, 0.96, 1.03);
    } else if (layer == G_ICE) {
        // from afar the crevasses and the grit carry the ice, not the picture, whose repeats showed
        grain = mix(1.0, grain, mix(0.25, 1.0, near));
        own *= near;
        patches = 1.0;
    } else if (laid) {
        // joints a few pixels wide rippled across a square seen flat on
        grain = mix(1.0, grain, 1.0 - smoothstep(12.0, 70.0, max(length(px), length(py)) * 1000.0));
        if (layer == G_ASPHALT) {
            // its grit alone: its stains and cracks came back all over a square, and seen flat on they were streaks of oil.
            // Against the same picture 40 cm a pixel, nothing larger than that is left
            vec4 soft; vec3 unused;
            rg_tap(layer, p, size, vec2(0.4, 0.0), vec2(0.0, 0.4), soft, unused);
            grain = mix(1.0, clamp(rg_lum(ah.rgb) / max(rg_lum(soft.rgb), 0.01), 0.75, 1.3), 1.0 - smoothstep(8.0, 40.0, max(length(px), length(py)) * 1000.0));
            own = 0.0;
            // its height too: the stains are in it as well, and as hollows in the ground's shade they were back
            ah.a = clamp(0.5 + (ah.a - soft.a) * 0.6, 0.0, 1.0);
        }
    }
    ah.rgb = mix(cover * grain, ah.rgb * G_GAIN[layer], own) * patches;
    nr.xy = (nr.xy * 2.0 - 1.0) * G_BUMP[layer] * ground_relief;
}

// Rock beds: how light the bed at this height is (0..1), its beds dipping and thinning along the wall. `fine` fades the thin ones.
float rg_beds(float y, vec2 p, float fine) {
    float h = y + (rg_noise(p, 640.0, 1.0) - 0.5) * 150.0 + (rg_noise(p, 40.0, 2.0) - 0.5) * 7.0;
    float b = rg_line(h / 46.0, 3.0) * 0.4 + rg_line(h / 13.0, 5.0) * 0.35;
    return b + mix(0.125, rg_line(h / 2.7, 9.0) * 0.25, fine);
}

// Streaks along the way the ice flows, which is down its slope: 0..1, some 45 m wide and ten times as long. Eight fixed
// directions, blended by how near the slope is to each. They are whole numbers, so a point 9600 m on reads the same
const vec2 FLOW[8] = { vec2(1.0, 0.0), vec2(2.0, 1.0), vec2(1.0, 1.0), vec2(1.0, 2.0), vec2(0.0, 1.0), vec2(-1.0, 2.0), vec2(-1.0, 1.0), vec2(-2.0, 1.0) };
float rg_streaks(vec2 p, vec2 down, float seed) {
    float sum = 0.0, all = 1e-4;
    for (int i = 0; i < 8; i++) {
        vec2 v = FLOW[i];
        float len = length(v), w = smoothstep(0.90, 1.0, abs(dot(down, v)) / len);
        if (w <= 0.0) continue;
        float cell = len < 1.2 ? 48.0 : len < 2.0 ? 64.0 : 96.0;
        float n = 960.0 / cell;   // the lattice's own period, both ways
        vec2 q = vec2(dot(p, v) / (cell * 10.0), dot(p, vec2(-v.y, v.x)) / cell);
        vec2 c = floor(q), f = q - c;
        f = f * f * (3.0 - 2.0 * f);
        vec4 k = mod(vec4(c, c + 1.0), n) + seed + float(i) * 23.0;
        sum += w * mix(mix(rg_hash(k.xy), rg_hash(k.zy), f.x), mix(rg_hash(k.xw), rg_hash(k.zw), f.x), f.y);
        all += w;
    }
    return sum / all;
}

// Everything the ground is here. `n` comes in as the smoothed world normal and leaves with the material's relief.
// `pattern`: CoverPalette's code (2: a vineyard). `facing`: the ground's normal along the way to the eye, 0 seen edge-on. `turn`: the pattern space's x axis in the mesh's frame.
void real_ground(inout vec3 col, inout vec3 n, vec3 pos, vec2 p, float dist, float facing, int pattern, out float rough, out float spec, out float cavity) {
    vec2 px = dFdx(p), py = dFdy(p);
    float dyx = dFdx(pos.y), dyy = dFdy(pos.y);
    float pixel = max(length(px), length(py));
    pixel = max(pixel, max(abs(dyx), abs(dyy)));

    // a pattern finer than a pixel would only sparkle there: it fades to its mean
    // what the cover's colour says: the palette's jitter is the same in all three channels, so the differences are clean
    vec3 s = rg_srgb(col);
    float rb = s.r - s.b, gr = s.g - s.r, luma = dot(s, vec3(0.333));
    float n1 = mix(rg_noise(p, 5.0, 3.0), 0.5, smoothstep(1.2, 4.0, pixel)), n2 = mix(rg_noise(p, 32.0, 4.0), 0.5, smoothstep(8.0, 25.0, pixel)), n3 = rg_noise(p, 160.0, 5.0);
    // where the permanent snow begins the palette fades to white: patches of snow there, not pale grass
    // the edge follows the ground's own metres, not the mesh's cells: strong noise, but only on colours on their way to white
    float n0 = mix(rg_noise(p, 1.5, 15.0), 0.5, smoothstep(0.4, 1.2, pixel));
    float n12 = rg_noise(p, 12.0, 16.0);
    float torn = (n0 - 0.5) * 0.09 + (n1 - 0.5) * 0.22 + (n12 - 0.5) * 0.16 * (1.0 - smoothstep(3.0, 10.0, pixel));
    float snow = smoothstep(-0.03, 0.03, luma + torn * smoothstep(0.56, 0.68, luma) * (1.0 - smoothstep(0.74, 0.81, luma)) - 0.755) * (1.0 - smoothstep(0.12, 0.2, rb));
    // old snow and ice end dirty, thin and wet: no white line round them. The mapped edge is where the colour changes by a
    // tenth and more a metre; inside a snowfield only the jitter does, far less
    float edge_here = smoothstep(0.03, 0.09, length(vec2(dFdx(luma), dFdy(luma))) / max(pixel, 1e-3)) * (1.0 - smoothstep(0.8, 2.0, pixel));
    float dirty = snow * max(1.0 - smoothstep(0.75, 0.82, luma), edge_here * (1.0 - smoothstep(0.86, 0.90, luma)));
    float ice = snow * (1.0 - smoothstep(-0.07, -0.055, rb)) * smoothstep(0.860, 0.870, luma);   // glacier 0.87-0.93, old snow 0.81-0.87: no wider, or single cells flip
    // the ice goes on to its very edge
    ice = max(ice, snow * edge_here * (1.0 - smoothstep(-0.05, -0.03, rb)));
    float rest = 1.0 - snow;
    float bed = rest * (1.0 - smoothstep(-0.12, -0.05, rb));
    rest -= bed;
    float paved = rest * (1.0 - smoothstep(0.036, 0.05, abs(rb))) * (1.0 - smoothstep(0.018, 0.03, abs(gr)));
    rest -= paved;
    // a town's cuttings and mounds are banks of grass: paving does not lie on a slope, and a cliff has no place there
    float bank = paved * (1.0 - smoothstep(0.80, 0.90, n.y)) * (1.0 - smoothstep(800.0, 1000.0, pos.y));   // higher up grey is rock
    paved -= bank;
    // on its way to the permanent snow's white (CoverPalette.SnowLine) rock passes through a paving's grey: a pale band
    // along one height, toothed by the mesh. Nothing is paved up there
    float cap = paved * smoothstep(2850.0, 2900.0, pos.y);
    // and ice mixed with the stones beside it is paving's grey too, a pale line round every island in a glacier. Up there
    // nothing laid is that light but a gallery's concrete roof, which turns to stone with it
    float rim = paved * smoothstep(0.52, 0.56, luma) * smoothstep(1500.0, 1700.0, pos.y);
    paved -= cap;
    rim = min(rim, paved);
    paved -= rim;
    float dry = rest * smoothstep(0.19, 0.24, rb) * (1.0 - smoothstep(-0.03, 0.0, gr));
    rest -= dry;
    float stone = rest * (1.0 - smoothstep(-0.028, -0.008, gr));
    rest -= stone;
    float vine = pattern == 2 ? rest : 0.0;
    rest -= vine;
    // between plants and snow the colours pass through a pale green nothing has: what the ice left there is grit and stones
    // (every plant is redder than it is blue, or as dark as a wood; the jitter moves luma by 0.03 a vertex, so no limit
    // may lie that close to a cover's own colour, or single cells show)
    float bared = rest * smoothstep(0.01, 0.03, gr) * max(smoothstep(0.49, 0.56, luma) * (1.0 - smoothstep(0.13, 0.2, rb)),
                  smoothstep(0.27, 0.40, luma + (n1 - 0.5) * 0.06) * (1.0 - smoothstep(0.0, 0.03, rb)));
    rest -= bared;
    stone += bared + cap + rim;
    bared += cap + rim;
    // what a glacier carries and has just laid down: Terrain/Earth/IceDebris marks it by a red no cover has
    float debris = stone * smoothstep(0.040, 0.055, -gr);
    // the wood's edge wanders by some metres, grass under its last trees
    // brightness alone does not tell a wood from a dark vertex of a meadow (it did: brown blobs all over them); a wood is
    // also less red against its blue. Wood 0.21-0.29, meadow and park 0.35-0.40, the jitter 0.03
    // at its edge the colour runs over some ten metres (Terrain/Earth/WoodEdge): the noise cuts an uneven line through that
    float shade = luma + rb * 0.5 + (n1 - 0.5) * 0.055 + (n12 - 0.5) * 0.045 + (n0 - 0.5) * 0.02;
    float forest = rest * smoothstep(0.05, 0.10, gr) * (1.0 - smoothstep(0.315, 0.345, shade));
    rest -= forest;
    float turf = rest * (1.0 - smoothstep(0.0, 0.11, gr + (n2 - 0.5) * 0.05));
    // on its way from paving to grass the colour is about as green as an alpine turf, and drew a brown strip along every street and
    // car park. A turf, heath or stubble is redder with it (rb - gr: 0.09 and more, such a blend 0.02 at most): below the alps
    // what is not is grass
    turf *= mix(smoothstep(0.025, 0.07, rb - gr), 1.0, smoothstep(1800.0, 2050.0, pos.y));
    float grass = rest - turf;
    float yard = stone * smoothstep(0.09, 0.115, rb);
    stone -= yard;
    // mapped rock and scree under the last plants' height is heath and turf with boulders and bare places between
    // from afar one sees through it to the stones: a cut edge there drew worms
    float soft = 0.10 * smoothstep(0.8, 5.0, pixel);
    // seen flat on a pixel is long but narrow: by its length the finer noise went, and smooth dark blots 30-50 m wide were left
    float narrow = max(sqrt(abs(px.x * py.y - px.y * py.x)), pixel * 0.25);
    float broken = (n12 - 0.5) * 0.34 * (1.0 - smoothstep(3.0, 9.0, narrow)) + (rg_noise(p, 5.0, 3.0) - 0.5) * 0.24 * (1.0 - smoothstep(1.2, 4.0, narrow)) * smoothstep(1.2, 4.0, pixel);
    float heath = stone * smoothstep(0.30 - soft, 0.48 + soft, n1 * 0.28 + n2 * 0.42 + n3 * 0.30 + (n0 - 0.5) * 0.22 + broken) * (1.0 - smoothstep(2500.0, 2850.0, pos.y + (n3 - 0.5) * 300.0))
                  * smoothstep(0.72, 0.88, n.y + (n1 - 0.5) * 0.10) * (1.0 - smoothstep(0.0, 0.6, debris))
                  * (1.0 - smoothstep(0.555, 0.60, luma));   // lighter than any stones: a cell half ice
    stone -= heath;

    float w[19];
    for (int i = 0; i < G_COUNT; i++) w[i] = 0.0;
    float worn = smoothstep(0.35, 0.75, n1 * 0.45 + n2 * 0.55);
    w[G_MEADOW] = grass * mix(1.0, 0.25, worn);
    w[G_PASTURE] = grass * mix(0.25, 1.0, worn) + turf * 0.35;
    w[G_ALPINE] = turf + heath;
    // under larch and in clearings grass comes through, more with the height, and wherever light gets in: along the wood's
    // edge and in a thin wood, which the cover paints lighter
    vec3 wood = rg_wood_floor(pos.y, smoothstep(0.215, 0.30, luma + rb * 0.5), n0, n1, n2, n3);
    float conifer = wood.x, moss = wood.y, open = wood.z;
    w[G_NEEDLES] = forest * conifer * (1.0 - open * 0.7);
    w[G_LITTER] = forest * (1.0 - conifer) * (1.0 - open * 0.5);
    w[G_PASTURE] += forest * open * 0.9;
    w[G_PASTURE] += bank;
    w[G_MOSS] = forest * moss * (1.0 - open * 0.6);
    // a vineyard: bare soil under the vines, grass sown between every other row
    float strip = 0.0, in_leaf = vine * smoothstep(80.0, 170.0, dist);   // where the drawn rows sink into the ground (220 m, 180 m)
    if (vine > 0.0) {
        float row = abs(fract(p.x / vine_row_spacing) - 0.5) * 2.0;
        float legible = 1.0 - smoothstep(0.3, 1.2, pixel);
        strip = mix(0.30, smoothstep(0.55, 0.85, row + (n1 - 0.5) * 0.3), legible) * (1.0 - in_leaf);   // in leaf, the rows nearly close
        w[G_SOIL] = vine * strip;
        w[G_PASTURE] += vine * (1.0 - strip);
    }
    w[G_DIRT] = dry;
    // gravel and grit lie in pockets between the big stones
    float fines = smoothstep(0.52, 0.72, n1 * 0.6 + rg_noise(p, 15.0, 17.0) * 0.4);
    w[G_SCREE] = stone * (1.0 - fines * 0.8);   // the bared ground too
    w[G_GRAVEL] = stone * fines * 0.8;
    w[G_ROCKFAR] = stone * smoothstep(0.45, 0.7, n2) * 0.9;
    w[G_GRAVEL] += yard;
    w[G_PEBBLES] = bed;
    w[G_SNOW] = snow - ice;
    w[G_ICE] = ice;
    // a town is asphalt up to its walls, paler than a road's (CoverClass.TownPaving, 0.49); only poured concrete is lighter (0.59)
    float slab = smoothstep(0.53, 0.57, luma), town = smoothstep(0.40, 0.46, luma) * (1.0 - slab);
    w[G_ASPHALT] = paved * (1.0 - slab);
    w[G_SLABS] = paved * slab;

    // the two strongest, and what the third leaves: no line where the second and the third change places
    int a = 0, b = 1;
    float wa = -1.0, wb = -1.0, wc = -1.0;
    for (int i = 0; i < G_COUNT; i++) {
        if (w[i] > wa) { wc = wb; wb = wa; b = a; wa = w[i]; a = i; }
        else if (w[i] > wb) { wc = wb; wb = w[i]; b = i; }
        else if (w[i] > wc) wc = w[i];
    }
    float share = clamp((wb - max(wc, 0.0)) / max(wa + wb - 2.0 * max(wc, 0.0), 1e-4), 0.0, 0.5);

    // the cover's own colour, as a photo shows it (common/real_land)
    vec3 cover = col * mix(1.0, 0.45, smoothstep(0.5, 0.75, luma) * (1.0 - snow) * (1.0 - paved) * (1.0 - stone - yard) * (1.0 - dry));
    cover = mix(cover, vec3(0.20, 0.185, 0.155), bared);
    cover = rg_land_colour(cover, grass + turf + forest + vine, grass + turf, forest, rg_parcel(p, n.y, pos.y) * grass, n1, n2, n3);
    cover = mix(cover, rg_alpine(rg_lowland(cover, pos.y), pos.y, n1, n2, n3), grass + turf);
    // near by a wood's colour is its floor's: grey-brown needles and leaves, moss, grass where light gets in (the pictures' own
    // leaves are orange). Further off it stands for the trees
    float close_by = 1.0 - smoothstep(200.0, 600.0, dist);
    cover = mix(cover, rg_wood_floor_colour(wood, n2), forest * close_by);
    // meadow with some of the wood's colour in it came out lime: it goes over to the shaded grass (greener ground is a park)
    cover = mix(cover, WOOD_GRASS, grass * close_by * (1.0 - smoothstep(0.340, 0.388, luma + rb * 0.5)) * (1.0 - smoothstep(0.145, 0.165, gr)));
    // stones as light as the palette's shone like sand: weathered they are a fifth white, and never one tone over a slope
    cover *= mix(1.0, 0.74 * (1.0 + (n3 - 0.5) * 0.35 + (n2 - 0.5) * 0.30), (stone + heath) * (1.0 - bared));
    cover = mix(cover, vec3(0.135, 0.125, 0.108) * (1.0 + (n2 - 0.5) * 0.3), min(debris * 1.2, 1.0));
    vec3 laid_town = vec3(0.150, 0.142, 0.128) * (1.0 + (n2 - 0.5) * 0.08);
    // over the Atlantic (the rock map's own measure of how far west: -17 in Ontario, -2 in Brittany) a pavement is pale
    // concrete, cut into flags of 1.5 m
    float overseas = 1.0 - smoothstep(-6.0, -5.0, dot(real_rock_x, vec3(pos.x, pos.z, 1.0)));
    if (overseas > 0.0 && paved * town > 0.0) {
        vec2 flag = p / 1.5, joint = abs(fract(flag) - 0.5), blur = max(abs(px), abs(py)) / 1.5;
        // a joint is a centimetre wide: spread over a wider pixel it is that much fainter, or every line is as thick and black
        // as a kerb, and each fall of the ground shows as a bend in it
        vec2 cut = smoothstep(vec2(0.488) - blur, vec2(0.496), joint) * (1.0 - smoothstep(vec2(0.05), vec2(0.35), blur)) * 0.010 / (0.010 + blur);
        vec2 k = mod(floor(flag), 6400.0);
        vec3 concrete = vec3(0.300, 0.290, 0.268) * (1.0 + (rg_hash(k) - 0.5) * 0.05 + (n2 - 0.5) * 0.06) * (1.0 - 0.45 * max(cut.x, cut.y));
        laid_town = mix(laid_town, concrete, overseas);
    }
    cover = mix(cover, laid_town, paved * town);
    // a vineyard is its leaves, and the brown soil between them
    vec3 leaves = vec3(0.052, 0.092, 0.020) * (1.0 + rg_parcel(p, 1.0, 0.0).x * 0.25 + (n2 - 0.5) * 0.3 + (n3 - 0.5) * 0.3);
    // further off the ground stands for the rows themselves: leaves only, and from above the shade between them too
    // (measured on the drawn rows: 0.6 from above, as light as a leaf seen along the slope)
    leaves = mix(leaves, leaves * vec3(1.0, 1.03, 0.6) * mix(1.0, 0.62, smoothstep(0.08, 0.42, facing)), in_leaf);
    // a whole slope of them is olive, with the soil and the grass of every other row in it
    float slope_off = smoothstep(200.0, 700.0, dist);
    leaves *= mix(vec3(1.0), vec3(1.17, 1.02, 1.45), slope_off * vine);
    if (slope_off * vine > 0.0) {
        // the rows stay legible as lines, every second, fourth, eighth of them as they come closer than a few pixels
        float lod = max(log2(max(max(abs(px.x), abs(py.x)) * 5.0 / vine_row_spacing, 1e-3)), 0.0);
        float every = vine_row_spacing * exp2(floor(lod));
        float line = mix(smoothstep(0.5, 0.95, abs(fract(p.x / every) - 0.5) * 2.0), smoothstep(0.5, 0.95, abs(fract(p.x / every * 0.5) - 0.5) * 2.0), fract(lod));
        leaves *= 1.0 - (line - 0.27) * 0.18 * slope_off * (1.0 - smoothstep(3.0, 4.0, lod));
    }
    cover = mix(cover, mix(leaves, vec3(0.115, 0.088, 0.058), strip * 0.85), vine * mix(0.9, 1.0, in_leaf));
    cover = mix(cover, vec3(0.090, 0.125, 0.035), bank);
    cover = mix(cover, mix(vec3(0.027, 0.037, 0.016), vec3(0.060, 0.066, 0.034), smoothstep(0.35, 0.75, n2 * 0.6 + n1 * 0.4)), heath * 0.92);
    cover = mix(cover, vec3(0.24, 0.23, 0.215), dirty * 0.85);
    cover *= 1.0 + (n1 - 0.5) * 0.14 * (1.0 - snow) * (1.0 - paved * 0.8);

    float near = 1.0 - smoothstep(25.0, 220.0, dist);
    vec4 ah; vec3 nr;
    rg_layer(a, p, px, py, cover, near, ah, nr);
    if (share > 0.02) {
        vec4 bh; vec3 br;
        rg_layer(b, p, px, py, cover, near, bh, br);
        // the taller of the two shows first; far off, where heights are averaged, a plain mix
        // plants give way to each other over metres, hard ground at an edge
        float hard = max(max(stone, yard), max(paved, snow));
        float t = clamp((share - 0.5) * mix(1.8, 3.0, hard) + (bh.a - ah.a) * mix(1.1, 2.2, hard) + 0.5, 0.0, 1.0);
        t = mix(share, t * smoothstep(0.02, 0.12, share), near);
        ah = mix(ah, bh, t);
        nr = mix(nr, br, t);
    }
    vec3 g = ah.rgb;
    rough = nr.z;
    cavity = mix(1.0, 0.55 + 0.45 * smoothstep(0.1, 0.55, ah.a), near * (1.0 - snow));
    float relief = 1.0 - smoothstep(60.0, 400.0, dist);
    vec2 tilt = pattern_turn(vec2(nr.x, -nr.y)) * relief;
    vec3 ground_n = normalize(n + vec3(tilt.x, 0.0, tilt.y));

    // glacier ice: crevasses across the flow, so along the contours, blue in their depth, grit between them
    if (ice > 0.01) {
        float bend = (rg_noise(p, 60.0, 6.0) - 0.5) * 16.0 + (rg_noise(p, 12.0, 7.0) - 0.5) * 4.0;
        float crack = 1.0 - smoothstep(0.03, 0.16, abs(fract((pos.y + bend) / mix(2.5, 7.0, smoothstep(0.98, 0.85, n.y))) - 0.5));
        // broken along their length: a crevasse is tens of metres long, not a line round the mountain
        crack *= smoothstep(0.985, 0.93, n.y) * smoothstep(0.42, 0.62, rg_noise(p, 24.0, 12.0) * 0.6 + n2 * 0.4) * (1.0 - smoothstep(0.7, 3.5, pixel));
        // grit melted out of the ice, in long smears and by the hundreds of metres
        float grit = smoothstep(0.42, 0.66, n3 * 0.45 + rg_noise(p, 60.0, 13.0) * 0.3 + n1 * 0.25);
        vec3 body = mix(vec3(0.255, 0.285, 0.315), vec3(0.125, 0.12, 0.11), grit * 0.7);
        // the moraines the ice carries down with it, dark bands along its flow; none where fresh snow still feeds it
        vec2 fx = pattern_turn(vec2(1.0, 0.0));
        vec2 down = vec2(dot(n.xz, fx), dot(n.xz, vec2(-fx.y, fx.x)));
        float flows = smoothstep(0.012, 0.035, length(down)) * smoothstep(0.82, 0.92, n.y) * (1.0 - smoothstep(2700.0, 3000.0, pos.y));
        if (ice_baked) {
            float bare_ice = 1.0 - smoothstep(2800.0, 3200.0, pos.y);
            float ridge = ice_relief.x + (n1 - 0.5) * 0.7 + (n0 - 0.5) * 0.4, rest_up = ice_relief.y;
            body *= 1.0 - 0.30 * smoothstep(-0.4, 0.8, ridge) * bare_ice;
            body = mix(body, vec3(0.075, 0.069, 0.061), smoothstep(0.55, 1.45, ridge) * 0.94 * bare_ice);
            // light on a crevasse field's crests, blue-grey shade in it
            body *= 1.0 + 0.25 * smoothstep(0.3, 1.6, rest_up) * bare_ice;
            body = mix(body, vec3(0.085, 0.125, 0.155), smoothstep(-0.3, -1.6, rest_up) * 0.75);
        } else if (flows > 0.0) {
            float band = rg_streaks(p, down / max(length(down), 1e-4), 51.0) + (n1 - 0.5) * 0.10;
            body = mix(body, vec3(0.070, 0.065, 0.058), smoothstep(0.52, 0.62, band) * 0.9 * flows);
            body *= 1.0 - 0.35 * flows * smoothstep(0.38, 0.52, band);
        }
        body = mix(body, vec3(0.10, 0.27, 0.36), crack * 0.85);
        g = mix(g, body * clamp(rg_lum(g) / max(rg_lum(cover), 0.05), 0.75, 1.2), ice);
        rough = mix(rough, 0.45, ice * 0.6);
        g = mix(g, vec3(0.20, 0.19, 0.175) * clamp(rg_lum(g) / 0.45, 0.6, 1.4), dirty * 0.8);
    }

    // steep ground is rock whatever the map says, the edge broken by the ground's own unevenness; snow holds a little steeper
    float edge = (n1 - 0.5) * 0.10 + (n2 - 0.5) * 0.10 + (ah.a - 0.5) * 0.08 * near;
    // in the low country soil and grass hold on banks where a mountain's would be rock
    float held = 0.14 * (1.0 - smoothstep(500.0, 1000.0, pos.y)) * (1.0 - stone);
    // far off the mesh is coarse: a green crest cut across its cells turned into a comb of rock teeth. The map knows real walls
    held = max(held, mix(0.20, 0.32, smoothstep(600.0, 1200.0, dist)) * smoothstep(150.0, 600.0, dist) * (grass + turf + forest));
    float rock = (1.0 - smoothstep(0.50, 0.66, n.y + edge + held + snow * 0.08)) * (1.0 - bank);
    // in summer snow lies only where it is not steep, on less and less the lower: a peak is dark rock with white between.
    // More of it on the side away from the sun (world -z is north); the coarse mesh far off is flatter than the mountain is
    float lies = mix(0.96, 0.84, smoothstep(2900.0, 4100.0, pos.y)) + (n3 - 0.5) * 0.12 + (n2 - 0.5) * 0.08
                 + n.z * 0.12 + 0.03 * smoothstep(1000.0, 6000.0, dist);
    lies = clamp(lies, 0.72, 0.985);
    // ice too falls off a wall, though it holds on far steeper ground than snow does
    float melted = (snow - ice) * (1.0 - smoothstep(lies - 0.05, lies + 0.05, n.y + edge)) + ice * (1.0 - smoothstep(0.70, 0.80, n.y + edge));
    rock = max(rock, melted);
    // mapped rock is bare on a mild slope too, scree lies where it could not stay on a wall
    rock = max(rock, stone * (1.0 - smoothstep(0.70, 0.84, n.y + edge)));
    if (rock > 0.01) {
        // the wall in the pattern's own axes
        vec2 ax = pattern_turn(vec2(1.0, 0.0));
        vec3 q = vec3(dot(n.xz, ax), n.y, dot(n.xz, vec2(-ax.y, ax.x)));
        vec3 bw = pow(abs(q), vec3(6.0));
        bw /= bw.x + bw.y + bw.z;
        vec3 at = vec3(pos.x, pos.z, 1.0);
        vec2 known = textureLod(rock_map, vec2(dot(real_rock_x, at), dot(real_rock_y, at)), 0.0).rg;
        float region = clamp(mix(rock_region, known.x, known.y) + (n3 - 0.5) * 0.25, 0.0, 1.0);
        int face = region > 0.5 ? G_GNEISS : G_LIMESTONE;
        float fine = 1.0 - smoothstep(0.6, 2.6, pixel);
        vec3 grain = vec3(0.0); vec3 bump = vec3(0.0); float height = 0.0;
        // near: the rock's own picture; from a few tens of metres a mountain side seen from the air, at two sizes
        float close = 1.0 - smoothstep(20.0, 160.0, dist);
        for (int axis = 0; axis < 3; axis++) {
            if (bw[axis] < 0.06) continue;
            vec2 uv = axis == 0 ? vec2(p.y, -pos.y) : axis == 1 ? p : vec2(p.x, -pos.y);
            vec2 ux = axis == 0 ? vec2(px.y, -dyx) : axis == 1 ? px : vec2(px.x, -dyx);
            vec2 uy = axis == 0 ? vec2(py.y, -dyy) : axis == 1 ? py : vec2(py.x, -dyy);
            vec3 t = vec3(0.0), tilt3 = vec3(0.0);
            vec4 c; vec3 r;
            float far_size = 64.0, wide = 400.0;
            vec3 far_mean = rg_mean(G_ROCKFAR);
            // leaned by patches, so the repeats never line up in rows across a mountain
            vec2 lean = vec2(rg_noise(uv, 150.0, 8.0) - 0.5, rg_noise(uv, 192.0, 9.0) - 0.5) * 70.0;
            vec4 fc; vec3 fn;
            rg_tap(G_ROCKFAR, uv + lean, far_size, ux, uy, fc, fn);
            float fg = rg_lum(fc.rgb) / rg_lum(far_mean);
            float wg = rg_lum(textureGrad(ground_ah, vec3((uv + lean * 3.0) / wide + 0.3, float(G_ROCKFACE)), ux / wide, uy / wide).rgb) / rg_lum(rg_mean(G_ROCKFACE));
            t = vec3(mix(1.0, fg, 0.8) * mix(1.0, wg, 0.8));
            vec2 slope = (fn.xy * 2.0 - 1.0) * 0.9;
            if (close > 0.0) {
                float size = G_SIZE[face];
                rg_tap(face, uv, size, ux, uy, c, r);
                t *= mix(1.0, rg_lum(c.rgb) / rg_lum(rg_mean(face)), close * 0.85);
                slope += (r.xy * 2.0 - 1.0) * G_BUMP[face] * close;
                height += c.a * bw[axis];
            }
            // the picture's x and up on this face, back to three axes
            tilt3 = axis == 0 ? vec3(0.0, slope.y, slope.x) : axis == 1 ? vec3(slope.x, 0.0, -slope.y) : vec3(slope.x, slope.y, 0.0);
            grain += t * bw[axis];
            bump += tilt3 * bw[axis];
        }
        float kept = max(step(0.06, bw.x) * bw.x + step(0.06, bw.y) * bw.y + step(0.06, bw.z) * bw.z, 0.2);
        grain /= kept;
        bump /= kept;
        // the beds: strong in limestone, faint in gneiss; a bed's top catches the light and what grows
        float beds = rg_beds(pos.y, p, fine);
        float up = rg_beds(pos.y + 1.6, p, fine);
        float layered = mix(1.0, 0.45, region) * (1.0 - smoothstep(12.0, 60.0, pixel));
        bump.y += (beds - up) * 2.2 * layered;
        vec3 stone_col = mix(rock_limestone, rock_gneiss, region);
        stone_col *= 1.0 + (beds - 0.5) * 0.6 * layered;
        // water stains run down a wall, lichen and iron warm it by patches
        float stain = rg_noise(vec2(p.x + p.y, pos.y * 0.07), 3.2, 10.0) * rg_noise(vec2(p.x - p.y, pos.y * 0.1), 9.6, 11.0);
        stone_col *= 1.0 - 0.35 * smoothstep(0.3, 0.65, stain) * (1.0 - bw.y);
        stone_col *= mix(vec3(1.0), vec3(1.16, 0.92, 0.68), smoothstep(0.5, 0.8, n2 * 0.4 + n3 * 0.6) * mix(0.30, 0.45, region));
        vec3 wall = stone_col * grain;
        // the ledges: grass and moss under the tree line's height, snow over the snow's
        float ledge = smoothstep(0.42, 0.62, n.y + bump.y * 0.10 + (n1 - 0.5) * 0.35 + (beds - 0.5) * 0.35);
        float green = ledge * (1.0 - smoothstep(1900.0, 2500.0, pos.y)) * (1.0 - snow);
        wall = mix(wall, cover * 0.75 * grain, green * 0.75 * (1.0 - stone * 0.6));
        wall = mix(wall, vec3(0.78, 0.82, 0.87), ledge * snow * 0.9 * (1.0 - melted));
        vec2 bt = pattern_turn(bump.xz);
        vec3 wall_n = normalize(n + vec3(bt.x, bump.y, bt.y) * 0.8 * ground_relief * (1.0 - smoothstep(4.0, 25.0, pixel)));
        g = mix(g, wall, rock);
        ground_n = normalize(mix(ground_n, wall_n, rock));
        rough = mix(rough, 0.88, rock);
        cavity = mix(cavity, mix(1.0, 0.5 + 0.5 * smoothstep(0.3, 0.85, height), close), rock);
    }
    // a normal turned away from a low sun's side by the relief must still face up from the ground
    n = ground_n;
    // The tufts', bushes' and stones' own shade, too fine to be drawn from afar, is part of the land's colour there: measured in
    // photos, a slope 1 km off is 0.6 of the same ground at one's feet. Snow, ice and paving have none; the vines' colour has some
    float own_shade = mix(0.63, 0.80, vine) + (1.0 - mix(0.63, 0.80, vine)) * max(snow, paved) * (1.0 - rock);
    col = g * ground_gain * mix(1.0, own_shade, smoothstep(150.0, 600.0, dist));
    // Only ice, snow, paving and rock shine. The pictures' own roughness is not to be trusted for that (the pasture's is
    // 0.26): under a low sun a meadow threw its light back like a wet road
    float bare = 1.0 - rock;
    rough = clamp(rough, mix(mix(mix(0.92, 0.72, paved * bare), 0.62, snow * bare), 0.38, ice * bare), 1.0);
    spec = mix(mix(mix(0.04, 0.3, paved), 0.35, snow), 0.5, ice);
    spec = mix(spec, 0.2, rock);
}

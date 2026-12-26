// The realistic styles' building materials (STYLE_REAL, included by body/building.gdshaderinc only): walls and roofs by
// kind, each a packed set (common/real_surface.gdshaderinc) tinted by the building's own colour, and their weathering.
// Sizes are the real module over the picture's count of it: a course of flat tiles 33 cm, a brick 6.7 cm.
#include "res://shaders/common/real_surface.gdshaderinc"


// A rendered wall, p metres along and up it, y metres over the floor. old: hand-laid lime render, uneven and stained;
// else a machine's fine one. seed the building's own number.
vec3 real_render(vec3 col, vec2 p, bool old, inout RealSurf s) {
    vec3 c = old ? real_lay(T_RENDER_OLD, p, 3.7, col, 0.6, 1.0, s) : real_lay(T_RENDER, p, 2.6, col, 0.5, 0.8, s);
    // the sun and the rain fade a wall in clouds of a few metres: also what hides the picture's repeat
    vec2 q = p + s.shift;
    float cloud = real_noise(q / 3.1) * 0.6 + real_noise(q / 0.9 + 7.0) * 0.4;
    s.rough = max(s.rough, 0.8);
    return c * mix(old ? 0.90 : 0.93, 1.04, cloud);
}

// A town's render (FacadeColours, picked to survive the Cartoon's blue shade: pastel yellow, pale green, deep ochre) as limewash and
// stone are: a third of the colour over a seventh, no greens, and a big or historic house drawn toward molasse. g its colour, sRGB.
// r < 0: no pale render (boards, sheet metal, a grey one), kept.
vec3 real_town(vec3 g, float house, float storeys, bool historic) {
    float l = dot(g, vec3(0.2126, 0.7152, 0.0722));
    float hi = max(g.r, max(g.g, g.b)), sat = (hi - min(g.r, min(g.g, g.b))) / max(hi, 0.01);
    if (l < (g.r > 1.45 * g.g ? 0.33 : 0.45) || sat < 0.06 && !historic) return vec3(-1.0);
    if (g.g > g.r) g = mix(g, l * vec3(1.045, 1.0, 0.90), g.b > g.g ? 0.4 : 0.9);
    // an ox-blood or a terracotta house is one on purpose: half of it stays
    float keep = sat < 0.14 ? 1.0 : (0.14 + (sat - 0.14) * (g.r > 1.45 * g.g ? 0.55 : 0.38)) / sat;
    g = mix(vec3(l), g, keep);
    bool grand = historic || storeys > 3.6, red = g.r > 1.45 * g.g;
    // one front in five is near white, as in Nyon and beside Lausanne's stone ones
    if (grand && !red && house > 0.0 && fract(house * 131.0) < 0.2) return vec3(0.604, 0.578, 0.515);
    float stone = grand ? 0.6 : house > 0.0 ? 0.25 : 0.42;   // a far stand-in knows neither: between the two
    if (!red) g = mix(vec3(l), g, grand ? 0.75 : 0.9) * (grand ? 0.82 : house > 0.0 ? 0.97 : 0.925);
    g = mix(g, grand ? vec3(0.628, 0.580, 0.512) : vec3(0.672, 0.618, 0.542), red ? stone * 0.3 : stone);
    return pow((g + 0.055) / 1.055, vec3(2.4));
}

// The render of a village house. The builder bakes every house, block of flats, Vaud farm and old village house from one to
// four creams (BuildingMeshBuilder.WallColor, RegionalLooks.Wall); a real village is white, cream, grey and pinkish side by
// side. baked its colour (linear); house its own number, 0 a piece with none (a far stand-in, a soffit): the mean of them.
// village: one of those two looks. Any other colour is a town's (real_town).
// Measured against photos of Lausanne, Nyon, Geneva, Riex and Cully (docs/notes/styles/realistic.md): hue 35 to 46 degrees, 8 to 19 % saturated.
// The tone curve takes about half of a colour's saturation, so what is written here is stronger than what is seen.
vec3 real_plaster(vec3 baked, float house, bool village, float storeys, bool historic) {
    vec3 g = 1.055 * pow(max(baked, vec3(0.0001)), vec3(1.0 / 2.4)) - 0.055;
    // ApplyAge darkens all three and warms red against blue: red x blue over green squared stays the kind's own
    float hue = g.r * g.b / max(g.g * g.g, 0.01), warm = g.r / max(g.g, 0.01);
    bool home = abs(hue - 0.9228) < 0.010 && warm > 1.068 && warm < 1.155 && g.g > 0.60 && g.g < 0.775;
    bool flats = abs(hue - 0.9693) < 0.008 && warm > 1.031 && warm < 1.115 && g.g > 0.57 && g.g < 0.735;
    if (!home && !flats && !village) return real_town(g, house, storeys, historic);
    float aged = clamp(g.g / (home ? 0.76 : flats ? 0.72 : 0.82), 0.8, 1.05);
    float k = fract(house * 131.0);
    vec3 c = house <= 0.0 ? vec3(0.491, 0.447, 0.366)
        : k < 0.30 ? vec3(0.552, 0.518, 0.442) : k < 0.50 ? vec3(0.529, 0.469, 0.351) : k < 0.66 ? vec3(0.478, 0.446, 0.382)
        : k < 0.78 ? vec3(0.386, 0.354, 0.293) : k < 0.85 ? vec3(0.409, 0.391, 0.345) : k < 0.94 ? vec3(0.460, 0.370, 0.301)
        : vec3(0.478, 0.386, 0.241);
    return c * mix(1.0, aged, 0.6);
}

// A chalet of the last decades: larch still honey-coloured, among the burnt ones. house its number, share how many are.
vec3 real_new_wood(vec3 col, float house, float share) {
    return house > 0.0 && fract(house * 57.0) < share ? mix(vec3(0.62, 0.25, 0.06), vec3(0.47, 0.19, 0.055), fract(house * 211.0)) : col;
}

// A town front's molasse, finely cut: 32 cm courses of blocks half a metre to 90 cm long, joints of 6 mm. Drawn, not laid: the
// picture's joints (real_ashlar) are a castle's. A joint is gone at a centimetre and a half a pixel, some 15 m off; the blocks'
// slight differences of tone stay on till they would flicker.
vec3 real_molasse(vec3 col, vec2 p, inout RealSurf s) {
    vec3 c = mix(col, real_lay(T_RENDER, p, 2.2, col, 0.4, 0.4, s), 0.6);
    s.rough = 0.88;
    float px = max(max(abs(s.dx.x) + abs(s.dy.x), abs(s.dx.y) + abs(s.dy.y)), 0.0002);
    const float course = 0.32;
    float row = floor(p.y / course);
    float size = mix(0.50, 0.90, real_hash(vec2(row, s.shift.x + 3.0)));
    float along = p.x / size + real_hash(vec2(row, s.shift.y + 11.0)) * 7.0;
    float block = floor(along);
    float tone = real_hash(vec2(block + row * 13.0, row + s.shift.x));
    float seen = 1.0 - smoothstep(0.02, 0.10, px);
    c *= mix(vec3(1.0), mix(vec3(0.915, 0.92, 0.93), vec3(1.07, 1.065, 1.045), tone), seen);
    vec2 edge = vec2(min(along - block, block + 1.0 - along) * size, min(p.y - row * course, (row + 1.0) * course - p.y));
    float joint = 1.0 - smoothstep(0.003, 0.003 + max(px, 0.002), min(edge.x, edge.y));
    c *= 1.0 - 0.34 * joint * (1.0 - smoothstep(0.004, 0.015, px));
    return c * mix(0.88, 1.07, real_noise((p + s.shift) / vec2(4.3, 2.2)));
}

// Large rough ashlar, 37 cm courses with deep joints: a castle's. A third of the picture's hue, each building's stone being its own.
vec3 real_ashlar(vec3 col, vec2 p, inout RealSurf s) {
    vec3 c = mix(col, real_lay(T_ASHLAR, p, 3.0, col, 0.7, 0.8, s), 0.75);
    return c * mix(0.86, 1.08, real_noise((p + s.shift) / vec2(4.3, 2.2)));
}

vec3 real_stone_pale(vec3 col, vec2 p, inout RealSurf s) {
    return real_lay(T_STONE_PALE, p, 3.0, col, 0.7, 1.0, s) * mix(0.88, 1.06, real_noise((p + s.shift) / 2.3));
}

vec3 real_rubble(vec3 col, vec2 p, inout RealSurf s) {
    return real_lay(T_RUBBLE, p, 2.9, col, 0.9, 1.0, s) * mix(0.86, 1.08, real_noise((p + s.shift) / 2.7));
}

// squared logs, 19 cm: weathered to silver where the rain reaches, darker under cover
vec3 real_logs(vec3 col, vec2 p, inout RealSurf s) {
    col = mix(vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))), col, 0.72) * 0.80;   // baked fresher than larch stays
    col *= mix(0.62, 1.10, real_hash(s.shift + 3.1));   // a century of sun between two chalets
    vec3 c = real_lay(T_LOGS, p, 2.7, col, 0.8, 1.0, s);
    return c * mix(0.80, 1.14, real_noise((p + s.shift) / vec2(5.0, 0.8)));
}

vec3 real_boards(vec3 col, vec2 p, inout RealSurf s) {
    vec3 c = real_lay(T_BOARDS, p, 1.6, col, 0.8, 1.0, s);
    return c * mix(0.78, 1.14, real_noise((p + s.shift) / vec2(0.8, 3.5)));
}

// Canadian modular brick, 20 x 6.7 cm with its joint: 20 courses and 6 bricks a picture, of longer bricks than ours
vec3 real_brick(vec3 col, vec2 p, inout RealSurf s) {
    // fired clay, not paint: the redder it is baked the more it is dulled
    col = mix(vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))), col, mix(0.70, 0.46, smoothstep(2.5, 6.0, col.r / max(col.b, 0.01)))) * 0.80;
    // and it is iron, a brown red: never more blue than two thirds of its green
    col.b = mix(col.b, min(col.b, col.g * 0.66), smoothstep(1.3, 2.0, col.r / max(col.g, 0.01)));
    col.g *= mix(1.0, 1.10, smoothstep(1.3, 2.0, col.r / max(col.g, 0.01)));
    col *= mix(0.84, 1.08, real_hash(s.shift + 1.7));
    // each band of 20 courses moved along by its own whole bricks, or the same dark one comes back every 1.34 m
    RealSurf at = s;
    const float squeeze = 1.34 / 1.20;
    p.x *= squeeze; s.dx.x *= squeeze; s.dy.x *= squeeze;
    s.shift = vec2(floor(real_hash(vec2(floor(p.y / 1.34), at.shift.x)) * 6.0) * 0.2233, 0.0);
    // a century-old wall in the picture, a machine's flush pointing here: a third of its relief and of its change of tone
    vec3 c = mix(col, real_lay(T_BRICK, p, 1.34, col, 0.4, 0.38, s), 0.62);
    s.ao = mix(1.0, s.ao, 0.4);
    // the mortar is lime whatever the brick: tinted like the clay it came out green. Grey in the picture, the clay is not
    vec2 k = vec2(1.0, -1.0) / 1.34;
    vec3 raw = textureGrad(town_ah, vec3((p + s.shift) * k, T_BRICK), s.dx * k, s.dy * k).rgb;
    float hi = max(raw.r, max(raw.g, raw.b));
    float mortar = 1.0 - smoothstep(0.34, 0.50, 1.0 - min(raw.r, min(raw.g, raw.b)) / max(hi, 0.01));
    vec3 lime = mix(vec3(0.27, 0.25, 0.215), col * 0.66, 0.5) * clamp(raw.g / 0.186, 0.75, 1.2);
    c = mix(c, lime, mortar * 0.85);
    s.shift = at.shift; s.dx = at.dx; s.dy = at.dy;
    return c * mix(0.88, 1.08, real_noise((p + s.shift) / vec2(2.9, 1.7)));
}

// A glass tower (OntarioHouses.TowerGlass) baked blue or grey is banded: bright aluminium panels, ribbons of dark glass
// between them; a green or a bronze one is glass from top to bottom. Told by its colour, so a far stand-in agrees.
const vec3 real_clad = vec3(0.500, 0.515, 0.535);

bool real_clad_tower(vec3 baked) {
    return baked.b > 1.7 * baked.r;
}

// where a storey's ribbon of glass starts and ends, metres up it; k the storey, 0 the street's
vec2 real_ribbon(float sh, float k) {
    return k < 0.5 ? vec2(0.35, sh - 0.55) : vec2(1.10, sh - 0.50);
}

// The panels, 0.8 m wide and half a parapet high, at p metres along and up the wall; px metres a pixel spans.
vec3 real_cladding(vec2 p, float sh, float px, inout RealSurf s) {
    vec2 size = vec2(0.8, sh / 5.0);
    vec2 cell = p / size, q = abs(fract(cell + 0.5) - 0.5) * size;
    float joint = (1.0 - smoothstep(0.008, 0.016 + 0.5 * px, min(q.x, q.y))) * (1.0 - smoothstep(0.03, 0.12, px));
    vec3 c = real_clad * mix(1.0, mix(0.95, 1.04, real_hash(floor(cell) + 3.0)), 1.0 - smoothstep(0.2, 0.6, px));
    s.rough = 0.38;   // baked enamel
    s.tilt = vec2(0.0);
    s.ao = 1.0;
    return c * mix(1.0, 0.42, joint) * mix(0.92, 1.03, real_noise((p + s.shift) / vec2(1.1, 6.0)));
}

// clapboard, 13 laps of 15 cm
vec3 real_siding(vec3 col, vec2 p, inout RealSurf s) {
    vec3 c = real_lay(T_SIDING, p, 1.95, col, 0.4, 1.0, s);
    s.rough = max(s.rough * 0.8, 0.4);
    return c * mix(0.93, 1.04, real_noise((p + s.shift) / vec2(3.7, 2.1)));
}

vec3 real_concrete(vec3 col, vec2 p, inout RealSurf s) {
    return real_lay(T_CONCRETE, p, 3.6, col, 0.3, 1.0, s) * mix(0.86, 1.06, real_noise((p + s.shift) / 2.6));
}

// What a tile roof's red turns to outdoors: brown-grey to a dull orange, by the place on the map alone (smooth over two or
// three houses), so a far stand-in has its house's. Other colours are kept. p the plan, alt the altitude: a chalet's roof
// (RegionalLooks.Roof's brown) is slate or grey shingles, and up in the resorts no roof is red.
vec3 real_clay(vec3 col, vec2 p, float alt) {
    float slate = smoothstep(0.35, 0.65, real_noise(p / 34.0 + 19.0));
    vec3 grey = mix(vec3(0.100, 0.092, 0.081), vec3(0.070, 0.074, 0.082), slate);
    if (all(lessThan(abs(col - vec3(0.1190, 0.0782, 0.0595)), vec3(0.005)))) return grey;
    float red = smoothstep(1.7, 3.2, col.r / max(col.b, 0.01));
    float hue = smoothstep(0.32, 0.68, real_noise(p / 30.0));
    float age = smoothstep(0.2, 0.8, real_noise(p / 9.0 + 41.0));
    vec3 laid = mix(vec3(0.106, 0.080, 0.064), vec3(0.160, 0.092, 0.060), hue) * mix(0.62, 1.18, age);
    return mix(col, mix(laid, grey, smoothstep(1150.0, 1350.0, alt)), red);
}

// Stone plates of a Valais or Ticino roof: thick gneiss, grey, no two alike, lichen on the old ones.
vec3 real_slab_roof(vec3 col, vec2 q, inout RealSurf s) {
    vec2 at = s.shift;
    s.shift = vec2(at.x, 0.0);
    vec3 c = real_lay(T_SLATES, vec2(q.x, mod(q.y, 6.55) + 0.257), 7.3, col * 0.72, 0.9, 1.0, s);   // slates twice the size
    s.shift = at;
    s.rough = max(s.rough, 0.7);
    vec2 w = q + at;
    c *= mix(0.72, 1.18, real_noise(w / vec2(0.62, 0.45)) * 0.6 + real_noise(w / 2.9) * 0.4);
    float lichen = smoothstep(0.66, 0.86, real_noise(w / 0.9) * 0.6 + real_noise(w / 0.13) * 0.4);
    return mix(c, vec3(0.21, 0.20, 0.12), lichen * 0.5);
}

// A front door's leaf, k its number: planks, painted or oiled.
vec3 real_door(float k, vec2 p, inout RealSurf s) {
    vec3 paint = k < 0.22 ? vec3(0.115, 0.058, 0.030) : k < 0.38 ? vec3(0.024, 0.050, 0.036) : k < 0.52 ? vec3(0.100, 0.104, 0.102)
        : k < 0.64 ? vec3(0.036, 0.038, 0.041) : k < 0.76 ? vec3(0.180, 0.098, 0.050) : k < 0.86 ? vec3(0.085, 0.022, 0.019)
        : k < 0.94 ? vec3(0.360, 0.345, 0.300) : vec3(0.040, 0.062, 0.085);
    vec3 c = real_lay(T_BOARDS, p, 1.6, paint, 0.25, 0.6, s);
    s.rough = 0.5;
    return c;
}

// A pitched roof's covering at q (metres along the eave, up the slope): a clay-coloured one flat or profiled tiles, a
// grey one slates or shingles. kind the roof's own number. The pictures' first course is a ridge or an eave: cut.
vec3 real_roof(vec3 col, vec2 q, float kind, inout RealSurf s) {
    bool clay = col.r > 1.35 * col.b;
    // one roof against the next; the colour itself is real_clay's
    if (clay) {
        col *= mix(vec3(0.82, 0.86, 0.92), vec3(1.14, 1.08, 1.0), fract(kind * 13.7));
        // side by side in one village: one in four pinkish, one in four grey-brown, whole roofs (a patch by the map broke in mid-slope)
        float kin = fract(kind * 47.3);
        if (kin < 0.25) col = mix(col, vec3(0.200, 0.128, 0.104), 0.65);
        else if (kin > 0.75) col = mix(col, vec3(0.104, 0.098, 0.091), 0.8);
    }
    vec2 at = s.shift;
    s.shift = vec2(at.x, 0.0);   // courses start at the eave
    vec3 c;
    if (clay && kind < 0.6) {
        c = real_lay(T_TILES_FLAT, q, 2.64, col, 0.6, 1.0, s);
    } else if (clay) {
        // the picture ends in a cut course and a ridge: eight whole courses of its twelve, over and over
        vec2 p = vec2(q.x, mod(q.y, 2.636) + 0.299);
        c = real_lay(T_TILES_ROMAN, p, 4.08, col, 0.25, 1.0, s);
    } else if (kind < 0.55) {
        vec2 p = vec2(q.x, mod(q.y, 3.64) + 0.143);
        c = real_lay(T_SLATES, p, 4.06, col, 0.7, 1.0, s);
    } else {
        c = real_lay(T_SHINGLES, q, 3.4, col, 0.5, 0.9, s);
    }
    s.shift = at;
    s.rough = clamp(s.rough, 0.45, 1.0);
    // weather: a few metres darker or paler, streaks down the slope, lichen and moss toward the damp eave
    vec2 w = q + at;
    c *= mix(0.78, 1.14, real_noise(w / 3.3) * 0.6 + real_noise(w / vec2(0.7, 4.0)) * 0.4);
    // and tile by tile: a paler, greyer or a burnt one among the others, gone before it could flicker
    float near = clamp(0.16 / max(length(s.dx) + length(s.dy), 0.001) - 0.6, 0.0, 1.0);
    float one = real_noise(w / vec2(0.21, 0.33));
    if (clay) c *= mix(vec3(1.0), mix(vec3(0.66, 0.70, 0.78), vec3(1.30, 1.24, 1.18), one), near * 0.8);
    float moss = smoothstep(0.62, 0.9, real_noise(w / 1.3) * 0.6 + real_noise(w / 0.21) * 0.4 + 0.18 * exp(-q.y / 1.2));
    return mix(c, vec3(0.075, 0.085, 0.035), moss * 0.55 * smoothstep(0.2, 0.9, fract(kind * 7.7)));
}

// The link from a garage door to its street lies in the house's mesh, unflagged: told apart from a roof by its own four
// colours (BuildingMeshBuilder.Link: pavement, mouth, kerb, asphalt).
bool real_drive(inout vec3 col, vec2 p, inout RealSurf s) {
    vec3 c = col;
    bool tar = all(lessThan(abs(c - vec3(0.0593, 0.0593, 0.0637)), vec3(0.0045)));
    bool laid = all(lessThan(abs(c - vec3(0.5071, 0.4919, 0.4480)), vec3(0.0045)))
        || all(lessThan(abs(c - vec3(0.3931, 0.3801, 0.3424)), vec3(0.0045)))
        || all(lessThan(abs(c - vec3(0.4770, 0.4624, 0.4200)), vec3(0.0045)));
    if (tar) col = real_lay_even(T_ASPHALT, p, 2.3, vec3(0.124, 0.122, 0.115), 0.12, 0.8, 1.0, 4.5, s) * mix(0.86, 1.10, real_noise(p / 1.3));
    else if (laid) col = real_lay(T_CONCRETE, p, 2.9, c * 0.55, 0.3, 1.0, s) * mix(0.82, 1.06, real_noise(p / 0.9));
    return tar || laid;
}

// A flat roof, or a facet with no frame of its own, on the pattern's plan p: gravel over bitumen on a true flat one.
vec3 real_flat_roof(vec3 col, vec2 p, bool flat_, float seed, inout RealSurf s) {
    vec3 c = flat_ && seed < 0.6 ? real_lay(T_GRAVEL, p, 2.0, col, 0.6, 1.0, s)
        : real_lay(T_BITUMEN, p, flat_ ? 3.0 : 1.7, col, 0.3, 0.7, s);
    return c * mix(0.80, 1.10, real_noise(p / 5.3) * 0.6 + real_noise(p / 1.1) * 0.4);
}

// The wood of a window at q in its opening of `size`, metres: the frame round it, two casements meeting in the middle
// (three in a wide one), a glazing bar across a tall one. 0 glass .. 1 wood, smoothed over the pixel.
float real_sash(vec2 q, vec2 size, float px) {
    float e = max(px, 0.004);
    float d = min(min(q.x, size.x - q.x), min(q.y, size.y - q.y)) - 0.065;
    float leaves = size.x > 1.9 ? 3.0 : size.x > 0.75 ? 2.0 : 1.0;
    float m = q.x / size.x * leaves;
    if (leaves > 1.5 && m > 0.5 && m < leaves - 0.5) d = min(d, abs(fract(m + 0.5) - 0.5) * size.x / leaves - 0.05);
    if (size.y > 1.35) d = min(d, abs(q.y - size.y * 0.68) - 0.018);
    return 1.0 - smoothstep(-0.5 * e, 0.5 * e, d);
}

// What weather leaves on a wall: splash and damp at the foot, soot under the eave and short faint runs out of it (most of
// the wall stays clean: runs down its whole height made every house look like bare concrete). y metres over the
// floor, top the wall's height, old 0..1.
vec3 real_weather(vec3 col, vec2 p, float top, float old, vec2 shift) {
    vec2 q = p + shift;
    float foot = 1.0 - smoothstep(0.1, 0.9 + 0.7 * real_noise(vec2(q.x / 0.8, 1.7)), p.y);
    vec3 c = col * mix(vec3(1.0), vec3(0.66, 0.64, 0.58), foot * mix(0.6, 1.0, old));
    float below = max(top - p.y, 0.0);
    float run = smoothstep(0.6, 0.95, real_noise(vec2(q.x / 0.35, q.y / 5.0))) * exp(-below / (0.5 + 1.6 * real_noise(vec2(q.x / 0.6, 5.3))));
    if (top > 1.0) c *= 1.0 - run * mix(0.05, 0.14, old);
    if (top > 1.0) c *= mix(1.0, 0.84, exp(-below / 0.35) * mix(0.5, 1.0, old));
    return c;
}

// The baked colours were picked for a cartoon's light: the palest render there reflects 0.86 of the light, a real white
// wall some 0.65. Pale ones brought down, dark ones kept.
vec3 real_albedo(vec3 col) {
    float l = dot(col, vec3(0.2126, 0.7152, 0.0722));
    return col * mix(1.0, 0.83, smoothstep(0.35, 0.9, l));
}

// A house's shutter paint, k its number: the towns' dark greens and slate greys, some brown, a little ox-blood, some
// pale and chalked.
vec3 real_shutter_paint(float k) {
    return k < 0.34 ? vec3(0.030, 0.068, 0.048) : k < 0.62 ? vec3(0.085, 0.100, 0.105) : k < 0.76 ? vec3(0.27, 0.29, 0.23)
        : k < 0.90 ? vec3(0.070, 0.042, 0.026) : vec3(0.115, 0.024, 0.020);
}

// How much of a pixel is still the bare wall, once windows, trim and shutters are drawn: paint keeps the wall's hue or
// changes it, a shadow only its brightness.
float real_bare(vec3 col, vec3 wall) {
    if (wall.r < 0.0) return 0.0;
    vec3 k = col / max(wall, vec3(0.004));
    float lo = min(k.r, min(k.g, k.b)), hi = max(k.r, max(k.g, k.b));
    return (1.0 - smoothstep(0.06, 0.2, (hi - lo) / max(hi, 0.01))) * smoothstep(0.45, 0.6, hi) * (1.0 - smoothstep(1.3, 1.6, hi));
}

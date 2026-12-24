// The realistic styles' building materials (STYLE_REAL, included by body/building.gdshaderinc only): walls and roofs by
// kind, each a packed set (common/real_surface.gdshaderinc) tinted by the building's own colour, and their weathering.
// Sizes are the real module over the picture's count of it: a course of flat tiles 33 cm, a brick 6.7 cm.
#include "res://shaders/common/real_surface.gdshaderinc"

uniform sampler2D render_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D render_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D render_old_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D render_old_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D ashlar_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D ashlar_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D stone_pale_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D stone_pale_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rubble_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D logs_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D logs_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D boards_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D boards_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D brick_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D brick_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D siding_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D siding_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D tiles_flat_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D tiles_flat_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D tiles_roman_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D tiles_roman_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D slates_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D slates_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D shingles_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D shingles_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D bitumen_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D bitumen_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gravel_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gravel_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D concrete_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D concrete_nr : filter_linear_mipmap_anisotropic, repeat_enable;

// A rendered wall, p metres along and up it, y metres over the floor. old: hand-laid lime render, uneven and stained;
// else a machine's fine one. seed the building's own number.
vec3 real_render(vec3 col, vec2 p, bool old, inout RealSurf s) {
    vec3 c = old ? real_lay(render_old_ah, render_old_nr, p, 3.7, col, 0.6, 1.0, s) : real_lay(render_ah, render_nr, p, 2.6, col, 0.5, 0.8, s);
    // the sun and the rain fade a wall in clouds of a few metres: also what hides the picture's repeat
    vec2 q = p + s.shift;
    float cloud = real_noise(q / 3.1) * 0.6 + real_noise(q / 0.9 + 7.0) * 0.4;
    s.rough = max(s.rough, 0.8);
    return c * mix(old ? 0.88 : 0.94, old ? 1.08 : 1.05, cloud);
}

// Molasse ashlar, 37 cm courses; a third of the picture's hue, each building's stone being its own colour.
vec3 real_ashlar(vec3 col, vec2 p, inout RealSurf s) {
    vec3 c = mix(col, real_lay(ashlar_ah, ashlar_nr, p, 3.0, col, 0.7, 0.8, s), 0.75);
    return c * mix(0.86, 1.08, real_noise((p + s.shift) / vec2(4.3, 2.2)));
}

vec3 real_stone_pale(vec3 col, vec2 p, inout RealSurf s) {
    return real_lay(stone_pale_ah, stone_pale_nr, p, 3.0, col, 0.7, 1.0, s) * mix(0.88, 1.06, real_noise((p + s.shift) / 2.3));
}

vec3 real_rubble(vec3 col, vec2 p, inout RealSurf s) {
    return real_lay(rubble_ah, rubble_nr, p, 2.9, col, 0.9, 1.0, s) * mix(0.86, 1.08, real_noise((p + s.shift) / 2.7));
}

// squared logs, 19 cm: weathered to silver where the rain reaches, darker under cover
vec3 real_logs(vec3 col, vec2 p, inout RealSurf s) {
    col = mix(vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))), col, 0.72) * 0.80;   // baked fresher than larch stays
    vec3 c = real_lay(logs_ah, logs_nr, p, 2.7, col, 0.8, 1.0, s);
    return c * mix(0.80, 1.14, real_noise((p + s.shift) / vec2(5.0, 0.8)));
}

vec3 real_boards(vec3 col, vec2 p, inout RealSurf s) {
    vec3 c = real_lay(boards_ah, boards_nr, p, 1.6, col, 0.8, 1.0, s);
    return c * mix(0.78, 1.14, real_noise((p + s.shift) / vec2(0.8, 3.5)));
}

// Canadian modular brick, 20 x 6.7 cm: 20 courses and 5 bricks a picture
vec3 real_brick(vec3 col, vec2 p, inout RealSurf s) {
    col = mix(vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))), col, 0.70) * 0.82;   // fired clay, not paint
    // each band of 20 courses moved along by its own whole bricks, or the same dark one comes back every 1.34 m
    vec2 at = s.shift;
    s.shift = vec2(floor(real_hash(vec2(floor(p.y / 1.34), at.x)) * 6.0) * 0.2233, 0.0);
    vec3 c = real_lay(brick_ah, brick_nr, p, 1.34, col, 0.75, 1.0, s);
    s.shift = at;
    return c * mix(0.88, 1.08, real_noise((p + s.shift) / vec2(2.9, 1.7)));
}

// clapboard, 13 laps of 15 cm
vec3 real_siding(vec3 col, vec2 p, inout RealSurf s) {
    vec3 c = real_lay(siding_ah, siding_nr, p, 1.95, col, 0.4, 1.0, s);
    s.rough = max(s.rough * 0.8, 0.4);
    return c * mix(0.93, 1.04, real_noise((p + s.shift) / vec2(3.7, 2.1)));
}

vec3 real_concrete(vec3 col, vec2 p, inout RealSurf s) {
    return real_lay(concrete_ah, concrete_nr, p, 3.6, col, 0.3, 1.0, s) * mix(0.86, 1.06, real_noise((p + s.shift) / 2.6));
}

// A pitched roof's covering at q (metres along the eave, up the slope): a clay-coloured one flat or profiled tiles, a
// grey one slates or shingles. kind the roof's own number. The pictures' first course is a ridge or an eave: cut.
vec3 real_roof(vec3 col, vec2 q, float kind, inout RealSurf s) {
    bool clay = col.r > 1.35 * col.b;
    // the baked clay is a painter's orange; laid tiles are browner and darker
    if (clay) col = mix(vec3(dot(col, vec3(0.2126, 0.7152, 0.0722))), col, 0.66) * 0.80;
    vec2 at = s.shift;
    s.shift = vec2(at.x, 0.0);   // courses start at the eave
    vec3 c;
    if (clay && kind < 0.6) {
        c = real_lay(tiles_flat_ah, tiles_flat_nr, q, 2.64, col, 0.6, 1.0, s);
    } else if (clay) {
        // the picture ends in a cut course and a ridge: eight whole courses of its twelve, over and over
        vec2 p = vec2(q.x, mod(q.y, 2.636) + 0.299);
        c = real_lay(tiles_roman_ah, tiles_roman_nr, p, 4.08, col, 0.25, 1.0, s);
    } else if (kind < 0.55) {
        vec2 p = vec2(q.x, mod(q.y, 3.64) + 0.143);
        c = real_lay(slates_ah, slates_nr, p, 4.06, col, 0.7, 1.0, s);
    } else {
        c = real_lay(shingles_ah, shingles_nr, q, 3.4, col, 0.5, 0.9, s);
    }
    s.shift = at;
    s.rough = clamp(s.rough, 0.45, 1.0);
    // weather: a few metres darker or paler, streaks down the slope, lichen and moss toward the damp eave
    vec2 w = q + at;
    c *= mix(0.78, 1.14, real_noise(w / 3.3) * 0.6 + real_noise(w / vec2(0.7, 4.0)) * 0.4);
    float moss = smoothstep(0.62, 0.9, real_noise(w / 1.3) * 0.6 + real_noise(w / 0.21) * 0.4 + 0.18 * exp(-q.y / 1.2));
    return mix(c, vec3(0.075, 0.085, 0.035), moss * 0.55 * smoothstep(0.2, 0.9, fract(kind * 7.7)));
}

// A flat roof, or a facet with no frame of its own, on the pattern's plan p: gravel over bitumen on a true flat one.
vec3 real_flat_roof(vec3 col, vec2 p, bool flat_, float seed, inout RealSurf s) {
    vec3 c = flat_ && seed < 0.6 ? real_lay(gravel_ah, gravel_nr, p, 2.0, col, 0.6, 1.0, s)
        : real_lay(bitumen_ah, bitumen_nr, p, flat_ ? 3.0 : 1.7, col, 0.3, 0.7, s);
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

// What weather leaves on a wall: splash and damp at the foot, soot under the eave, faint runs down it. y metres over the
// floor, top the wall's height, old 0..1.
vec3 real_weather(vec3 col, vec2 p, float top, float old, vec2 shift) {
    vec2 q = p + shift;
    float foot = 1.0 - smoothstep(0.1, 0.9 + 0.7 * real_noise(vec2(q.x / 0.8, 1.7)), p.y);
    vec3 c = col * mix(vec3(1.0), vec3(0.66, 0.64, 0.58), foot * mix(0.45, 0.9, old));
    float run = smoothstep(0.55, 0.9, real_noise(vec2(q.x / 0.35, q.y / 5.0)));
    c *= 1.0 - run * mix(0.04, 0.14, old);
    if (top > 1.0) c *= mix(1.0, 0.84, exp(-max(top - p.y, 0.0) / 0.35) * mix(0.5, 1.0, old));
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

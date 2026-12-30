shader_type spatial;
render_mode cull_back, depth_draw_opaque;
// An apron's concrete in the realistic styles (#3366, src/Airports/Airfield/Look/ApronSheet.cs): slabs of 7.5 by 5 m with sealed joints, each
// poured a little lighter or darker and brushed across, some old and cracked, darker where water and oil have run.
//   UV   metres along and across the slabs; UV2 metres from the apron's edge, its number
#define STYLE_LIT
#define STYLE_REAL
#include "res://shaders/common/real_apron.gdshaderinc"

const vec2 SLAB = vec2(7.5, 5.0);

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    POSITION = PROJECTION_MATRIX * apron_clip(CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world_pos), 0.0022);
}

void fragment() {
    if (UV2.x < 0.0 || portal_clipped(world_pos, CAMERA_POSITION_WORLD)) {
        discard;
    }
    vec2 p = UV;
    RealSurf s = real_surf(p, vec2(UV2.y * 3.7));
    vec2 w = max(abs(s.dx) + abs(s.dy), vec2(1e-4));
    float px = max(w.x, w.y);
    float near = clamp(1.2 - px * 12.0, 0.0, 1.0);   // the finest: gone once a pixel is 10 cm

    vec2 q = p / SLAB, cell = floor(q);
    float one = real_hash(cell + UV2.y * 17.0);
    float strip = real_hash(vec2(floor(q.y / 3.0), floor(q.x / 9.0)) + UV2.y * 5.0);   // a stretch poured at another time
    float old = step(0.86, strip);
    float shade = 1.0 + (one - 0.5) * 0.13 + (strip - 0.5) * 0.10;
    vec3 base = mix(vec3(0.158, 0.147, 0.130), vec3(0.118, 0.110, 0.098), old);
    vec3 c = real_lay_even(T_CONCRETE, p, 3.1, base, 0.25, 0.6, 0.9, 4.0, s) * shade;

    // brushed across while wet
    float brush = real_noise(vec2(p.x * 95.0, p.y * 1.3 + one * 40.0));
    c *= 1.0 + (brush - 0.5) * 0.16 * near;
    s.tilt.x += (brush - 0.5) * 0.12 * near;
    // stains: broad and pale, and small dark spots of oil
    // (the finer goes as its cells get smaller than a pixel)
    c *= mix(0.80, 1.06, real_noise(p / 11.0) * 0.55 + mix(0.5, real_noise(p / 2.3), clamp(2.0 - px / 0.8, 0.0, 1.0)) * 0.45);
    float spot = smoothstep(0.74, 0.96, real_noise(p / 0.21) * 0.8 + real_noise(p / 0.07) * 0.2) * smoothstep(0.60, 0.85, real_noise(p / 9.0 + 31.0));
    c *= 1.0 - 0.35 * spot * clamp(0.15 / px, 0.0, 1.0);
    // tyres of what drives there: faint streaks along the slabs
    c *= 1.0 - 0.14 * mix(0.25, smoothstep(0.45, 0.85, real_noise(vec2(p.x / 26.0, p.y / 0.42)) * 0.6 + real_noise(vec2(p.x / 9.0, p.y / 0.15)) * 0.4), clamp(1.6 - w.y / 0.3, 0.0, 1.0));

    // the joints: sealed with bitumen, dirt beside them
    vec2 d = (abs(fract(q) - 0.5) - 0.5) * SLAB;
    float joint = max(apron_line(d.x, 0.030, w.x), apron_line(d.y, 0.030, w.y));
    float dirt = max(exp(d.x / 0.10), exp(d.y / 0.10)) * clamp(0.15 / px, 0.0, 1.0);
    c *= 1.0 - 0.16 * dirt * (0.4 + 0.6 * real_noise(p / 0.8));
    // cracks wander over the old ones
    if (old > 0.5) {
        float wander = real_noise(p / 1.9 + one * 9.0) + 0.35 * real_noise(p / 0.31);
        float slope = max(length(vec2(dFdx(wander), dFdy(wander))), 1e-5);
        float crack = clamp(1.2 - abs(wander - 0.68) / slope, 0.0, 1.0) * clamp(0.012 / px, 0.0, 1.0);
        joint = max(joint, crack * step(0.35, one));
    }
    c = mix(c, vec3(0.026, 0.025, 0.024), joint * 0.85);

    // ploughed as a road is, snow stays along the edge
    c = occasion_snow_amount(c, 0.08 + 0.6 * (1.0 - smoothstep(0.0, 4.0, UV2.x)));
    c = occasion_mist(c, world_pos, length(VERTEX));

    vec3 n = facet_normal(VERTEX, INV_VIEW_MATRIX);
    n = dot(n, CAMERA_POSITION_WORLD - world_pos) < 0.0 ? -n : n;
    vec3 along = normalize(dFdx(world_pos) * dFdy(p.y) - dFdy(world_pos) * dFdx(p.y) + vec3(1e-7, 0.0, 0.0));
    along *= dFdx(p.x) * dFdy(p.y) - dFdy(p.x) * dFdx(p.y) < 0.0 ? -1.0 : 1.0;
    n = real_tilt(n, along, normalize(cross(n, along)), s.tilt * near);
    c = style_grade(c);
    // seen edge on, a texture's slope may come out infinite, and one such pixel glows over half the picture
    if (!(all(greaterThanEqual(c, vec3(0.0))) && all(lessThanEqual(c, vec3(4.0))))) {
        c = vec3(0.1);
    }
    ALBEDO = c;
    NORMAL = style_view_normal(VIEW_MATRIX, n);
    ROUGHNESS = clamp(s.rough, 0.72, 0.95);
    SPECULAR = 0.35;
    AO = s.ao;
    AO_LIGHT_AFFECT = 0.3;
    EMISSION = c * door_light(world_pos, vec3(0.0, 1.0, 0.0));
}

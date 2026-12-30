shader_type spatial;
render_mode cull_back, depth_draw_opaque;
// The asphalt of taxiways and runways in the realistic styles (#3366, PavementSheet.cs): dark and even, relaid in stretches, and round it a rougher,
// darker shoulder that the grass has grown into.
//   UV metres on the airport's plan; UV2.x metres inside the pavement's edge (the shoulder: to -4)
#define STYLE_LIT
#define STYLE_REAL
#include "res://shaders/common/real_apron.gdshaderinc"

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    POSITION = PROJECTION_MATRIX * apron_clip(CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world_pos), 0.0012);
}

void fragment() {
    vec2 p = UV;
    float inside = UV2.x;
    RealSurf s = real_surf(p, vec2(3.7));
    vec2 w = max(abs(s.dx) + abs(s.dy), vec2(1e-4));
    float px = max(w.x, w.y);
    float near = clamp(1.2 - px * 12.0, 0.0, 1.0);
    // tufts grow into the edge: uneven by a hand's width, by more now and then
    float ragged = (real_noise(p / 0.16) - 0.5) * 0.16 * near + (real_noise(p / 1.1) - 0.5) * 0.45;
    if (inside < -3.6 + ragged || portal_clipped(world_pos, CAMERA_POSITION_WORLD)) {
        discard;
    }
    float beside = 1.0 - smoothstep(-0.20 - w.x, -0.12 + w.x, inside);
    float patches = real_noise(p / 47.0) * 0.6 + real_noise(p / 19.0) * 0.4;
    vec3 base = mix(vec3(0.098, 0.096, 0.091), vec3(0.070, 0.069, 0.066), beside);
    vec3 c = real_lay_even(T_ASPHALT, p, 2.3, base, 0.12, 0.7, 1.0, 4.5, s);
    // each noise goes as its cells get smaller than a pixel
    c *= mix(0.86, 1.10, smoothstep(0.25, 0.75, patches)) * mix(1.0, mix(0.93, 1.06, real_noise(p / 3.1)), clamp(2.0 - px / 1.0, 0.0, 1.0));
    // the joint between the two, sealed; soil washed over the outer edge
    c = mix(c, vec3(0.026, 0.025, 0.024), apron_line(inside + 0.16, 0.05, px) * 0.8);
    c = mix(c, vec3(0.105, 0.088, 0.062), (1.0 - smoothstep(-3.6, -2.5, inside + ragged * 1.5)) * 0.6);

    c = occasion_snow_amount(c, 0.08 + 0.6 * (1.0 - smoothstep(-3.0, 2.0, inside)));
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
    ROUGHNESS = clamp(s.rough, 0.75, 0.96);
    SPECULAR = 0.3;
    AO = s.ao;
    AO_LIGHT_AFFECT = 0.3;
    EMISSION = c * door_light(world_pos, vec3(0.0, 1.0, 0.0));
}

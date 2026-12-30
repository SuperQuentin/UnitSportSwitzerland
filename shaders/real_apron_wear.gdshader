shader_type spatial;
render_mode blend_mix, cull_back, depth_draw_never;
// What aircraft leave on an airport's ground in the realistic styles (#3366, ApronSheet.cs), over concrete, asphalt and paint: rubber in the
// wheels' two bands along every taxi line, the dark of the touchdown zones, oil and fuel where they stand.
//   UV     metres along, metres from the middle; UV2 the kind (WearKind), how much; COLOR.r the main wheels' track over 20 m
#define STYLE_LIT
#define STYLE_REAL
#include "res://shaders/common/real_apron.gdshaderinc"

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    POSITION = PROJECTION_MATRIX * apron_clip(CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world_pos), 0.0048);
}

float blob(vec2 p, vec2 at, vec2 size) { vec2 d = (p - at) / size; return exp(-dot(d, d)); }

void fragment() {
    if (portal_clipped(world_pos, CAMERA_POSITION_WORLD)) {
        discard;
    }
    float along = UV.x, off = UV.y, track = COLOR.r * 20.0, beside = abs(off) - track * 0.5;
    float a = 0.0;
    vec3 c = vec3(0.022, 0.021, 0.020);
    if (UV2.x < 0.5) {
        // not all roll on the line: broad bands, single passes in them
        float broad = exp(-pow(beside / 0.95, 2.0)), nose = exp(-pow(off / 0.55, 2.0));
        float pass = real_noise(vec2(off * 4.5, along / 38.0)) * 0.6 + real_noise(vec2(off * 13.0, along / 17.0)) * 0.4;
        a = (0.34 * broad + 0.20 * nose) * smoothstep(0.15, 0.85, pass) * (0.55 + 0.45 * real_noise(vec2(along / 21.0, off / 3.0)));
    } else if (UV2.x < 1.5) {
        // hundreds of short streaks a day, most some 300 m past the threshold
        float when = smoothstep(0.0, 170.0, along) * (1.0 - smoothstep(330.0, 900.0, along));
        float lateral = exp(-pow(beside / 2.6, 2.0)) + 0.35 * exp(-pow(off / 2.0, 2.0));
        float streak = real_noise(vec2(off * 5.0, along / 34.0)) * 0.55 + real_noise(vec2(off * 14.0, along / 13.0 + 7.0)) * 0.45;
        a = 0.80 * when * lateral * smoothstep(0.12, 0.75, streak);
    } else {
        float k = track / 7.6;
        vec2 p = vec2(along - 3.0 * k, abs(off)) / k;   // metres of an A320 behind the nose wheel
        float drip = real_noise(UV / 0.42) * 0.55 + real_noise(UV / 0.11) * 0.45;
        a = 0.42 * blob(p, vec2(12.6, 3.8), vec2(1.5, 0.9)) + 0.30 * blob(p, vec2(0.0, 0.0), vec2(1.3, 0.6));
        a += 0.5 * blob(p, vec2(10.6, 5.75), vec2(2.2, 0.9)) * smoothstep(0.42, 0.72, drip);
        a += 0.16 * blob(p, vec2(9.0, 0.0), vec2(8.0, 4.5)) * smoothstep(0.35, 0.8, real_noise(UV / 1.9));
        a *= 0.6 + 0.4 * drip;
        c = vec3(0.030, 0.026, 0.021);
    }
    a *= UV2.y * (1.0 - smoothstep(1500.0, 2400.0, length(VERTEX)));
    vec3 n = facet_normal(VERTEX, INV_VIEW_MATRIX);
    n = dot(n, CAMERA_POSITION_WORLD - world_pos) < 0.0 ? -n : n;
    ALBEDO = style_grade(occasion_mist(c, world_pos, length(VERTEX)));
    ALPHA = clamp(a, 0.0, 0.85) * (1.0 - 0.8 * clamp(world_snow, 0.0, 1.0));
    NORMAL = style_view_normal(VIEW_MATRIX, n);
    ROUGHNESS = 0.62;
    SPECULAR = 0.4;
}

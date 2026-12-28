shader_type spatial;
// The crowd of Collectors (Horde.cs): vertex colours (linear; alpha 0 glows), burnt away like paper by the instance's custom x.
render_mode diffuse_toon, specular_toon, cull_disabled, depth_draw_opaque;

#include "res://shaders/film_common.gdshaderinc"

varying vec3 rest;
varying float burn;

void vertex() {
    rest = VERTEX;
    burn = INSTANCE_CUSTOM.x;
    rest.x += INSTANCE_CUSTOM.y * 7.0;
}

void fragment() {
    ALBEDO = COLOR.rgb;
    ROUGHNESS = 0.9;
    RIM = 0.5;
    RIM_TINT = 0.4;
    if (COLOR.a < 0.5) EMISSION = COLOR.rgb * 2.5;
    if (burn > 0.0) {
        float v = vnoise(rest.xy * 3.5 + rest.z * 2.0) * 0.7 + vnoise(rest.zy * 11.0) * 0.3;
        float d = v - burn * 1.15 + 0.08;
        if (d < 0.0) discard;
        float ember = 1.0 - smoothstep(0.05, 0.16, d);
        float hot = min(burn * 3.0, 1.0);
        ALBEDO = mix(ALBEDO, vec3(0.20, 0.008, 0.004), hot);
        EMISSION = mix(vec3(0.55, 0.02, 0.0) * hot * (1.0 - burn), vec3(1.0, 0.30, 0.02) * 3.0, ember);
    }
}

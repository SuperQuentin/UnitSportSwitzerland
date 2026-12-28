shader_type spatial;
// Ripe wheat (WheatField.cs): a clump placed by INSTANCE_CUSTOM (x, y, z, its own number), swaying with t, lying down
// where something landed.
render_mode diffuse_toon, specular_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float t = 0.0;
uniform float wave = 0.35;            // seconds for the press to reach the rim
uniform int flats = 0;
uniform vec4 centres[4];              // x, z, half across, half along
uniform vec4 axes[4];                 // along (x, z), sweep
uniform float since[4];               // seconds since each landing

varying float height;

void vertex() {
    vec3 at = INSTANCE_CUSTOM.xyz;
    float seed = INSTANCE_CUSTOM.w;
    float a = seed * 6.2831;
    float c = cos(a), s = sin(a);
    mat2 turn = mat2(vec2(c, s), vec2(-s, c));
    vec3 v = VERTEX * (0.88 + 0.3 * hash1(seed * 91.0));
    v.xz = turn * v.xz;
    vec3 n = NORMAL;
    n.xz = turn * n.xz;
    float h = v.y;
    height = h;

    // gusts running across the field
    float bend = clamp(h / 0.9, 0.0, 1.2);
    bend *= bend;
    float gust = sin(t * 1.7 - at.x * 0.45 - at.z * 0.3) + 0.45 * sin(t * 3.1 - at.x * 1.1 + at.z * 0.7 + seed * 2.0);
    vec2 sway = vec2(0.09, 0.055) * gust + vec2(sin(t * 4.3 + seed * 40.0), cos(t * 3.7 + seed * 23.0)) * 0.012;

    float down = 0.0;
    vec2 lie = vec2(0.0);
    for (int i = 0; i < flats; i++) {
        vec2 along = axes[i].xy;
        vec2 across = vec2(-along.y, along.x);
        vec2 d = at.xz - centres[i].xy;
        vec2 q = vec2(dot(d, across), dot(d, along)) / centres[i].zw;
        float r = length(q) + (seed - 0.5) * 0.14;
        if (r > 1.0) continue;
        float k = clamp((since[i] - r * wave) / 0.12, 0.0, 1.0);
        if (k <= down) continue;
        down = k;
        vec2 out_way = length(d) > 0.01 ? normalize(d) : along;
        lie = normalize(out_way + along * axes[i].z * 2.0 + vec2(seed - 0.5, hash1(seed * 7.0) - 0.5) * 0.5);
    }

    v.xz += sway * bend * (1.0 - down);
    if (down > 0.0) {
        float angle = down * (1.38 + 0.14 * hash1(seed * 13.0));
        float along_lie = h * sin(angle);
        v.xz += lie * along_lie;
        v.y = h * cos(angle) + 0.03 * down + 0.05 * hash1(seed * 5.0) * down;
    }
    VERTEX = v + at;
    // lit from above more than from the side: the field reads as one mass
    NORMAL = normalize(mix(n, vec3(0.0, 1.0, 0.0), 0.55));
}

void fragment() {
    // darker down among the stalks
    float shade = mix(0.55, 1.0, smoothstep(0.0, 0.7, height));
    ALBEDO = COLOR.rgb * shade;
    ROUGHNESS = 1.0;
    EMISSION = COLOR.rgb * shade * 0.06;
}

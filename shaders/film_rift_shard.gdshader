shader_type spatial;
// Shards of sky drifting round the Gate (GateRift.cs); each placed by its instance number and t.
render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float t = 0.0;
uniform float grow = 1.0;
uniform float fade = 0.0;
uniform vec2 half_size = vec2(45.0, 60.0);

varying float tone;
varying vec3 bary;

void vertex() {
    float i = float(INSTANCE_ID);
    float ang = hash1(i) * 6.2831853 + t * (0.02 + 0.05 * hash1(i + 1.0));
    float ring = 1.12 + 0.45 * hash1(i + 2.0);
    float size = half_size.x * (0.025 + 0.085 * pow(hash1(i + 3.0), 2.0)) * grow * (1.0 - fade);
    vec3 centre = vec3(cos(ang) * half_size.x * ring, sin(ang) * half_size.y * ring,
        (hash1(i + 4.0) - 0.5) * half_size.x * 0.5);
    centre.y += sin(t * 0.6 + i) * half_size.y * 0.02 - fade * fade * half_size.y * 0.8;
    vec3 axis = normalize(vec3(hash1(i + 5.0) - 0.5, hash1(i + 6.0) - 0.5, hash1(i + 7.0) - 0.5) * 0.6 + vec3(0.0, 0.0, 0.5));
    VERTEX = spin(axis, t * (0.3 + hash1(i + 8.0)) + i) * (VERTEX * size) + centre;
    tone = hash1(i + 9.0);
    bary = COLOR.rgb;
}

void fragment() {
    float e = min(bary.x, min(bary.y, bary.z));
    ALBEDO = e < 0.09 ? (tone < 0.6 ? BLOOD * 1.3 : WHITE) : (tone < 0.45 ? DARK : (tone < 0.75 ? BLOOD * 0.3 : PLATE * 0.6));
}

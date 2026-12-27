shader_type spatial;
// A monster bursting into burning paper (BurningShards.cs), in units of its size.
render_mode unshaded, cull_disabled, shadows_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float since = 0.0;

varying float kind;
varying float burnt;
varying vec3 bary;
varying vec2 at;

void vertex() {
    float i = float(INSTANCE_ID);
    float z = hash1(i + 1.0) * 2.0 - 1.0;
    float a = hash1(i + 2.0) * 6.2831853;
    vec3 dir = vec3(cos(a) * sqrt(1.0 - z * z), z, sin(a) * sqrt(1.0 - z * z));
    float speed = 0.45 + 1.15 * hash1(i + 3.0);
    float life = 0.9 + 1.0 * hash1(i + 4.0);
    burnt = since / life;
    float go = 1.0 - exp(-since * 4.0);
    vec3 centre = dir * (0.12 + speed * go) + vec3(0.0, 0.25 * go - 0.32 * since * since, 0.0);
    float size = (0.045 + 0.15 * pow(hash1(i + 5.0), 2.5)) * step(burnt, 1.0);
    vec3 axis = normalize(vec3(hash1(i + 6.0) - 0.5, hash1(i + 7.0) - 0.5, hash1(i + 8.0) - 0.5));
    at = VERTEX.xy + vec2(i, i * 1.7);
    VERTEX = spin(axis, i + since * (2.0 + 9.0 * hash1(i + 9.0)) * exp(-since)) * (VERTEX * size) + centre;
    kind = hash1(i + 10.0);
    bary = COLOR.rgb;
}

void fragment() {
    float left = vnoise(at * 2.2) * 0.8 + vnoise(at * 6.0) * 0.2 - (burnt - 0.35) * 1.4;
    if (left < 0.0) discard;
    vec3 c = kind < 0.5 ? DARK : (kind < 0.8 ? BLOOD : PLATE);
    if (min(bary.x, min(bary.y, bary.z)) < 0.06) c = kind < 0.5 ? BLOOD : DARK;
    if (left < 0.22 && burnt > 0.2) c = left < 0.09 ? WHITE : BLOOD * 1.6;
    if (since < 0.08) c = WHITE;
    ALBEDO = c;
}

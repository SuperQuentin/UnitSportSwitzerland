shader_type spatial;
// Flakes of burning paper (AshFall.cs): each falls through the box again and again, placed by its number and t.
render_mode unshaded, cull_disabled, shadows_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float t = 0.0;
uniform vec3 box = vec3(10.0, 8.0, 10.0);
uniform float flake = 0.09;

varying float kind;
varying float seed;

void vertex() {
    float i = float(INSTANCE_ID);
    float fall = (0.35 + 0.55 * hash1(i + 1.0)) / box.y;
    float y = fract(hash1(i + 2.0) - t * fall);
    vec3 centre = vec3((hash1(i + 3.0) - 0.5) * box.x, y * box.y, (hash1(i + 4.0) - 0.5) * box.z);
    centre.x += sin(t * (0.5 + hash1(i + 5.0)) + i) * 0.45;
    centre.z += cos(t * (0.4 + hash1(i + 6.0)) + i * 1.7) * 0.35;
    float size = flake * (0.4 + 1.2 * pow(hash1(i + 7.0), 2.0)) * smoothstep(0.0, 0.05, y) * smoothstep(1.0, 0.95, y);
    vec3 axis = normalize(vec3(hash1(i + 8.0) - 0.5, hash1(i + 9.0) - 0.5, hash1(i + 10.0) - 0.5));
    VERTEX = spin(axis, t * (0.8 + 2.2 * hash1(i + 11.0)) + i) * (VERTEX * size) + centre;
    kind = hash1(i + 12.0);
    seed = i;
}

void fragment() {
    vec2 p = (UV - 0.5) * 2.0;
    float e = 1.0 - length(p) - (vnoise(p * 2.6 + seed) - 0.35) * 0.9;
    if (e < 0.0) discard;
    vec3 c = kind < 0.6 ? DARK : (kind < 0.85 ? BLOOD * 0.35 : PLATE * 0.7);
    // half of them still burn along an edge
    float hot = dot(p, vec2(cos(seed), sin(seed)));
    if (kind > 0.45 && hot > -0.1 && e < 0.24) c = e < 0.09 ? WHITE : BLOOD * 1.6;
    ALBEDO = c;
}

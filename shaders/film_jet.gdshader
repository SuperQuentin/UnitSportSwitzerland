shader_type spatial;
// The Jet d'Eau's column and crown (JetDeau.cs): flat white water with streaks climbing, ragged edges, and the cut.
render_mode unshaded, cull_disabled, shadows_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float t = 0.0;
uniform float part = 0.0;       // 0 whole, 1 below the cut, 2 above it
uniform float since = 0.0;      // seconds since the cut
uniform float drop = 0.0;       // how far the upper part has fallen
uniform float cut_y = 70.0;
uniform float cut_slope = 0.9;
uniform float height = 140.0;

varying vec3 local;

void vertex() {
    local = VERTEX;
    float a = atan(VERTEX.z, VERTEX.x);
    float w = vnoise(vec2(a * 3.0, VERTEX.y * 0.16 - t * 4.0)) - 0.5;
    VERTEX.xz *= 1.0 + w * (0.30 + 0.55 * VERTEX.y / height);
    // the wind leans it
    VERTEX.x += pow(VERTEX.y / height, 3.0) * (4.0 + 1.2 * sin(t * 1.3 + VERTEX.y * 0.04));
}

void fragment() {
    float plane = cut_y + local.x * cut_slope;
    if (part == 1.0 && local.y > plane) discard;
    if (part == 2.0 && (local.y < plane || local.y - drop < 0.0)) discard;
    float a = atan(local.z, local.x);
    float rise = vnoise(vec2(a * 5.0, local.y * 0.11 - t * 3.4));
    float fine = vnoise(vec2(a * 13.0, local.y * 0.35 - t * 9.0));
    float facing = abs(dot(NORMAL, VIEW));
    float high = local.y / height;
    if (facing < 0.55 && fine + facing < 0.62 + high * 0.25) discard;
    if (high > 0.84 && fine < (high - 0.84) * 3.6) discard;
    vec3 c = WHITE;
    if (rise < 0.42 || facing < 0.45) c = PLATE;
    if (rise < 0.27 || local.x > 2.0 && facing < 0.75) c = vec3(0.36, 0.24, 0.30);
    if (part > 0.5 && since < 1.2) {
        float near = abs(local.y - plane);
        if (near < 4.5 * (1.0 - since / 1.2)) c = near < 1.2 ? DARK : BLOOD;
    }
    ALBEDO = c;
}

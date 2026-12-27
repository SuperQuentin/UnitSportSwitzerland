shader_type spatial;
// The water falling back on the lee side of the Jet d'Eau (JetDeau.cs): streaks and holes, thinner as it falls.
render_mode unshaded, cull_disabled, shadows_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float t = 0.0;
uniform float drop = 0.0;
uniform float gone = 0.0;

varying vec3 local;

void vertex() {
    local = VERTEX;
    float s = UV.y;
    VERTEX.x += s * (sin(t * 1.1 + s * 5.0 + UV2.x * 9.0) * 2.0 + (vnoise(vec2(s * 6.0 - t, UV2.x * 5.0)) - 0.5) * 6.0);
    VERTEX.z += s * (vnoise(vec2(s * 5.0 - t * 0.8, UV2.x * 3.0 + 9.0)) - 0.5) * 8.0;
}

void fragment() {
    if (local.y - drop < 0.0) discard;
    float k = UV.x;     // 0 at the column, 1 the outer arc
    float s = UV.y;     // 0 at the top, 1 at the water
    float fall = vnoise(vec2(k * 34.0 + UV2.x * 20.0, s * 7.0 - t * 1.7)) * 0.6
        + vnoise(vec2(k * 90.0, s * 26.0 - t * 5.0)) * 0.4;
    float density = 0.62 - 0.30 * s - 0.28 * smoothstep(0.6, 1.0, k) - gone;
    density += smoothstep(0.10, 0.0, abs(k - 0.93)) * 0.10 - step(0.985, k);
    if (fall > density) discard;
    ALBEDO = fall < density - 0.18 ? WHITE : (fall < density - 0.07 ? PLATE : vec3(0.36, 0.24, 0.30));
}

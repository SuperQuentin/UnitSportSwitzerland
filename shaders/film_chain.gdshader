shader_type spatial;
// A link of the red chain (RedChain.cs): white-hot where the wire faces the eye, blood red to its edge, a dark rim.
render_mode unshaded, fog_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float t = 0.0;

varying float beat;

void vertex() {
    // heat running along the chain
    beat = 0.5 + 0.5 * sin(t * 9.0 - float(INSTANCE_ID) * 0.55);
}

void fragment() {
    float f = abs(dot(normalize(NORMAL), normalize(VIEW)));
    vec3 c = BLOOD * 1.5;
    if (f < 0.34) c = BLOOD * 0.3;
    if (f > 0.91 - 0.06 * beat) c = PLATE;
    if (f > 0.975 - 0.05 * beat) c = WHITE * 1.3;
    ALBEDO = c;
}

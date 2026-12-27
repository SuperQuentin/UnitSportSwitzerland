shader_type spatial;
// The Ledger's page (LedgerPage.cs): red-tinted parchment, a ruled frame and torn edges that glow.
render_mode unshaded, cull_disabled, shadows_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float t = 0.0;

void fragment() {
    vec2 m = vec2(UV.x * 0.9, UV.y * 1.2);   // metres from the top left
    float e = min(min(m.x, 0.9 - m.x), min(m.y, 1.2 - m.y));
    float torn = e - (vnoise(m * 38.0) * 0.014 + vnoise(m * 130.0) * 0.006);
    if (torn < 0.0) discard;
    float stain = vnoise(m * 5.0) * 0.65 + vnoise(m * 21.0) * 0.35;
    vec3 c = mix(PLATE, vec3(0.62, 0.20, 0.17), smoothstep(0.48, 0.85, stain) * 0.55 + smoothstep(0.20, 0.0, e) * 0.55);
    // the creases
    float crease = min(abs(m.y - 0.4), abs(m.y - 0.8));
    c *= 1.0 - 0.28 * smoothstep(0.012, 0.0, crease);
    if (abs(e - 0.050) < 0.006) c = DARK;
    if (abs(e - 0.066) < 0.0025) c = BLOOD;
    float pulse = 0.5 + 0.5 * sin(t * 4.0 + (m.x + m.y) * 9.0);
    if (torn < 0.022) c = BLOOD * (1.0 + 0.6 * pulse);
    if (torn < 0.007 + 0.004 * pulse) c = WHITE;
    if (!FRONT_FACING) c = torn < 0.022 ? c : BLOOD * (0.16 + 0.12 * stain);
    ALBEDO = c;
}

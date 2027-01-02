shader_type spatial;
// A soft red glow behind a film prop (LedgerPage.cs).
render_mode unshaded, cull_disabled, blend_add, depth_draw_never, shadows_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float strength = 1.0;

void fragment() {
    vec2 p = (UV - 0.5) * 2.0;
    float d = length(p * p * p * 0.55 + p * 0.45);
    ALBEDO = BLOOD;
    ALPHA = pow(clamp(1.0 - d, 0.0, 1.0), 2.0) * strength;
}

shader_type spatial;
// The red glow round the chain (RedChain.cs): a fatter link, faint, added over what is behind.
render_mode unshaded, blend_add, depth_draw_never, shadows_disabled, fog_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float t = 0.0;
uniform float fade = 1.0;

void fragment() {
    float f = abs(dot(normalize(NORMAL), normalize(VIEW)));
    ALBEDO = BLOOD;
    ALPHA = pow(f, 3.0) * (0.2 + 0.04 * sin(t * 7.0)) * fade;
}

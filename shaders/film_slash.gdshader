shader_type spatial;
// The killing blow (StrikeSlash.cs): a crescent strip. UV.x along the arc, UV.y from inner (0) to outer (1), past both for the glow.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float head = 1.0;    // how far the blade has gone
uniform float thin = 0.0;    // 0 full crescent, 1 a line

void fragment() {
    float u = UV.x;
    if (u > head) discard;
    float v = UV.y;
    // shrinks onto the line near the outer edge
    float centre = 0.72;
    float x = (v - centre) / mix(1.0, 0.13, thin) + centre;
    // speed streaks torn out of the inner side
    float streak = vnoise(vec2(x * 22.0, u * 5.0));
    vec3 c;
    float a = 1.0;
    if (x < -0.04 || x > 1.04) {
        c = BLOOD;
        float d = x < 0.0 ? -x : x - 1.0;
        a = pow(clamp(1.0 - d / 0.3, 0.0, 1.0), 2.0) * 0.55 * (1.0 - thin * 0.7);
    } else if (x < 0.0 || x > 0.975) {
        c = DARK;
    } else {
        if (x < 0.45 && streak < 0.62 - x) discard;
        c = BLOOD;
        float core = smoothstep(0.0, 0.3, u);
        if (x > mix(0.90, 0.52, core) && x < 0.91) c = PLATE;
        if (x > mix(0.90, 0.60, core) && x < 0.89) c = WHITE * 1.2;
    }
    // the tip flares while the blade moves
    if (head < 0.999 && x > 0.3 && x < 0.975 && head - u < 0.09 * (x - 0.3)) c = WHITE * 1.2;
    ALBEDO = c;
    ALPHA = a;
}

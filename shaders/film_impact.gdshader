shader_type spatial;
// The manga impact frame (ImpactLines.cs): a full-screen quad of speed lines on black, drawn over everything in the world.
render_mode unshaded, cull_disabled, depth_draw_never, depth_test_disabled, shadows_disabled, fog_disabled;

#include "res://shaders/film_common.gdshaderinc"

uniform float frame = 0.0;       // the drawing's number: a new set of lines each
uniform float inverted = 0.0;
uniform vec2 focus = vec2(0.5, 0.5);
uniform float backdrop = 1.0;    // 1 black plate, 0 lines only over the picture

void vertex() {
    POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

void fragment() {
    vec2 p = SCREEN_UV - focus;
    p.x *= VIEWPORT_SIZE.x / VIEWPORT_SIZE.y;
    float r = length(p);
    float a = atan(p.y, p.x) / 6.2831853 + 0.5;
    float ink = 0.0;
    float red = 0.0;
    for (int layer = 0; layer < 3; layer++) {
        float n = layer == 0 ? 67.0 : (layer == 1 ? 149.0 : 331.0);
        float x = a * n;
        float i = floor(x);
        float seed = i + float(layer) * 517.0 + frame * 71.0;
        if (hash1(seed) > 0.55) continue;
        float start = 0.17 + 0.34 * hash1(seed + 1.0) + float(layer) * 0.05;
        // a wedge: nothing at its point, its full width at the screen's edge
        float w = (0.15 + 0.35 * hash1(seed + 2.0)) * clamp((r - start) / 0.55, 0.0, 1.0);
        float line = 1.0 - smoothstep(w - fwidth(x) * 0.7, w + fwidth(x) * 0.7, abs(fract(x) - 0.5));
        if (r < start) line = 0.0;
        if (hash1(seed + 3.0) < 0.22) red = max(red, line);
        else ink = max(ink, line);
    }
    // the white burst at the heart, its edge in spikes
    float s = a * 41.0;
    float spike = mix(hash1(floor(s) + frame), hash1(mod(floor(s) + 1.0, 41.0) + frame), fract(s));
    float burst = 1.0 - smoothstep(-0.004, 0.004, r - (0.035 + 0.075 * spike * spike));

    vec3 c = vec3(0.0);
    c = mix(c, BLOOD, red);
    c = mix(c, WHITE, max(ink, burst * backdrop));
    if (inverted > 0.5) c = max(red, 0.0) > 0.5 && ink < 0.5 ? BLOOD : mix(WHITE, DARK, max(ink, burst * backdrop));
    float a_out = backdrop > 0.5 ? 1.0 : max(max(ink, red), 0.0);
    ALBEDO = c;
    ALPHA = a_out;
}

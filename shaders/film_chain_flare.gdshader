shader_type spatial;
// The flare at the chain's flying end (RedChain.cs), facing the camera.
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

#include "res://shaders/film_common.gdshaderinc"

void vertex() {
    float size = length(MODEL_MATRIX[0].xyz);
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0] * size, INV_VIEW_MATRIX[1] * size, INV_VIEW_MATRIX[2] * size, MODEL_MATRIX[3]);
}

void fragment() {
    vec2 p = (UV - 0.5) * 2.0;
    float d = length(p);
    float glow = pow(clamp(1.0 - d, 0.0, 1.0), 2.0);
    // four short rays
    float ray = max(1.0 - abs(p.x) * 14.0, 0.0) * (1.0 - abs(p.y)) + max(1.0 - abs(p.y) * 14.0, 0.0) * (1.0 - abs(p.x));
    ALBEDO = mix(BLOOD * 1.6, WHITE, clamp(glow * 1.4 - 0.3, 0.0, 1.0));
    ALPHA = clamp(glow + ray * 0.6, 0.0, 1.0);
}

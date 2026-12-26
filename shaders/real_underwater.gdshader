// Under the water in the realistic styles (#2792; World/WaterSurface shows it): what the water takes of the view, colour
// by colour. Two passes, since each colour fades at its own pace: this one multiplies the picture by what is left of it,
// its next pass (real_underwater_light) adds the light the water itself throws into the eye.
shader_type spatial;
render_mode unshaded, cull_disabled, depth_test_disabled, depth_draw_never, blend_mul, fog_disabled, shadows_disabled;
#include "res://shaders/common/underwater_real.gdshaderinc"

void fragment() {
    vec3 dir;
    float dist = water_path(SCREEN_UV, INV_PROJECTION_MATRIX, INV_VIEW_MATRIX, CAMERA_POSITION_WORLD, dir);
    ALBEDO = exp(-take * dist);
}

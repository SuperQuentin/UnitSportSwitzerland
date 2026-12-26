// The light the water throws into the eye (real_underwater's second pass): brighter toward the surface and the sun, dimmer
// with every metre down.
shader_type spatial;
render_mode unshaded, cull_disabled, depth_test_disabled, depth_draw_never, blend_add, fog_disabled, shadows_disabled;
#include "res://shaders/common/underwater_real.gdshaderinc"
global uniform vec3 world_tint;
global uniform vec3 world_sky_sun;

void fragment() {
    vec3 dir;
    float dist = water_path(SCREEN_UV, INV_PROJECTION_MATRIX, INV_VIEW_MATRIX, CAMERA_POSITION_WORLD, dir);
    float under = max(surface_y - CAMERA_POSITION_WORLD.y, 0.0);
    // looking up is looking at the light, down into the dark
    float up = 0.55 + 0.45 * smoothstep(-0.8, 0.9, dir.y);
    float sun = pow(max(dot(dir, normalize(vec3(world_sky_sun.x * 0.7, abs(world_sky_sun.y) + 0.35, world_sky_sun.z * 0.7))), 0.0), 6.0);
    vec3 light = world_tint * exp(-take * 0.8 * under) * (up + 0.7 * sun * smoothstep(0.0, 0.3, world_sky_sun.y));
    ALBEDO = back * strength * light * (1.0 - exp(-take * dist));
}

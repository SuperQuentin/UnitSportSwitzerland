shader_type spatial;
render_mode unshaded, fog_disabled, blend_mul, depth_draw_never, depth_test_disabled, cull_disabled, shadows_disabled;
// Drawn last into a side of the panorama (#2957, World/Globe/ShorePanorama): what has no depth is the sky. The stars, the sun's glow and
// the moon are meshes, and each square of them, drawn or not, stood in the picture as land. Multiplied, so only the share goes.

uniform sampler2D scene_depth : hint_depth_texture, filter_nearest;

void vertex() {
    POSITION = vec4(VERTEX.xy * 2.0, 1.0, 1.0);
}

void fragment() {
    if (texture(scene_depth, SCREEN_UV).r > 0.0) discard;
    ALBEDO = vec3(0.0);
    ALPHA = 0.0;
}

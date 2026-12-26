shader_type canvas_item;
render_mode blend_disabled, unshaded;
// One side of the panorama into its place, alpha and all (#2957, World/Globe/ShorePanorama).

void fragment() {
    COLOR = texture(TEXTURE, UV);
}

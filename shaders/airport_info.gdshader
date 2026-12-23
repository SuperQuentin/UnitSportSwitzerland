// The words of an airport's boards and signs (#2608, Airports/Info): glyph quads from the shared atlas (ShopSignAtlas, white on
// clear), the vertex colour their paint. Lit from inside, so the same by day and night. Nothing is set per frame.
shader_type spatial;
render_mode unshaded, cull_back, shadows_disabled, depth_draw_never;

uniform sampler2D atlas : source_color, filter_linear_mipmap_anisotropic, repeat_disable, hint_default_transparent;

void fragment() {
	ALBEDO = COLOR.rgb;
	ALPHA = texture(atlas, UV).a;
}

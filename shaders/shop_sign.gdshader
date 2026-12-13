// A shop front's word on its fascia (#2261, Interiors/ShopDress): quads cut from the shared atlas of every word (ShopSignAtlas,
// white on clear), the vertex colour the letters' paint. Lit from behind at night (world_night), a little by day so they read in
// the fascia's shade. Nothing is set per frame.
shader_type spatial;
render_mode cull_back, shadows_disabled;

#include "res://shaders/common/world.gdshaderinc"

uniform sampler2D atlas : source_color, filter_linear_mipmap, repeat_disable, hint_default_transparent;

void fragment() {
	float a = texture(atlas, UV).a;
	ALBEDO = COLOR.rgb;
	EMISSION = COLOR.rgb * (0.10 + 0.85 * world_night);
	ROUGHNESS = 0.7;
	ALPHA = a;
	ALPHA_SCISSOR_THRESHOLD = 0.5;
}

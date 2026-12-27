// Realistic+'s sky (#2731): real_sky.gdshaderinc with volume clouds, marched at half size.
shader_type sky;
render_mode use_half_res_pass;
#define AIR_STEPS 16
#define CLOUD_STEPS 22
#define CLOUD_FINE 4
#define CLOUD_LIGHT_STEPS 4
#include "res://shaders/real_sky.gdshaderinc"

void sky() {
	float dither = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715)))) * 0.6 + 0.2;
	if (AT_HALF_RES_PASS) {
		vec4 cl = clouds(EYEDIR, normalize(world_sky_sun), dither);
		COLOR = cl.rgb;
		ALPHA = cl.a;
	} else if (AT_CUBEMAP_PASS) {
		COLOR = real_sky(EYEDIR, clouds(EYEDIR, normalize(world_sky_sun), 0.5), false);
	} else {
		COLOR = real_sky(EYEDIR, HALF_RES_COLOR, true);
	}
}

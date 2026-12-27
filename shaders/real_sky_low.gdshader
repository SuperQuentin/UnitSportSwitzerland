// Realistic-'s sky (#2731): the same air and clouds as real_sky.gdshader in fewer steps, one pass, for the Mobile renderer.
shader_type sky;
#define AIR_STEPS 8
#define CLOUD_STEPS 6
#define CLOUD_FINE 1
#define CLOUD_LIGHT_STEPS 2
#include "res://shaders/real_sky.gdshaderinc"

void sky() {
	vec4 cl = clouds(EYEDIR, normalize(world_sky_sun), 0.5);
	COLOR = real_sky(EYEDIR, cl, !AT_CUBEMAP_PASS);
}

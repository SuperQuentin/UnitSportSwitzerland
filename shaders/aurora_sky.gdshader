// The northern lights in the sky (#2945, World/Aurora/AuroraSky): one quad over the screen, added to what is behind,
// under every ridge. Near the ground it shows the dome map; from high up and space it marches each pixel, up to the
// ground the scene drew there.
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, depth_test_disabled, cull_disabled, fog_disabled, shadows_disabled;

uniform sampler2D scene_depth : hint_depth_texture, filter_nearest;
uniform vec3 eye_km;
uniform mat3 to_magnetic;
uniform bool marched = false;
uniform int steps = 48;

#include "res://shaders/common/aurora.gdshaderinc"
#include "res://shaders/common/aurora_dome.gdshaderinc"

void vertex() {
	POSITION = vec4(VERTEX.xy, 0.5, 1.0);
}

void fragment() {
	float depth = texture(scene_depth, SCREEN_UV).r;
	vec4 at = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, max(depth, 1e-7), 1.0);
	vec3 seen = at.xyz / at.w;
	vec3 dir = normalize(mat3(INV_VIEW_MATRIX) * seen);
	vec3 c;
	if (marched) {
		c = aurora(eye_km, normalize(to_magnetic * dir), depth > 0.0 ? length(seen) / 1000.0 : 1e9, steps);
	} else {
		if (depth > 0.0 || dir.y <= 0.0) discard;
		c = textureLod(world_aurora_dome, aurora_uv(dir), 0.0).rgb;
	}
	ALBEDO = c * world_aurora;
}

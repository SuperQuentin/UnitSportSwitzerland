// The northern lights in the sky (#2945, World/Aurora/AuroraSky): one quad over the screen, added to what is behind,
// under every ridge. Near the ground it shows the map of the camera's own view
// (aurora_view.gdshader), or the dome map (a headset, the lowest quality); from high up and space it marches each pixel, up to the ground the scene drew there.
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, depth_test_disabled, cull_disabled, fog_disabled, shadows_disabled;

uniform sampler2D scene_depth : hint_depth_texture, filter_nearest;
uniform vec3 eye_km;
uniform mat3 to_magnetic;
uniform bool marched = false;
uniform int steps = 48;
uniform sampler2D view_map : repeat_disable, filter_linear;
uniform mat3 view_axes;
uniform vec2 view_reach = vec2(0.0);   // tangents of half the view map's width and height; 0: no such map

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
		// by direction, not by pixel: the map may be of a camera a frame older
		vec3 v = transpose(view_axes) * dir;
		vec2 at_map = view_reach.x > 0.0 && v.z < 0.0 ? v.xy / (-v.z * view_reach) : vec2(2.0);
		c = max(abs(at_map.x), abs(at_map.y)) < 1.0 ? textureLod(view_map, at_map * vec2(0.5, -0.5) + 0.5, 0.0).rgb
			: textureLod(world_aurora_dome, aurora_uv(dir), 0.0).rgb;
	}
	ALBEDO = c * world_aurora;
}

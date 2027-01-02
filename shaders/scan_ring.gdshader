shader_type spatial;
// The terrain scan's ring (#3292, src/Items/TerrainScanner.cs): a box round the scanner that paints a band where the
// drawn surface (the depth buffer) lies at the ring's distance, so it runs over ground, roads, bridges and rocks
// without a mesh of its own. Its radius is TerrainScan.Radius, its speed TerrainScan.RingSpeed.
render_mode unshaded, cull_front, depth_test_disabled, depth_draw_never, shadows_disabled, fog_disabled, blend_mix;
#include "res://shaders/common/curvature.gdshaderinc"

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform float age = 0.0;
uniform float ring_speed = 50.0;
uniform float radius = 80.0;
uniform float trail = 7.0;

varying flat vec3 centre;

void vertex() {
	centre = MODEL_MATRIX[3].xyz;
}

void fragment() {
	float front = age * ring_speed;
	if (front > radius + trail) discard;
	float depth = texture(depth_tex, SCREEN_UV).r;
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	vec3 ndc = vec3(SCREEN_UV, depth) * 2.0 - 1.0;
#else
	if (depth <= 0.0) discard;   // the sky
	vec3 ndc = vec3(SCREEN_UV * 2.0 - 1.0, depth);
#endif
	vec4 view = INV_PROJECTION_MATRIX * vec4(ndc, 1.0);
	view.xyz /= view.w;
	vec3 world = uncurve((INV_VIEW_MATRIX * vec4(view.xyz, 1.0)).xyz, CAMERA_POSITION_WORLD);
	vec3 from = world - centre;
	float r = length(from.xz);
	float behind = front - r;
	if (behind < 0.0 || behind > trail || r > radius || abs(from.y) > 90.0) discard;
	float crest = 1.0 - smoothstep(0.4, 1.0, behind);
	float tail = pow(1.0 - behind / trail, 2.0);
	ALBEDO = mix(vec3(0.05, 0.75, 1.0), vec3(1.0), crest);
	ALPHA = max(crest * 0.85, tail * 0.45) * (1.0 - smoothstep(radius * 0.75, radius, r));
}

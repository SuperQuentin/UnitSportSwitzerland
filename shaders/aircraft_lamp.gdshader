// An aircraft's outside lamps from afar and its landing lights from any distance (#2927, src/Avatar/AircraftLamps.cs): each is a quad whose
// corners share its point, laid a few pixels across on the screen whatever the distance and the lens. Nothing is set per frame.
//   COLOR.rgb the colour
//   NORMAL    the way the beam points (a landing light)
//   UV        the corner (-1..1)
//   UV2.x     1 a landing light: only from in front; 0 seen from all round
//   UV2.y     its size on a 1080 line screen by night, pixels (of a lamp seen from all round: its glow is 2.4 times as wide)
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;

#include "res://shaders/common/curvature.gdshaderinc"

global uniform float world_night;

// a landing light's glare from near by, metres across, by night and seen along the beam
uniform float glare_m = 1.5;

varying vec2 corner;
varying vec3 light;

void vertex() {
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 to_eye = MAIN_CAM_INV_VIEW_MATRIX[3].xyz - world;
	float dist = max(length(to_eye), 0.01);
	float dark = smoothstep(0.0, 0.7, world_night);
	float strength;
	float px = UV2.y;
	float metres = 0.0;
	if (UV2.x > 0.5) {
		float ahead = dot(normalize(mat3(MODEL_MATRIX) * NORMAL), to_eye / dist);
		// the beam's heart (whole within 7 degrees, gone at 28) and the little that spills round it (gone at 65)
		float heart = smoothstep(0.883, 0.9925, ahead);
		float spill = smoothstep(0.42, 0.883, ahead);
		// by day a small point, in the beam only, that the haze takes; by night it dazzles
		float day = heart * clamp(1.4 - dist / 8000.0, 0.0, 1.0);
		float night = (0.35 * spill + 1.9 * heart) * clamp(pow(3000.0 / dist, 0.4), 0.45, 1.0);
		strength = mix(day, night, dark);
		// (only the middle two fifths of it are bright: 9 is a point of 3 or 4)
		px = mix(mix(9.0, 6.0, clamp(dist / 6000.0, 0.0, 1.0)), px * (0.5 + 1.3 * heart), dark);
		metres = glare_m * heart * dark;
	} else {
		// by day the sun outshines them: from near by only
		strength = mix(clamp(1.2 - dist / 4000.0, 0.0, 0.8), clamp(pow(3000.0 / dist, 0.4), 0.5, 1.0) * 1.2, dark);
		px *= mix(1.5, 2.4, dark);
	}
	light = COLOR.rgb * COLOR.rgb * strength;   // (squared: a red or green heart stays red or green)

	vec4 v = CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world);
	// a little toward the camera, out of the wing it sits in
	float d = max(length(v.xyz), 0.01);
	v.xyz *= 1.0 - min(0.3, 0.02 * d) / d;
	VERTEX = v.xyz;
	POSITION = PROJECTION_MATRIX * v;
	px = max(px * VIEWPORT_SIZE.y / 1080.0, metres / d * abs(PROJECTION_MATRIX[1][1]) * 0.5 * VIEWPORT_SIZE.y);
	POSITION.xy += UV * px / VIEWPORT_SIZE * POSITION.w;
	corner = UV;
	if (strength <= 0.004) POSITION = vec4(2.0, 2.0, 2.0, 1.0);
}

void fragment() {
	float a = clamp(1.0 - length(corner), 0.0, 1.0);
	// a hard bright heart in a soft ring; the heart hides what is behind it, the ring only adds
	float heart = smoothstep(0.55, 0.8, a);
	ALBEDO = light * (a * a * 0.6 + heart * 1.2);
	ALPHA = heart * clamp(max(light.r, max(light.g, light.b)), 0.0, 1.0);
}

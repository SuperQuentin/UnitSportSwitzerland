// An airport's lights as points (#2607, src/Airports/Airfield/Look/AirfieldMeshes): each is a quad whose four corners share its point, laid
// a few pixels across on the screen whatever the distance, so a runway is a string of lights from 10 km out. Nothing is set per frame.
//   COLOR.rgb the colour toward the beam, COLOR.a how strong it is by day (0 out by day)
//   NORMAL    the way the beam points; UV the corner (-1..1)
//   UV2.x     what it is: 0 a beam, 1 all round, 2 a PAPI unit, 3 a flasher, 4 a guard light's lamp, 5 a stop bar, 6 the beacon, 7 a beam
//             with another colour behind
//   UV2.y     2: the angle it turns white at, degrees; 3: its place in the run, 0..1; 4: 0 or 1; 5: the bar's number; 7: the back colour's number
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;

#include "res://shaders/common/curvature.gdshaderinc"

global uniform float world_night;

// stop bars switched off, 32 to a number (AirfieldLook.SetStopBar)
uniform int bars_off[8];
// a light's size: metres across near by, never under this many pixels of a 1080 line screen
uniform float size_m = 0.5;
uniform float size_px = 3.4;

varying vec2 corner;
varying vec3 light;

vec3 back_colour(int i) {
	return i == 1 ? vec3(1.0, 0.62, 0.08) : i == 2 ? vec3(1.0, 0.05, 0.03) : i == 3 ? vec3(0.05, 1.0, 0.35) : vec3(1.0, 0.95, 0.85);
}

void vertex() {
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 eye = MAIN_CAM_INV_VIEW_MATRIX[3].xyz;
	vec3 to_eye = eye - world;
	float dist = max(length(to_eye), 0.01);
	vec3 way = to_eye / dist;
	vec3 beam = normalize(mat3(MODEL_MATRIX) * NORMAL);
	vec3 up = normalize(MODEL_MATRIX[1].xyz);
	float ahead = dot(beam, way);
	int kind = int(UV2.x + 0.5);
	float day = COLOR.a;
	vec3 colour = COLOR.rgb;
	float on = 1.0;
	float gain = 1.0;
	if (kind == 0) {
		on = smoothstep(0.05, 0.45, ahead);
	} else if (kind == 7) {
		if (ahead < 0.0) colour = back_colour(int(UV2.y + 0.5));
		// seen from the side a runway's edge light is a dim ring
		on = max(smoothstep(0.05, 0.45, abs(ahead)), 0.25);
	} else if (kind == 2) {
		float angle = degrees(asin(clamp(dot(way, up), -1.0, 1.0)));
		// three minutes of arc of pink between the red and the white
		colour = mix(vec3(1.0, 0.03, 0.02), vec3(1.0, 0.97, 0.90), smoothstep(-0.025, 0.025, angle - UV2.y));
		on = smoothstep(0.3, 0.7, ahead);
		gain = 1.7;
	} else if (kind == 3) {
		// two runs a second, a flash of a twentieth
		on = smoothstep(0.05, 0.4, ahead) * step(fract(TIME * 2.0 - UV2.y * 0.5), 0.07);
		gain = 3.0;
	} else if (kind == 4) {
		on = smoothstep(0.0, 0.3, ahead) * step(0.5, fract(TIME * 0.75 + UV2.y * 0.5));
		gain = 1.3;
	} else if (kind == 5) {
		int bar = int(UV2.y + 0.5);
		on = smoothstep(0.0, 0.3, ahead) * float(((bars_off[bar / 32] >> (bar % 32)) & 1) == 0);
	} else if (kind == 6) {
		// white and green by turns, 24 flashes a minute, as the lamp comes round
		float t = fract(TIME * 0.2);
		colour = t < 0.5 ? vec3(1.0, 0.98, 0.92) : vec3(0.1, 1.0, 0.4);
		on = pow(max(0.0, 1.0 - abs(fract(t * 2.0) - 0.5) * 8.0), 2.0);
		gain = 3.0;
	}
	float strength = on * gain * mix(day, 1.0, world_night);
	// fades with the distance, but slowly: a lit runway is seen from very far
	strength *= clamp(pow(900.0 / dist, 0.6), 0.16, 1.0);
	light = colour * strength;

	vec4 v = CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world);
	// a little toward the camera: over the paint and the far ground's coarse cells
	float d = max(length(v.xyz), 0.01);
	v.xyz *= 1.0 - (min(0.06, 0.2 * d) + clamp(d - 40.0, 0.0, 4000.0) * 0.004) / d;
	VERTEX = v.xyz;
	POSITION = PROJECTION_MATRIX * v;
	float per_px = VIEWPORT_SIZE.y / 1080.0;
	float near_px = size_m / d * PROJECTION_MATRIX[1][1] * -0.5 * VIEWPORT_SIZE.y;
	float px = max(abs(near_px), size_px * per_px * clamp(0.75 + 0.25 * gain, 0.8, 1.5));
	POSITION.xy += UV * px / VIEWPORT_SIZE * POSITION.w * 2.0;
	corner = UV;
	if (strength <= 0.004) POSITION = vec4(2.0, 2.0, 2.0, 1.0);
}

void fragment() {
	float a = clamp(1.0 - length(corner), 0.0, 1.0);
	// a hard bright heart in a soft ring
	float heart = smoothstep(0.55, 0.8, a);
	ALBEDO = light * (a * a * 0.9 + heart * 1.6);
	// the heart hides what is behind it, or a red light on a sunlit meadow turns orange; the ring only adds
	ALPHA = heart * clamp(max(light.r, max(light.g, light.b)), 0.0, 1.0);
}

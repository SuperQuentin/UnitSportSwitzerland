// An airfield's windsock (#2607, src/Airports/Airfield/Look/AirfieldModels): a cone along -Z from its ring, UV.x 0 at the ring and 1 at
// the tail. The wind stretches it: full by 15 knots (Annex 14's cone), hanging down the mast in still air. The mesh is built once.
shader_type spatial;
render_mode cull_disabled, diffuse_lambert;

#include "res://shaders/common/curvature.gdshaderinc"

// m/s
uniform float wind = 5.0;

void vertex() {
	float full = clamp(wind / 7.7, 0.0, 1.0);
	// it hangs more toward the tail: the angle below level grows along it
	float fall = mix(1.35, 0.06, full);
	float along = -VERTEX.z;
	float a = fall * (0.65 + 0.35 * UV.x) + 0.05 * UV.x * sin(TIME * (2.0 + wind) - UV.x * 5.0);
	float sway = 0.10 * UV.x * UV.x * sin(TIME * (1.3 + 0.5 * wind) - UV.x * 3.0);
	vec3 dir = vec3(sin(sway) * cos(a), -sin(a), -cos(sway) * cos(a));
	vec3 side = vec3(1.0, 0.0, 0.0);
	vec3 up = normalize(cross(side, dir)) * -1.0;
	// the hollow cloth sags where the wind does not fill it
	float round_ = mix(0.55, 1.0, clamp(full * 1.4 - UV.x * 0.4, 0.0, 1.0));
	VERTEX = dir * along + side * VERTEX.x + up * VERTEX.y * round_;
	NORMAL = normalize(side * cos(UV.y * TAU) + up * sin(UV.y * TAU));
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	POSITION = CURVED_CLIP(PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world);
}

void fragment() {
	ALBEDO = COLOR.rgb;
	if (!FRONT_FACING) { NORMAL = -NORMAL; }
	ROUGHNESS = 0.9;
}

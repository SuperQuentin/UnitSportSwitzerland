shader_type spatial;
render_mode unshaded, blend_add, cull_back, depth_draw_never, shadows_disabled;
// The spawn protection's bubble (#2408): a soft shell round a body for the two seconds it cannot be hurt, in its team's colour. A fresnel rim that
// pulses on the clock, so nothing is set from C# after it is made (no per-frame parameter, no per-frame allocation).
uniform vec3 tint : source_color = vec3(1.0, 0.45, 0.06);
uniform float strength = 1.0;

void fragment() {
	float rim = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 2.2);
	float pulse = 0.65 + 0.35 * sin(TIME * 9.0);
	ALBEDO = tint * (0.35 + 1.4 * rim) * pulse * strength;
	ALPHA = clamp(0.18 + 0.75 * rim, 0.0, 1.0);
}

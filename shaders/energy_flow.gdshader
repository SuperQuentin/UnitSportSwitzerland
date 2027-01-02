// A power cable of the solar house (#3123, src/World/Energy/SolarHouse): a tube built once, UV.x the metres along its flow.
// Beads are swellings of the tube that travel with `phase`; strength 0 leaves a dim, smooth cable.
shader_type spatial;
render_mode unshaded, shadows_disabled, fog_disabled;

#include "res://shaders/common/curvature.gdshaderinc"

uniform vec3 colour : source_color = vec3(0.98, 0.72, 0.10);
uniform vec3 idle : source_color = vec3(0.24, 0.27, 0.31);
uniform float phase = 0.0;
uniform float strength = 0.0;
uniform float spacing = 0.05;
// how far a bead stands out of the cable, and half its length, m
uniform float swell = 0.007;
uniform float half_length = 0.012;

varying float along;

float bead(float s) {
	float x = (fract((s - phase) / spacing) - 0.5) * spacing / half_length;
	return sqrt(max(1.0 - x * x, 0.0));
}

void vertex() {
	along = UV.x;
	if (strength > 0.0) {
		VERTEX += NORMAL * bead(along) * swell * (0.6 + 0.4 * strength);
	}
	POSITION = CURVED_CLIP(PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0), (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
}

void fragment() {
	float b = bead(along);
	vec3 lit = mix(colour * (0.55 + 0.2 * strength), mix(colour, vec3(1.0), 0.12), smoothstep(0.1, 0.7, b));
	ALBEDO = strength > 0.0 ? lit : idle;
}

shader_type spatial;
render_mode diffuse_toon, specular_toon, cull_disabled, depth_draw_opaque;

// The Seven Gates film's Collector: vertex colours (linear; alpha 0 glows, alpha 0.75 an arm: all of it goes with the upper half), cut by a plane into two halves,
// and burnt away like paper with a red rim.

uniform float dissolve = 0.0;          // 0 whole, 1 gone
uniform vec4 cut = vec4(0.0, 1.0, 0.0, 0.0);   // xyz normal, w offset, in the figure's mesh space
uniform float cut_side = 0.0;          // 0 no cut, 1 keep above the plane, -1 keep below
uniform float cut_glow = 0.0;

varying vec3 rest;

void vertex() {
	rest = VERTEX;
}

float hash(vec3 p) {
	p = fract(p * 0.3183099 + 0.1);
	p *= 17.0;
	return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float noise(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(hash(i), hash(i + vec3(1, 0, 0)), f.x), mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y),
		mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x), mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

void fragment() {
	ALBEDO = COLOR.rgb;
	ROUGHNESS = 0.9;
	RIM = 0.35;
	RIM_TINT = 0.6;
	if (COLOR.a < 0.5) EMISSION = COLOR.rgb * 2.0;
	float ember = 0.0;
	if (cut_side != 0.0) {
		float d = (dot(rest, cut.xyz) - cut.w) * cut_side;
		bool arm = COLOR.a > 0.6 && COLOR.a < 0.9;
		if (arm) {
			if (cut_side < 0.0) discard;
			d = 1.0;
		}
		if (d < 0.0) discard;
		ember = cut_glow * (1.0 - smoothstep(0.008, 0.028, d));
		if (!FRONT_FACING) ember = cut_glow;
	}
	if (dissolve > 0.0) {
		// the edges (far from the trunk's axis, and the top) go first, in ragged holes
		float out_ = clamp(length(rest.xz) * 1.6 + max(rest.y - 1.5, 0.0) * 0.9, 0.0, 1.0);
		float v = noise(rest * 7.0) * 0.45 + noise(rest * 23.0) * 0.15 + (1.0 - out_) * 0.4;
		float d = v - dissolve * 1.08;
		if (d < 0.0) discard;
		ALBEDO = mix(ALBEDO, vec3(0.008, 0.004, 0.003), 1.0 - smoothstep(0.04, 0.16, d));
		ember = max(ember, 1.0 - smoothstep(0.015, 0.055, d));
	}
	if (ember > 0.0) {
		ALBEDO = mix(ALBEDO, vec3(0.05, 0.0, 0.0), ember);
		EMISSION = mix(EMISSION, vec3(1.0, 0.09, 0.01) * 3.0, ember);
	}
}

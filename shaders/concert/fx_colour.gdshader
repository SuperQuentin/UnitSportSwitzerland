// Screen effects that recolour the picture (ScreenFxPipeline). mode: 0 duotone, 1 posterize, 2 thermal, 3 night vision,
// 4 negative (x-ray), 5 hue cycle, 6 solarize, 7 glow (halation), 8 vintage film, 9 one colour kept, 10 gradient map.
shader_type canvas_item;

#include "res://shaders/concert/fx_common.gdshaderinc"

vec3 ramp(float t, vec3 c0, vec3 c1, vec3 c2, vec3 c3) {
	t = clamp(t, 0.0, 1.0) * 3.0;
	if (t < 1.0) return mix(c0, c1, t);
	if (t < 2.0) return mix(c1, c2, t - 1.0);
	return mix(c2, c3, t - 2.0);
}

vec3 effect(vec2 uv) {
	vec3 c = tex(uv);
	float l = luma(c);
	if (mode == 0) return mix(col_a * 0.22, mix(col_b, vec3(1.0), 0.3), smoothstep(0.05, 0.85, l));
	if (mode == 1) return floor(c * 3.0 + 0.5) / 3.0;
	if (mode == 2) {
		vec3 t = ramp(l, vec3(0.02, 0.0, 0.25), vec3(0.6, 0.0, 0.6), vec3(1.0, 0.55, 0.0), vec3(1.0, 1.0, 0.75));
		return t;
	}
	if (mode == 3) {
		vec2 px = floor(uv * res);
		float grain = (hash21(px + floor(beat * 8.0) * 13.0) - 0.5) * 0.12;
		float line = 0.88 + 0.12 * step(0.5, fract(uv.y * 90.0));
		float lens = smoothstep(0.75, 0.35, length((uv - 0.5) * vec2(aspect() * 0.7, 1.0)));
		return vec3(0.12, 1.0, 0.25) * clamp(pow(l, 0.7) * 1.25 + grain, 0.0, 1.0) * line * lens;
	}
	if (mode == 4) return vec3(pow(1.0 - l, 1.5)) * vec3(0.7, 0.92, 1.0);
	if (mode == 5) return clamp(hue_turn(c, beat * PI / 8.0 + variant * TAU), vec3(0.0), vec3(1.0));
	if (mode == 6) return abs(sin(c * PI * 1.6 + vec3(0.0, 0.3, 0.6)));
	if (mode == 7) {
		vec3 sum = vec3(0.0);
		for (int i = 1; i <= 24; i++) {
			float k = float(i);
			float ang = k * 2.39996;
			float rad = sqrt(k / 24.0) * 0.06;
			vec3 s = tex(uv + vec2(cos(ang) / aspect(), sin(ang)) * rad);
			sum += max(s - vec3(0.45), vec3(0.0));
		}
		vec3 halo = sum / 24.0 * vec3(2.6, 2.0, 1.8);
		return 1.0 - (1.0 - c * 0.95) * (1.0 - clamp(halo, vec3(0.0), vec3(1.0)));
	}
	if (mode == 8) {
		vec2 px = floor(uv * res / 1.5);
		float frame = floor(beat * 6.0);
		float grain = (hash21(px + frame * 17.0) - 0.5) * 0.16;
		float scratch = step(0.996, hash21(vec2(floor(uv.x * res.x * 0.5), floor(beat * 3.0))));
		float vig = smoothstep(0.95, 0.3, length((uv - 0.5) * vec2(1.3, 1.1)));
		vec3 sepia = mix(vec3(0.1, 0.06, 0.03), vec3(1.0, 0.9, 0.68), pow(l, 0.9));
		return (sepia + grain + scratch * 0.25) * (0.4 + 0.6 * vig);
	}
	if (mode == 9) {
		// keeps the hues near the show's second colour, the rest black and white
		float hi = max(c.r, max(c.g, c.b)), lo = min(c.r, min(c.g, c.b));
		vec3 n = normalize(c - vec3(lo) + 1e-4);
		vec3 k = normalize(col_b - vec3(min(col_b.r, min(col_b.g, col_b.b))) + 1e-4);
		float keep = smoothstep(0.82, 0.96, dot(n, k)) * smoothstep(0.08, 0.25, hi - lo);
		return mix(vec3(clamp((l - 0.5) * 1.25 + 0.5, 0.0, 1.0)), c, keep);
	}
	return ramp(l, vec3(0.03, 0.0, 0.08), col_a, col_b, vec3(1.0, 0.97, 0.9));
}

void fragment() {
	COLOR = vec4(mix(tex(UV), effect(UV), amt), 1.0);
}

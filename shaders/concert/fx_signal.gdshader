// Screen effects of a bad signal (ScreenFxPipeline). Nothing changes the whole picture's brightness from one step to the next.
// mode: 0 RGB split, 1 VHS, 2 glitch blocks, 3 scanline roll, 4 interlace tear, 5 CRT.
shader_type canvas_item;

#include "res://shaders/concert/fx_common.gdshaderinc"

vec3 split(vec2 uv, vec2 off) {
	return vec3(tex(uv + off).r, tex(uv).g, tex(uv - off).b);
}

vec3 effect(vec2 uv) {
	if (mode == 0) {
		float a = beat * PI / 8.0 + variant * TAU;
		return split(uv, vec2(cos(a) / aspect(), sin(a)) * (0.012 + 0.022 * kick()));
	}
	if (mode == 1) {
		float line = floor(uv.y * 144.0);
		float wob = (hash21(vec2(line, floor(beat * 12.0))) - 0.5) * 0.006 + sin(uv.y * 14.0 + beat * 3.0) * 0.003;
		float band = smoothstep(0.09, 0.0, abs(uv.y - fract(1.1 - beat * 0.125)));
		wob += band * (hash21(vec2(line, floor(beat * 8.0))) - 0.5) * 0.09;
		vec2 p = uv + vec2(wob, 0.0);
		float y = luma(tex(p));
		// colour smeared and late, as tape does it
		vec3 c = vec3(0.0);
		for (int i = 1; i <= 4; i++) c += tex(p - vec2(float(i) * 0.008, 0.0));
		c /= 4.0;
		vec3 mixed = vec3(y) + (c - vec3(luma(c))) * 1.15;
		float snow = step(0.985, hash21(floor(uv * res / 2.0) + floor(beat * 12.0))) * band;
		return mixed * (0.92 + 0.08 * step(0.5, fract(uv.y * 144.0))) + snow * 0.5 + vec3(0.02, 0.0, 0.035);
	}
	if (mode == 2) {
		float step_n = floor(beat * 2.0);
		vec2 g = vec2(8.0, 14.0);
		vec2 block = floor(uv * g + vec2(floor(hash21(vec2(step_n, 1.0)) * 4.0), 0.0));
		float pick = hash21(block + step_n * 3.7);
		float row = floor(uv.y * 22.0);
		float tear = step(0.86, hash21(vec2(row, step_n))) * (hash21(vec2(row, step_n + 0.5)) - 0.5) * 0.16;
		vec2 p = uv + vec2(tear, 0.0);
		if (pick > 0.86) {
			p += (vec2(hash21(block + 11.0), hash21(block + 23.0)) - 0.5) * vec2(0.35, 0.12);
			return split(p, vec2(0.02, 0.0)).gbr * 0.5 + tex(p) * 0.5;
		}
		return split(p, vec2(0.008 + abs(tear) * 0.2, 0.0));
	}
	if (mode == 3) {
		float roll = fract(uv.y - beat * 0.25);
		float bar = smoothstep(0.0, 0.08, roll) * smoothstep(0.3, 0.1, roll);
		float jump = 0.04 * exp(-fract(beat * 0.25) * 8.0);
		vec3 c = split(vec2(uv.x + bar * 0.012, fract(uv.y + jump)), vec2(0.004, 0.0));
		float lines = 0.75 + 0.25 * step(0.5, fract(uv.y * res.y / 4.0));
		return c * lines * (1.0 - bar * 0.35) + vec3(0.02, 0.03, 0.05) * bar;
	}
	if (mode == 4) {
		float odd = step(0.5, fract(uv.y * res.y / 6.0));
		float wave = sin(uv.y * 9.0 + beat * PI) * 0.01 + 0.012 + 0.03 * kick();
		float tear_at = fract(beat * 0.37 + variant);
		float tear = step(tear_at, uv.y) * step(uv.y, tear_at + 0.12) * 0.07;
		return tex(uv + vec2((odd * 2.0 - 1.0) * wave + tear, 0.0)) * (0.82 + 0.18 * odd);
	}
	vec2 d = uv - 0.5;
	vec2 p = 0.5 + d * (1.0 + 0.16 * dot(d, d) * 2.0);
	if (p.x < 0.0 || p.y < 0.0 || p.x > 1.0 || p.y > 1.0) return vec3(0.01);
	vec3 c = split(p, vec2(0.002, 0.0));
	float cell = max(1.0, floor(res.y / 288.0 + 0.5));
	float column = mod(floor(p.x * res.x / cell), 3.0);
	vec3 mask = column < 0.5 ? vec3(1.25, 0.75, 0.75) : (column < 1.5 ? vec3(0.75, 1.25, 0.75) : vec3(0.75, 0.75, 1.25));
	float scan = 0.68 + 0.32 * abs(sin(p.y * res.y / (cell * 3.0) * PI));
	float vig = smoothstep(0.85, 0.35, length(d * vec2(1.15, 1.1)));
	return c * mask * scan * (0.45 + 0.55 * vig) * 1.25;
}

void fragment() {
	COLOR = vec4(mix(tex(UV), effect(UV), amt), 1.0);
}

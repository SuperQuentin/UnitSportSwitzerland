// Screen effects in print and line (ScreenFxPipeline). Cell sizes follow the picture's height, so they read the same at 256 and
// 1024 wide. mode: 0 halftone, 1 CMYK dots, 2 dither, 3 pixel art, 4 characters, 5 neon edges, 6 hatching, 7 comic.
shader_type canvas_item;

#include "res://shaders/concert/fx_common.gdshaderinc"

vec2 turn(vec2 p, float a) {
	return mat2(vec2(cos(a), sin(a)), vec2(-sin(a), cos(a))) * p;
}

// a round dot of the given ink share on a grid turned by a, cell px wide; returns its coverage
float screen_dot(vec2 px, float a, float cell, float share) {
	vec2 p = turn(px, a) / cell;
	float d = length(fract(p) - 0.5);
	float radius = sqrt(clamp(share, 0.0, 1.0)) * 0.68;
	return 1.0 - smoothstep(radius - 1.0 / cell, radius + 1.0 / cell, d);
}

// 5x5 characters, one bit a dot, from a blank to a solid block
int glyph(int k) {
	if (k == 0) return 0;
	if (k == 1) return 4096;                                   // .
	if (k == 2) return (4 << 5) | (4 << 15);                  // :
	if (k == 3) return 31 << 10;                               // -
	if (k == 4) return (4 << 5) | (31 << 10) | (4 << 15) | 4 | (4 << 20);  // +
	if (k == 5) return 17 | (10 << 5) | (31 << 10) | (10 << 15) | (17 << 20); // *
	if (k == 6) return 10 | (31 << 5) | (10 << 10) | (31 << 15) | (10 << 20); // #
	return 14 | (31 << 5) | (27 << 10) | (31 << 15) | (14 << 20); // @
}

vec3 effect(vec2 uv) {
	vec2 px = uv * res;
	float unit = res.y / 288.0;
	if (mode == 0) {
		float cell = max(4.0, 7.0 * unit);
		vec2 g = turn(px, 0.4) / cell;
		vec2 centre = turn((floor(g) + 0.5) * cell, -0.4) / res;
		vec3 c = tex(centre);
		float ink = screen_dot(px, 0.4, cell, pow(luma(c), 0.8) * 1.15);
		return mix(c * 0.12, min(c * 1.35, vec3(1.0)), ink);
	}
	if (mode == 1) {
		float cell = max(4.0, 6.0 * unit);
		vec3 c = tex(uv);
		float k = 1.0 - max(c.r, max(c.g, c.b));
		vec3 cmy = (1.0 - c - k) / max(1.0 - k, 1e-3);
		vec3 paper = vec3(0.97, 0.95, 0.9);
		paper *= 1.0 - screen_dot(px, 0.26, cell, cmy.x) * vec3(0.9, 0.1, 0.05);
		paper *= 1.0 - screen_dot(px, 1.31, cell, cmy.y) * vec3(0.05, 0.85, 0.15);
		paper *= 1.0 - screen_dot(px, 0.0, cell, cmy.z) * vec3(0.02, 0.08, 0.9);
		paper *= 1.0 - screen_dot(px, 0.79, cell, k) * 0.92;
		return paper;
	}
	if (mode == 2) {
		float cell = max(1.0, floor(1.6 * unit + 0.5));
		vec2 p = floor(px / cell);
		// the 4x4 ordered threshold, built from the 2x2 one
		vec2 m = mod(p, 2.0), n = mod(floor(p / 2.0), 2.0);
		float t = (4.0 * mod(2.0 * m.x + 3.0 * m.y, 4.0) + mod(2.0 * n.x + 3.0 * n.y, 4.0) + 0.5) / 16.0;
		vec3 c = tex((p + 0.5) * cell / res);
		return floor(c * 2.0 + t) / 2.0;
	}
	if (mode == 3) {
		float cell = max(3.0, res.y / 80.0);
		vec2 p = floor(px / cell);
		vec2 at = (p + 0.5) * cell / res;
		vec3 c = floor(tex(at) * 4.0 + 0.5) / 4.0;
		float line = step(1.2, edge(at, cell));
		return mix(c, vec3(0.08, 0.05, 0.1), line);
	}
	if (mode == 4) {
		float cell = max(6.0, floor(res.y / 40.0));
		vec2 p = floor(px / cell);
		vec3 c = tex((p + 0.5) * cell / res);
		int k = int(clamp(pow(luma(c), 0.75) * 8.6, 0.0, 7.0));
		ivec2 bit = ivec2(floor(fract(px / cell) * 6.0));
		float on = 0.0;
		if (bit.x < 5 && bit.y < 5) on = float((glyph(k) >> (bit.x + bit.y * 5)) & 1);
		return mix(c * 0.12, min(c * 1.5 + 0.1, vec3(1.0)), on);
	}
	if (mode == 5) {
		float e = smoothstep(0.25, 1.1, edge(uv, max(1.0, 1.5 * unit)));
		float glow = smoothstep(0.1, 1.4, edge(uv, max(3.0, 5.0 * unit)));
		vec3 ink = mix(col_a, col_b, clamp(uv.x + 0.25 * sin(beat * PI / 4.0 + uv.y * 3.0), 0.0, 1.0));
		return tex(uv) * 0.16 + ink * (e * 1.4 + glow * 0.45) + vec3(e * e * 0.3);
	}
	if (mode == 6) {
		float l = luma(tex(uv));
		float gap = max(3.0, 5.0 * unit);
		float ink = 0.0;
		if (l < 0.8) ink = max(ink, step(fract((px.x + px.y) / gap), 0.22));
		if (l < 0.55) ink = max(ink, step(fract((px.x - px.y) / gap), 0.26));
		if (l < 0.35) ink = max(ink, step(fract(px.y / gap), 0.3));
		if (l < 0.18) ink = max(ink, step(fract(px.x / gap), 0.4));
		ink = max(ink, smoothstep(0.5, 1.2, edge(uv, unit + 0.5)));
		return mix(vec3(0.95, 0.92, 0.85), vec3(0.08, 0.08, 0.12), ink);
	}
	vec3 c = tex(uv);
	float hi = max(c.r, max(c.g, c.b));
	vec3 flat_c = c / max(hi, 1e-3) * (floor(hi * 3.0 + 0.7) / 3.0);
	flat_c = mix(vec3(luma(flat_c)), flat_c, 1.35);
	float shade = 1.0 - smoothstep(0.2, 0.5, luma(c));
	flat_c *= 1.0 - 0.45 * screen_dot(px, 0.79, max(4.0, 6.0 * unit), shade * 0.6);
	float line = smoothstep(0.55, 0.9, edge(uv, max(1.0, 1.4 * unit)));
	return mix(clamp(flat_c, vec3(0.0), vec3(1.0)), vec3(0.03), line);
}

void fragment() {
	COLOR = vec4(mix(tex(UV), effect(UV), amt), 1.0);
}

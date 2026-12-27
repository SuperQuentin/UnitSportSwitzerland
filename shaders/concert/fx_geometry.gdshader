// Screen effects that move the picture about (ScreenFxPipeline). mode: 0 kaleidoscope, 1 mirror, 2 quad mirror, 3 tiles,
// 4 split screen, 5 tunnel, 6 fisheye, 7 ripple, 8 twirl, 9 zoom pulse, 10 droste, 11 mosaic, 12 slices, 13 shatter.
shader_type canvas_item;

#include "res://shaders/concert/fx_common.gdshaderinc"

vec3 effect(vec2 uv) {
	vec2 asp = vec2(aspect(), 1.0);
	vec2 d = (uv - 0.5) * asp;
	float r = length(d);
	float a = atan(d.y, d.x);
	if (mode == 0) {
		float n = variant > 0.5 ? 8.0 : 6.0;
		float seg = TAU / n;
		float f = abs(mod(a + beat * 0.12, seg) - seg * 0.5);
		float z = 1.0 - 0.06 * kick();
		return refl(0.5 + vec2(cos(f - 1.5708), sin(f - 1.5708)) * r * z / asp * 1.1);
	}
	if (mode == 1) {
		float x = 0.5 - abs(uv.x - 0.5);
		if (variant > 0.5) x = 1.0 - x;
		return tex(vec2(x, uv.y));
	}
	if (mode == 2) {
		return refl(vec2(0.5) - (abs(uv - 0.5) - vec2(0.25)));
	}
	if (mode == 3) {
		float n = variant > 0.5 ? 3.0 : 2.0;
		vec2 g = uv * n;
		vec2 c = floor(g);
		vec2 f = fract(g);
		if (mod(c.x + c.y, 2.0) > 0.5) f.x = 1.0 - f.x;
		return tex(f);
	}
	if (mode == 4) {
		// three panels: the wide picture in the middle, a punch-in on each side of it
		float g = uv.x * 3.0;
		float i = floor(g);
		float f = fract(g);
		float zoom = i == 1.0 ? 1.0 : 1.7 + 0.1 * kick();
		vec2 centre = vec2(0.5, i == 1.0 ? 0.5 : 0.42);
		vec2 p = centre + vec2((f - 0.5) / 3.0, uv.y - 0.5) / zoom;
		float line = step(0.012, f) * step(f, 0.988);
		return tex(p) * line;
	}
	if (mode == 5) {
		vec2 p = vec2(a / TAU * 4.0, 0.35 / max(r, 0.03) + beat * 0.25);
		vec3 wall = refl(p) * smoothstep(0.02, 0.35, r);
		// the artist stays in the middle of it
		return mix(refl(0.5 + d / asp * 1.3), wall, smoothstep(0.2, 0.34, r));
	}
	if (mode == 6) {
		float k = 0.9 + 0.35 * kick();
		return refl(0.5 + d * (0.55 + k * r * r) / asp);
	}
	if (mode == 7) {
		float w = sin(r * 38.0 - beat * TAU) * 0.018 * (0.5 + kick()) * smoothstep(0.02, 0.2, r);
		return refl(uv + d / max(r, 0.001) * w / asp);
	}
	if (mode == 8) {
		float t = max(0.0, 1.0 - r / 0.75);
		float turn = a + t * t * 3.5 * sin(since * PI / 8.0);
		return refl(0.5 + vec2(cos(turn), sin(turn)) * r / asp);
	}
	if (mode == 9) {
		float k = kick();
		vec3 sum = vec3(0.0);
		for (int i = 0; i < 8; i++) {
			float z = 1.0 + 0.16 * k + float(i) * 0.022 * k;
			sum += tex(0.5 + (uv - 0.5) / z);
		}
		return sum / 8.0;
	}
	if (mode == 10) {
		// screens within the screen, drifting in: one more level every two bars
		float s = 0.62;
		vec2 q = (uv - 0.5) * pow(s, fract(since / 8.0));
		for (int i = 0; i < 6; i++) {
			if (max(abs(q.x), abs(q.y)) >= 0.5 * s) break;
			q /= s;
		}
		float m = max(abs(q.x), abs(q.y));
		float rim = m < 0.5 * s + 0.008 ? 0.25 : 1.0;
		return tex(0.5 + q) * rim;
	}
	if (mode == 11) {
		float cells = 36.0 - 12.0 * kick();
		vec2 g = vec2(floor(cells * aspect()), floor(cells));
		return tex((floor(uv * g) + 0.5) / g);
	}
	if (mode == 12) {
		float band = floor(uv.y * 11.0);
		float shift = (hash21(vec2(band, floor(beat))) - 0.5) * 0.22 * exp(-fract(beat) * 2.5);
		return refl(uv + vec2(shift, 0.0));
	}
	// shatter: a jittered cell grid, every shard pushed its own way on the beat
	vec2 g = uv * asp * 5.0;
	vec2 cell = floor(g);
	float best = 9.0, second = 9.0;
	vec2 id = cell;
	for (int y = -1; y <= 1; y++) {
		for (int x = -1; x <= 1; x++) {
			vec2 c = cell + vec2(float(x), float(y));
			vec2 p = c + vec2(hash21(c), hash21(c + 7.3));
			float dist = length(g - p);
			if (dist < best) {
				second = best;
				best = dist;
				id = c;
			} else if (dist < second) second = dist;
		}
	}
	vec2 push = (vec2(hash21(id + 3.1), hash21(id + 9.7)) - 0.5) * (0.04 + 0.08 * kick());
	float crack = smoothstep(0.0, 0.035, second - best);
	return refl(uv + push) * mix(0.35, 1.0, crack);
}

void fragment() {
	COLOR = vec4(mix(tex(UV), effect(UV), amt), 1.0);
}

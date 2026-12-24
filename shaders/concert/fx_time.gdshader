// Screen effects made of earlier frames (ScreenFxPipeline): h0..h5 are the feed a quarter of a beat apart, head the newest.
// mode: 0 echo trails, 1 feedback zoom, 2 freeze frame, 3 stutter, 4 double exposure, 5 slit scan, 6 smear, 7 screen in screen.
shader_type canvas_item;

#include "res://shaders/concert/fx_common.gdshaderinc"

uniform sampler2D h0 : filter_linear, repeat_disable;
uniform sampler2D h1 : filter_linear, repeat_disable;
uniform sampler2D h2 : filter_linear, repeat_disable;
uniform sampler2D h3 : filter_linear, repeat_disable;
uniform sampler2D h4 : filter_linear, repeat_disable;
uniform sampler2D h5 : filter_linear, repeat_disable;
uniform int head = 0;

// the frame k quarter beats ago, 0..5
vec3 past(vec2 uv, int k) {
	vec2 p = clamp(uv, vec2(0.0), vec2(1.0));
	int i = (head - clamp(k, 0, 5) + 6) % 6;
	if (i == 0) return texture(h0, p).rgb;
	if (i == 1) return texture(h1, p).rgb;
	if (i == 2) return texture(h2, p).rgb;
	if (i == 3) return texture(h3, p).rgb;
	if (i == 4) return texture(h4, p).rgb;
	return texture(h5, p).rgb;
}

vec3 over(vec3 a, vec3 b) {
	return 1.0 - (1.0 - a) * (1.0 - clamp(b, vec3(0.0), vec3(1.0)));
}

vec3 effect(vec2 uv) {
	vec3 c = tex(uv);
	if (mode == 0) {
		// step print: the brightest of the fading copies, each drifting out and tinted
		vec3 out_c = c;
		for (int k = 1; k <= 5; k++) {
			float t = float(k);
			vec2 p = 0.5 + (uv - 0.5) / (1.0 + 0.035 * t) - vec2(0.022 * t * (variant > 0.5 ? 1.0 : -1.0), 0.0);
			vec3 tint = mix(col_b, col_a, t / 5.0) + 0.35;
			out_c = max(out_c, past(p, k) * tint * (1.0 - 0.13 * t));
		}
		return out_c;
	}
	if (mode == 1) {
		vec3 out_c = c * 0.85;
		for (int k = 1; k <= 5; k++) {
			float t = float(k);
			vec2 d = (uv - 0.5) * vec2(aspect(), 1.0);
			float a = t * 0.07 * sin(beat * PI / 8.0);
			d = mat2(vec2(cos(a), sin(a)), vec2(-sin(a), cos(a))) * d / (1.0 + 0.17 * t);
			vec3 old = past(0.5 + d / vec2(aspect(), 1.0), k);
			float ring = smoothstep(0.08, 0.3, length((uv - 0.5) * vec2(aspect(), 1.0)));
			out_c = over(out_c, max(old - 0.2, vec3(0.0)) * hue_turn(vec3(1.0, 0.6, 0.4), t * 0.9) * (0.75 - 0.1 * t) * ring);
		}
		return out_c;
	}
	if (mode == 2) {
		// the frame of the moment the effect came in, slowly pushed in on
		vec2 p = 0.5 + (uv - 0.5) / (1.0 + min(since, 16.0) * 0.012);
		vec3 f = texture(h0, p).rgb;
		vec2 q = abs(uv - 0.5);
		float rim = step(0.475, max(q.x, q.y));
		return mix(mix(vec3(luma(f)), f, 0.55), vec3(0.95), rim);
	}
	if (mode == 3) {
		// each beat's first frame held, then let go on the off beat
		int k = int(floor(fract(beat) * 4.0));
		return fract(beat * 0.5) < 0.5 ? past(uv, k) : past(uv, k % 2);
	}
	if (mode == 4) {
		vec2 p = 0.5 + (uv - 0.5) / 1.7 + vec2(variant > 0.5 ? 0.16 : -0.16, -0.04);
		vec3 ghost = past(p, 4);
		ghost = mix(vec3(luma(ghost)), ghost, 0.5) * 0.65;
		return over(c * 0.9, ghost);
	}
	if (mode == 5) {
		float x = variant > 0.5 ? uv.x : uv.y;
		float f = x * 5.0;
		int k = int(floor(f));
		return mix(past(uv, k), past(uv, k + 1), smoothstep(0.7, 1.0, fract(f)));
	}
	if (mode == 6) {
		// datamosh like: blocks dragged by what moved since a moment ago, the old picture bleeding through
		vec2 g = vec2(32.0, 18.0);
		vec2 block = (floor(uv * g) + 0.5) / g;
		float moved = length(tex(block) - past(block, 3));
		vec2 drag = (vec2(hash21(block * 91.0), hash21(block * 53.0)) - 0.5) * 0.12 * min(1.0, 0.25 + moved * 2.5);
		vec3 old = past(uv + drag, 2 + int(hash21(block * 17.0 + floor(beat)) * 3.0));
		return mix(tex(uv + drag * 0.5), old, clamp(0.4 + moved, 0.0, 0.85));
	}
	// screen in screen: the picture a moment ago in a corner
	vec2 size = vec2(0.34);
	vec2 at = vec2(variant > 0.5 ? 0.63 : 0.03, 0.62);
	vec2 q = (uv - at) / size;
	if (q.x > -0.02 && q.y > -0.035 && q.x < 1.02 && q.y < 1.035) {
		if (q.x < 0.0 || q.y < 0.0 || q.x > 1.0 || q.y > 1.0) return vec3(0.95);
		return past(q, 4);
	}
	return c;
}

void fragment() {
	COLOR = vec4(mix(tex(UV), effect(UV), amt), 1.0);
}

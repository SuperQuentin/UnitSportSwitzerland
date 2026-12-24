// Screen effects around the picture (ScreenFxPipeline). mode: 0 vignette, 1 light leak, 2 ratio bars, 3 the band under a title.
shader_type canvas_item;

#include "res://shaders/concert/fx_common.gdshaderinc"

vec3 effect(vec2 uv) {
	vec3 c = tex(uv);
	if (mode == 0) {
		float v = smoothstep(0.72, 0.22, length((uv - 0.5) * vec2(1.1, 1.0)));
		return c * (0.12 + 0.88 * v);
	}
	if (mode == 1) {
		float t = since * 0.18 + variant * 6.0;
		vec2 p = uv * vec2(aspect(), 1.0);
		float a = smoothstep(0.9, 0.0, length(p - vec2(0.1 + 0.25 * sin(t), 0.2 + 0.3 * cos(t * 0.7))));
		float b = smoothstep(1.0, 0.0, length(p - vec2(aspect() - 0.15, 0.7 + 0.25 * sin(t * 1.3))));
		vec3 leak = vec3(1.0, 0.45, 0.12) * a * 0.75 + vec3(0.95, 0.2, 0.55) * b * 0.55;
		return 1.0 - (1.0 - c) * (1.0 - leak);
	}
	if (mode == 2) {
		// cinema scope bars, or a squarer frame at the sides; they slide in and out with the effect
		if (variant > 0.5) {
			float bar = 0.5 * (1.0 - (4.0 / 3.0) / aspect()) * amt;
			return uv.x < bar || uv.x > 1.0 - bar ? vec3(0.0) : c;
		}
		float bar = 0.5 * (1.0 - aspect() / 2.39) * amt;
		return uv.y < bar || uv.y > 1.0 - bar ? vec3(0.0) : c;
	}
	float band = smoothstep(0.58, 0.82, uv.y);
	vec3 under = mix(c, col_a * 0.18, band * 0.85);
	float rule = step(abs(uv.y - 0.965), 0.008) * step(uv.x, clamp(since * 0.5, 0.0, 1.0));
	return mix(under, col_b, rule);
}

void fragment() {
	// the bars grow by themselves: they are not cross faded
	float k = mode == 2 ? 1.0 : amt;
	COLOR = vec4(mix(tex(UV), effect(UV), k), 1.0);
}

shader_type spatial;
// The terrain scan's marks (#3292, src/Items/TerrainScanner.cs): flat quads on the drawn ground, one MultiMesh a pulse.
// INSTANCE_CUSTOM: x = ScanClass, y = distance from the scanner (m). Each class has its own shape as well as its colour:
// a dot (easy), a triangle pointing uphill (steep), a cross (too steep), two waves (deep water), a jagged bar along the
// strip (crevasse). Unshaded, the same in every style; a dark rim keeps them readable on snow.
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled, blend_mix, skip_vertex_transform;
#include "res://shaders/common/curvature.gdshaderinc"

uniform float age = 0.0;
uniform float ring_speed = 50.0;      // TerrainScan.RingSpeed
uniform float seconds = 8.0;          // TerrainScan.MarkSeconds
uniform float fade_seconds = 1.5;     // TerrainScan.FadeSeconds

varying flat float kind;
varying flat float away;

void vertex() {
	kind = INSTANCE_CUSTOM.x;
	away = INSTANCE_CUSTOM.y;
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec4 view = curved_view(VIEW_MATRIX * vec4(world, 1.0), world, MAIN_CAM_INV_VIEW_MATRIX[3].xyz, VIEW_MATRIX);
	// toward the eye along its own line of sight: the same spot on screen, clear of the ground's depth
	view.xyz *= 1.0 - min(0.12, 0.05 + length(view.xyz) * 0.004) / max(length(view.xyz), 0.5);
	VERTEX = view.xyz;
	NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
}

float box(vec2 p, vec2 half_size) {
	vec2 d = abs(p) - half_size;
	return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0);
}

// signed distance to the class's shape on p in [-1, 1], +y the quad's "up"
float shape(vec2 p) {
	if (kind < 0.5) return length(p) - 0.36;
	if (kind < 1.5) {
		// an equilateral triangle, tip up
		const float k = 1.7320508;
		float r = 0.66;
		vec2 q = vec2(abs(p.x) - r, p.y + r / k);
		if (q.x + k * q.y > 0.0) q = vec2(q.x - k * q.y, -k * q.x - q.y) / 2.0;
		q.x -= clamp(q.x, -2.0 * r, 0.0);
		return -length(q) * sign(q.y);
	}
	if (kind < 2.5) {
		vec2 q = vec2(p.x + p.y, p.y - p.x) * 0.7071068;
		return min(box(q, vec2(0.82, 0.19)), box(q, vec2(0.19, 0.82)));
	}
	if (kind < 3.5) {
		float wave = 0.17 * sin(p.x * 6.2831853);
		float two = min(abs(p.y - wave - 0.34), abs(p.y - wave + 0.34)) - 0.13;
		return max(two, abs(p.x) - 0.84);
	}
	float zig = 0.34 * (abs(fract(p.x * 1.1) - 0.5) * 4.0 - 1.0);
	return max(abs(p.y - zig) - 0.24, abs(p.x) - 0.92);
}

vec3 colour() {
	if (kind < 0.5) return vec3(0.04, 0.85, 0.12);
	if (kind < 1.5) return vec3(1.0, 0.66, 0.0);
	if (kind < 2.5) return vec3(1.0, 0.03, 0.02);
	if (kind < 3.5) return vec3(0.02, 0.35, 1.0);
	return vec3(0.95, 0.06, 1.0);
}

void fragment() {
	float reached = age * ring_speed - away;
	if (reached < 0.0) discard;
	vec2 p = vec2(UV.x, 1.0 - UV.y) * 2.0 - 1.0;
	float d = shape(p);
	float edge = max(fwidth(d), 0.001);
	float rim = 1.0 - smoothstep(0.16 - edge, 0.16 + edge, d);
	if (rim <= 0.0) discard;
	float fill = 1.0 - smoothstep(-edge, edge, d);
	// white for a moment as the ring passes
	float flash = 1.0 - smoothstep(0.0, 9.0, reached);
	ALBEDO = mix(vec3(0.01), mix(colour(), vec3(1.0), flash * 0.7), fill);
	ALPHA = rim * (1.0 - smoothstep(seconds - fade_seconds, seconds, age)) * (kind < 0.5 ? 0.85 : 0.96);
}

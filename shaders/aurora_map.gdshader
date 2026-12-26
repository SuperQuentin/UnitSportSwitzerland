// The northern lights over a camera near the ground as a dome map (#2945, World/Aurora/AuroraSky): across the way round,
// up the angle over the horizon. Drawn once a frame in a small viewport, so the sky, both eyes of a headset and every lake
// share one march. HDR; the map is stored as it is, no tonemap.
shader_type canvas_item;
render_mode unshaded, blend_disabled;

uniform vec3 eye_km;
uniform mat3 to_magnetic;   // world axes to the magnetic ones
uniform int steps = 40;

#include "res://shaders/common/aurora.gdshaderinc"

void fragment() {
	float round_ = (UV.x - 0.5) * TAU, up = UV.y * 0.5 * PI;
	vec3 dir = vec3(sin(round_) * cos(up), sin(up), cos(round_) * cos(up));
	COLOR = vec4(aurora(eye_km, normalize(to_magnetic * dir), 1e9, steps), 1.0);
}

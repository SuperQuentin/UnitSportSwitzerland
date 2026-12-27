// The northern lights as the camera sees them, at a third of its resolution and a little past its edges (#2945,
// World/Aurora/AuroraSky): the sky from the ground. They are soft all over, so a ninth of the pixels draws them
// as well; shaders/aurora_sky.gdshader lays it behind the ridges at full resolution. HDR, stored as it is.
shader_type canvas_item;
render_mode unshaded, blend_disabled;

uniform vec3 eye_km;
uniform mat3 to_magnetic;   // world axes to the magnetic ones
uniform mat3 view_axes;     // the camera's axes in the world
uniform vec2 view_reach;    // tangents of half the map's width and height
uniform int steps = 48;

#include "res://shaders/common/aurora.gdshaderinc"

void fragment() {
	vec2 at = (UV * 2.0 - 1.0) * vec2(1.0, -1.0) * view_reach;
	COLOR = vec4(aurora(eye_km, normalize(to_magnetic * (view_axes * vec3(at, -1.0))), 1e9, steps), 1.0);
}

// The night side of a sign's faces (#3322, Airports/Landside/World/LandsideMesh): a second pass over a mesh of its own colours, adding light to what
// its builder marked (vertex alpha 0) as a panel lit from within does, with world_night. By day, and for everything unmarked, every triangle is
// folded away before it is drawn. No light source, nothing set per frame.
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_back, shadows_disabled, fog_disabled;

#include "res://shaders/common/world.gdshaderinc"

// how much of its own colour a face shines with, and from how far that has gone, metres
uniform float gain = 0.6;
uniform vec2 fade = vec2(250.0, 600.0);

void vertex() {
	if (COLOR.a > 0.5 || world_night < 0.01) {
		VERTEX = vec3(0.0);
	}
}

void fragment() {
	ALBEDO = COLOR.rgb * gain * world_night * (1.0 - smoothstep(fade.x, fade.y, length(VERTEX)));
}

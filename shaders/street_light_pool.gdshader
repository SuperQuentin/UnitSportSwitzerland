// A street lamp's pool of light on the ground (#2252, Terrain/StreetLights): a flat quad under each lamp, its UV running
// -1..1 across it, its vertex colour the lamp's warm white times its strength. Additive, drawn only at night (world_night)
// and while the street lamps are on (world_lamps: off for the Morgestraich, #1357). Nothing is set per frame. The quad is
// pulled toward the camera so a pool laid at the sidewalk's height still shows on the road a kerb lower.
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;

global uniform float world_night;
global uniform float world_lamps;

// metres the pool is pulled toward the eye (a kerb's step at street-level angles)
uniform float pull = 0.8;
uniform float strength = 0.55;
// metres the eye must be below a bridge deck's pool to lose it (#2340): it lights the deck's top, not the valley under it
uniform float below_margin = 0.5;

varying float seen;
varying flat vec4 lamp;   // the vertex colour, the same at a pool's four corners

void vertex() {
	lamp = COLOR;
	// a deck's pool (vertex alpha a quarter in from 0 or 1) is lost from below the deck, the eye's height along the tile's
	// own up (the Earth frame's tiles lean); a street's pool always shows, a steep street's uphill rim above the eye too
	vec3 up = normalize((MODEL_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
	float deck = step(0.125, min(COLOR.a, 1.0 - COLOR.a));
	seen = max(1.0 - deck, step(-below_margin, dot(CAMERA_POSITION_WORLD - (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz, up)));
	vec3 view = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float dist = length(view);
	view *= max(dist - pull, dist * 0.5) / max(dist, 0.001);
	POSITION = PROJECTION_MATRIX * vec4(view, 1.0);
	// by day (or lamps out) the pool adds nothing: every vertex off the screen (as colony_lights), so no fragment is drawn
	if (world_night * world_lamps <= 0.001) POSITION = vec4(2.0, 2.0, 2.0, 1.0);
}

void fragment() {
	float r = length(UV);
	// a soft disc, brightest under the lamp. A wide street's pool (vertex alpha 1) falls off by the plain smoothstep and lights
	// the street out to about three quarters of its radius (#2340); a narrow lane's (alpha 0, smaller and dimmer from the
	// mesh) falls off squared, tight round the lamp, so a lane keeps dark gaps between its lamps (#2389)
	float a = 1.0 - smoothstep(0.0, 1.0, r);
	float f = mix(a * a, a, step(0.5, lamp.a));
	// MSAA reads UV and `seen` outside a pool seen edge on (one a km off): any number, or none at all (#3531). No light there
	if (!(r < 1.0) || !(seen <= 1.5)) f = 0.0;
	ALBEDO = lamp.rgb * f * strength * world_night * world_lamps * step(0.5, seen);
}

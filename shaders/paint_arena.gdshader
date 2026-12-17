shader_type spatial;
// IN_WORLD (#2408, a networked match): the arena hangs in the world's sky, whose sun, ambient and sky reflections are the valley's, not the sandbox's tuned set, and washed the
// faces to white. The variant ignores the world's lights and ambient and lights itself as the sandbox does (a fixed sun in the arena's own frame, a fixed ambient), so a
// face reads the same grey in a match and in the sandbox. ArenaNode.Create(layout, inWorld: true) defines it.
#ifdef IN_WORLD
render_mode ambient_light_disabled;
#endif
// The paint arena's one material (#2408, docs/notes/combat/paint-arena.md). The mesh is built once; the paint is a
// texture: one R8 texel per 0.25 m cell (0 none, 1 team A, 2 team B), a panel's cells a rectangle of the atlas.
// Inputs per vertex: UV2 = atlas position in cells, CUSTOM0 = (x, y, width, height) of the panel's rectangle in
// cells, COLOR = the grey box colour, COLOR.a 0 on what cannot hold paint, TANGENT = the panel's U axis.
//
// NO BLEEDING: every fetch is clamped to its own panel's rectangle (texelFetch, no filtering), so a neighbour in the
// atlas is never read; the atlas also keeps one empty cell around each panel. Paint does not continue over an edge
// between two panels as a smooth shape: each side clamps to its own last cell.
//
// The hard 0.25 m cells become a blob: the four nearest cells' coverage per team is blended bilinearly, a 3D value
// noise (in arena space, so it runs on over a corner) moves the 0.5 threshold, and the result is a soft-edged
// mask. The same coverage's slope tilts the normal into a slight raised rim, a wet roughness gives the highlight,
// and each team has its own fine pattern (A diagonal stripes, B dots) so colour is never the only clue.
// Lit as the Cartoon style does (one soft terminator, sun shadows as the same band, a faint rim); the other
// styles borrow it. Compiles under forward_plus and mobile (no sampler beyond the atlas, no derivative but fwidth).

uniform sampler2D paint_atlas : filter_nearest, repeat_disable;
uniform vec3 colour_a : source_color = vec3(1.0, 0.45, 0.06);
uniform vec3 colour_b : source_color = vec3(0.08, 0.38, 1.0);
uniform float edge_noise = 0.55;     // how far the noise moves the edge, in coverage
uniform float rim_strength = 0.34;  // the raised rim's normal tilt
uniform float wetness = 1.0;         // 0 dry .. 1 wet gloss
uniform float shadow_share = 1.0;   // 1: the arena receives the sun's shadows (the sandbox); 0: lit flat (an arena in the world's own lights, whose bias is not tuned for thin boxes)
uniform float toon_edge = 0.08;
uniform float toon_rim = 0.22;
uniform vec3 sun_dir = vec3(0.45, 0.78, 0.43);   // arena-local, towards the sun (IN_WORLD)
uniform float sun_energy = 0.5;
uniform float ambient_level = 0.2;   // a face away from the sun reads about 0.3 of a lit one, as the sandbox's do (a floor 184, its shaded side 104 of 255), never near white

varying vec2 atlas_cell;
varying flat vec4 panel_rect;
varying vec3 arena_pos;

void vertex() {
	atlas_cell = UV2;
	panel_rect = CUSTOM0;
	arena_pos = VERTEX;
}

float hash13(vec3 p3) {
	p3 = fract(p3 * 0.1031);
	p3 += dot(p3, p3.zyx + 31.32);
	return fract((p3.x + p3.y) * p3.z);
}

float value_noise(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float x00 = mix(hash13(i), hash13(i + vec3(1.0, 0.0, 0.0)), f.x);
	float x10 = mix(hash13(i + vec3(0.0, 1.0, 0.0)), hash13(i + vec3(1.0, 1.0, 0.0)), f.x);
	float x01 = mix(hash13(i + vec3(0.0, 0.0, 1.0)), hash13(i + vec3(1.0, 0.0, 1.0)), f.x);
	float x11 = mix(hash13(i + vec3(0.0, 1.0, 1.0)), hash13(i + vec3(1.0, 1.0, 1.0)), f.x);
	return mix(mix(x00, x10, f.y), mix(x01, x11, f.y), f.z);
}

// (team A, team B) coverage of one cell
vec2 cell_cover(ivec2 t) {
	float c = floor(texelFetch(paint_atlas, t, 0).r * 255.0 + 0.5);
	return vec2(c == 1.0 ? 1.0 : 0.0, c == 2.0 ? 1.0 : 0.0);
}

void fragment() {
	vec3 albedo = COLOR.rgb;
	float rough = 0.92;
	float paint_mask = 0.0;
	if (COLOR.a > 0.5) {
		vec2 p = atlas_cell - 0.5;
		vec2 base = floor(p);
		vec2 f = p - base;
		ivec2 lo = ivec2(panel_rect.xy + 0.5);
		ivec2 hi = lo + ivec2(panel_rect.zw + 0.5) - ivec2(1);
		ivec2 t = ivec2(base);
		vec2 c00 = cell_cover(clamp(t, lo, hi));
		vec2 c10 = cell_cover(clamp(t + ivec2(1, 0), lo, hi));
		vec2 c01 = cell_cover(clamp(t + ivec2(0, 1), lo, hi));
		vec2 c11 = cell_cover(clamp(t + ivec2(1, 1), lo, hi));
		vec2 cov = mix(mix(c00, c10, f.x), mix(c01, c11, f.x), f.y);
		float total = cov.x + cov.y;
		if (total > 0.0) {
			float h00 = c00.x + c00.y, h10 = c10.x + c10.y, h01 = c01.x + c01.y, h11 = c11.x + c11.y;
			vec2 grad = vec2(mix(h10 - h00, h11 - h01, f.y), mix(h01 - h00, h11 - h10, f.x));
			float n = value_noise(arena_pos * 2.3) * 0.65 + value_noise(arena_pos * 7.1 + 11.0) * 0.35;
			float thr = 0.5 + (n - 0.5) * edge_noise;
			// wider where the surface runs away from the eye or far off: a saw-toothed edge is the 0.25 m cells showing
			float graze = 1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0);
			float soft = max(0.08 + 0.12 * graze * graze, fwidth(total) * 1.4);
			paint_mask = smoothstep(thr - soft, thr + soft, total);
			// which team shows: the larger share, its boundary roughened by the same noise
			float share = cov.y / total + (n - 0.5) * 0.35;
			float is_b = smoothstep(0.42, 0.58, share);
			// patterns, on the panel's own cell grid
			float stripe = smoothstep(0.65, 0.85, abs(fract((atlas_cell.x + atlas_cell.y) * 1.0) - 0.5) * 2.0);
			float dots = 1.0 - smoothstep(0.17, 0.25, length(fract(atlas_cell * 2.0) - 0.5));
			vec3 col_a = colour_a * (1.0 - 0.11 * stripe);
			vec3 col_b = colour_b * (1.0 + 0.2 * dots);
			vec3 paint = mix(col_a, col_b, is_b);
			// the rim: a bump along the mask's edge, tilting the normal against the coverage slope
			float u = clamp((total - (thr - 0.25)) / 0.5, 0.0, 1.0);
			vec2 tilt = grad * (6.0 * u * (1.0 - u) / 0.5) * rim_strength;
			NORMAL = normalize(NORMAL - tilt.x * TANGENT - tilt.y * BINORMAL);
			float rim_band = 4.0 * u * (1.0 - u);
			// thick wet paint: a darker lower edge where the coverage thins, a lighter lip on the rim
			paint *= (1.0 - 0.26 * (1.0 - smoothstep(0.08, 0.5, u))) * (1.0 + 0.2 * rim_band);
			albedo = mix(albedo, paint, paint_mask);
			rough = mix(rough, mix(0.7, 0.12, wetness), paint_mask);
		}
	}
	ALBEDO = albedo;
	ROUGHNESS = rough;
	SPECULAR = 0.5;
#ifdef IN_WORLD
	// the sandbox's lighting by hand: ambient, one toon sun band, the rim and the wet highlight, all as emission over a black diffuse
	vec3 sun = normalize((VIEW_MATRIX * MODEL_MATRIX * vec4(sun_dir, 0.0)).xyz);
	float ndl_w = dot(NORMAL, sun);
	float lit_w = smoothstep(0.0, toon_edge, ndl_w);
	float rim_w = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 4.0);
	float gloss_w = smoothstep(0.5, 0.7, 1.0 - rough);
	float spec_w = pow(max(dot(NORMAL, normalize(sun + VIEW)), 0.0), 22.0);
	vec3 glow = albedo * (ambient_level + sun_energy * lit_w);
	glow += albedo * smoothstep(0.45, 0.55, rim_w) * lit_w * toon_rim * sun_energy;
	glow += vec3(sun_energy * 0.75) * gloss_w * smoothstep(0.34, 0.46, spec_w) * lit_w;
	ALBEDO = vec3(0.0);
	SPECULAR = 0.0;
	EMISSION = glow;
#endif
}

#ifndef IN_WORLD
void light() {
	float ndl = dot(NORMAL, LIGHT);
	// near the terminator the shadow term fades out: a face edge-on to the sun self-shadows in stripes
	float shadow = LIGHT_IS_DIRECTIONAL
		? mix(1.0, smoothstep(0.3, 0.6, ATTENUATION), smoothstep(0.1, 0.35, ndl))
		: ATTENUATION;
	shadow = mix(1.0, shadow, shadow_share);
	float lit = smoothstep(0.0, toon_edge, ndl) * shadow;
	DIFFUSE_LIGHT += lit * LIGHT_COLOR / PI;
	float rim = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 4.0);
	SPECULAR_LIGHT += smoothstep(0.45, 0.55, rim) * lit * toon_rim * LIGHT_COLOR / PI * ALBEDO;
	// wet paint: a hard toon highlight, only where the roughness is low
	float gloss = smoothstep(0.5, 0.7, 1.0 - ROUGHNESS);
	float spec = pow(max(dot(NORMAL, normalize(LIGHT + VIEW)), 0.0), 22.0);
	// the highlight slides over the surface (a slow wave in the normal's tilt), so wet paint glints as you move or wait
	float slide = 0.5 + 0.5 * sin(dot(NORMAL.xz, vec2(7.0, 5.0)) + dot(VIEW.xz, vec2(3.0, 2.0)) + TIME * 0.9);
	SPECULAR_LIGHT += gloss * smoothstep(0.34, 0.46, spec * (0.75 + 0.5 * slide)) * lit * LIGHT_COLOR * 0.75 / PI;
}
#endif

// The phone's hologram relief (#1827, docs/notes/ui/phone-hologram.md). Built in Cartoon first: a cyan light that
// still reads the relief by shading (a north-west sun in the model's own frame, in toon steps), contour lines, scan
// lines, a glow at the disc's edge and on the ridges, and a scan line that builds it up. PS1 snaps its vertices to a
// low-resolution grid and shades flat; Realistic shades smoothly. Everything that moves is a uniform set on change
// or TIME: the mesh is never rebuilt for a turn, a zoom or a pan.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_always, cull_disabled, shadows_disabled, fog_disabled;

// the disc shown: its centre (model x, z) and radius in model metres; outside it nothing is drawn
uniform vec3 disc = vec3(0.0, 0.0, 1.0);
// 0 PS1, 1 Cartoon, 2 Realistic
uniform int style = 1;
// the build-up: 0 nothing, 1 all of it; a scan line sweeps across the disc (fade: a plain fade, Reduce motion)
uniform float reveal : hint_range(0.0, 1.0) = 1.0;
uniform bool fade = false;
// metres between contour lines (the zoom band's), and the vertical factor's model metres per real metre
uniform float contour_m = 100.0;
// the model's y back to metres above the sea: base_m + y * metres_per_unit
uniform float base_m = 0.0;
uniform float metres_per_unit = 1.0;
uniform float alpha = 0.8;
uniform vec4 tint : source_color = vec4(0.45, 0.86, 1.0, 1.0);
uniform vec4 deep : source_color = vec4(0.03, 0.22, 0.34, 1.0);
uniform vec4 water : source_color = vec4(0.37, 0.71, 1.0, 1.0);

varying vec3 local_pos;
varying vec3 local_normal;
varying vec4 data;

void vertex() {
	local_pos = VERTEX;
	local_normal = NORMAL;
	data = COLOR;
	// POSITION written once means always written (Godot takes it for every vertex)
	vec4 clip = PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	if (style == 0) {
		// PS1: the vertex snapped to a 320 x 240 grid, as that hardware's wobble
		vec2 grid = vec2(160.0, 120.0);
		clip.xy = round(clip.xy / clip.w * grid) / grid * clip.w;
	}
	POSITION = clip;
}

void fragment() {
	vec2 off = local_pos.xz - disc.xy;
	float r = length(off) / max(disc.z, 1e-6);
	if (r > 1.0 || data.a < 0.5) discard;

	// the build-up: a line sweeping from the far (north) edge of the disc to the near one
	float across = clamp((off.y / max(disc.z, 1e-6)) * 0.5 + 0.5, 0.0, 1.0);
	float front = fade ? 1.0 : reveal * 1.08;
	if (!fade && across > front) discard;

	// a sun in the north-west, high: the relief reads by its light (Swiss maps' convention)
	vec3 n = normalize(local_normal);
	vec3 sun = normalize(vec3(-0.6, 0.75, -0.6));
	float lit = clamp(dot(n, sun), 0.0, 1.0);
	if (style == 1) lit = (floor(lit * 4.0 + 0.5) / 4.0) * 0.85 + lit * 0.15;   // toon steps, a little give
	else if (style == 0) lit = floor(lit * 5.0) / 5.0;
	float height = base_m + local_pos.y * metres_per_unit;
	vec3 col = mix(deep.rgb, tint.rgb, 0.12 + 0.88 * lit);
	// higher is brighter, towards white at the snow
	col = mix(col, vec3(0.91, 0.99, 1.0), smoothstep(2600.0, 4400.0, height) * 0.35);
	col = mix(col, water.rgb * (0.55 + 0.25 * lit), data.g);

	// contour lines, thin and steady at any zoom
	float c = height / max(contour_m, 1.0);
	float w = fwidth(c);
	float line = 1.0 - smoothstep(0.0, w * 1.4, abs(fract(c + 0.5) - 0.5));
	line *= (1.0 - data.g) * step(0.5, data.a);
	col += vec3(0.35, 0.6, 0.7) * line * 0.3;

	// ridges catch the light: a rim where the slope turns away from the eye
	vec3 view_n = normalize((VIEW_MATRIX * MODEL_MATRIX * vec4(n, 0.0)).xyz);
	float fres = pow(1.0 - clamp(dot(view_n, VIEW), 0.0, 1.0), 3.0);
	col += tint.rgb * fres * (style == 2 ? 0.2 : 0.3);

	// the disc's edge glows
	float edge = smoothstep(0.86, 1.0, r);
	col += tint.rgb * edge * 0.6;

	// scan lines across the picture, slowly climbing
	float scan = 0.5 + 0.5 * sin(FRAGCOORD.y * 1.9 + TIME * 3.0);
	col *= 0.9 + 0.1 * scan;

	// the line of the build-up, bright as it passes
	float a = alpha;
	if (!fade) {
		float band = 1.0 - smoothstep(0.0, 0.05, abs(across - front));
		col += vec3(0.8, 1.0, 1.0) * band * step(front, 1.04);
	} else a *= reveal;

	ALBEDO = col;
	ALPHA = clamp(a + edge * 0.1, 0.0, 1.0);
}

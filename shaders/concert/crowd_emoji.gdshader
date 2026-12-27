// The emoji that rise from the concert crowd for what the words sung lean to (#2552, ConcertEmoji):
// one MultiMesh of quads, an instance written once when it is born: its place over a person's head,
// INSTANCE_CUSTOM = (glyph row of HeadFxNode's atlas, birth time s, seed 0..1, size). The rise, sway,
// billboard and fade are all here, off `now`; a dead one is folded to nothing. The fade is the ordered
// dither of head_fx.gdshader: no alpha blending, nothing to sort.
shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, skip_vertex_transform, fog_disabled;

uniform sampler2D glyphs : source_color, filter_nearest;
uniform float glyph_count = 15.0;
uniform float now = 0.0;
// EmojiRules.LifeSeconds
uniform float life = 2.5;

const float RISE = 2.0;

varying float v_alpha;
varying flat float v_glyph;

void vertex() {
	float age = now - INSTANCE_CUSTOM.y;
	float u = age / life;
	float seed = INSTANCE_CUSTOM.z;
	// the instance's own transform is in MODEL_MATRIX
	vec3 head = MODEL_MATRIX[3].xyz;
	vec3 right = INV_VIEW_MATRIX[0].xyz;
	right = normalize(vec3(right.x, 0.0, right.z) + vec3(1e-4, 0.0, 0.0));
	// bigger further off (the same size on screen), so it still reads from a stand: half a metre near, up to 3.5 m across the bowl
	float size = INSTANCE_CUSTOM.w * clamp(distance(CAMERA_POSITION_WORLD, head) * 0.042, 0.5, 3.5);
	// a little pop as it leaves the head
	size *= (u >= 0.0 && u < 1.0) ? mix(0.5, 1.0, smoothstep(0.0, 0.15, u)) : 0.0;
	vec3 centre = head + vec3(0.0, 0.2 + size * 0.5 + RISE * u, 0.0) + right * sin(age * 3.0 + seed * 6.28) * 0.12;
	vec3 world = centre + right * VERTEX.x * size + INV_VIEW_MATRIX[1].xyz * VERTEX.y * size;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	NORMAL = vec3(0.0, 0.0, 1.0);
	v_alpha = smoothstep(0.0, 0.12, u) * (1.0 - smoothstep(0.65, 1.0, u));
	v_glyph = INSTANCE_CUSTOM.x;
}

// a 4x4 ordered dither for the fades (head_fx.gdshader)
float bayer(vec2 p) {
	ivec2 i = ivec2(mod(p, 4.0));
	int m[16] = int[](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);
	return (float(m[i.y * 4 + i.x]) + 0.5) / 16.0;
}

void fragment() {
	vec4 c = texture(glyphs, vec2((v_glyph + UV.x) / glyph_count, UV.y));
	if (c.a < 0.5 || v_alpha <= bayer(FRAGCOORD.xy)) {
		discard;
	}
	ALBEDO = c.rgb;
}

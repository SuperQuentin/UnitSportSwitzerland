// The lyric emoji on the stage's screens (#2552, ConcertScreenEmoji): flat on the wall, not billboarded. An
// instance is written once when its slot comes due: INSTANCE_CUSTOM = (glyph row of HeadFxNode's atlas +
// sway seed * 0.9, birth in song time s, x as a fraction of the wall's width, size as a fraction of its
// height, 0 an empty slot). The rise, sway and fade are all here, off `now`. Nothing outside the wall is
// drawn. The fade is the ordered dither of head_fx.gdshader: no alpha blending, nothing to sort.
shader_type spatial;
render_mode unshaded, cull_back, shadows_disabled, skip_vertex_transform, fog_disabled;

uniform sampler2D glyphs : source_color, filter_nearest;
uniform float glyph_count = 15.0;
uniform float now = 0.0;
// EmojiRules.ScreenLife and ScreenSway
uniform float life = 5.0;
uniform float sway = 0.02;
uniform vec2 wall = vec2(11.0, 6.5);
// the screen's dimmer and the strobe's wash
uniform vec4 tint : source_color = vec4(1.0);

// proud of the pixels, the camera feed and a video quad
const float PROUD = 0.03;
// and pulled towards the eye by this share of the distance, more for each instance: the same place on screen,
// no z-fighting far off, with the wall or between two that overlap
const float BIAS = 0.0004;
const float STEP = 0.00004;

varying vec2 v_wall;
varying float v_alpha;
varying flat float v_glyph;

void vertex() {
	float age = now - INSTANCE_CUSTOM.y;
	float u = age / life;
	float size = (u >= 0.0 && u < 1.0) ? INSTANCE_CUSTOM.w * wall.y : 0.0;
	float seed = fract(INSTANCE_CUSTOM.x) / 0.9;
	// from just under the bottom edge to just over the top one
	vec2 centre = vec2(INSTANCE_CUSTOM.z * wall.x + sin(age * 2.0 + seed * 6.28) * sway * wall.y,
		mix(-0.5 * (wall.y + size), 0.5 * (wall.y + size), u));
	vec2 at = centre + VERTEX.xy * size;
	v_wall = at / wall;
	VERTEX = (VIEW_MATRIX * MODEL_MATRIX * vec4(at, PROUD, 1.0)).xyz * (1.0 - BIAS - float(INSTANCE_ID) * STEP);
	NORMAL = vec3(0.0, 0.0, 1.0);
	v_alpha = smoothstep(0.0, 0.08, u) * (1.0 - smoothstep(0.88, 1.0, u));
	v_glyph = floor(INSTANCE_CUSTOM.x);
}

// a 4x4 ordered dither for the fades (head_fx.gdshader)
float bayer(vec2 p) {
	ivec2 i = ivec2(mod(p, 4.0));
	int m[16] = int[](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);
	return (float(m[i.y * 4 + i.x]) + 0.5) / 16.0;
}

void fragment() {
	vec4 c = texture(glyphs, vec2((v_glyph + UV.x) / glyph_count, UV.y));
	if (abs(v_wall.x) > 0.5 || abs(v_wall.y) > 0.5 || c.a < 0.5 || v_alpha <= bayer(FRAGCOORD.xy)) {
		discard;
	}
	ALBEDO = c.rgb * tint.rgb;
}

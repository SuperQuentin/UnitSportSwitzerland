shader_type canvas_item;
render_mode unshaded;
// The old photo over the phone's viewfinder (#2639, RephotoGhost.cs): pinned to the direction it was taken in, so it lies on
// the real view once the camera stands where the photographer stood. Its corner marks are pinned with it, a second set is the
// viewfinder's own: they meet when the framing is right. An arrow for a photo out of the frame, a dial for the stand.

uniform sampler2D photo : filter_linear_mipmap, repeat_disable;
uniform mat3 to_photo = mat3(1.0);   // lens directions to the old camera's
uniform vec2 lens_tan = vec2(0.77, 0.55);    // half width and height of the view at distance 1
uniform vec2 photo_tan = vec2(0.74, 0.55);
uniform vec2 inner = vec2(0.93, 0.91);       // the picture inside its white border, as a share of the print
uniform float opacity = 0.0;
uniform float blur = 0.0;       // mip level: far from the stand it is a blur
uniform float held = 0.0;       // 1: the whole old photo, square on, to compare
uniform float closed = 0.0;     // 1: it matches, the corners close into a frame
uniform vec2 away = vec2(0.0);  // which way the photo lies when it is out of the frame (x right, y up); 0: in it
uniform vec2 stand = vec2(0.0); // the stand on the dial, up is ahead; its length 0..1
uniform float there = 0.0;      // 1: on the stand
uniform float shown = 1.0;      // the guides' own fade
uniform vec4 tint : source_color = vec4(1.0);
uniform vec4 good : source_color = vec4(1.0, 0.85, 0.35, 1.0);

vec4 print_at(vec2 q, float lod) {
	vec2 s = q * inner;
	if (abs(s.x) > 1.0 || abs(s.y) > 1.0) return vec4(0.0);
	return vec4(textureLod(photo, vec2(0.5 + 0.5 * s.x, 0.5 - 0.5 * s.y), lod).rgb, 1.0);
}

float line(float d, float w, float aa) { return 1.0 - smoothstep(w, w + aa, abs(d)); }

// corner marks at 0.8 of the picture's half size, in units of its half height
float corners(vec2 q, float aspect, float reach, float w) {
	vec2 a = abs(q) * vec2(aspect, 1.0);
	vec2 k = vec2(0.8 * aspect, 0.8);
	float v = line(a.x - k.x, w, 0.006) * step(a.y, k.y + w) * step(k.y - reach, a.y);
	float h = line(a.y - k.y, w, 0.006) * step(a.x, k.x + w) * step(k.x - reach, a.x);
	return max(v, h);
}

vec4 over(vec4 under, vec3 c, float a) {
	float o = a + under.a * (1.0 - a);
	return o <= 0.0 ? vec4(0.0) : vec4((c * a + under.rgb * under.a * (1.0 - a)) / o, o);
}

void fragment() {
	vec2 p = vec2(UV.x * 2.0 - 1.0, 1.0 - 2.0 * UV.y);
	float aspect = lens_tan.x / lens_tan.y, shape = photo_tan.x / photo_tan.y;
	vec3 d = to_photo * vec3(p * lens_tan, -1.0);
	vec2 q = d.z < -0.05 ? d.xy / -d.z / photo_tan : vec2(9.0);
	vec2 fixed_q = p * vec2(aspect / shape, 1.0);

	vec4 ghost = print_at(q, blur);
	vec4 whole = print_at(fixed_q * 1.12, 0.0);
	vec4 c = vec4(mix(ghost.rgb, whole.rgb, held * whole.a), mix(ghost.a * opacity, max(whole.a, 0.0), held));

	float guides = shown * (1.0 - held);
	vec3 mark = mix(tint.rgb, good.rgb, closed);
	float reach = mix(0.16, 1.8, closed), w = mix(0.007, 0.011, closed);
	// a dark edge under each mark: they read on snow and on rock
	float pinned = corners(q, shape, reach, w), own = corners(fixed_q, shape, reach, w);
	c = over(c, vec3(0.0), 0.45 * guides * max(corners(q, shape, reach + 0.006, w + 0.006), corners(fixed_q, shape, reach + 0.006, w + 0.006)));
	c = over(c, mix(vec3(1.0), good.rgb, closed), own * guides * 0.95);
	c = over(c, mark, pinned * guides);

	vec2 s = p * vec2(aspect, 1.0);
	if (dot(away, away) > 0.01) {
		vec2 u = normalize(away);
		vec2 at = u * min(0.60 * aspect / max(abs(u.x), 0.001), 0.62 / max(abs(u.y), 0.001));
		float along = dot(s - at, u), across = abs(dot(s - at, vec2(-u.y, u.x)));
		float arrow = line(along + across, 0.022, 0.008) * (1.0 - smoothstep(0.10, 0.108, across));
		float edge = line(along + across, 0.034, 0.008) * (1.0 - smoothstep(0.112, 0.12, across));
		c = over(c, vec3(0.0), edge * 0.45 * guides);
		c = over(c, tint.rgb, arrow * guides);
	}

	vec2 o = s - vec2(0.36 - aspect, -0.56);
	float r = length(o);
	c = over(c, vec3(0.05, 0.06, 0.08), 0.5 * guides * (1.0 - smoothstep(0.215, 0.222, r)));
	c = over(c, vec3(1.0), guides * 0.9 * line(r - 0.045, 0.006, 0.005));
	c = over(c, good.rgb, guides * there * (1.0 - smoothstep(0.034, 0.04, r)));
	float dot_r = length(o - stand * 0.18);
	c = over(c, tint.rgb, guides * (1.0 - there) * (1.0 - smoothstep(0.028, 0.034, dot_r)));
	COLOR = c;
}

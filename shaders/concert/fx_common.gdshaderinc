// The concert screens' video mixer effects (#2597), shared by the fx_*.gdshader families: one canvas pass over the camera
// picture at its own size. amt: the effect's mix over the clean picture; beat: the song's beat; since: beats since the
// effect came in; variant: a 0..1 draw. No TIME: the same numbers draw the same picture on every peer.
uniform sampler2D src : filter_linear, repeat_disable;
uniform int mode = 0;
uniform float amt = 1.0;
uniform float beat = 0.0;
uniform float since = 0.0;
uniform float variant = 0.5;
uniform vec2 res = vec2(512.0, 288.0);
uniform vec3 col_a = vec3(0.1, 0.2, 0.8);
uniform vec3 col_b = vec3(1.0, 0.6, 0.2);

float hash21(vec2 p) {
	p = fract(p * vec2(127.34, 311.7));
	p += dot(p, p + 41.23);
	return fract(p.x * p.y);
}

float luma(vec3 c) {
	return dot(c, vec3(0.299, 0.587, 0.114));
}

// a picture repeated by reflection outside 0..1
vec2 mirrored(vec2 uv) {
	return 1.0 - abs(1.0 - mod(uv, 2.0));
}

vec3 tex(vec2 uv) {
	return texture(src, clamp(uv, vec2(0.0), vec2(1.0))).rgb;
}

vec3 refl(vec2 uv) {
	return texture(src, mirrored(uv)).rgb;
}

// 1 on the beat, gone before the next: for movement only, never for brightness
float kick() {
	return exp(-fract(beat) * 5.0);
}

float aspect() {
	return res.x / res.y;
}

vec3 hue_turn(vec3 c, float a) {
	vec3 k = vec3(0.57735);
	return c * cos(a) + cross(k, c) * sin(a) + k * dot(k, c) * (1.0 - cos(a));
}

// the edge strength of the picture around uv (Sobel on brightness)
float edge(vec2 uv, float px) {
	vec2 d = px / res;
	float tl = luma(tex(uv + d * vec2(-1.0, -1.0))), t = luma(tex(uv + d * vec2(0.0, -1.0))), tr = luma(tex(uv + d * vec2(1.0, -1.0)));
	float l = luma(tex(uv + d * vec2(-1.0, 0.0))), r = luma(tex(uv + d * vec2(1.0, 0.0)));
	float bl = luma(tex(uv + d * vec2(-1.0, 1.0))), b = luma(tex(uv + d * vec2(0.0, 1.0))), br = luma(tex(uv + d * vec2(1.0, 1.0)));
	float gx = tr + 2.0 * r + br - tl - 2.0 * l - bl;
	float gy = bl + 2.0 * b + br - tl - 2.0 * t - tr;
	return length(vec2(gx, gy));
}

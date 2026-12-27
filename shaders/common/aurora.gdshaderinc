// The northern lights (#2945, src/World/Aurora, docs/notes/world/northern-lights.md): the light along a ray through the
// real shell of air they stand in, 95 to 420 km up, over the magnetic poles' ovals. One function for the ground, the
// lakes and space: from under the oval curtains overhead, from Switzerland on a weak night only their red tops over the
// horizon, from orbit a ring round each pole.
//
// A curtain is a thin sheet standing on a winding line on the ground, so it is not sampled (a step of 20 km would miss
// it): between two steps the line's distance is taken as straight and the sheet's width integrated exactly, its height and
// its rays read where the ray crosses it. Forty-eight steps draw them as sharp as the pixel.
//
// All in km, in the magnetic axes about the Earth's centre: z the north geomagnetic pole.

uniform float aurora_edge = 90.0;      // the oval's edge, degrees of magnetic latitude (AuroraRules.Storm)
uniform float aurora_power = 0.0;      // its light, 0 none
uniform float aurora_time = 0.0;       // seconds on the shared clock, wraps at 16384: every speed and every count of cells below divides it evenly
uniform vec3 aurora_sun = vec3(0.0);   // toward the sun, magnetic axes: no lights over a day side

const float AU_EARTH = 6371.0;
const float AU_LOW = 95.0;
const float AU_TOP = 420.0;

float au_hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

// value noise, 0..1, round after `around` cells across and 256 along
float au_noise(vec2 p, float around) {
	vec2 i = floor(p), f = p - i;
	f = f * f * (3.0 - 2.0 * f);
	float x0 = mod(i.x, around), x1 = mod(i.x + 1.0, around);
	float y0 = mod(i.y, 256.0), y1 = mod(i.y + 1.0, 256.0);
	return mix(mix(au_hash(vec2(x0, y0)), au_hash(vec2(x1, y0)), f.x), mix(au_hash(vec2(x0, y1)), au_hash(vec2(x1, y1)), f.x), f.y);
}

// the integral of a sheet's bell across it, from its middle to g widths off
float au_bell(float g) { return 0.5 * tanh(1.2 * g); }

// where a point stands: x its share of the way round the pole, y km inside the oval's edge
vec2 au_place(vec3 p) {
	float r = length(p);
	float lat = asin(clamp(abs(p.z) / r, 0.0, 1.0));
	return vec2(atan(p.y, p.x) / TAU + 0.5, (lat - radians(aurora_edge)) * AU_EARTH);
}

// how the line of the curtains winds, km; `fine` lets the small folds in (a long step would jump over them)
float au_wind(vec2 at, float fine) {
	float t = aurora_time;
	float w = (au_noise(vec2(at.x * 48.0, t / 64.0), 48.0) - 0.5) * 260.0;
	w += (au_noise(vec2(at.x * 220.0 + 7.0, t / 32.0), 220.0) - 0.5) * 110.0;
	w += (au_noise(vec2(at.x * 900.0 + 3.0, t / 16.0), 900.0) - 0.5) * 20.0 * fine;
	return w;
}

// the colour by height: green from its sharp lower border, purple over it, red at the top
vec3 au_colour(float h, float reach) {
	float g = smoothstep(96.0, 109.0, h) * exp(-max(h - 109.0, 0.0) / (22.0 + 26.0 * reach));
	float p = smoothstep(115.0, 175.0, h) * exp(-max(h - 175.0, 0.0) / 55.0);
	float r = smoothstep(180.0, 260.0, h) * exp(-max(h - 280.0, 0.0) / 60.0);
	return vec3(0.10, 1.0, 0.38) * g + vec3(0.40, 0.12, 0.85) * p * 0.20 + vec3(0.95, 0.07, 0.16) * r * 0.12
		+ vec3(0.95, 0.20, 0.55) * smoothstep(94.0, 98.0, h) * (1.0 - smoothstep(98.0, 105.0, h)) * 0.3 * reach;
}

vec2 au_sphere(vec3 o, vec3 d, float r) {
	float b = dot(o, d);
	float disc = b * b - dot(o, o) + r * r;
	if (disc < 0.0) return vec2(1.0, -1.0);
	float s = sqrt(disc);
	return vec2(-b - s, -b + s);
}

// the light along a ray from `eye` toward `dir`, up to `reach_km` (what the scene drew there), in `count` steps
vec3 aurora(vec3 eye, vec3 dir, float reach_km, int count) {
	if (aurora_power <= 0.0) return vec3(0.0);
	vec2 top = au_sphere(eye, dir, AU_EARTH + AU_TOP);
	if (top.y <= 0.0 || top.x > top.y) return vec3(0.0);
	float from = max(top.x, 0.0), to = min(top.y, reach_km);
	vec2 ground = au_sphere(eye, dir, AU_EARTH);
	if (ground.x <= ground.y && ground.x > 0.0) to = min(to, ground.x);
	// inside the empty air under them: from where the ray comes up into the shell
	vec2 low = au_sphere(eye, dir, AU_EARTH + AU_LOW);
	bool hollow = low.x <= low.y && low.y > 0.0;
	if (hollow && low.x <= 0.0) from = max(from, low.y);
	if (hollow && low.x > 0.0) to = min(to, low.x);
	if (to <= from) return vec3(0.0);

	float ds = (to - from) / float(count);
	float fine = 1.0 - smoothstep(14.0, 45.0, ds);
	// from space a ring with an empty cap; under it they go on toward the pole, or the far north would have none in a storm
	float space = smoothstep(300.0, 2000.0, length(eye) - AU_EARTH);
	vec3 sum = vec3(0.0);
	vec3 p0 = eye + dir * from;
	vec2 a0 = au_place(p0);
	float w0 = a0.y + au_wind(a0, fine);
	float h0 = length(p0) - AU_EARTH;
	for (int i = 1; i <= count; i++) {
		vec3 p1 = eye + dir * (from + ds * float(i));
		vec2 a1 = au_place(p1);
		// more than 455 km outside the edge no wind of theirs (195 km at most) brings a curtain or its glow in
		float w1 = a1.y < -455.0 ? a1.y : a1.y + au_wind(a1, fine);
		float h1 = length(p1) - AU_EARTH;
		float mid = 0.5 * (w0 + w1);
		if (mid > -260.0) {
			// one curtain every 190 km inside the edge, dimmer toward the pole
			float k = max(round(mid / 190.0 - 0.3), 0.0);
			float line = (k + 0.3) * 190.0;
			float width = mix(7.0, 3.6, fine);
			float t = aurora_time;
			float x0 = abs(a1.x - a0.x) < 0.5 ? 0.5 * (a0.x + a1.x) : a1.x;
			// a curtain is bright here and gone there, and drifts
			float ring = 1.0 - smoothstep(500.0, 1000.0, mid);
			float body = au_noise(vec2(x0 * 90.0 + k * 13.0, t / 32.0 + k * 31.0), 90.0);
			body = smoothstep(0.22, 0.8, body) * mix(0.18 + 0.82 * exp(-max(mid, 0.0) / 420.0), ring * exp(-max(mid, 0.0) / 420.0), space) * (k == 0.0 ? 1.0 : 0.7);
			// a ray along a sheet, down a fold, stays in it for many steps: parts of 2.5 km there, finer than its rays (3.3 km), or it shows them as notches and fine lines
			float g0 = (w0 - line) / width, g1 = (w1 - line) / width;
			// none where the curtain is dark
			int parts = body < 0.003 ? 0 : min(abs(g0), abs(g1)) < 6.0 && abs(g1 - g0) < 12.0 ? int(clamp(ceil(ds / 2.5), 4.0, 10.0)) : 1;
			float part = ds / float(max(parts, 1));
			vec3 q0 = p0;
			for (int j = 1; j <= parts; j++) {
				vec3 q1 = mix(p0, p1, float(j) / float(parts));
				if (j < parts) {
					vec2 aq = au_place(q1);
					g1 = (aq.y + au_wind(aq, fine) - line) / width;
				} else {
					g1 = (w1 - line) / width;
				}
				float dg = g1 - g0;
				float gm = 0.5 * (g0 + g1);
				float through = abs(dg) > 0.02 ? (au_bell(g1) - au_bell(g0)) / dg : 0.6 / pow(cosh(clamp(1.2 * gm, -20.0, 20.0)), 2.0);
				through *= part / width;
				if (through > 0.0005) {
					float at = clamp(abs(dg) > 1e-4 ? -g0 / dg : 0.5, 0.0, 1.0);
					// the line winds between the two steps: once more from where it was thought to be, or the hems are drawn as saw teeth
					if (g0 * g1 < 0.0) {
						vec2 am = au_place(mix(q0, q1, at));
						float gh = (am.y + au_wind(am, fine) - line) / width;
						at = g0 * gh < 0.0 ? at * g0 / (g0 - gh) : at + (1.0 - at) * gh / (gh - g1);
					}
					// a ray along the sheet is in it all the way: its middle, not the one place it crosses
					at = mix(0.5, at, smoothstep(0.3, 2.0, abs(dg)));
					vec3 hit = mix(q0, q1, at);
					float h = length(hit) - AU_EARTH;
					float x = au_place(hit).x;
					// its rays: fine upright streaks, each to its own height
					float rays = au_noise(vec2(x * 4096.0 + t * 0.25, t / 8.0 + k * 17.0), 4096.0) * 0.6 + au_noise(vec2(x * 8192.0 - t * 0.5, t / 4.0), 8192.0) * 0.4;
					rays = mix(0.5, rays, 1.0 - smoothstep(25.0, 80.0, ds));
					vec3 c = au_colour(h + (rays - 0.5) * 10.0, rays) * (0.35 + 1.5 * rays * rays);
					sum += c * min(through, 6.0) * body * 0.9;
				}
				q0 = q1; g0 = g1;
			}
			// the soft light round and between them, and the high red of the whole oval
			float wash = smoothstep(-170.0, 90.0, mid) * exp(-max(mid, 0.0) / 700.0) * mix(1.0, 6.0 * ring, space);
			float hm = 0.5 * (h0 + h1);
			sum += (au_colour(hm, 0.4) * 0.028 + vec3(0.95, 0.07, 0.17) * smoothstep(170.0, 250.0, hm) * (1.0 - smoothstep(320.0, 415.0, hm)) * 0.005)
				* wash * (0.35 + 1.2 * body) * ds / 60.0;
		}
		p0 = p1; a0 = a1; w0 = w1; h0 = h1;
	}
	// by night only: gone where the sun stands less than some 6 degrees under the horizon
	vec3 over = normalize(eye + dir * 0.5 * (from + to));
	float night = dot(aurora_sun, aurora_sun) > 0.0 ? smoothstep(-0.05, -0.2, dot(over, aurora_sun)) : 1.0;
	// low over the horizon the light comes through many times the air, which takes the green out before the red: why a far
	// aurora is seen red. From the ground only
	float high = length(eye) - AU_EARTH;
	float airs = exp(-high / 8.0) / (max(dot(dir, eye) / length(eye), 0.0) + 0.03);
	// their red tops, seen edge on from space, would drown the green ring every picture from orbit shows
	return sum * mix(vec3(1.0), vec3(0.3, 1.0, 0.65), space) * exp(-vec3(0.035, 0.105, 0.13) * airs) * aurora_power * night;
}

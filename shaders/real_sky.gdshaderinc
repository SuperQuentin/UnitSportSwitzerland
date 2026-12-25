// The realistic styles' sky (#2731, docs/notes/styles/realistic.md): sunlight scattered once through an Earth's air
// (Rayleigh, haze, ozone) with a cheap term for the light scattered again, from the camera's altitude, so noon's blue, the
// pale horizon, the red low sun, the Earth's shadow and the blue hour all come out of the sun's height and the haze.
// Kilometres everywhere. The same sums in C#: Styles/SkyModel (the sun's colour, the ambient, the haze); keep them alike.
// A wrapper defines AIR_STEPS, CLOUD_STEPS and CLOUD_LIGHT_STEPS, and CLOUD_FINE: into how many a step is cut inside a cloud (1: none).

global uniform vec3 world_sky_sun;       // toward the true sun, night too (World/DayNight), every frame
global uniform float water_time;         // seconds, for the clouds' drift: a material's own uniform would redo the radiance

uniform float sun_power = 2.4;           // sunlight above the air, in DirectionalLight energy
uniform vec3 sun_white = vec3(1.0, 1.02, 1.08);
uniform float exposure = 1.0;            // the eye's, by the hour (SkyModel.Adapt); the sun's light carries it too
uniform float haze = 0.8;                // aerosols: 1 an alpine day, 3 a murky valley
uniform float vivid = 1.35;              // the sky as a camera draws it, its blue a little deeper than the light it gives
// the clear sky of a high sun as the photos hold it: its strength, the power on its colour, the power on its lightness (a camera
// draws the pale foot of the sky darker and bluer than one scattering gives), and its tone. Fitted on eleven points of the clear
// skies of Cully, London, Nyon, Bettmerhorn and the Aletsch glacier, from the horizon to 40 degrees up
uniform vec3 deep = vec3(0.53, 1.15, 0.50);
uniform vec3 deep_tone = vec3(1.0, 1.14, 1.62);
// over the valleys' air, from 1 to 2 km up: darker by this share, and by this much steeper from the horizon to the zenith
// (Bettmerhorn, Aletsch glacier)
uniform vec2 deep_high = vec2(0.52, 0.25);
// the last degrees over the horizon, where so much air is in the way that no blue of its own is left: a soft pale blue
uniform vec3 deep_low = vec3(0.78, 1.03, 1.20);
// a thin pale veil over all the sky: the valleys' summer haze (x, a quarter of it from 2 km up, or the zenith there loses all its red)
// and the moist air of a day with clouds (y)
uniform vec2 milk = vec2(0.06, 0.2);
uniform vec3 milk_light = vec3(0.62, 0.76, 0.95);
// what lights the scene: its share of the sky's colour, its strength. Under a clear sky the sunlit ground, walls and leaves throw
// much of it back, near white: shaded asphalt is a dull grey 1.5 to 2 stops under the sunlit, not blue. A deck lights evenly
uniform vec2 lights = vec2(0.25, 1.85);
uniform vec2 lights_deck = vec2(0.6, 1.1);
uniform float altitude = 0.5;            // the camera's, km
uniform float energy = 1.0;              // dimmed as the camera leaves the air (World/Globe/Atmosphere)
uniform vec3 grade = vec3(1.0);          // an occasion's re-colouring
uniform vec3 night_top = vec3(0.002, 0.003, 0.008);
uniform vec3 night_low = vec3(0.004, 0.005, 0.011);
uniform vec3 ground = vec3(0.10, 0.11, 0.07);
uniform vec3 cloud_ambient = vec3(0.35, 0.42, 0.55);   // the sky's mean light (SkyModel), before exposure
uniform float cover = 0.0;               // the day's cloud, 0..1
uniform float disc = 1.0;                // the sun's disc drawn, or not
uniform sampler3D cloud_noise : repeat_enable, filter_linear_mipmap;
uniform vec2 wind = vec2(0.008, 0.003);  // km/s

const float RG = 6371.0;
const float AIR_TOP = 70.0;
// what one scattering and a guess at the rest leave out of a real clear day (the sky a sixth of the sun, by the photos)
const float AIR_GAIN = 1.5;
const float HR = 8.0, HM = 1.2;
const vec3 BETA_R = vec3(0.005802, 0.013558, 0.0331);
const float BETA_M = 0.003996;
// what the high air still sends down after sunset, its blue last
const vec3 AFTERGLOW = vec3(0.0008, 0.0018, 0.0045);
const vec3 BETA_O = vec3(0.000650, 0.001881, 0.000085);

// the air along a ray to space from a height with exponential density, in vertical columns (Chapman's function, Schueler's fit)
float chapman(float x, float mu) {
	float c = sqrt(1.5707963 * x);
	if (mu >= 0.0) return c / ((c - 1.0) * mu + 1.0);
	float x0 = sqrt(max(1.0 - mu * mu, 0.0)) * x;
	return 2.0 * sqrt(1.5707963 * x0) * exp(min(x - x0, 60.0)) - c / ((c - 1.0) * -mu + 1.0);
}

// what is left of sunlight at height h with the sun at mu (cosine from the zenith there)
vec3 sun_through(float h, float mu) {
	h = max(h, 0.0);
	float r = HR * exp(-h / HR) * chapman((RG + h) / HR, mu);
	float m = HM * exp(-h / HM) * chapman((RG + h) / HM, mu);
	float q = RG / (RG + 25.0);
	float o = 15.0 / sqrt(max(1.0 - q * q * (1.0 - mu * mu), 0.01));
	return exp(-min(BETA_R * r + BETA_M / 0.9 * haze * m + BETA_O * o, vec3(80.0)));
}

float hg(float c, float g) {
	return (1.0 - g * g) / (12.566371 * pow(max(1.0 + g * g - 2.0 * g * c, 1e-4), 1.5));
}

// the air's light along dir up to tmax km (0: to the end of the air), what it lets through in `through`
vec3 air_light(vec3 dir, vec3 sun, float tmax, out vec3 through) {
	float r0 = RG + max(altitude, 0.02);
	float b = r0 * dir.y;
	float top = -b + sqrt(max(b * b + (RG + AIR_TOP - r0) * (RG + AIR_TOP + r0), 0.0));
	float gd = b * b - (r0 - RG) * (r0 + RG);
	bool hit = dir.y < 0.0 && gd > 0.0;
	float len = hit ? -b - sqrt(gd) : top;
	if (tmax > 0.0) { hit = hit && len < tmax; len = min(len, tmax); }
	float c = dot(dir, sun);
	float pr = 0.0596831 * (1.0 + c * c);
	float pm = mix(hg(c, 0.76), hg(c, 0.2), 0.35);
	vec3 depth = vec3(0.0), sum = vec3(0.0);
	float before = 0.0;
	for (int i = 0; i < AIR_STEPS; i++) {
		float f = (float(i) + 1.0) / float(AIR_STEPS);
		float to = len * f * f;
		float dt = to - before, t = before + dt * 0.5;
		before = to;
		float r = sqrt(r0 * r0 + 2.0 * r0 * dir.y * t + t * t);
		float h = max(r - RG, 0.0);
		float mu = (r0 * sun.y + t * c) / r;
		float dr = exp(-h / HR), dm = exp(-h / HM) * haze;
		vec3 sr = BETA_R * dr;
		float sm = BETA_M * dm;
		vec3 ext = sr + sm / 0.9 + BETA_O * max(0.0, 1.0 - abs(h - 25.0) / 15.0);
		vec3 step_t = exp(-ext * dt);
		vec3 lit = sun_through(h, mu);
		// scattered again and again: as from everywhere, a soft share of the light there and just over it
		vec3 again = 0.159 * (0.55 * lit + 0.25 * sun_through(h + 6.0, max(mu, -0.05) * 0.8 + 0.12) * smoothstep(-0.12, 0.12, mu)
			+ AFTERGLOW * smoothstep(-0.21, -0.02, mu));
		vec3 s = lit * (sr * pr + sm * pm) + again * (sr + sm);
		sum += exp(-depth) * s * (1.0 - step_t) / max(ext, vec3(1e-7));
		depth += ext * dt;
	}
	through = exp(-depth);
	vec3 col = sum * 3.1415927;
	if (hit) {
		vec3 lit = sun_through(0.0, sun.y) * max(sun.y, 0.0);
		col += through * ground * (lit + cloud_ambient / max(sun_power, 1e-3));
	}
	return col * sun_power * sun_white * AIR_GAIN;
}

// --- clouds: cumulus in a round layer over the camera, the day's cover deciding how much of the sky they hold ---

float remap(float v, float a, float b) { return clamp((v - a) / (b - a), 0.0, 1.0); }

float cloud_density(vec3 p, float f, float lod) {
	vec3 q = vec3(p.x + wind.x * water_time, p.y, p.z + wind.y * water_time);
	// where they stand, tens of km wide patches of more and less
	float map = textureLod(cloud_noise, vec3(q.x / 46.0, 0.37, q.z / 46.0), 0.0).r * 0.55
		+ textureLod(cloud_noise, vec3(q.x / 13.0, 0.71, q.z / 13.0), 0.0).r * 0.45;
	float want = mix(0.05, 0.68, sqrt(cover)) + 0.5 * smoothstep(0.6, 1.0, cover);
	float here = clamp(map - (1.0 - want), 0.0, 1.0) * 3.2;
	if (here <= 0.0) return 0.0;
	// flat at the foot, domed on top, higher where there is more of it
	float shape = smoothstep(0.0, 0.08, f) * (1.0 - smoothstep(0.25 + 0.6 * min(here, 1.0), 0.45 + 0.6 * min(here, 1.0), f));
	float n = textureLod(cloud_noise, vec3(q.x, q.y * 1.3, q.z) / 4.1, lod).r;
	float d = remap(n * min(here * 1.4, 1.25) * shape, 0.36, 0.80);
	if (d <= 0.0) return 0.0;
	float fine = textureLod(cloud_noise, vec3(q.x, q.y, q.z) / 0.93, lod).g;
	return remap(d, 0.32 * (1.0 - fine) * (1.0 - 0.5 * d), 1.0);
}

float layer_at(float r0, float dy, float h) {
	float b = r0 * dy;
	return -b + sqrt(max(b * b + (RG + h - r0) * (RG + h + r0), 0.0));
}

// rgb: the clouds' light, a: how much of the sky behind they hide
vec4 clouds(vec3 dir, vec3 sun, float dither) {
	if (cover < 0.02 || dir.y < 0.005) return vec4(0.0);
	float base = max(2.4, altitude + 1.1), thick = 1.5;
	float r0 = RG + max(altitude, 0.02);
	float t0 = layer_at(r0, dir.y, base), t1 = layer_at(r0, dir.y, base + thick);
	t1 = min(t1, t0 + 9.0);
	if (t0 > 160.0) return vec4(0.0);
	float dt = (t1 - t0) / float(CLOUD_STEPS);
	float lod = clamp(log2(t0 / 14.0), 0.0, 3.0);
	float mu = (r0 * sun.y + t0 * dot(dir, sun)) / (RG + base);
	// a full deck is lit from above only: what reaches its foot is a fifth
	vec3 light = sun_through(base + 0.5, mu) * sun_power * sun_white * mix(1.0, 0.2, smoothstep(0.55, 0.95, cover));
	float c = dot(dir, sun);
	float phase = mix(hg(c, 0.75), hg(c, -0.15), 0.6) * 12.566371;
	float left = 1.0;
	vec3 sum = vec3(0.0);
	// long steps to find a cloud, short ones inside: a long one there is all but opaque, and its dither showed as grain
	float t = t0 + dither * dt, part = dt / float(CLOUD_FINE);
	int clear = CLOUD_FINE;   // short steps since the last cloud; at CLOUD_FINE long ones again
	for (int i = 0; i < CLOUD_STEPS + (CLOUD_FINE - 1) * 12 && t < t1; i++) {
		vec3 p = dir * t;
		float h = sqrt(r0 * r0 + 2.0 * r0 * dir.y * t + t * t) - RG;
		float f = (h - base) / thick;
		float d = cloud_density(vec3(p.x, h, p.z), f, lod);
		if (d <= 0.0) {
			if (clear < CLOUD_FINE) { clear++; t += part; }
			else t += dt;
			continue;
		}
		if (clear >= CLOUD_FINE && CLOUD_FINE > 1) {
			// its edge lies somewhere in the long step just made: back to its start
			clear = 0;
			t = max(t - dt + part, t0);
			continue;
		}
		clear = CLOUD_FINE > 1 ? 0 : clear;
		float shade = 0.0;
		float ls = 0.10;
		vec3 q = vec3(p.x, h, p.z);
		for (int j = 0; j < CLOUD_LIGHT_STEPS; j++) {
			q += sun * ls;
			shade += cloud_density(q, (q.y - base) / thick, lod + 1.0) * ls;
			ls *= 1.8;
		}
		float tau = shade * 26.0;
		// the straight light, and the light that found its way round (two softer octaves)
		float direct = exp(-tau) * phase * 0.42 + exp(-tau * 0.25) * 0.22 + exp(-tau * 0.06) * 0.10;
		vec3 s = light * direct + cloud_ambient * (0.45 + 0.55 * f);
		float a = 1.0 - exp(-d * part * 26.0);
		t += part;
		sum += left * a * s;
		left *= 1.0 - a;
		if (left < 0.02) break;
	}
	float a = 1.0 - left;
	// the air between, and the layer's far edge
	float far = exp(-t0 * (0.006 + 0.004 * haze)) * smoothstep(160.0, 90.0, t0);
	return vec4(sum, a) * far;
}

// a thin sheet very high up, drawn out along the wind
float cirrus(vec3 dir) {
	if (dir.y < 0.02) return 0.0;
	vec2 p = dir.xz / (dir.y + 0.08) * 8.0 + wind * water_time * 0.5;
	vec2 q = vec2(p.x * 0.8 + p.y * 0.6, p.y * 0.8 - p.x * 0.6);
	float a = textureLod(cloud_noise, vec3(q.x / 90.0, 0.2, q.y / 22.0), 0.0).r;
	float b = textureLod(cloud_noise, vec3(q.x / 21.0, 0.6, q.y / 4.0), 0.0).r;
	return smoothstep(0.52, 1.0, a * 0.72 + b * 0.38) * smoothstep(0.02, 0.25, dir.y);
}

vec3 sun_disc(vec3 dir, vec3 sun, vec3 through) {
	// the true disc, 0.27 degrees, its edge darker, in the glare a lens and an eye put round it: without that a white dot
	float a = acos(clamp(dot(dir, sun), -1.0, 1.0));
	vec3 light = through * sun_power * sun_white;
	// the glare is of the sun that reaches the eye: none once the Earth hides it, or the night's exposure (x32) lit half the sky
	vec3 glare = sun_through(altitude, sun.y) * sun_power * sun_white * (1.6 * exp(-a / 0.012) + 0.35 * exp(-a / 0.05) + 0.06 * exp(-a / 0.2));
	float r = a / 0.00465;
	if (r > 1.6) return glare;
	float limb = 1.0 - 0.5 * (1.0 - sqrt(max(1.0 - min(r, 1.0) * min(r, 1.0), 0.0)));
	return glare + light * 60.0 * limb * (1.0 - smoothstep(0.9, 1.15, r));
}

vec3 vivify(vec3 c) {
	float l = dot(c, vec3(0.2126, 0.7152, 0.0722));
	return max(mix(vec3(l), c, vivid), vec3(0.0));
}

// the clear air by day, as the photos hold it. A low sun's colours, a deck and the air seen from space stay as they were
vec3 deepen(vec3 c, float sun_up) {
	float by = smoothstep(0.08, 0.45, sun_up) * (1.0 - smoothstep(0.55, 0.95, cover)) * smoothstep(20.0, 8.0, altitude);
	vec3 plain = vivify(c);
	float l = max(dot(c, vec3(0.2126, 0.7152, 0.0722)), 1e-5);
	// the tone turned a colourless horizon mauve, and leaving it out left a hard white band there (#2731)
	float blue = smoothstep(0.9, 2.6, c.b / max(c.r, 1e-5));
	vec3 hue = mix(deep_low, max(c, vec3(0.0)) / l, blue);
	float up = smoothstep(1.0, 2.0, altitude);
	float much = deep.x * (1.0 - deep_high.x * blue * up) * pow(l * exposure / 0.4, deep.z + deep_high.y * blue * up) * 0.4 / max(exposure, 1e-3);
	float veil = milk.x * (1.0 - 0.75 * up) + milk.y * smoothstep(0.05, 0.5, cover);
	// light added more than blue taken away: mixed in, a day with some cloud was a dull grey-blue
	vec3 clear_air = much * deep_tone * pow(hue, vec3(deep.y));
	return mix(plain, clear_air * (1.0 - 0.3 * veil) + milk_light * veil / max(exposure, 1e-3), by);
}

vec3 real_sky(vec3 dir, vec4 cl, bool with_disc) {
	vec3 sun = normalize(world_sky_sun);
	vec3 through;
	vec3 col = air_light(dir, sun, 0.0, through);
	float low = pow(1.0 - clamp(dir.y, 0.0, 1.0), 4.0);
	vec3 night = mix(night_top, night_low, low) / max(exposure, 1e-3);
	col += night;
	if (with_disc) col = deepen(col, sun.y);
	if (with_disc && dir.y > -0.05) col += vivify(sun_disc(dir, sun, through)) * disc;
	float thin = cirrus(dir) * 0.55 * smoothstep(0.03, 0.4, cover) * (1.0 - smoothstep(0.7, 0.95, cover));
	vec3 high = sun_through(9.0, sun.y) * sun_power * sun_white * (0.16 + 0.5 * hg(dot(dir, sun), 0.7)) + cloud_ambient * 0.5;
	col = mix(col, with_disc ? vivify(high) : high, thin * clamp(through.g, 0.0, 1.0));
	col = col * (1.0 - cl.a) + (with_disc ? vivify(cl.rgb) : cl.rgb);
	if (!with_disc) {
		float l = dot(col, vec3(0.2126, 0.7152, 0.0722));
		vec2 li = mix(lights, lights_deck, smoothstep(0.55, 0.95, cover));
		col = mix(vec3(l), col, li.x) * li.y;
	}
	return col * exposure * grade * energy;
}

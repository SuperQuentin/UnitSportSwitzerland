// The concert crowd (#885): thousands of low-poly people in one MultiMesh, drawn here.
// INSTANCE_CUSTOM: x = the person's own phase (0..1), yzw = their shirt colour.
// Vertex colour: the body part's colour, alpha 1 where the shirt is, 0.25 on the wristband.
// They bounce on the beat as hard as the show asks (energy), sway a little, and catch the
// rig's light (tint): the crowd flashes with the show, with no light of its own.
// The wristbands (#986): each band tests its person against the IR emitters' cones (ir, world
// frame, Wristbands.cs) and lights in the colour of the strongest that covers it, or in the
// transmitter's (bands_all) when that is brighter. Only the band's vertices pay for the test.
// Hard electronic (#2130, hard_state.x = 1): a right arm (alpha 0.6, folded away on any other song)
// pumps a fist on every kick; a break sways them and raises phones (the band lit white); they crouch
// into the drop and jump on it, the wave rolling out from the stage at WAVE m/s; seeded small groups
// shuffle or jumpstyle. Nothing per person on the CPU: two uniforms, set when they change.
shader_type spatial;
render_mode unshaded, cull_disabled, fog_disabled;

uniform float beat = 0.0;
uniform float energy = 0.0;
uniform vec3 tint : source_color = vec3(0.2);
uniform float arms_up = 0.0;
// a seated crowd (a jazz night's lawn, #1394): 1 lowers the person 0.45 m, the legs folded under; 0 stands
uniform float seated = 0.0;

// four per emitter: (position, cos half angle), (beam now), (beam a moment ago), (colour, power)
uniform vec4 ir[64];
uniform int ir_count = 0;
// the transmitter: colour and level; its effect (0 solid, 1 twinkle, 2 beat flash) and rate
uniform vec4 bands_all = vec4(0.0);
uniform vec2 bands_effect = vec2(0.0);

// hard electronic: x 1 on a hard song, y the kick in (0 in a break), z the crouch into the drop 0..1, w s since the drop
uniform vec4 hard_state = vec4(0.0, 0.0, 0.0, 1000.0);
// the stage's front in the world (the drop's jump rolls out from it); w the song's beats a second
uniform vec4 hard_stage = vec4(0.0, 0.0, 0.0, 2.5);

const float WAVE = 30.0;
const vec3 SHOULDER = vec3(0.27, 1.40, 0.0);
const vec3 WRIST = vec3(0.27, 0.84, 0.0);

varying vec3 shirt;
varying float flash;
varying vec4 band;

float hash(float x) {
	return fract(sin(x * 127.1) * 43758.5453);
}

// a point of the arm swung about the shoulder by a (rad): 0 hanging, PI/2 pointing at the stage (-Z), PI straight up
vec3 swing(vec3 v, float a) {
	vec2 d = vec2(v.y - SHOULDER.y, v.z - SHOULDER.z);
	float c = cos(a), s = sin(a);
	return vec3(v.x, SHOULDER.y + c * d.x - s * d.y, SHOULDER.z + s * d.x + c * d.y);
}

void vertex() {
	float seed = INSTANCE_CUSTOM.x;
	shirt = INSTANCE_CUSTOM.yzw;
	band = vec4(0.0);
	bool is_band = COLOR.a > 0.1 && COLOR.a < 0.4;
	bool is_arm = COLOR.a > 0.5 && COLOR.a < 0.7;
	float raised = arms_up * step(0.5, fract(seed * 7.0));

	// ---- hard electronic: the pose of this person at this moment
	bool hard = hard_state.x > 0.5;
	float arm = 0.0, phone = 0.0, crouch = 0.0, jump = 0.0, bounce = 0.0, sway_h = 0.0;
	vec2 feet = vec2(0.0);
	if (hard) {
		vec2 rel = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xz - hard_stage.xz;
		float late = length(rel) / WAVE;
		float kick = hard_state.y, cr = hard_state.z, since = hard_state.w;
		float ts = since - late;
		// the drop has not reached them yet: still down, waiting
		if (ts < 0.0) cr = 1.0;
		float wave = step(0.0, ts) * (1.0 - smoothstep(6.0, 8.0, ts));
		float punch = exp(-fract(beat + seed * 0.06) * 7.0);
		float drive = kick * (1.0 - cr), brk = (1.0 - kick) * (1.0 - cr);
		bool holder = fract(seed * 3.0) > 0.45;
		// most pump a fist from forward-up to straight up on the kick; the rest keep a hand low
		float a_drive = fract(seed * 11.0) < 0.7 ? mix(2.18, 3.0, punch) : 0.5;
		arm = a_drive * drive + (holder ? 2.6 : 0.3) * brk + 0.35 * cr;
		phone = holder ? brk : 0.0;
		bounce = drive * 0.07 * pow(abs(sin(3.14159 * (beat + seed * 0.06))), 3.0);
		sway_h = brk * sin((beat * 0.25 + seed) * 6.2832) * 0.12;
		crouch = cr;
		// a few small groups dance: a shuffle's sliding feet or jumpstyle's kicks, one side a beat
		vec2 cell = floor(rel / 4.0);
		if (wave < 0.01 && hash(cell.x * 17.0 + cell.y * 131.0) < 0.12 && fract(seed * 5.0) > 0.25) {
			float side = sin(3.14159 * beat);
			arm = mix(arm, 0.6 + 0.3 * side, drive);
			if (hash(cell.x * 3.0 + cell.y * 7.0 + 1.0) > 0.5) { feet.y = 0.25 * side * drive; bounce = drive * 0.12 * abs(side); }
			else feet.x = 0.18 * side * drive;
		}
		// the drop: everyone jumps, fists up, on the beat as it reaches them
		jump = wave * 0.5 * pow(abs(sin(3.14159 * (beat - late * hard_stage.w))), 1.5);
		arm = mix(arm, 3.0, wave);
	}
	if (is_band) {
		// the person's wrist in the world (the instance's own transform is in MODEL_MATRIX)
		vec3 p = (MODEL_MATRIX * vec4(hard ? swing(WRIST, arm) : WRIST + vec3(0.0, raised, 0.0), 1.0)).xyz;
		vec3 lit = vec3(0.0);
		float best = 0.0;
		for (int k = 0; k < ir_count; k++) {
			vec4 a = ir[k * 4];
			vec3 n = normalize(p - a.xyz);
			// the beam's sweep from a moment ago to now: the nearest of its directions
			vec3 b0 = ir[k * 4 + 2].xyz, b1 = ir[k * 4 + 1].xyz, e = b1 - b0;
			float t = clamp(dot(n - b0, e) / max(dot(e, e), 1e-6), 0.0, 1.0);
			float c = dot(n, normalize(mix(b0, b1, t)));
			vec4 col = ir[k * 4 + 3];
			float s = col.a * smoothstep(a.w, mix(a.w, 1.0, 0.12), c);
			if (s > best) { best = s; lit = col.rgb; }
		}
		// every band at once: solid, a random twinkle, or a random half on each beat
		float all = bands_all.a;
		if (bands_effect.x > 1.5) {
			all *= step(0.5, hash(seed * 53.0 + floor(beat))) * exp(-fract(beat) * 2.5);
		} else if (bands_effect.x > 0.5) {
			float tw = TIME * (0.15 + 2.0 * bands_effect.y) + seed * 17.0;
			all *= step(0.6, hash(seed * 31.0 + floor(tw))) * sin(3.14159 * fract(tw));
		}
		if (all > best) { best = all; lit = bands_all.rgb; }
		// a phone held up in a break: its screen
		if (phone * 0.9 > best) { best = phone * 0.9; lit = vec3(0.85, 0.9, 1.0); }
		band = vec4(lit * best, 1.0);
		// a lit LED reads bigger than its plastic: the band swells with its light
		float glow = max(lit.r, max(lit.g, lit.b)) * best;
		VERTEX = vec3(0.27, 0.84, 0.0) + (VERTEX - vec3(0.27, 0.84, 0.0)) * (1.0 + 0.8 * glow);
		if (hard) VERTEX = swing(VERTEX, arm);
		else {
			// up with the hand in a chorus
			VERTEX.y += raised * 1.0;
			VERTEX.x -= raised * 0.04;
		}
	}
	// the arm is there for hard songs only: folded into the shoulder otherwise
	if (is_arm) VERTEX = hard ? swing(VERTEX, arm) : SHOULDER;
	if (seated > 0.0) {
		if (VERTEX.y > 0.8) VERTEX.y -= 0.45 * seated;
		else VERTEX.y *= 1.0 - 0.5625 * seated;
	}
	if (hard) {
		// the crouch: knees bent, the body lowered and leaning to the stage; the feet slide in a dance
		float c = crouch * 0.85;
		if (COLOR.a < 0.05 && VERTEX.y < 0.81) {
			float foot = 1.0 - VERTEX.y / 0.8;
			VERTEX.y *= 1.0 - 0.5 * c;
			VERTEX.x += feet.x * foot;
			VERTEX.z += feet.y * foot;
		} else {
			VERTEX.z -= 0.25 * c * max(0.0, VERTEX.y - 0.4);
			VERTEX.y -= 0.4 * c;
		}
		VERTEX.x += sway_h * VERTEX.y - feet.x * 0.2;
		VERTEX.y += bounce + jump;
	} else {
		// a hop on every beat, some on the off-beat: a crowd is never quite together
		float ph = beat + (seed > 0.8 ? 0.5 : seed * 0.15);
		float hop = energy * 0.16 * pow(abs(sin(3.14159 * ph)), 3.0);
		float sway = sin((beat * 0.5 + seed) * 6.2832) * 0.06 * (0.3 + energy) * VERTEX.y;
		VERTEX.x += sway;
		VERTEX.y += hop;
		// hands in the air: the shirt's top corners rise in a chorus
		if (COLOR.a > 0.9 && VERTEX.y > 1.3 && arms_up > 0.0) VERTEX.y += arms_up * 0.45 * step(0.5, fract(seed * 7.0));
	}
	flash = seed;
}

void fragment() {
	vec3 base = mix(COLOR.rgb, shirt, COLOR.a > 0.45 ? 1.0 : COLOR.a);
	ALBEDO = base * (0.07 + tint);
	// a band is its own light: the rig's colour does not wash it
	if (band.a > 0.5) ALBEDO = COLOR.rgb * 0.5 + band.rgb * 1.5;
}

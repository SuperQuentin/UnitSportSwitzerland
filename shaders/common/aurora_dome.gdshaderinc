// The northern lights' dome map (#2945, World/Aurora/AuroraSky), for whatever mirrors the sky: the lakes of every style.
global uniform sampler2D world_aurora_dome : repeat_enable, filter_linear;
// how much of it there is to see, by night, cloud and style; 0: nothing up there, do not read the map
global uniform float world_aurora;

// the map's directions: across all the way round, up from the horizon to overhead by angle
vec2 aurora_uv(vec3 dir) {
	return vec2(atan(dir.x, dir.z) / TAU + 0.5, asin(clamp(dir.y, 0.0, 1.0)) / (0.5 * PI));
}

// what water mirrors of them toward `r` (world axes), drawn out up and down by `smear` radians as ripples do
vec3 aurora_mirrored(vec3 r, float smear) {
	vec2 at = aurora_uv(normalize(vec3(r.x, max(r.y, 0.004), r.z)));
	float up = smear / (0.5 * PI);
	vec3 c = vec3(0.0);
	for (int i = -2; i <= 2; i++) {
		float k = float(i) * 0.5;
		c += textureLod(world_aurora_dome, vec2(at.x, clamp(abs(at.y + k * up), 0.002, 0.998)), 0.0).rgb * (1.0 - 0.45 * abs(k));
	}
	return c * (world_aurora / 3.65);
}

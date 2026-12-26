// The AI traffic's lamps (#2746, Avatar/TrafficCar): one mesh per car, unshaded so they shine at night. A vertex's lamp is
// in UV.x (0 head, 1 tail and brake, 2 left indicator, 3 right one), its colour in the vertex colour. What is lit is one
// instance uniform per car, set only when it changes: x the headlamps' and y the tail lamps' brightness, z and w the left
// and right indicators, 0 off, else 1 plus the blink's own phase. An indicator off is folded to a point, not drawn.
shader_type spatial;
render_mode unshaded, shadows_disabled;

instance uniform vec4 lamps_lit = vec4(1.0, 0.42, 0.0, 0.0);

varying flat float v_lit;

void vertex() {
	int lamp = int(UV.x + 0.5);
	v_lit = lamp == 0 ? lamps_lit.x : lamp == 1 ? lamps_lit.y : 1.0;
	if (lamp >= 2) {
		float on = lamp == 2 ? lamps_lit.z : lamps_lit.w;
		// 90 flashes a minute (UN R48: 60 to 120), lit half the time
		if (on < 0.5 || fract(TIME * 1.5 + on) > 0.5) VERTEX = vec3(0.0, 0.6, 0.0);
	}
}

void fragment() {
	ALBEDO = COLOR.rgb * v_lit;
}

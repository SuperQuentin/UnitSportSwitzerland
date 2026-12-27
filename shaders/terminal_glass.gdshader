// The panes of an airport terminal (#2579): a faint tint one looks through from both sides, more of it at a grazing angle. At
// night it darkens with the sky it reflects, or it would hang a pale veil before the lit halls and the dark apron. No depth
// is written: an aircraft's own windows, smoke or a bridge's panes behind it stay drawn.
shader_type spatial;
render_mode blend_mix, cull_disabled, depth_draw_never, shadows_disabled, unshaded;

global uniform float world_night;

void fragment() {
    float edge = 1.0 - abs(dot(normalize(NORMAL), VIEW));
    ALBEDO = COLOR.rgb * mix(1.0, 0.2, world_night);
    ALPHA = 0.08 + 0.26 * edge * edge;
}

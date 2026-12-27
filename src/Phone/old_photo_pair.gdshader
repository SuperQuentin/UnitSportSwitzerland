shader_type canvas_item;
render_mode unshaded;
// Then and now (#2639, PhoneScreens.Pair.cs): the old picture left of the split, today's right of it, one white line between.

uniform sampler2D then_tex : filter_linear_mipmap, repeat_disable;
uniform sampler2D now_tex : filter_linear_mipmap, repeat_disable;
uniform vec2 inner = vec2(0.93, 0.91);   // the old picture inside its print
uniform vec2 now_scale = vec2(1.0);      // today's frame cropped to the old one's shape
uniform float split : hint_range(0.0, 1.0) = 1.0;
uniform vec4 paper : source_color = vec4(0.93, 0.90, 0.82, 1.0);

void fragment() {
	// the white border goes round both: the pair is one print
	vec2 q = (UV - 0.5) / inner + 0.5;
	bool picture = all(greaterThanEqual(q, vec2(0.0))) && all(lessThanEqual(q, vec2(1.0)));
	vec3 c = paper.rgb;
	if (picture) {
		c = q.x < split ? texture(then_tex, UV).rgb : texture(now_tex, (q - 0.5) * now_scale + 0.5).rgb;
		float px = fwidth(q.x);
		float on = step(0.0015, split) * step(split, 0.9985);
		c = mix(c, vec3(1.0), on * (1.0 - smoothstep(px * 1.5, px * 2.5, abs(q.x - split))));
	}
	COLOR = vec4(c, 1.0);
}

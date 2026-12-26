// What a see-through pane mirrors, added over it in the realistic styles (#2733): the next pass StyleKit.Glass gives the
// vehicles' glass. The pane's own material tints and dims what is behind; its mesh has no normals, so it mirrors nothing.
// The vertices are the pass before's, untouched, so both land on the same depth.
shader_type spatial;
render_mode blend_add, depth_draw_never, cull_back, diffuse_burley, specular_schlick_ggx, shadows_disabled, fog_disabled;

void fragment() {
    vec3 f = cross(dFdy(VERTEX), dFdx(VERTEX));
    if (dot(f, f) > 1e-20) {
        NORMAL = normalize(f);
    }
    ALBEDO = vec3(0.0);
    ROUGHNESS = 0.04;
    SPECULAR = 0.6;
}

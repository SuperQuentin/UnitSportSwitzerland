// What the realistic styles tell apart on the vertex-coloured meshes (figures and vehicles, #2733): their builders give no
// material but the colour, so the known colours (Avatar/HumanMeshBuilder.Body, the vehicles' builders) are matched. Linear,
// as the mesh carries them; a mesh stores 8 bits a channel.
#ifndef COMMON_REAL_FIGURE
#define COMMON_REAL_FIGURE

bool real_is(vec3 c, vec3 known) {
    vec3 d = abs(c - known);
    return max(d.r, max(d.g, d.b)) < 0.0045;
}

// The flat primitives carry one made-up normal (MeshScratch.NoNormal, turned: straight along z), only the rounded ones a true one.
bool real_flat(vec3 normal) {
    return distance(normal, vec3(0.0, 0.0, 1.0)) < 0.002;
}

// The view-space normal to light with: the facet's own unless the mesh gave a true one that agrees with it.
vec3 real_facet(vec3 view_pos, vec3 normal, bool flat_) {
    vec3 f = cross(dFdy(view_pos), dFdx(view_pos));
    if (dot(f, f) < 1e-20) {
        return normal;
    }
    f = normalize(f);
    return flat_ || dot(f, normal) < 0.5 ? f : normal;
}
#endif

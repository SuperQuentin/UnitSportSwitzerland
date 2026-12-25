// The metres of water between the eye and what a pixel shows (real_underwater, real_underwater_light).
uniform sampler2D scene_depth : hint_depth_texture, filter_nearest;
// one metre of water: what it takes, the share of the light it throws back (near body/water_real.gdshaderinc's lake, less green: under water it is all one sees)
uniform vec3 take = vec3(0.50, 0.19, 0.21);
uniform vec3 back = vec3(0.032, 0.066, 0.064);
uniform float strength = 3.6;
// the surface's height over the camera, world space (set every frame while shown)
uniform float surface_y = 0.0;

void vertex() {
    // the quad covers the screen whatever the camera does
    POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

float water_path(vec2 uv, mat4 inv_proj, mat4 inv_view, vec3 eye, out vec3 dir) {
    float depth = texture(scene_depth, uv).r;
    vec4 view = inv_proj * vec4(uv * 2.0 - 1.0, max(depth, 1e-9), 1.0);
    vec3 at = view.xyz / view.w;
    dir = (inv_view * vec4(normalize(at), 0.0)).xyz;
    // reverse Z: 0 is the sky
    float dist = depth <= 0.0 ? 1e5 : length(at);
    // the surface is transparent, so it is not in the depth: a ray that leaves the water ends there
    if (dir.y > 1e-4) {
        dist = min(dist, max(surface_y - eye.y, 0.0) / dir.y);
    }
    return dist;
}

shader_type spatial;
// The small stones on the realistic ground (#2732, Terrain/GroundScatter): the ground's own rock pictures on three axes.
#include "res://shaders/portal_clip.gdshaderinc"

uniform sampler2DArray ground_ah : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray ground_nr : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float reach = 45.0;
const float LIMESTONE = 12.0;   // Styles/RealGround.Layers

varying vec3 local;
varying vec3 local_n;
varying vec3 at_world;
varying float own;

void vertex() {
    own = INSTANCE_CUSTOM.y;
    float gone = 1.0 - smoothstep(0.0, 0.2, 1.0 - distance(MODEL_MATRIX[3].xyz, CAMERA_POSITION_WORLD) / reach - own * 0.4);
    VERTEX *= 1.0 - gone;
    local = VERTEX * length(MODEL_MATRIX[0].xyz) + own * 7.0;
    local_n = NORMAL;
    at_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    if (portal_clipped(at_world, CAMERA_POSITION_WORLD)) {
        discard;
    }
    vec3 bw = pow(abs(normalize(local_n)), vec3(4.0));
    bw /= bw.x + bw.y + bw.z;
    vec3 q = local / 0.9;
    vec3 t = texture(ground_ah, vec3(q.yz, LIMESTONE)).rgb * bw.x + texture(ground_ah, vec3(q.xz, LIMESTONE)).rgb * bw.y
           + texture(ground_ah, vec3(q.xy, LIMESTONE)).rgb * bw.z;
    vec3 mean = max(textureLod(ground_ah, vec3(0.5, 0.5, LIMESTONE), 12.0).rgb, vec3(0.02));
    // lichen on what faces the sky
    ALBEDO = COLOR.rgb * mix(0.75, 1.2, own) * dot(t / mean, vec3(0.333)) * mix(vec3(1.0), vec3(1.0, 1.02, 0.8), bw.y * 0.5);
    ROUGHNESS = 0.9;
    SPECULAR = 0.15;
}

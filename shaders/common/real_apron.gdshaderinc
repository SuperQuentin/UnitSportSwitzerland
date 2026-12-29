// An airport's ground in the realistic styles (#3366): what real_apron and real_apron_wear share.
#include "res://shaders/common/world.gdshaderinc"
#include "res://shaders/common/retro.gdshaderinc"
#include "res://shaders/common/style.gdshaderinc"
#include "res://shaders/world_occasion.gdshaderinc"
#include "res://shaders/door_light.gdshaderinc"
#include "res://shaders/portal_clip.gdshaderinc"
#include "res://shaders/world_origin.gdshaderinc"
#include "res://shaders/common/real_surface.gdshaderinc"

varying vec3 world_pos;

// Toward the eye by a share of the distance, as the roads and the paint are (road.gdshaderinc), so that it wins the depth test over the coarser ground far off.
vec4 apron_clip(vec4 view, float bias) {
    float dist = length(view.xyz);
    float lift = clamp((dist - 800.0) * 0.001, 0.0, 2.0);
    return vec4(view.xyz * (1.0 - lift / max(dist, 1.0) - bias), view.w);
}

// a line `wide` metres at distance `d`, over a pixel `w` wide: as much darker as it is of the pixel
float apron_line(float d, float wide, float w) {
    return clamp((wide * 0.5 - abs(d)) / w + 0.5, 0.0, 1.0) * min(1.0, wide / w);
}

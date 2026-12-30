shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled;
// The floodlights' light on an apron in the realistic styles (#3366, ApronFloods.cs), where no real light of theirs shines: what Godot's spot
// light would add to the ground, so that one takes over from the other unseen. Added over the ground, at night only.
//   UV metres to the right and ahead of the lamp; UV2 the lamp's height above this ground, its number; COLOR.r its tilt down
#define STYLE_LIT
#define STYLE_REAL
#include "res://shaders/common/real_apron.gdshaderinc"

uniform vec3 lamp_colour : source_color = vec3(1.0);
uniform vec4 lamp;       // range, cosine of the cone, unused, energy
// the lamps that shine as real lights: number, how much
uniform vec2 real_lamps[8];

varying flat float share;
varying flat float tilt;

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    share = 1.0;
    tilt = COLOR.r;
    for (int i = 0; i < 8; i++) {
        if (abs(real_lamps[i].x - UV2.y) < 0.5) share = 1.0 - real_lamps[i].y;
    }
    POSITION = PROJECTION_MATRIX * apron_clip(CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), world_pos), 0.0056);
    if (world_night <= 0.002) {
        POSITION = vec4(2.0, 2.0, 2.0, 1.0);
    }
}

void fragment() {
    if (portal_clipped(world_pos, CAMERA_POSITION_WORLD)) {
        discard;
    }
    vec3 way = vec3(UV.x, -UV2.x, UV.y);
    float d = length(way);
    float n = d / lamp.x;
    n *= n;
    n = max(1.0 - n * n, 0.0);
    float cone = max(dot(way / d, vec3(0.0, -sin(tilt), cos(tilt))), lamp.y);
    // no fall with the distance: ApronFloods.Decay is 0
    float light = n * n * (1.0 - (1.0 - cone) / (1.0 - lamp.y)) * max(UV2.x / d, 0.0);
    // what strays from lamps and lit hulls, too faint for a real light: the concrete between two masts is never as dark as the taxiway
    float out_here = clamp(1.0 - dot(vec2(UV.x / 84.0, UV.y / (UV.y < 0.0 ? 14.0 : 100.0)), vec2(UV.x / 84.0, UV.y / (UV.y < 0.0 ? 14.0 : 100.0))), 0.0, 1.0);
    float stray = 0.06 * out_here * out_here;
    float sum = light * share + stray;
    // (seen edge on with MSAA, a varying may be any number: no light then)
    sum = sum >= 0.0 && sum <= 1.1 ? sum : 0.0;
    ALBEDO = vec3(0.150, 0.140, 0.124) * lamp_colour * lamp.w * sum * world_night;
}

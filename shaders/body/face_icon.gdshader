// A face on the emote wheel's Faces pages (#2168, phase B): the very face shader the figures wear
// (face.gdshaderinc), on a round of skin, so a slot shows exactly what picking it puts on one's head.
// The figures' four instance uniforms become plain ones here (the macro below): each slot has its own
// material, set when the page turns (EmoteWheel.WheelDrawing). Blinks and glances run as on a head.
shader_type canvas_item;

#define instance
#include "res://shaders/body/face.gdshaderinc"

// the genome's code (FaceGenome.Code), the iris in linear, the skin as the UI draws it (sRGB)
uniform vec2 face_code = vec2(0.0);
uniform vec3 iris = vec3(0.12, 0.05, 0.02);
uniform vec3 skin = vec3(0.92, 0.75, 0.62);

vec3 to_srgb(vec3 c) {
    return mix(c * 12.92, 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), c));
}

void fragment() {
    vec2 c = UV * 2.0 - 1.0;
    float r = length(c);
    if (r > 1.0) {
        discard;
    }
    vec3 col = skin;
    // the face band's square in the round's middle
    vec2 fuv = (UV - 0.08) / 0.84;
    if (fuv.x >= 0.0 && fuv.x < 1.0 && fuv.y >= 0.0 && fuv.y < 1.0) {
        vec4 f = face_px(fuv, face_code, iris, TIME);
        if (f.a >= 0.5) {
            col = to_srgb(f.rgb);
        }
    }
    // a dark rim, so a pale face reads on the glass
    if (r > 0.92) {
        col = to_srgb(FACE_LINE);
    }
    COLOR = vec4(col, 1.0);
}

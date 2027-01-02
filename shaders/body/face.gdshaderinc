// The procedural pixel face (#657, docs/notes/avatar/procedural-faces.md), included by
// avatar.gdshaderinc and drawn on the face band (finish 11). Nothing is a texture: every pixel of
// the face's grid is tested against a few shapes (eyes, irises, lids, brows, mouth, nose, blush,
// freckles, stubble), so any of them can move.
//   - The face itself (Avatar.Face.FaceGenome) rides the band's second UV, two whole numbers below
//     2^24 (MeshScratch.FaceBand); the bit layout is FaceGenome.Code's: change both together.
//   - What it does (Avatar.Face.FaceState) comes in four instance uniforms, set by
//     Avatar.Face.FaceAnimator only when they change; a mesh with several figures in it (a bus, a
//     plane's cabin) leaves them at rest, and every face in it still blinks and glances by itself
//     on its genome's seed, so idle life costs no CPU and nothing on the network.
// Face space: 16 units across and down, the old atlas's pixels (x to the viewer's right, y down),
// sampled at the centres of the genome's grid (16..40 pixels), so edges stay pixel-hard in every
// style. Colours are the old atlas's, in linear.

instance uniform vec4 face_eyes = vec4(1.0, 1.0, 0.0, 0.0);  // open L, open R (times the blink), gaze x, y (-1..1)
instance uniform vec4 face_mouth = vec4(0.0);                  // smile -1..1, jaw 0..1, wide -1..1, brow -1..1
instance uniform vec4 face_mood = vec4(0.0);                   // blush 0..1, squint 0..1, special eyes, seed offset
// #2168: drawn mouth kind (Avatar.Face.FaceMouth), the marks' bits (FaceFx), brow skew -1..1, spare.
// Four of the shader's sixteen instance-uniform slots (docs/notes/core/instance-uniform-buffer.md).
instance uniform vec4 face_extra = vec4(0.0);
// #2178, #2400: the phone reflected in a fursuit's eye: strength, cover (0 far, 1 held), 1 = a remote's soft glint,
// the owner's eye that reflects (+1 the viewer's right one, -1 the left)
instance uniform vec4 face_phone = vec4(0.0);
#include "res://shaders/body/phone_eye.gdshaderinc"
// the open phone's screen (the owner's live SubViewport)
global uniform sampler2D phone_eye_tex : filter_linear, repeat_disable;
// #2400: the real reflection, in the owner's schematic (test_output/eye_reflection/schematic.html) carried onto the real eye. Two small
// cameras: the world (phone_eye_world, looked up by direction through phone_world_xf and phone_eye_fit.x) and the near layer,
// one looking at the real phone from the eye, cropped to what the eye shows, with transparent background (own body and the phone, whose
// screen is a hole in its alpha; premultiplied; phone_eye_cam through phone_eye_cam_xf, which has the crop in it),
// looked up by the point where the ray meets the phone's plane.
global uniform sampler2D phone_eye_world : filter_linear, repeat_disable;
global uniform sampler2D phone_eye_cam : filter_linear, repeat_disable;
global uniform mat4 phone_eye_cam_xf;
// the reflecting eye (columns: centre, outward tangent and 1 / half width in m, up tangent and 1 / half height, normal)
global uniform mat4 phone_eye_frame;
// the ideal phone in the ideal frame V (columns: centre and half width in cm, right and half height, up, normal)
global uniform mat4 phone_ideal;
// the real phone's screen (columns: centre and half width, right and half height, up, normal toward the holder), in the world, m
global uniform mat4 phone_scr;
// the own head as a sphere (centre, radius), and the own body's: what the two eye cameras leave out
global uniform vec4 phone_eye_head;
global uniform vec4 phone_world_hide;
// 0 freezes the blink and the glances (stills: the model viewer, the face probe)
uniform float face_fine = 1.0;   // #3121: pixels drawn per grid pixel; above 1 the same shapes and line weights with fine edges (film close-ups)
uniform float face_idle = 1.0;

varying flat vec2 v_face;

const vec3 FACE_LINE = vec3(0.0100, 0.0061, 0.0100);    // sRGB 0.10 0.07 0.10
const vec3 FACE_WHITE = vec3(0.9310, 0.9131, 0.8796);   // 0.97 0.96 0.94
const vec3 FACE_MOUTH = vec3(0.2140, 0.0175, 0.0273);   // 0.50 0.14 0.18
const vec3 FACE_INSIDE = vec3(0.0742, 0.0080, 0.0161);  // 0.30 0.08 0.12
const vec3 FACE_TONGUE = vec3(0.6795, 0.1329, 0.1714);  // 0.85 0.40 0.45
const vec3 FACE_BLUSH = vec3(0.9131, 0.2747, 0.3434);   // 0.96 0.56 0.62
const vec3 FACE_NOSE = vec3(0.4851, 0.1845, 0.1329);    // 0.72 0.46 0.40
const vec3 FACE_FRECKLE = vec3(0.3916, 0.1470, 0.0742); // 0.66 0.42 0.30
const vec3 FACE_STUBBLE = vec3(0.1065, 0.0742, 0.0638); // 0.36 0.30 0.28
const vec3 FACE_HEART = vec3(0.7913, 0.0185, 0.0513);   // 0.90 0.15 0.25
// #2168
const vec3 FACE_TEAR = vec3(0.2634, 0.6380, 0.9550);    // 0.55 0.82 0.98
const vec3 FACE_TEAR_RIM = vec3(0.0732, 0.2634, 0.6920);// 0.30 0.55 0.85
const vec3 FACE_VEIN = vec3(0.6920, 0.0134, 0.0196);    // 0.85 0.12 0.15
const vec3 FACE_GLOOM = vec3(0.2051, 0.1035, 0.3916);   // 0.49 0.41 0.66
const vec3 FACE_COLD = vec3(0.2140, 0.5225, 0.9550);    // 0.50 0.75 0.98
const vec3 FACE_SICK = vec3(0.1706, 0.5070, 0.1130);    // 0.45 0.74 0.37
const vec3 FACE_STAR = vec3(1.0000, 0.6380, 0.0331);    // 1.00 0.82 0.20
const vec3 FACE_STAR_RIM = vec3(0.4480, 0.1950, 0.0100);// 0.70 0.48 0.10
const vec3 FACE_BLUSH_HATCH = vec3(0.6920, 0.1195, 0.1960); // 0.85 0.38 0.48
// #2556: makeup. Eyeshadow by Avatar.Face.ShadowColour (black, purple, blue, rose), lipstick by Lipstick (none, dark, red, berry)
const vec3 FACE_SHADOW[4] = {
    vec3(0.0050, 0.0040, 0.0070),  // black, a touch softer than the line
    vec3(0.0900, 0.0120, 0.2000),  // purple 0.33 0.12 0.48
    vec3(0.0120, 0.0450, 0.3000),  // blue 0.12 0.23 0.58
    vec3(0.4300, 0.0120, 0.0550)   // rose 0.69 0.12 0.26
};
const vec3 FACE_LIPSTICK[4] = {
    FACE_MOUTH,
    vec3(0.0300, 0.0010, 0.0140),  // dark plum 0.19 0.03 0.12
    vec3(0.6900, 0.0070, 0.0130),  // red 0.85 0.08 0.12
    vec3(0.7900, 0.0700, 0.2600)   // berry 0.90 0.29 0.55
};

// per EyeShape: half width, half height, tilt (+ the outer corner down), the upper lid's rest (0 open)
const vec4 FACE_EYES[11] = {
    vec4(1.45, 1.75, 0.0, 0.0),   // round
    vec4(1.85, 1.20, -0.10, 0.12),// almond
    vec4(1.70, 1.40, 0.30, 0.30), // droopy
    vec4(1.80, 1.15, -0.35, 0.15),// sharp
    vec4(0.95, 0.95, 0.0, 0.0),   // button: a dark dot
    vec4(1.55, 2.30, 0.0, 0.0),   // anime
    vec4(1.70, 1.45, 0.05, 0.50), // sleepy
    vec4(1.85, 1.95, 0.0, 0.0),   // wide
    vec4(2.40, 1.70, -0.38, 0.0), // alien (#880): a big dark almond slanting up to the temples
    vec4(2.30, 2.50, 0.0, 0.0),   // kemono round (#2178): a huge round glossy eye
    vec4(2.40, 2.80, 0.0, 0.0)    // toon pie (#2178): a huge white eye, a pie-cut black pupil
};
// per MouthShape: rest smile, rest jaw, width factor, teeth
const vec4 FACE_MOUTHS[8] = {
    vec4(0.0, 0.0, 1.0, 0.0),   // line
    vec4(0.6, 0.0, 0.9, 0.0),   // smile
    vec4(0.0, 0.0, 1.0, 0.0),   // cat
    vec4(0.8, 0.35, 1.1, 1.0),  // grin
    vec4(0.0, 0.15, 0.5, 0.0),  // oh
    vec4(0.3, 0.0, 1.0, 0.0),   // smirk
    vec4(-0.55, 0.0, 0.9, 0.0), // frown
    vec4(0.9, 0.55, 1.3, 1.0)   // beam
};

float face_hash(float n) {
    return fract(sin(n * 12.9898 + 4.1414) * 43758.5453);
}

float face_hash2(vec2 c) {
    return fract(sin(dot(c, vec2(12.9898, 78.233))) * 43758.5453);
}

// 1 open, 0 shut: a blink every 3-6 s at a random moment of its own period, now and then a double
float face_blink(float seed, float t) {
    float period = 3.0 + 2.8 * face_hash(seed * 17.0);
    float k = floor(t / period + seed);
    float local = (t / period + seed - k) * period;
    float at = 0.3 + (period - 1.0) * face_hash(k + seed * 31.0);
    float d = local - at;
    float open = clamp(abs(d - 0.07) / 0.07, 0.0, 1.0);
    if (face_hash(k * 1.7 + seed) < 0.2) {
        open = min(open, clamp(abs(d - 0.33) / 0.07, 0.0, 1.0));
    }
    return open;
}

// a glance: mostly ahead, now and then held somewhere else for a second or two
vec2 face_glance(float seed, float t) {
    float k = floor(t / 1.6 + seed * 3.0);
    if (face_hash(k + seed * 5.0) < 0.55) {
        return vec2(0.0);
    }
    return vec2(face_hash(k * 3.1 + seed) * 2.0 - 1.0, face_hash(k * 5.7 + seed) * 2.0 - 1.0) * vec2(0.6, 0.3);
}

// the heart's inside, p in -1..1 (y down)
bool face_heart(vec2 p) {
    p.y = -p.y * 1.1 + 0.25;
    p.x = abs(p.x);
    float a = p.y - sqrt(p.x) * 0.75;
    return p.x * p.x + a * a * 1.6 < 0.62;
}

// a drop (#2168: a tear, sweat), its round end at q = 0, its point up; s its radius
vec4 face_drop(vec2 q, float s, float px) {
    float y = q.y;
    if (y > s || y < -2.1 * s) {
        return vec4(0.0);
    }
    float hw = y >= 0.0 ? sqrt(max(s * s - y * y, 0.0)) : s * (1.0 + y / (2.1 * s));
    if (abs(q.x) > hw) {
        return vec4(0.0);
    }
    if (hw - abs(q.x) < px * 0.95 || (y >= 0.0 && length(q) > s - px * 0.95)) {
        return vec4(FACE_TEAR_RIM, 1.0);
    }
    if (q.x < -s * 0.1 && q.x > -s * 0.1 - px * 1.05 && y > -s * 0.8 && y < s * 0.2) {
        return vec4(1.0);   // a glint
    }
    return vec4(FACE_TEAR, 1.0);
}

// the opening of a drawn mouth (#2168): (top, bottom) at dx, n = dx / half width in -1..1
vec2 face_lips(int kind, float n, float ja, float my) {
    float s = sqrt(max(1.0 - n * n, 0.0));
    if (kind == 1) {
        // laugh: a D, flat on top
        float top = my - 0.7 - 0.25 * n * n;
        return vec2(top, top + (1.5 + 1.9 * ja) * s);
    } else if (kind == 2) {
        // shark: a wide rounded slot
        float c = my + 0.4;
        float r = pow(s, 0.4);
        return vec2(c - (0.9 + 0.5 * ja) * r, c + (1.0 + 0.9 * ja) * r);
    } else if (kind == 3) {
        // wail: the corners pulled down, wide open
        return vec2(my - 0.8 + 1.0 * n * n, my + 0.8 + 1.8 * ja - 0.5 * n * n);
    } else if (kind == 5) {
        // wavy and open: a wobbling slot
        float wave = 0.5 * sin(n * 6.2832);
        return vec2(my - 0.55 + wave, my + 0.55 + 1.1 * ja * s + wave * 0.6);
    } else if (kind == 8) {
        // yawn: a tall oval
        float c = my + 0.6;
        float h = 1.1 + 0.8 * ja;
        return vec2(c - h * s, c + h * s);
    } else if (kind == 12) {
        // scream: a bigger, taller oval
        float c = my + 0.9;
        float h = 1.5 + 1.1 * ja;
        return vec2(c - h * s, c + h * s);
    } else if (kind == 15) {
        // roar (#2556): a tall rounded rectangle from the nose nearly to the chin
        float q = pow(max(1.0 - pow(abs(n), 4.0), 0.0), 0.25);   // a rounded rectangle
        return vec2(my - 2.4 * q, min(my + (2.3 + 3.3 * ja) * q, 18.2));
    } else if (kind == 16) {
        // belt (#2556): a held note, a round open mouth
        float c = my + 1.4;
        float h = 2.2 + 1.3 * ja;
        return vec2(c - h * s, c + h * s);
    } else if (kind == 17) {
        // snarl (#2556): the lip curled up on the viewer's right, a slot of teeth
        float k = clamp(n, 0.0, 1.0);
        return vec2(my - 0.7 - 0.9 * k * k - 0.2 * n * n, my + (0.8 + 1.5 * ja) * pow(s, 0.5) - 0.3 * n * n);
    }
    // grin: shut teeth, the corners up
    return vec2(my - 1.0 - 0.35 * n * n, my + 1.0 - 1.4 * n * n);
}

// the curve of a drawn line mouth (#2168) at n = dx / half width
float face_line_y(int kind, float n, float my, float smile) {
    if (kind == 4) {
        return my + 0.6 * sin(n * 6.2832 + 3.1416);    // wavy
    } else if (kind == 6) {
        return my - 0.45 + 1.1 * n * n;                 // pout: a small frown
    } else if (kind == 11) {
        return my + 0.6 * sin(abs(n) * 3.1416) - 0.15;  // a cat's ω
    } else if (kind == 13) {
        float k = max(n + 0.25, 0.0) / 1.25;
        return my + 0.2 - 1.1 * k * k;                  // smirk: one corner up
    } else if (kind == 7) {
        return my + 0.9 * smile * (0.5 - n * n);        // tongue out: the lips as they bend
    }
    return my;                                          // flat
}

// a drawn mouth (#2168): its pixel, or alpha 0 for skin
vec4 face_kind_mouth(int kind, vec2 p, float dx, float my, float w0, float ja, float smile, float wide, float px, float half_px, vec2 cell) {
    if (kind == 14) {
        // a small "o", or a whistle's pucker
        vec2 o = vec2(dx, p.y - my - 0.3);
        float rr = (0.7 + 1.2 * ja) * (1.0 + 0.25 * wide);
        float dl = length(o / vec2(1.0, 1.0 + 0.4 * ja));
        if (abs(dl - rr) <= half_px) {
            return vec4(FACE_LINE, 1.0);
        }
        if (dl < rr) {
            return vec4(FACE_INSIDE, 1.0);
        }
        return vec4(0.0);
    }
    bool open = kind == 1 || kind == 2 || kind == 3 || kind == 5 || kind == 8 || kind == 9 || kind == 12 || kind >= 15;
    float w = w0 * (kind == 2 ? 1.15 : kind == 8 ? 0.6 : kind == 12 ? 0.72 : kind == 15 ? 1.45 : kind == 16 ? 1.0 : kind == 17 ? 1.05 : kind == 6 ? 0.5 : kind == 10 ? 0.65
        : kind == 11 ? 0.75 : kind == 7 || kind == 13 ? 0.8 : 1.0);
    if (!open) {
        // a line, lit wherever the curve crosses the pixel's column
        if (abs(dx) <= w) {
            float yl = face_line_y(kind, clamp((dx - px * 0.5) / w, -1.0, 1.0), my, smile);
            float yr = face_line_y(kind, clamp((dx + px * 0.5) / w, -1.0, 1.0), my, smile);
            if (p.y >= min(yl, yr) - half_px && p.y <= max(yl, yr) + half_px) {
                return vec4(FACE_LINE, 1.0);
            }
            if (kind == 7) {
                // the tongue, out under the lips a little off the middle
                vec2 tq = (p - vec2(8.0 + 0.45, max(yl, yr) + 0.55)) / vec2(0.8, 0.95);
                if (p.y > max(yl, yr) && length(tq) <= 1.0) {
                    return vec4(length(tq) > 1.0 - px * 1.1 ? FACE_LINE : FACE_TONGUE, 1.0);
                }
            }
        }
        return vec4(0.0);
    }
    if (abs(dx) > w) {
        return vec4(0.0);
    }
    vec2 tb = face_lips(kind, dx / w, ja, my);
    if (tb.y - tb.x < px * 1.2) {
        // too thin to open at this grid: a line
        return abs(p.y - (tb.x + tb.y) * 0.5) <= half_px ? vec4(FACE_LINE, 1.0) : vec4(0.0);
    }
    if (p.y < tb.x || p.y > tb.y) {
        return vec4(0.0);
    }
    // the rim: a pixel with a neighbour outside
    vec2 l = abs(dx - px) <= w ? face_lips(kind, (dx - px) / w, ja, my) : vec2(1e3, -1e3);
    vec2 rt = abs(dx + px) <= w ? face_lips(kind, (dx + px) / w, ja, my) : vec2(1e3, -1e3);
    if (p.y - px < tb.x || p.y + px > tb.y || p.y < l.x || p.y > l.y || p.y < rt.x || p.y > rt.y) {
        return vec4(FACE_LINE, 1.0);
    }
    float depth = tb.y - tb.x;
    if (kind == 9) {
        // a grin: teeth, chattering (a gap every other pixel) when the mouth is unhappy
        if (smile < 0.0 && mod(cell.x, 2.0) < 0.5) {
            return vec4(FACE_LINE, 1.0);
        }
        if (smile >= 0.0 && depth > px * 3.5 && abs(p.y - (tb.x + tb.y) * 0.5) <= half_px) {
            return vec4(FACE_LINE, 1.0);
        }
        return vec4(FACE_WHITE, 1.0);
    }
    if (kind == 2) {
        // shark teeth: a zigzag from above and below
        float u = px * max(1.0, floor(0.55 / px + 0.5));
        float tri = abs(fract(dx / (2.0 * u) + 0.25) - 0.5) * 2.0;
        if (p.y - tb.x < depth * 0.42 * (1.0 - tri) + half_px * 0.2 || tb.y - p.y < depth * 0.42 * tri + half_px * 0.2) {
            return vec4(FACE_WHITE, 1.0);
        }
        return vec4(FACE_INSIDE, 1.0);
    }
    if (kind == 17) {
        // a snarl: all teeth, a dark line between the rows
        if (depth > px * 3.0 && abs(p.y - (tb.x + tb.y) * 0.5) <= half_px) {
            return vec4(FACE_LINE, 1.0);
        }
        return vec4(FACE_WHITE, 1.0);
    }
    if ((kind == 1 || kind >= 15) && depth > px * 3.0 && p.y < tb.x + px * (kind == 1 ? 1.5 : 1.2)) {
        return vec4(FACE_WHITE, 1.0);   // the top teeth of a laugh, a roar, a belt
    }
    if ((kind == 1 || kind == 3 || kind == 8 || kind == 12 || kind == 15 || kind == 16) && p.y > tb.y - depth * 0.42 && abs(dx) < w * 0.62) {
        return vec4(FACE_TONGUE, 1.0);
    }
    return vec4(FACE_INSIDE, 1.0);
}

// the upper lid's edge in an eye's own frame (y down), as face_px draws it and the phone's reflection stops at it (#2400): lowered by
// closing (open) and by an expression (cut, slope), never past the catchlight hl (radius hr) unless the blink closes it (open_free)
float face_lid(float open, float open_free, float cut, float slope, float ex, float rx, float ry, vec2 hl, float hr, float half_px) {
    float lid = -ry + (1.0 - open) * ry * 1.9 + (cut + slope * ex / rx) * ry;
    float lid_free = -ry + (1.0 - open_free) * ry * 1.9;
    float lid_at_hl = -ry + (1.0 - open) * ry * 1.9 + (cut + slope * hl.x / rx) * ry;
    float lid_cap = hl.y - hr - half_px * 1.6;
    return lid - max(lid_at_hl - max(lid_cap, lid_free), 0.0);
}

// #2168: how much bigger than the genome's an expression draws the eyes. Big, teary and sparkling eyes are
// a size up, and any expression opens them a size up as it comes on, up to a fifth for a strong one, easing
// back with it (how far its smile, brows, blush, squint and skew are from rest; 0 at rest and idle). A
// fursuit's eyes (#2178: kemono round, toon pie) are huge already: they grow a tenth at most, so they keep
// clear of each other and the mouth, and the phone's reflection (face_phone_px) is sized by the same.
float face_eye_grow(int special, int shape) {
    float grow = special == 17 ? 1.22 : (special == 12 ? 1.12 : (special == 6 ? 1.08 : 1.0));
    float strength = clamp(max(max(abs(face_mouth.x), abs(face_mouth.w)), max(max(face_mood.x, face_mood.y), abs(face_extra.z))), 0.0, 1.0);
    grow = max(grow, min(grow * (1.0 + 0.2 * strength), 1.3));
    return (shape == 9 || shape == 10) ? min(grow, 1.1) : grow;
}

// the blurred landscape at the eye's point qn, magnified smoothly: a cubic B-spline in four bilinear taps, so no texel shows
vec3 phone_world_blurred(vec2 qn) {
    vec2 size = vec2(textureSize(phone_eye_world, 0));
    vec2 p = (qn / PHONE_BLUR_SPAN * 0.5 + 0.5) * size - 0.5;
    vec2 f = fract(p);
    p -= f;
    vec2 f2 = f * f;
    vec2 f3 = f2 * f;
    vec2 w0 = (1.0 - f) * (1.0 - f) * (1.0 - f) / 6.0;
    vec2 w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0;
    vec2 w3 = f3 / 6.0;
    vec2 g0 = w0 + w1;
    vec2 g1 = 1.0 - g0;
    vec2 a = (p - 0.5 + w1 / g0) / size;
    vec2 b = (p + 1.5 + w3 / g1) / size;
    return g0.y * (g0.x * textureLod(phone_eye_world, a, 0.0).rgb + g1.x * textureLod(phone_eye_world, vec2(b.x, a.y), 0.0).rgb)
        + g1.y * (g0.x * textureLod(phone_eye_world, vec2(a.x, b.y), 0.0).rgb + g1.x * textureLod(phone_eye_world, b, 0.0).rgb);
}

const vec3 PHONE_WALL_TOP = vec3(0.107, 0.234, 0.480);   // the default wallpaper's dusk (Phone.Wallpaper), linear
const vec3 PHONE_WALL_BOT = vec3(0.710, 0.480, 0.300);

const float PHONE_EYE_STRENGTH = 0.9;   // over the iris

// #2178, #2400: the phone in a fursuit's huge eye. rgb = what to add as light (emission), a = how much the eye's own colour gives
// way, -1 = nothing here, the skin shows (above a smooth lid). A remote's (face_phone.z) is a soft glint of the wallpaper. The owner's is a real reflection in one eye (face_phone.w): the
// view ray (ray, from cam) onto the eye's flat plane, the dome's normal there, the reflected ray; the phone's screen is that ray
// against the screen's plane, drawn from the live screen (only its u flipped, so it reads) through the hole the
// eye camera's picture has there, and the hands and arms in front of it or round it come from that picture, looked up by the
// reflected ray's point in it, over the blurred world. The lid of a blink covers it (face_lid). Sampled at the fragment, not on the face's pixel grid.
// A trip's flight into the eye (face_phone.z under 0, face_phone.y over 1): the lids stay open, any eye reflects, a human's too, and
// the pupil opens over the picture until it is all dark.
vec4 face_phone_px(vec2 uv, vec2 code, vec3 ray, vec3 cam, float t) {
    int lo = int(round(code.x));
    int hi = int(round(code.y));
    int shape = (lo & 7) | (((hi >> 16) & 1) << 3);
    int special = int(face_mood.z + 0.5);
    // #2168: no reflection in eyes drawn as something else (crosses, hearts, spirals, arcs, > <, blanks, dots,
    // lines, stars)
    float hold = clamp(-face_phone.z, 0.0, 1.0);
    if ((shape != 9 && shape != 10 && hold <= 0.0) || (special >= 1 && special <= 4) || special == 7 || (special >= 9 && special <= 11)
            || special == 13) {
        return vec4(0.0);
    }
    float size = 1.0 + 0.14 * float((lo >> 3) & 3);
    float spacing = 3.3 + 0.35 * float((lo >> 5) & 3);
    float eye_y = 6.9 + 0.45 * float((lo >> 7) & 3);
    vec2 rr = FACE_EYES[shape].xy * size * face_eye_grow(special, shape);
    if (shape != 9 && shape != 10 && (special == 6 || special == 12 || special == 17)) {
        rr = max(rr, vec2(1.75, 2.0));   // as face_px draws them
    }
    vec2 p = clamp(uv, 0.0, 1.0) * 16.0;
    bool right = p.x >= 8.0;
    if (special == 5 && !right) {
        return vec4(0.0);
    }
    vec2 d = vec2(p.x - (right ? 8.0 + spacing : 8.0 - spacing), p.y - eye_y);   // true left-right, not mirrored
    d.y += FACE_EYES[shape].z * (right ? -d.x : d.x);   // a slanting eye (none of the suits')
    float r = length(d / rr);
    vec2 ei = d / rr.y;
    float s = face_phone.x;
    if (face_phone.z > 0.5) {
        // a remote's phone is open: a soft glint of its wallpaper low in the eye
        vec2 g = (ei - vec2(0.02, 0.12)) / vec2(0.38, 0.27);
        float m = (1.0 - smoothstep(0.35, 1.0, length(g))) * (1.0 - smoothstep(0.7, 0.8, r)) * s;
        vec3 wall = mix(PHONE_WALL_TOP, PHONE_WALL_BOT, clamp(g.y * 0.5 + 0.5, 0.0, 1.0));
        return vec4(wall * m * 1.4, m * 0.5);
    }
    // the one eye that reflects
    if ((face_phone.w > 0.0) != right) {
        return vec4(0.0);
    }
    // a window pixel on the phone's plane (cm): the eye's middle, where the phone is, shows about 20 cm of it per half height
    float px_cm = length(fwidth(uv)) * 0.7071 * 16.0 / rr.y * 20.0;
    float disk = 1.0 - smoothstep(0.96, 1.0, r);
    // held in the eye, the eye's black outline is a smooth ring, not the face's pixel steps
    float ring = (1.0 - smoothstep(1.06, 1.15, r)) * clamp(face_phone.y * 2.0 - 1.0, 0.0, 1.0) * s;
    // the lid: the eye face_px draws, below its lid and open; the lid's own line stays dark
    float res = 16.0 + 8.0 * float((hi >> 2) & 3);
    float seed = float((hi >> 4) & 255) / 255.0 + face_mood.w;
    vec2 cell = floor(clamp(uv, 0.0, 0.9999) * res);
    vec2 pc = (cell + 0.5) / res * 16.0;
    float px = 16.0 / res;
    float half_px = px * 0.5 + 0.001;
    float lx = 8.0 - abs(pc.x - 8.0);
    vec2 e = vec2(lx - (8.0 - spacing), pc.y - eye_y);
    float side = right ? -1.0 : 1.0;
    float angry = max(-face_mouth.w, 0.0);
    float worry = max(face_mouth.w, 0.0) * clamp(-face_mouth.x * 2.0, 0.0, 1.0);
    float cut = 0.0;
    float slope = 0.3 * angry - 0.28 * worry;
    float under = 9.0;
    if (special == 15) { cut = 0.55; slope = 0.65; }
    else if (special == 16) { cut = 0.5; slope = -0.6; }
    else if (special == 8) { cut = 0.85; slope = -0.12; under = 0.55; }
    else if (special == 14) { cut = 1.0; slope = -0.22; }
    vec2 hl = shape == 9 ? vec2(-0.30 * rr.x * side, -0.34 * rr.y) : vec2(0.20 * rr.x * side, -0.22 * rr.y);
    float hr = shape == 9 ? max(px * 1.2, rr.y * 0.25) : max(px * 1.0, rr.y * 0.15);
    float rest = FACE_EYES[shape].w;
    float open = (right ? face_eyes.y : face_eyes.x) * mix(1.0, face_blink(seed, t), face_idle);
    open *= 1.0 - 0.45 * face_mood.y;
    open = mix(open, max(open, 1.0), hold);
    open = clamp(open * (1.0 - rest), 0.0, 1.0);
    float open_free = clamp(mix(1.0, face_blink(seed, t), face_idle * (1.0 - hold)) * (1.0 - rest), 0.0, 1.0);
    // held in the eye (or on the way into it) a lid that comes down fills the picture: its edge is a smooth curve there, not the face's pixel steps
    float lid_line = 0.0;
    vec2 es = vec2(right ? -d.x : d.x, d.y);
    float lid_s = face_lid(open, open_free, cut, slope, es.x, rr.x, rr.y, hl, hr, half_px);
    if (face_phone.y > 0.5 && s > 0.5 && (open < 0.16 || lid_s > -0.96 * rr.y)) {
        if (r > 1.15) {
            return vec4(0.0);
        }
        float th = max(half_px * 0.8, 0.16);
        if (open < 0.16) {
            float f = 1.0 - clamp((es.x * es.x) / (rr.x * rr.x), 0.0, 1.0);
            bool line = abs(es.x) < rr.x && abs(es.y - rr.y * (0.15 + 0.3 * f)) <= th * (0.35 + 0.65 * f);
            return vec4(0.0, 0.0, 0.0, line ? 1.0 : -1.0);
        }
        if (es.y < lid_s - th) {
            return vec4(0.0, 0.0, 0.0, -1.0);
        }
        lid_line = 1.0 - smoothstep(lid_s + th * 0.6, lid_s + th * 1.6, es.y);
        if (es.y > under * rr.y) {
            return vec4(0.0);
        }
        if (disk <= 0.0) {
            return vec4(0.0, 0.0, 0.0, ring);
        }
    } else {
        if (disk <= 0.0) {
            return vec4(0.0, 0.0, 0.0, ring);
        }
        if (open < 0.16) {
            return vec4(0.0);   // shut: face_px draws the closing line
        }
        float lid = face_lid(open, open_free, cut, slope, e.x, rr.x, rr.y, hl, hr, half_px);
        if (e.y < lid + half_px || e.y > under * rr.y) {
            return vec4(0.0);   // above the lid (skin and the lid's line), or under a raised lower lid
        }
    }

    // the reflection: the schematic's maths in V, the ideal frame of the eye. A point of the drawn eye (q, cm, x outward, y up) bends the
    // normal by q * (1 / R + k / 100 * r^4); the ray from the lens (10 cm out) to that point is reflected, and met with the phone (26 cm
    // from the face, 28 degrees down). It does not depend on where the player's view is: the eye is a picture. C# does the same steps
    // (FootPlayer.IdealReflect), for the mouse.
    mat4 F = phone_eye_frame;
    vec3 N = F[3].xyz;
    float dn = dot(ray, N);
    if (dn > -0.02) {
        return vec4(0.0);
    }
    vec3 H = cam + ray * (dot(F[0].xyz - cam, N) / dn);   // the view ray on the eye's flat plane
    vec3 off = H - F[0].xyz;
    vec2 qn = vec2(dot(off, F[1].xyz) * F[1].w, dot(off, F[2].xyz) * F[2].w);
    vec3 p0 = vec3(qn * PHONE_EYE_HALF, 0.0);
    vec3 refl = phone_eye_reflect(qn);
    mat4 I = phone_ideal;
    mat4 A = phone_v_axes;
    float k = dot(refl, I[3].xyz);
    float tp = abs(k) > 1e-5 ? dot(I[0].xyz - p0, I[3].xyz) / k : -1.0;
    vec2 su = vec2(9.0);   // -1..1 right and up the phone's screen (its own right: +x is the holder's right)
    if (tp > 0.0) {
        vec3 loc = p0 + refl * tp - I[0].xyz;
        su = vec2(dot(loc, I[1].xyz) / I[0].w * A[3].w, dot(loc, I[2].xyz) / I[1].w);
    }
    // the landscape: blurred behind a held phone, sharp when the eye mirrors it alone
    vec3 col;
    if (phone_eye_dome[1].x > 0.5) {
        col = phone_world_blurred(qn);
    } else {
        vec2 wuv;
        vec2 euv;
        float edge;
        phone_world_uv(refl, wuv, euv, edge);
        col = mix(textureLod(phone_eye_world, wuv, 0.0).rgb, textureLod(phone_eye_world, euv, 0.0).rgb, edge);
    }
    col = max(col, vec3(0.0));   // the cameras give linear light (no tone map yet): this surface is tone mapped once, like the direct view
    if (tp > 0.0) {
        // the phone itself, by its shape: the screen and a little bezel round it, their edges one pixel of the window wide
        vec2 past = (abs(su) - 1.0) * vec2(I[0].w, I[1].w);   // cm beyond the screen's edge
        float soft = max(px_cm, 1e-3);
        float glass = 1.0 - smoothstep(-0.5, 0.5, max(past.x, past.y) / soft);
        float frame = 1.0 - smoothstep(-0.5, 0.5, (length(max(past + 0.9, 0.0)) - 1.2) / soft);   // 3 mm of bezel, corners of 12 mm
        vec3 scr = pow(textureLod(phone_eye_tex, vec2(0.5 - 0.5 * su.x, 0.5 - 0.5 * su.y), 0.0).rgb, vec3(2.2));   // u flipped: it reads
        col = mix(col, mix(vec3(0.03), scr, glass), frame);
        // the near layer over it (the own body, and the phone with a hole for its screen), where the ray meets the phone's plane
        vec3 P = phone_scr[0].xyz + phone_scr[1].xyz * (su.x * phone_scr[0].w) + phone_scr[2].xyz * (su.y * phone_scr[1].w);
        vec3 vn = (phone_eye_cam_xf * vec4(P, 1.0)).xyz;
        if (-vn.z > 0.02) {
            vec2 nuv = vec2(0.5 - 0.5 * vn.x / vn.z, 0.5 + 0.5 * vn.y / vn.z);
            if (nuv.x > 0.0 && nuv.x < 1.0 && nuv.y > 0.0 && nuv.y < 1.0) {
                vec4 np = textureLod(phone_eye_cam, nuv, 0.0);
                col = max(np.rgb, vec3(0.0)) + col * (1.0 - clamp(np.a, 0.0, 1.0));   // its colour is premultiplied: no fringe at an edge
            }
        }
    }
    float rim = smoothstep(0.65, 1.2, length(qn));   // a glow that grows to the rim, no ring where it starts
    col += 0.7 * rim * vec3(0.5, 0.6, 0.7) * 0.4;
    float shine = 1.0 - smoothstep(0.12, 0.15, length(qn * PHONE_EYE_HALF / 5.1 - vec2(-0.62, 0.60)));
    float a = disk * s * PHONE_EYE_STRENGTH * (1.0 - 0.25 * smoothstep(0.8, 1.0, r));
    col = mix(col, vec3(1.0), shine * 0.9);
    // the flight in: the picture sinks and the pupil opens from the middle until all is dark
    float deep = clamp(face_phone.y - 1.0, 0.0, 1.0);
    float pupil = 1.9 * deep;
    float dark = max(lid_line, smoothstep(0.0, 0.08, deep) * (1.0 - smoothstep(pupil * 0.35, pupil + 0.02, r)));
    col *= 1.0 - 0.65 * smoothstep(0.0, 0.7, deep);
    return vec4(col * disk * s * (1.0 - dark), mix(max(max(a, shine * 0.9 * disk * s), ring), 1.0, dark * disk * s));
}

// rgb, and alpha 0 where the face leaves the skin showing
vec4 face_px(vec2 uv, vec2 code, vec3 iris_col, float t) {
    // whole numbers up to 2^24: round, never + 0.5 (at 8 million a float steps by 1, so x + 0.5 rounds up a whole one)
    int lo = int(round(code.x));
    int hi = int(round(code.y));
    int shape = (lo & 7) | (((hi >> 16) & 1) << 3);   // the 4th bit (#880: alien eyes) rides the high half
    float size = 1.0 + 0.14 * float((lo >> 3) & 3);   // #728: a size up from 0.85 + 0.12 (bigger eyes)
    float spacing = 3.3 + 0.35 * float((lo >> 5) & 3);
    float eye_y = 6.9 + 0.45 * float((lo >> 7) & 3);
    float iris_k = 0.5 + 0.1 * float((lo >> 9) & 3);
    bool lashes = ((lo >> 11) & 1) == 1;
    bool shine = ((lo >> 12) & 1) == 1;
    int brow = (lo >> 13) & 3;
    float brow_w = ((lo >> 15) & 1) == 1 ? 2.0 : 1.0;
    int mouth = (lo >> 16) & 7;
    float mouth_w = 1.1 + 0.45 * float((lo >> 19) & 3);
    int nose = (lo >> 21) & 3;
    bool blush = ((lo >> 23) & 1) == 1;
    bool freckles = (hi & 1) == 1;
    bool stubble = ((hi >> 1) & 1) == 1;
    float res = 16.0 + 8.0 * float((hi >> 2) & 3);
    float seed = float((hi >> 4) & 255) / 255.0 + face_mood.w;
    float brow_h = 0.45 * float((hi >> 12) & 3);
    float mouth_y = 11.7 + 0.4 * float((hi >> 14) & 3);
    int shadow = (hi >> 17) & 3;          // #2556: eyeshadow none / smoky / wing
    vec3 shadow_col = FACE_SHADOW[(hi >> 19) & 3];
    int lipstick = (hi >> 21) & 3;        // #2556: lipstick none / dark / red / berry

    // #2556: below the band's old edge (v >= 1, an extra row under the chin) only a roar's or a belt's mouth draws
    int mkind = int(round(face_extra.x));
    if (uv.y >= 1.0 && mkind != 15 && mkind != 16) {
        return vec4(0.0);
    }
    vec2 cell = floor(vec2(clamp(uv.x, 0.0, 0.9999), clamp(uv.y, 0.0, 1.19)) * res * face_fine);
    vec2 p = (cell + 0.5) / (res * face_fine) * 16.0;
    float px = 16.0 / res;
    float half_px = px * 0.5 + 0.001;
    int fx = int(round(face_extra.y));
    // the mood the brows and lids read (#2168): knitted down is angry; raised with a frown, worried
    float bm = face_mouth.w;
    float angry = max(-bm, 0.0);
    float worry = max(bm, 0.0) * clamp(-face_mouth.x * 2.0, 0.0, 1.0);

    // ---- eyes: mirrored onto the left half, each with its own lid and the gaze unmirrored
    bool right = p.x >= 8.0;
    float lx = 8.0 - abs(p.x - 8.0);
    vec2 ec = vec2(8.0 - spacing, eye_y);
    vec4 sh = FACE_EYES[shape];
    if (shape == 8) {
        // an alien has no brows (#880): its eyes carry the mood, wider in surprise, the outer
        // corners drooping when sad, slanting harder when cross
        float b = face_mouth.w;
        sh.xy *= vec2(1.0 + 0.06 * max(b, 0.0), 1.0 + 0.2 * max(b, 0.0));
        sh.z += 0.45 * max(-face_mouth.x, 0.0) - 0.3 * max(-b, 0.0);
    }
    int special = int(face_mood.z + 0.5);
    if (special == 5) {
        special = right ? 0 : 4;   // a wink: the viewer's left eye shut happy, the other open
    }
    float grow = face_eye_grow(special, shape);
    float rx = sh.x * size * grow;
    float ry = sh.y * size * grow;
    if (special == 1 || special == 2 || special == 3 || special == 6 || special == 9 || special == 12 || special == 13 || special == 17) {
        // drawn eyes (crosses, hearts, spirals, sparkles, blanks, tears, stars, big) are drawn at least
        // this big, so they read the same on small eyes as on big ones
        rx = max(rx, 1.75);
        ry = max(ry, 2.0);
    }
    vec2 d = vec2(lx - ec.x, p.y - ec.y);
    vec2 e = vec2(d.x, d.y + sh.z * d.x);
    float idle = face_idle;
    float hold = clamp(-face_phone.z, 0.0, 1.0);   // a trip's flight into the eye (#2400): no blink, the lids up
    float open = (right ? face_eyes.y : face_eyes.x) * mix(1.0, face_blink(seed, t), idle);
    open *= 1.0 - 0.45 * face_mood.y;
    open = mix(open, max(open, 1.0), hold);
    open = clamp(open * (1.0 - sh.w), 0.0, 1.0);
    vec2 gaze = clamp(face_eyes.zw + idle * face_glance(seed, t), -1.0, 1.0);
    vec2 q = e / vec2(rx, ry);
    float r = length(q);
    float ring = px * 1.1 / ry;
    // the upper lid (#2168): lowered by a cut and slanted, in ry per rx (+ the inner corner down:
    // angry; - the outer corner down: sad); the mood slants it a little on its own
    float cut = 0.0;
    float slope = 0.3 * angry - 0.28 * worry;
    float under = 9.0;   // a lower lid pushed up (smug), in ry
    if (special == 15) {
        cut = 0.55; slope = 0.65;   // angry
    } else if (special == 16) {
        cut = 0.5; slope = -0.6;    // sad
    } else if (special == 8) {
        cut = 0.85; slope = -0.12; under = 0.55;   // smug
    } else if (special == 14) {
        cut = 1.0; slope = -0.22;   // half-lidded
    }
    bool lit = shine || special == 6 || special == 12 || special == 17;

    if (special == 1) {
        // crosses: knocked out
        if (max(abs(d.x), abs(d.y)) < ry * 0.85 && abs(abs(d.x) - abs(d.y)) < px * 0.75) {
            return vec4(FACE_LINE, 1.0);
        }
    } else if (special == 2) {
        if (max(abs(d.x), abs(d.y)) < ry * 1.1 && face_heart(d / (ry * 1.05))) {
            return vec4(FACE_HEART, 1.0);
        }
    } else if (special == 3) {
        // spirals: dizzy, turning
        float sr = length(d) / (ry * 1.05);
        float sa = atan(d.y, right ? -d.x : d.x) / 6.2832;
        if (sr < 1.0 && fract(sr * 2.6 - sa - t * 0.8) < 0.32) {
            return vec4(FACE_LINE, 1.0);
        }
    } else if (special == 7) {
        // squeezed shut, > <: the point towards the nose
        float w = rx * 0.8;
        float h = ry * 0.7;
        if (abs(d.x) <= w + half_px) {
            float k = clamp((w - d.x) / (2.0 * w), 0.0, 1.0);
            if (abs(abs(d.y) - h * k) <= half_px * 1.25) {
                return vec4(FACE_LINE, 1.0);
            }
        }
    } else if (special == 9) {
        // blank: a white circle, shocked (a pinpoint pupil) or furious (none)
        float rb = (rx + ry) * 0.47;
        float dl = length(d);
        if (abs(dl - rb) <= half_px * 1.1) {
            return vec4(FACE_LINE, 1.0);
        }
        if (dl < rb) {
            if (bm > -0.2 && length(d - vec2(0.0, ry * 0.05)) <= max(px * 0.62, rb * 0.2)) {
                return vec4(FACE_LINE, 1.0);
            }
            return vec4(FACE_WHITE, 1.0);
        }
    } else if (special == 10) {
        // dots: blank, puzzled
        if (length(d - vec2(0.0, ry * 0.1)) <= max(px * 0.9, ry * 0.32)) {
            return vec4(FACE_LINE, 1.0);
        }
    } else if (special == 11) {
        // flat lines: deadpan
        if (abs(d.x) < rx * 0.95 && abs(d.y - ry * 0.15) <= half_px * 1.2) {
            return vec4(FACE_LINE, 1.0);
        }
    } else if (special == 13) {
        // stars: starstruck, gold with a dark rim and a glint
        float rs = ry * 1.1;
        float a = atan(d.x, -d.y);
        float k = abs(mod(a, 1.2566) - 0.6283) / 0.6283;   // 0 at a valley, 1 at a point
        float edge = rs * mix(0.48, 1.0, k * k);
        float dl = length(d);
        if (dl <= edge) {
            if (dl > edge - px * 0.95) {
                return vec4(FACE_STAR_RIM, 1.0);
            }
            if (lit && length(d - vec2(-0.3 * rs, -0.25 * rs)) <= max(px * 0.6, rs * 0.14)) {
                return vec4(1.0);
            }
            return vec4(FACE_STAR, 1.0);
        }
    } else if (special == 4 || open < 0.16) {
        // shut: a line, arched up when happy, sagging when merely closed
        float f = 1.0 - clamp((e.x * e.x) / (rx * rx), 0.0, 1.0);
        float y = special == 4 ? ry * 0.15 - ry * 0.65 * f : ry * 0.15 + ry * 0.3 * f;
        if (abs(e.x) < rx && abs(e.y - y) <= half_px * 1.2) {
            return vec4(FACE_LINE, 1.0);
        }
        if (lashes && special != 4 && e.x < -rx * 0.75 && e.x > -rx - px * 1.2 && abs(e.y - y + px) <= half_px) {
            return vec4(FACE_LINE, 1.0);
        }
    } else {
        float ir = min(rx, ry * 0.8) * iris_k * (special == 17 ? 0.72 : 1.0);
        float side = right ? -1.0 : 1.0;   // +gaze.x is +lx for the left eye, -lx for the right
        vec2 ic = vec2(side * gaze.x * max(rx - ir * 0.8, 0.0), gaze.y * max(ry - ir, 0.0) * 0.6 + ry * 0.12);
        vec2 hl = ic + vec2(-0.38 * ir * side, -0.42 * ir);   // the catchlight, lit from the viewer's upper left
        bool sparkly = special == 6 || special == 12;
        float hr = max(px * 0.75, ir * (sparkly ? 0.32 : 0.22));
        if (shape == 9) {
            // a fursuit's eyes (#2178) have their own catchlights: the lid stops over those
            hl = vec2(-0.30 * rx * side, -0.34 * ry);
            hr = max(px * 1.2, ry * 0.25);
        } else if (shape == 10) {
            hl = vec2(0.20 * rx, -0.22 * ry);   // the pupil's shine is mirrored with its wedge, not with side
            hr = max(px * 1.0, ry * 0.15);
        }
        // #2168: what an expression lowers (its cut, squint, narrowing) stops with the lid's edge just over
        // the catchlight, the whole lid lifted so its slant stays: a lidded eye on a narrow genome is still
        // an eye, not a slit. The blink and the shape's own rest lid are not held back.
        float open_free = clamp(mix(1.0, face_blink(seed, t), idle * (1.0 - hold)) * (1.0 - sh.w), 0.0, 1.0);
        float lid = face_lid(open, open_free, cut, slope, e.x, rx, ry, hl, hr, half_px);
        float low = max(under * ry, ic.y + ir * 0.45 + half_px);   // a raised lower lid stops under the pupil
        // #2382: a toon eye whose expression lowers the lid by a real amount (not the blink, not a faint mood) draws a simple pupil
        bool lowered = shape == 10 && cut + abs(slope) + face_mood.y > 0.25;
        if (r <= 1.0) {
            if (e.y < lid - half_px) {
                // above the lid: skin
            } else if (e.y > low + half_px) {
                // below a raised lower lid: skin
            } else if (abs(e.y - lid) <= half_px * (lid > -ry * 0.9 ? 1.6 : 1.0) || (r > 1.0 - ring && e.y < ry * 0.25)
                    || (under < 2.0 && abs(e.y - low) <= half_px)) {
                return vec4(FACE_LINE, 1.0);   // the lid's edge and the upper outline
            } else if (shape == 4) {
                // a button eye: dark, its shine
                vec2 hl = vec2(-0.3 * rx, -0.35 * ry) + gaze * 0.2;
                if (lit && length(e - hl) <= px * 0.75) {
                    return vec4(1.0);
                }
                return vec4(FACE_LINE, 1.0);
            } else if (shape == 9 || shape == 10) {
                // a fursuit's huge eye (#2178): a soft dark outline all round, then
                float side = right ? -1.0 : 1.0;
                if (r > 1.0 - ring * 1.5) {
                    return vec4(FACE_LINE, 1.0);
                }
                vec2 g = vec2(side * gaze.x * 0.16 * rx, gaze.y * 0.14 * ry);
                if (shape == 9) {
                    // round and glossy: a big coloured iris (darker above), a big dark pupil, two shines
                    float ir = ry * 0.90;
                    vec2 ic = e - g;
                    float dl = length(ic);
                    if (shine && length(e - (vec2(-0.30 * rx * side, -0.34 * ry) + g * 0.5)) <= max(px * 1.2, ry * 0.25)) {
                        return vec4(1.0);
                    }
                    if (shine && length(e - (vec2(0.32 * rx * side, 0.36 * ry) + g * 0.5)) <= max(px * 0.8, ry * 0.11)) {
                        return vec4(1.0);
                    }
                    if (dl <= ir) {
                        if (dl <= ir * 0.46) {
                            return vec4(FACE_LINE, 1.0);   // the pupil
                        }
                        return vec4(iris_col * mix(0.55, 1.2, clamp(ic.y / ir * 0.5 + 0.5, 0.0, 1.0)), 1.0);
                    }
                    return vec4(mix(FACE_LINE, iris_col, 0.5), 1.0);
                }
                if (lowered) {
                    // a lowered lid: no wedge, one solid pupil, under the lid with a row of white between or, with no
                    // room, hanging from it (its black joined to the lid line), white at the sides and below
                    float pr = ry * 0.56;
                    float cx = g.x * 1.6;
                    float k = slope * ry / rx;
                    float lw = lid + max(k * (cx - 0.85 * pr - e.x), k * (cx + 0.85 * pr - e.x));   // the lid's lowest edge over the pupil
                    float fit = ry * sqrt(max(1.0 - pow((abs(cx) + 0.85 * pr) / rx, 2.0), 0.0)) - ring * 1.5 * ry - px * 0.3;
                    float room = min(min(ry * 0.76, fit), low - half_px * 2.0) - lw;
                    float gap = px * 2.2;
                    bool hang = room < 2.0 * pr + gap;
                    if (hang) {
                        pr = clamp((room + px) * 0.5, px * 1.6, pr);
                    }
                    float cy = hang ? lw - px + pr : lw + gap + pr;
                    vec2 pu = e - vec2(cx, cy);
                    if (hang) {
                        pu.y = max(pu.y, 0.0);   // straight up into the lid
                    }
                    if (length(pu / vec2(0.85, 1.0)) <= pr) {
                        float sr = max(px * 0.8, pr * 0.26);
                        vec2 sc = vec2(0.3 * pr, max(-0.3 * pr, lw + px * 1.5 + sr - cy));
                        if (shine && pr > px * 2.6 && sc.y + sr < 0.6 * pr && length(e - vec2(cx, cy) - sc) <= sr) {
                            return vec4(1.0);
                        }
                        return vec4(FACE_LINE, 1.0);
                    }
                    return vec4(FACE_WHITE, 1.0);
                }
                // pie: white, a black pupil with a wedge bitten out toward the upper outer corner, a shine
                vec2 pc = e - g * 1.6;
                if (length(pc / vec2(0.85, 1.0)) <= ry * 0.62) {
                    float a = atan(pc.y, pc.x);
                    float da = abs(mod(a + 2.356 + 3.1416, 6.2832) - 3.1416);
                    if (da > 0.55) {
                        if (shine && length(e - (vec2(0.20 * rx, -0.22 * ry) + g)) <= max(px * 1.0, ry * 0.15)) {
                            return vec4(1.0);
                        }
                        return vec4(FACE_LINE, 1.0);
                    }
                }
                return vec4(FACE_WHITE, 1.0);
            } else if (shape == 8) {
                // an alien's eye (#880): all dark, a big shine and a small one lit from the viewer's
                // upper left, moving a little with the gaze, and a crescent of the eye colour below
                // a smile pushes the lower lid up into a happy arch
                float happy = clamp(face_mouth.x, 0.0, 1.0);
                float f = 1.0 - clamp((e.x * e.x) / (rx * rx), 0.0, 1.0);
                float under_a = ry * (1.0 - 0.75 * happy) - happy * 0.45 * ry * f;
                if (e.y > under_a + half_px) {
                    return vec4(0.0);
                }
                if (happy > 0.05 && e.y > under_a - half_px) {
                    return vec4(FACE_LINE, 1.0);
                }
                vec2 g = vec2(side * gaze.x * 0.16 * rx, gaze.y * 0.14 * ry);
                if (lit && length(e - (vec2(-0.30 * rx * side, -0.28 * ry) + g)) <= max(px * 1.1, ry * 0.32)) {
                    return vec4(1.0);
                }
                if (lit && length(e - (vec2(0.34 * rx * side, 0.30 * ry) + g)) <= max(px * 0.7, ry * 0.15)) {
                    return vec4(1.0);
                }
                if (r > 0.66 && e.y > ry * 0.18) {
                    return vec4(mix(FACE_LINE, iris_col, 0.6), 1.0);
                }
                return vec4(mix(FACE_LINE, iris_col, 0.1), 1.0);
            } else {
                float dl = length(e - ic);
                bool wet = special == 12 && e.y > ry * 0.5;   // teary: a pool of tears along the lower lid
                if (dl <= ir) {
                    if (lit && length(e - hl) <= hr) {
                        return vec4(1.0);
                    }
                    if (sparkly && length(e - (ic + vec2(0.4 * ir * side, 0.42 * ir))) <= max(px * 0.55, ir * 0.16)) {
                        return vec4(1.0);   // a second, smaller glint low on the other side
                    }
                    if (wet) {
                        return vec4(mix(iris_col, FACE_TEAR, 0.55), 1.0);
                    }
                    if (ir > px * 2.2 && dl <= ir * 0.4) {
                        return vec4(iris_col * 0.3, 1.0);   // the pupil, once the iris is big enough to hold one
                    }
                    // the iris in the figure's eye colour, a shade darker round its rim
                    return vec4(iris_col * (dl > ir - px ? 0.7 : 1.0), 1.0);
                }
                if (wet) {
                    return vec4(FACE_TEAR, 1.0);
                }
                return vec4(FACE_WHITE, 1.0);
            }
        } else if (lashes && r < 1.0 + ring * 1.4 && e.x < -rx * 0.55 && e.y < -ry * 0.05 && e.y >= lid - px) {
            return vec4(FACE_LINE, 1.0);   // lashes off the outer corner
        }
    }

    // ---- brows: raised, knitted, tilted (#2168: further, worried with a frown, one up when skewed)
    int bshape = brow;
    float skew = face_extra.z * (right ? 1.0 : -1.0);
    if (bshape == 0 && shape != 8 && (abs(bm) > 0.3 || abs(face_extra.z) > 0.3)) {
        bshape = 1;   // a browless face still shows a strong mood with thin arches
    }
    if (bshape != 0 && (fx & 256) == 0) {
        float raise = max(bm, 0.0) * 1.35 - angry * 0.55 + skew * 0.8;
        float tilt = (bshape == 3 ? 0.32 : 0.0) + angry * 0.62 - worry * 0.55 - max(bm, 0.0) * (1.0 - worry) * 0.12
            - max(skew, 0.0) * 0.12;
        float bl = 1.55 * size + 0.2;
        float bx = ec.x + 0.15;
        float db = lx - bx;
        if (abs(db) < bl) {
            float curve = bshape == 1 ? -0.5 * (1.0 - (db / bl) * (db / bl)) : 0.0;
            float by = ec.y - ry - 1.0 - brow_h - raise + curve + tilt * db;
            // a strong mood thickens the brows a pixel, so it reads from further off
            float bw = (brow == 0 ? 1.0 : brow_w) + (angry > 0.55 || worry > 0.55 ? 1.0 : 0.0);
            float half_w = min(bw, 2.0) * px * 0.5 + 0.001;
            if (p.y >= by - half_w && p.y < by + half_w) {
                return vec4(FACE_LINE, 1.0);
            }
        }
    }

    // ---- eyeshadow (#2556): a band over and round the eye, in the eye's own tilted frame, so a lid that
    // shuts (blink, a squint) carries it; a wing runs out to the temple. Under the brows, over the bare lid.
    if (shadow != 0 && lx < 7.0) {
        // the band: an ellipse over the eye, its top a little under the brow, its inner end short of the nose bridge
        float hv = shadow == 2 ? 1.3 : 1.15;
        float cv = shadow == 2 ? 0.3 : 0.2;
        vec2 sq = vec2(e.x / (rx * (shadow == 2 ? 1.6 : 1.4)), (e.y + ry * cv) / (ry * hv));
        float sd = length(sq);
        bool lit_shadow = false;
        if (e.y < ry * 0.3 && sd < 1.0) {
            // the edge of a smoky band is dithered, a heavy one is solid
            lit_shadow = shadow == 2 || sd < 0.8 || mod(cell.x + cell.y, 2.0) < 0.5;
        }
        if (shadow == 2 && !lit_shadow) {
            // the wing: a tapering stroke from over the eye's outer half up and out to the brow's end
            vec2 a0 = vec2(-rx * 0.3, -ry * 0.2);
            vec2 b0 = vec2(-rx - 1.6, -ry * 1.55);
            vec2 ab = b0 - a0;
            float tt = clamp(dot(e - a0, ab) / dot(ab, ab), 0.0, 1.0);
            lit_shadow = length(e - a0 - ab * tt) < mix(1.7, 0.5, tt) + px * 0.25;
        }
        if (lit_shadow) {
            return vec4(shadow_col, 1.0);
        }
    }

    // ---- mouth: bent by the smile, opened by the jaw, widened or pursed
    vec4 ms = FACE_MOUTHS[mouth];
    float smile = clamp(face_mouth.x + ms.x, -1.0, 1.0);
    float jaw = clamp(face_mouth.y + ms.y, 0.0, 1.0);
    float wide = face_mouth.z;
    float dx = p.x - 8.0;
    vec3 lip = (mouth == 0 || mouth == 6) ? FACE_LINE : FACE_MOUTH;
    float lipw = 0.0;   // #2556: lipstick paints the lips a pixel thicker, in its colour
    if (lipstick != 0) {
        lip = FACE_LIPSTICK[lipstick];
        lipw = px * 0.8;
    }
    // #1153: a small jaw must already show an opening. The old linear jaw * 3.05 kept a held note
    // (jaw ~0.34) under a pixel and drew the lips as a line; the curve below is the same at jaw 1
    // and a third more open at 0.34, so singing reads at every face grid.
    float ja = pow(jaw, 0.75);
    int kind = int(round(face_extra.x));
    if (kind != 0) {
        // #2168: a drawn mouth from the anime sheet, dark-lined so it reads from a few metres
        vec4 m = face_kind_mouth(kind, p, dx, mouth_y, clamp(mouth_w * 1.25, 2.1, 3.0), ja, face_mouth.x, wide, px, half_px, cell);
        if (m.a > 0.5) {
            return (lipstick != 0 && m.rgb == FACE_LINE) ? vec4(lip, 1.0) : m;   // the lips' rim in lipstick
        }
    } else if (mouth == 4) {
        // an "oh": a ring, wider as the jaw drops
        vec2 o = vec2(dx, p.y - mouth_y - 0.3);
        float rr = (0.55 + 1.1 * ja) * (1.0 + 0.25 * wide);
        float dl = length(o / vec2(1.0, 1.0 + 0.4 * ja));
        if (abs(dl - rr) <= half_px + lipw) {
            return vec4(lip, 1.0);
        }
        if (dl < rr) {
            return vec4(FACE_INSIDE, 1.0);
        }
    } else {
        float w = mouth_w * ms.z * (1.0 + 0.35 * wide) * (1.0 - 0.25 * max(-wide, 0.0));
        if (abs(dx) <= w) {
            float f = 1.0 - (dx / w) * (dx / w);
            float yc = mouth_y + smile * 0.9 * (f - 0.5);
            if (mouth == 2) {
                yc = mouth_y + 0.55 * sin(abs(dx) / w * 3.1416) - 0.1;   // a cat's ω
            } else if (mouth == 5) {
                yc -= 0.6 * smile * dx / w;   // a smirk: one corner up
            }
            float ap = 3.05 * ja;
            float top = yc - ap * 0.15 * f;
            float bottom = yc + ap * 0.85 * f * (1.0 - 0.3 * max(-wide, 0.0));
            if (bottom - top > px) {
                if (abs(p.y - top) <= half_px + lipw || abs(p.y - bottom) <= half_px + lipw) {
                    return vec4(lip, 1.0);
                }
                if (p.y > top && p.y < bottom) {
                    if (ms.w > 0.5 && p.y < top + 0.75) {
                        return vec4(FACE_WHITE, 1.0);   // teeth
                    }
                    if (jaw > 0.35 && p.y > bottom - 0.9 && abs(dx) < w * 0.6) {
                        return vec4(FACE_TONGUE, 1.0);
                    }
                    return vec4(FACE_INSIDE, 1.0);
                }
            } else if (abs(p.y - yc) <= half_px + lipw) {
                return vec4(lip, 1.0);
            }
        }
    }

    if (p.y >= 16.0) {
        return vec4(0.0);   // under the old band: the mouth only
    }

    // ---- nose
    if (nose == 1 && abs(p.x - 8.0) < px && abs(p.y - 10.2) <= half_px) {
        return vec4(FACE_NOSE, 1.0);
    } else if (nose == 2 && ((p.x >= 8.0 && p.x < 8.0 + px && p.y > 8.8 && p.y < 10.5)
            || (p.x >= 8.0 - px && p.x < 8.0 + px && abs(p.y - 10.4) <= half_px))) {
        return vec4(FACE_NOSE, 1.0);
    } else if (nose == 3 && abs(abs(p.x - 8.0) - px * 1.5) < half_px && abs(p.y - 10.3) <= half_px) {
        return vec4(FACE_NOSE, 1.0);
    }

    // ---- marks (#2168): tears, sweat, the anger vein
    if ((fx & 8) != 0) {
        // streams from both eyes, widening as they run down the cheeks
        float y0 = ec.y + ry * 0.5;
        if (p.y > y0) {
            float run = p.y - y0;
            float cx = ec.x - 0.15 * run;
            float hw = 0.6 + 0.16 * run;
            float sd = abs(lx - cx);
            if (sd <= hw) {
                if (sd > hw - px) {
                    return vec4(FACE_TEAR_RIM, 1.0);
                }
                return vec4(lx - cx < -hw * 0.2 && lx - cx > -hw * 0.2 - px * 1.05 ? vec3(1.0) : FACE_TEAR, 1.0);
            }
        }
    }
    if ((fx & 4) != 0) {
        vec4 drop = face_drop(p - vec2(8.0 - spacing - rx * 0.55, ec.y + ry + 1.0), 0.75, px);
        if (drop.a > 0.5) {
            return drop;
        }
    }
    if ((fx & 2) != 0) {
        vec4 drop = face_drop(p - vec2(8.0 + spacing + rx * 0.55 + 0.9, ec.y - ry - 0.6), 0.85, px);
        if (drop.a > 0.5) {
            return drop;
        }
    }
    if ((fx & 16) != 0) {
        // the anger vein: four brackets round a gap, on the viewer's right of the forehead
        vec2 vc = vec2(8.0 + spacing + 1.2, max(ec.y - ry - 3.8, 1.7));
        vec2 v = abs(p - vc);
        float a = max(0.45, px);
        float b = a + max(1.0, px * 2.0);
        if ((abs(v.x - a) <= half_px && v.y >= a - half_px && v.y <= b) || (abs(v.y - a) <= half_px && v.x >= a - half_px && v.x <= b)) {
            return vec4(FACE_VEIN, 1.0);
        }
    }

    // ---- cheeks: a hatched blush band (#2168), blush (dithered when light), freckles, stubble
    if ((fx & 1) != 0) {
        vec2 bc = vec2(p.x - 8.0, p.y - (ec.y + ry + 0.75));
        float reach = spacing + rx + 0.4;
        if (abs(bc.y) < 0.95 && abs(bc.x) < reach - max(abs(bc.y) - 0.3, 0.0) * 1.2) {
            return vec4(mod(cell.x + cell.y, 3.0) < 0.5 ? FACE_BLUSH_HATCH : FACE_BLUSH, 1.0);
        }
    }
    float flush = (blush ? 0.55 : 0.0) + face_mood.x;
    if (flush > 0.01) {
        vec2 bc = vec2(lx - ec.x + 0.3, p.y - (ec.y + ry + 1.1));
        if (length(bc / vec2(1.5, 0.6)) < 1.0 && (flush > 0.75 || mod(cell.x + cell.y, 2.0) < 0.5)) {
            return vec4(FACE_BLUSH, 1.0);
        }
    }
    if (freckles && abs(lx - ec.x) < 1.6 && p.y > ec.y + ry + 0.4 && p.y < ec.y + ry + 2.2
            && face_hash2(cell) < 0.16) {
        return vec4(FACE_FRECKLE, 1.0);
    }
    if (stubble && p.y > mouth_y - 1.1 && lx > 2.6 && mod(cell.x + cell.y, 2.0) < 0.5 && face_hash2(cell) > 0.55) {
        return vec4(FACE_STUBBLE, 1.0);
    }

    // ---- tints over the bare skin (#2168): gloom lines down the forehead, cold, sick
    if ((fx & 32) != 0 && lx > 2.6 && p.y > 0.6 && mod(cell.x, 2.0) < 0.5
            && p.y < ec.y - ry * 0.4 + 1.2 * face_hash(cell.x * 1.37)) {
        return vec4(FACE_GLOOM, 1.0);
    }
    if ((fx & (128 | 64)) != 0 && lx > 2.6 && p.y > 0.6 && mod(cell.x, 2.0) < 0.5
            && p.y < ec.y - ry * 0.2 + 1.2 * face_hash(cell.x * 2.11)) {
        return vec4((fx & 128) != 0 ? FACE_SICK : FACE_COLD, 1.0);   // the face gone green, or blue with cold
    }
    return vec4(0.0);
}

// The realistic styles' people (#309, docs/notes/avatar/realistic-people.md): what each vertex of Avatar.Real.RealBody's figure is
// (CUSTOM1.w = -kind, Avatar.Real.RealKind), moved and coloured. Included by shaders/body/avatar.gdshaderinc under STYLE_REAL only, after
// face.gdshaderinc: the same face uniforms (Avatar.Face.FaceState) move this face's lids, brows and mouth. The textures are
// Avatar.Real.RealPeople's, all from assets/realistic/people/people.bin.
#ifndef COMMON_REAL_PERSON
#define COMMON_REAL_PERSON

const int RP_CLOTH = 10;
const int RP_FACE = 11;
const int RP_SKIN = 12;
const int RP_EYE = 13;
const int RP_MOUTH = 14;
const int RP_BROW = 15;
const int RP_HAIR = 16;
const int RP_SHOE = 17;
const int RP_SHELL = 18;

uniform sampler2DArray real_faces : source_color, filter_linear_mipmap, repeat_disable;   // a woman's and a man's: pale, dark, asian, the same in middle age
uniform vec3 real_face_mean[12];                                                            // each one's cheeks, linear
uniform sampler2DArray real_hair : filter_linear_mipmap, repeat_disable;                  // r light and dark, a cover
uniform sampler2DArray real_brows : filter_linear_mipmap, repeat_disable;                 // r how thick they grow: four of a woman's, four of a man's
uniform sampler2D real_lash : filter_linear_mipmap, repeat_disable;
uniform sampler2D real_moves : filter_nearest, repeat_disable;                            // a column a vertex, a row a move (RealBody.Morphs)

varying flat int v_real;
varying vec3 v_mark;

// the brows' part of the face's picture (build_people.py's BROW_BOX)
const vec4 RP_BROWS = vec4(0.492, 0.405, 0.556, 0.617);

float rp_seed(vec2 code) {
    return float((int(round(code.y)) >> 4) & 255) / 255.0 + face_mood.w;
}

// Avatar.Real.RealBody.FaceCode: 0 in the twenties, 1 past seventy
float rp_age(vec2 code) {
    return float((int(round(code.y)) >> 13) & 7) / 7.0;
}

vec3 rp_hair(vec2 code) {
    int c = int(round(code.x));
    vec3 h = vec3(float((c >> 16) & 255), float((c >> 8) & 255), float(c & 255)) / 255.0;
    return h * h;
}

// Avatar.Real.RealMesh.Tangent
vec3 rp_tangent(vec3 n) {
    vec3 u = abs(n.y) < 0.9 ? vec3(0.0, 1.0, 0.0) : vec3(0.0, 0.0, 1.0);
    return normalize(u - n * dot(n, u));
}

// A face's vertex moved by the lids, the brows and the mouth: the offsets are the resting head's, turned with the surface.
vec3 rp_moved(vec3 vertex, vec3 normal, vec3 tangent, vec4 mark, vec2 code) {
    int col = int(mark.x + 0.5);
    if (col <= 0) {
        return vertex;
    }
    float seed = rp_seed(code);
    int special = int(face_mood.z + 0.5);
    float lid = mix(1.0, face_blink(seed, TIME), face_idle) * (1.0 - 0.45 * face_mood.y);
    // happy, a tight squeeze, flat: shut; half-lidded, smug, angry, sad: lowered; a wink: the viewer's left one
    float cut = special == 4 || special == 7 || special == 11 ? 1.0 : special == 14 || special == 8 ? 0.45 : special == 15 || special == 16 ? 0.25 : 0.0;
    // a lid at rest covers the top of the iris, more of it with the years: an eye wholly open stares
    lid *= 0.94 - 0.06 * fract(seed * 3.1) - 0.08 * rp_age(code);
    float right = 1.0 - clamp(face_eyes.y * lid * (1.0 - cut), 0.0, 1.0);
    float left = 1.0 - clamp(face_eyes.x * lid * (1.0 - (special == 5 ? 1.0 : cut)), 0.0, 1.0);
    float smile = face_mouth.x;
    float jaw = face_mouth.y;
    float wide = face_mouth.z;
    float brow = face_mouth.w;
    // the drawn mouths (Avatar.Face.FaceMouth) as what a mouth can do
    int kind = int(round(face_extra.x));
    if (kind == 1 || kind == 9) { smile = max(smile, 0.9); jaw = max(jaw, kind == 1 ? 0.45 : 0.12); wide = max(wide, 0.4); }
    else if (kind == 2 || kind == 17) { smile = min(smile, -0.5); jaw = max(jaw, 0.2); wide = max(wide, 0.6); }
    else if (kind == 3 || kind == 12 || kind == 15) { smile = min(smile, -0.4); jaw = max(jaw, 0.9); }
    else if (kind == 5 || kind == 8 || kind == 14 || kind == 16) { jaw = max(jaw, kind == 14 ? 0.35 : 0.7); wide = min(wide, -0.5); }
    else if (kind == 6) { wide = min(wide, -0.8); }
    else if (kind == 7) { jaw = max(jaw, 0.3); smile = max(smile, 0.3); }
    else if (kind == 11 || kind == 13) { smile = max(smile, 0.5); }
    float w[9];
    w[0] = right;   // the figure's left eye is the viewer's right one
    w[1] = left;
    // (lips at rest are pressed together a little)
    w[2] = clamp(jaw, 0.0, 1.0) - 0.036 * (1.0 - smoothstep(0.0, 0.08, jaw));
    // everybody's resting mouth is a little different
    w[3] = clamp(smile + (kind == 0 && smile > -0.05 ? 0.06 + 0.20 * fract(seed * 7.3) : 0.0), 0.0, 1.0);
    w[4] = clamp(-smile, 0.0, 1.0);
    wide += 0.3 * (fract(seed * 13.7) - 0.5);
    // (never drawn down at rest: that is anger)
    brow += 0.04 + 0.26 * fract(seed * 5.9);
    w[5] = clamp(wide, 0.0, 1.0);
    w[6] = clamp(-wide, 0.0, 1.0);
    w[7] = clamp(brow, 0.0, 1.0);
    w[8] = clamp(-brow, 0.0, 1.0);
    vec3 o = vec3(0.0);
    for (int i = 0; i < 9; i++) {
        if (abs(w[i]) > 0.002) {
            o += texelFetch(real_moves, ivec2(col, i), 0).xyz * w[i];
        }
    }
    float high = floor(mark.y / 4096.0);
    vec2 flat_n = vec2(high, mark.y - high * 4096.0) / 4095.0 * 2.0 - 1.0;
    vec3 n = vec3(flat_n, 1.0 - abs(flat_n.x) - abs(flat_n.y));
    if (n.z < 0.0) {
        n.xy = (1.0 - abs(n.yx)) * vec2(n.x < 0.0 ? -1.0 : 1.0, n.y < 0.0 ? -1.0 : 1.0);
    }
    n = normalize(n);
    vec3 t = rp_tangent(n);
    return vertex + tangent * dot(o, t) + cross(normal, tangent) * dot(o, cross(n, t)) + normal * dot(o, n);
}

float rp_hash(vec3 p) {
    p = fract(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return fract((p.x + p.y) * p.z);
}

float rp_noise(vec3 p) {
    vec3 i = floor(p);
    vec3 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(mix(rp_hash(i), rp_hash(i + vec3(1, 0, 0)), f.x), mix(rp_hash(i + vec3(0, 1, 0)), rp_hash(i + vec3(1, 1, 0)), f.x), f.y),
               mix(mix(rp_hash(i + vec3(0, 0, 1)), rp_hash(i + vec3(1, 0, 1)), f.x), mix(rp_hash(i + vec3(0, 1, 1)), rp_hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

// A cloth's folds as a height in metres: soft hanging ones, and creases across the elbow and the knee (p at rest, the figure upright).
float rp_folds(vec3 p, float loose, float part) {
    float hang = rp_noise(vec3(p.x * 26.0, p.y * 5.0, p.z * 26.0) + 3.7) - 0.5;
    float drift = rp_noise(p * vec3(11.0, 15.0, 11.0) + 9.1) - 0.5;
    float h = (hang * 0.0115 + drift * 0.0100) * clamp(loose, 0.0, 1.6);
    if (part > 0.5) {
        float joint = part > 1.5 ? 0.50 : 1.175;
        float reach = part > 1.5 ? 0.13 : 0.10;
        float near = exp(-pow((p.y - joint) / reach, 2.0));
        float across = rp_noise(vec3(p.x * 13.0, p.y * 62.0 + p.z * 14.0, p.z * 13.0)) - 0.5;
        h += across * 0.0090 * near * clamp(loose + 0.35, 0.0, 1.3);
    } else {
        // the trunk's: gathered over the waist, where it bends
        float near = exp(-pow((p.y - 1.05) / 0.085, 2.0));
        h += (rp_noise(vec3(p.x * 9.0 + p.y * 12.0, p.y * 44.0, p.z * 9.0)) - 0.5) * 0.0080 * near * clamp(loose + 0.2, 0.0, 1.3);
    }
    return h;
}

// a bump of height h (metres) on the view-space normal n at view-space p
vec3 rp_bump(vec3 p, vec3 n, float h) {
    vec3 dx = dFdx(p);
    vec3 dy = dFdy(p);
    vec3 r1 = cross(dy, n);
    vec3 r2 = cross(n, dx);
    float det = dot(dx, r1);
    vec3 g = sign(det) * (dFdx(h) * r1 + dFdy(h) * r2);
    return normalize(abs(det) * n - g);
}

// the same from the height's own steps to the next pixel right and down: smooth, where dFdx of a height is one step for four pixels
vec3 rp_bump_by(vec3 p, vec3 n, vec2 dh) {
    vec3 dx = dFdx(p);
    vec3 dy = dFdy(p);
    vec3 r1 = cross(dy, n);
    vec3 r2 = cross(n, dx);
    float det = dot(dx, r1);
    return normalize(abs(det) * n - sign(det) * (dh.x * r1 + dh.y * r2));
}

// Skin tones are picked bright, for the drawn styles: real pale skin gives back about half the light, and less of its blue
vec3 rp_flesh(vec3 c) {
    return c * mix(vec3(1.0), vec3(0.70, 0.62, 0.57), smoothstep(0.08, 0.62, dot(c, vec3(0.2126, 0.7152, 0.0722))));
}

struct RpSurface {
    vec3 albedo;
    vec3 normal;
    vec3 light;       // what comes through, red
    float rough;
    float spec;
    float rim;
    float sss;        // how far light spreads inside (Forward+)
    bool gone;
};

float rp_spot(vec2 uv, vec2 at, vec2 size) {
    vec2 d = (vec2(uv.x, 0.512 + abs(uv.y - 0.512)) - at) / size;
    return exp(-dot(d, d));
}

// a line of this half width (metres) where d is 0, fading as it gets thinner than a pixel
float rp_line(float d, float wide) {
    float px = max(fwidth(d), 1e-6);
    return (1.0 - smoothstep(wide, wide + px, abs(d))) * clamp(wide * 2.0 / px, 0.0, 1.0);
}

float aa_near(vec3 view_pos) {
    return clamp(1.5 - length(view_pos), 0.0, 1.0);
}

RpSurface rp_surface(int kind, vec3 mark, vec3 base, vec3 view_pos, vec3 normal, vec2 uv, vec2 code, vec3 rest) {
    RpSurface s;
    s.albedo = base;
    s.normal = normal;
    s.light = vec3(0.0);
    s.rough = 0.9;
    s.spec = 0.25;
    s.rim = 0.0;
    s.sss = 0.0;
    s.gone = false;
    if (kind == RP_CLOTH) {
        float dist = length(view_pos);
        float seen = clamp(1.5 - dist / 14.0, 0.0, 1.0);
        vec3 rx = dFdx(rest);
        vec3 ry = dFdy(rest);
        // dyed cloth is never as bright or as pure as a colour picked on a screen
        base = mix(vec3(dot(base, vec3(0.2126, 0.7152, 0.0722))), base, 0.88) * 0.80;
        float folds = 0.0;
        vec2 step_h = vec2(0.0);
        if (seen > 0.0) {
            folds = rp_folds(rest, mark.y, mark.z) * seen;
            if (dist < 9.0) {
                step_h = vec2(rp_folds(rest + rx, mark.y, mark.z), rp_folds(rest + ry, mark.y, mark.z)) * seen - folds;
            }
        }
        float h = dist < 9.0 ? 0.0 : folds;
        // the hem: a doubled edge and its seam, two centimetres up
        float fine = clamp(1.5 - fwidth(mark.x) * 260.0, 0.0, 1.0) * step(0.05, mark.y);
        float seam = 1.0 - smoothstep(0.0008, 0.0022, abs(mark.x - 0.019));
        h += fine * (smoothstep(0.022, 0.019, mark.x) * 0.0010 - seam * 0.0012);
        step_h += vec2(dFdx(h), dFdy(h));
        s.normal = rp_bump_by(view_pos, normal, step_h);
        // the weave: gone at three pixels a thread, before it could flicker
        vec3 q = rest * 420.0;
        float weave = clamp(1.6 - length(fwidth(q)) * 5.0, 0.0, 1.0);
        s.albedo = base * (1.0 + weave * 0.10 * sin((rest.x + rest.z) * 2600.0) * sin(q.y * 6.2)) * (1.0 - fine * seam * 0.25);
        // less light reaches the bottom of a fold
        s.albedo *= 1.0 + clamp(folds * 26.0, -0.24, 0.10);
        if (dist < 21.0) {
            // worn cloth is never one colour, and its yarn never one thickness: slubs, gone before they are a pixel
            float yarn = clamp(1.7 - length(max(abs(rx), abs(ry))) * 260.0, 0.0, 1.0);
            s.albedo *= 0.92 + 0.16 * rp_noise(rest * 21.0);
            s.albedo *= yarn > 0.0 ? 1.0 + yarn * 0.22 * (rp_noise(rest * vec3(210.0, 90.0, 210.0)) - 0.5) : 1.0;
        }
        s.rough = 0.86;
        s.spec = 0.2;
        s.rim = 0.14;
    } else if (kind == RP_FACE || kind == RP_SKIN) {
        base = rp_flesh(base);
        s.albedo = base;
        if (kind == RP_FACE) {
            int layer = clamp(int(floor((uv.x + 0.5) / 2.0)), 0, 11);
            vec2 at = vec2(uv.x - 2.0 * float(layer), uv.y);
            vec3 mean = max(real_face_mean[layer], vec3(0.01));
            vec3 pic = clamp(texture(real_faces, vec3(at, float(layer))).rgb / mean, 0.0, 1.9);
            // a lowered lid was folded away at rest, and its normal with it: there the surface itself says where it faces
            vec3 facing = normalize(cross(dFdx(view_pos), dFdy(view_pos)));
            float lids = smoothstep(0.30, 0.65, rp_spot(at, vec2(0.545, 0.567), vec2(0.030, 0.046)));
            if (lids > 0.0) {
                facing *= dot(facing, view_pos) > 0.0 ? -1.0 : 1.0;
                normal = normalize(mix(normal, facing, 0.85 * lids * (1.0 - smoothstep(0.35, 0.80, dot(normal, facing)))));
                s.normal = normal;
                // and what the picture paints dark on it (lashes, the slit) would be a hole
                pic = mix(pic, max(pic, vec3(0.80, 0.73, 0.71)), lids);
            }
            int hi = int(round(code.y));
            float seed = rp_seed(code);
            float age = rp_age(code);
            float dist = length(view_pos);
            float pale = smoothstep(0.06, 0.40, dot(base, vec3(0.2126, 0.7152, 0.0722)));
            // the picture is the face's: down the neck and round the back it gives way to the figure's own skin
            float share = smoothstep(1.575, 1.615, rest.y) * smoothstep(-0.015, 0.035, -rest.z);
            float ears = rp_spot(at, vec2(0.600, 0.715), vec2(0.075, 0.050));
            float lips = rp_spot(at, vec2(0.787, 0.512), vec2(0.040, 0.036));
            float lip = smoothstep(0.42, 0.72, lips);
            float nose = rp_spot(at, vec2(0.692, 0.512), vec2(0.030, 0.030));
            float cheeks = rp_spot(at, vec2(0.660, 0.620), vec2(0.050, 0.046));
            float brow_bone = rp_spot(at, vec2(0.470, 0.512), vec2(0.050, 0.120));
            s.albedo = base * mix(vec3(1.0), mix(pic, vec3(1.0), 0.30 * lip), max(share, 0.8 * ears));
            // the blood under it: the nose, the cheeks, the ears and the chin are redder than the forehead, in everyone by another amount
            float ruddy = clamp(0.75 * cheeks + 0.9 * nose + 0.9 * ears + 0.35 * rp_spot(at, vec2(0.865, 0.512), vec2(0.035, 0.045)), 0.0, 1.0)
                * mix(0.45, 1.0, fract(seed * 11.3)) * (1.0 - lip);
            s.albedo *= mix(vec3(1.0), mix(vec3(1.02, 0.90, 0.88), vec3(1.07, 0.76, 0.72), pale), ruddy);
            // skin is never one tone: patches a finger wide, and finer ones
            if (dist < 7.0) {
                float broad = rp_noise(rest * 55.0) - 0.5;
                float fine = dist < 3.0 ? rp_noise(rest * 260.0) - 0.5 : 0.0;
                s.albedo *= 1.0 + vec3(0.02, 0.14, 0.13) * broad * mix(0.5, 1.0, pale) + 0.10 * fine;
            }
            float blush = clamp(face_mood.x + float((int(round(face_extra.y)) & 1)), 0.0, 1.0);
            s.albedo = mix(s.albedo, s.albedo * vec3(1.25, 0.62, 0.60), blush * 0.75 * rp_spot(at, vec2(0.655, 0.615), vec2(0.055, 0.040)));
            // thin skin under the eye, darker with the years
            s.albedo *= mix(vec3(1.0), vec3(0.80, 0.70, 0.74), (0.30 + 0.45 * age) * share * rp_spot(at, vec2(0.592, 0.565), vec2(0.016, 0.034)));
            int stick = (hi >> 21) & 3;
            if (stick > 0) {
                vec3 col = stick == 1 ? vec3(0.055, 0.008, 0.020) : stick == 2 ? vec3(0.42, 0.018, 0.022) : vec3(0.36, 0.045, 0.110);
                s.albedo = mix(s.albedo, col, lip * share);
            }
            int shadow = (hi >> 17) & 3;
            if (shadow > 0) {
                s.albedo = mix(s.albedo, FACE_SHADOW[(hi >> 19) & 3], 0.6 * share * rp_spot(at, vec2(0.545, 0.567), vec2(0.022, 0.034)));
            }
            if ((hi & 1) == 1 && dist < 9.0) {
                vec3 q = vec3(at * vec2(230.0, 460.0), 3.0);
                float f = smoothstep(0.74, 0.88, rp_noise(q) * 0.72 + rp_noise(q * 0.31) * 0.36);
                s.albedo = mix(s.albedo, s.albedo * vec3(0.70, 0.50, 0.40), f * share * rp_spot(at, vec2(0.63, 0.575), vec2(0.055, 0.075)));
            }
            if (age > 0.4 && dist < 9.0) {
                // the sun's own spots, of fifty years and more
                float f = smoothstep(0.66, 1.0, rp_noise(vec3(at * vec2(75.0, 150.0), seed * 40.0)));
                s.albedo *= mix(vec3(1.0), vec3(0.74, 0.62, 0.52), f * (age - 0.3) * (1.0 - lip) * share);
            }
            vec3 hair = rp_hair(code);
            float grain = dist < 4.0 ? rp_noise(vec3(at * vec2(330.0, 640.0), 1.0)) : 0.5;
            if (((hi >> 1) & 1) == 1) {
                // a few days' beard: the jaw, the chin, over the lip and down to the neck
                float jaw = smoothstep(0.70, 0.79, at.x + 0.35 * max(abs(at.y - 0.512) - 0.11, 0.0)) * (1.0 - smoothstep(0.30, 0.60, lips)) * smoothstep(0.24, 0.17, abs(at.y - 0.512))
                    * (1.0 - smoothstep(0.93, 1.0, at.x));
                s.albedo = mix(s.albedo, mix(s.albedo * vec3(0.62, 0.62, 0.66), hair * 0.55, 0.35), jaw * smoothstep(-0.15, 0.85, grain) * 0.72);
            }
            // the hair's edge: it thins out into the skin strand by strand
            float roots = clamp(mark.z, 0.0, 1.0) * (1.0 - smoothstep(0.05, 0.35, ears));
            if (roots > 0.01) {
                float strand = dist < 6.0 ? rp_noise(vec3(rest.x * 1500.0, rest.y * 210.0, rest.z * 700.0)) - 0.5 : 0.0;
                s.albedo = mix(s.albedo, hair * 0.5, 0.92 * smoothstep(0.10, 0.80, roots + strand * 0.75 * smoothstep(0.0, 0.25, roots)));
            }
            // the brows, in the hair's colour but never as pale or as bright as a dyed or a fair head's
            vec2 bv = (at - RP_BROWS.xy) / (RP_BROWS.zw - RP_BROWS.xy);
            // (their inner ends a few millimetres up: drawn as they are, half of them frown)
            bv.x += 0.24 * smoothstep(0.10, 0.02, abs(at.y - 0.512));
            if (bv.x > 0.0 && bv.x < 1.0 && bv.y > 0.0 && bv.y < 1.0 && (int(round(face_extra.y)) & 256) == 0) {
                float thick = texture(real_brows, vec3(bv, float(((hi >> 2) & 3) + 4 * ((hi >> 12) & 1)))).r;
                float fair = smoothstep(0.03, 0.30, dot(hair, vec3(0.2126, 0.7152, 0.0722)));
                vec3 ink = mix(hair * 0.55, mix(vec3(0.040, 0.024, 0.014), hair, 0.22), fair);
                s.albedo = mix(s.albedo, min(ink, s.albedo * 0.8), clamp(pow(thick, 0.55) * 1.35 * (1.0 - 0.15 * age), 0.0, 0.94));
            }
            // the turned-in edge of the lips is lip as well, never the pale skin the picture has there
            s.albedo = mix(s.albedo, min(s.albedo, base * mix(vec3(0.86, 0.66, 0.66), vec3(0.88, 0.50, 0.47), pale)), smoothstep(0.45, 0.75, lips));
            // oil on the forehead and the nose, dry cheeks, wet lips
            s.rough = 0.54 - 0.12 * nose - 0.07 * brow_bone - 0.16 * lip + 0.06 * age;
            if (dist < 3.5) {
                // what the picture paints darker lies deeper: creases, the lips' lines, wrinkles. Then the pores
                float near = clamp(1.6 - dist / 2.2, 0.0, 1.0);
                vec2 ux = dFdx(uv);
                vec2 uy = dFdy(uv);
                const vec3 GREY = vec3(0.3, 0.5, 0.2);
                float h = dot(pic, GREY);
                vec2 dh = vec2(dot(texture(real_faces, vec3(at + ux, float(layer))).rgb / mean, GREY), dot(texture(real_faces, vec3(at + uy, float(layer))).rgb / mean, GREY)) - h;
                // (not across the picture's own hair, brows and eyes)
                dh = clamp(dh, vec2(-0.12), vec2(0.12)) * (0.00045 + 0.0009 * age) * share * (1.0 - roots) * smoothstep(0.03, 0.01, length(ux) + length(uy));
                if (dist < 1.6) {
                    vec2 k = vec2(520.0, 1000.0);
                    float fade = clamp(1.6 - length(fwidth(at * k)) * 1.6, 0.0, 1.0) * near;
                    if (fade > 0.0) {
                        float pore = rp_noise(vec3(at * k, 5.0));
                        dh += (vec2(rp_noise(vec3((at + ux) * k, 5.0)), rp_noise(vec3((at + uy) * k, 5.0))) - pore) * 0.00007 * fade * (1.0 - 0.6 * lip);
                        s.rough += (pore - 0.5) * 0.12 * fade;
                    }
                }
                s.normal = rp_bump_by(view_pos, normal, dh * near);
            }
            s.spec = 0.36 + 0.10 * lip;
        } else {
            s.rough = 0.55;
            s.spec = 0.36;
            if (length(view_pos) < 7.0) {
                s.albedo *= 1.0 + vec3(0.02, 0.12, 0.11) * (rp_noise(rest * 55.0) - 0.5);
            }
        }
        // the blood under it shows where the light ends
        s.light = base * vec3(0.090, 0.038, 0.024);
        s.sss = 0.25;
        if (kind == RP_FACE && mark.z < -0.02) {
            // the mouth's lining (RealBody.Skin): dark and matt, no sky in it
            float deep = smoothstep(0.02, 0.30, -mark.z);
            s.albedo = mix(s.albedo, vec3(0.11, 0.028, 0.025), deep);
            s.light *= 1.0 - deep;
            s.rough = mix(s.rough, 0.9, deep);
            s.spec *= 1.0 - deep;
        }
    } else if (kind == RP_EYE) {
        vec3 d = normalize(mark);
        float seed = rp_seed(code);
        vec2 gaze = clamp(face_eyes.zw + face_idle * face_glance(seed, TIME), -1.0, 1.0);
        // the viewer's right is the figure's left: -x of the mesh, which faces -z
        vec3 to = normalize(vec3(-gaze.x * 0.42, -gaze.y * 0.30, -1.0));
        float a = acos(clamp(dot(d, to), -1.0, 1.0));
        vec3 white = mix(vec3(0.31, 0.283, 0.262), vec3(0.26, 0.155, 0.13), smoothstep(0.55, 0.95, abs(d.x)) * 0.6);
        float vein = aa_near(view_pos) * smoothstep(0.56, 0.90, abs(d.x)) * smoothstep(0.66, 0.78, rp_noise(vec3(d.x * 7.0, d.y * 38.0, seed * 30.0)));
        white *= mix(vec3(1.0), vec3(0.92, 0.62, 0.58), vein * 0.6);
        float ang = atan(dot(d, vec3(0.0, 1.0, 0.0)) - to.y, d.x - to.x);
        // spokes from the pupil's frill to the dark rim, broad ones and thin ones
        float fibre = 0.55 + 0.55 * rp_noise(vec3(ang * 7.0, a * 9.0, 2.0)) + 0.45 * rp_noise(vec3(ang * 21.0, a * 4.0, 7.0)) + 0.25 * smoothstep(0.30, 0.24, a);
        // (a dark iris still shows a little brown round its pupil)
        // (in photographs an iris is a greyed, deep colour: the picked one as it is glows like a lamp)
        vec3 hue = mix(vec3(dot(base, vec3(0.2126, 0.7152, 0.0722))), base, 0.62);
        vec3 iris = (hue * 0.95 + vec3(0.018, 0.012, 0.008)) * fibre * mix(1.35, 0.85, smoothstep(0.22, 0.50, a));
        iris *= 1.0 - 0.72 * smoothstep(0.40, 0.50, a);
        float aa = max(fwidth(a), 0.01);
        // a few pixels of eye: one of them must not be all white, or all highlight
        float small = smoothstep(0.12, 0.45, aa);
        s.albedo = mix(iris, white, smoothstep(0.50 - aa, 0.50 + aa, a));
        s.albedo = mix(vec3(0.004), s.albedo, smoothstep(0.165 - aa, 0.165 + aa, a));
        // the upper lid's shade on the ball
        s.albedo *= mix(0.30, 1.0, smoothstep(0.52, 0.10, d.y)) * mix(0.72, 1.0, smoothstep(-0.62, -0.30, d.y));
        // the light a wet eye always holds: up and to one side of the pupil, wider as the eye gets small
        float glint = acos(clamp(dot(d, normalize(to + vec3(-0.13, 0.17, 0.0))), -1.0, 1.0));
        s.albedo = mix(s.albedo, vec3(1.0), 0.9 * (1.0 - small) * (1.0 - smoothstep(0.070, 0.095 + aa * 0.5, glint)));
        s.albedo = mix(s.albedo, mix(iris, white, 0.55) * 0.62, small);
        int special = int(face_mood.z + 0.5);
        if (special == 2 && face_heart(vec2(d.x, -d.y) / 0.42)) {
            s.albedo = FACE_HEART;
        }
        s.rough = mix(0.08, 0.55, small);
        s.spec = mix(0.5, 0.25, small);
    } else if (kind == RP_MOUTH) {
        // teeth only show in an open mouth: between resting lips they would be a white line
        float open = max(smoothstep(0.12, 0.35, face_mouth.y), step(0.5, face_extra.x));
        s.albedo = base * (mark.x > 0.5 ? mix(0.10, 0.85, open) : 0.6);
        s.rough = 0.35;
        s.spec = 0.2 * open;
    } else if (kind == RP_BROW) {
        // the lashes thin out with distance, or they close over the eye as one dark bar
        vec4 t = texture(real_lash, uv);
        float wide = length(fwidth(uv));
        // (and gone in the shadow maps, whose pixels are as wide as the card: it laid the whole eye in shadow)
        s.gone = wide > 0.05 || t.a < 0.42 + clamp(wide * 40.0, 0.0, 0.5);
        s.albedo = base;
        s.rough = 0.75;
    } else if (kind == RP_HAIR) {
        vec2 size = vec2(textureSize(real_hair, 0).xy);
        vec2 px = max(abs(dFdx(uv)), abs(dFdy(uv))) * size;
        float lod = max(0.0, log2(max(px.x, px.y)));
        vec4 t = texture(real_hair, vec3(uv, mark.x));
        // the smaller pictures average the gaps in: keep as much hair at every distance
        // a card's edge ends in strands, not in one cut
        float strand = lod < 4.0 ? rp_noise(vec3(uv * vec2(420.0, 420.0), mark.x)) - 0.5 : 0.0;
        s.gone = t.a * (1.0 + lod * 0.30) < 0.42 + strand * 0.42 * clamp(1.4 - lod * 0.35, 0.0, 1.0);
        // the strands against what is round them: the pictures have broad bands of gloss painted in, which read as a painted cap
        float broad = max(texture(real_hair, vec3(uv, mark.x), 4.5).r, 0.10);
        // (fair hair lets light through: its gaps are never as dark against it as a dark head's)
        float fair = smoothstep(0.04, 0.30, dot(base, vec3(0.2126, 0.7152, 0.0722)));
        float lit = clamp(pow(t.r / broad, mix(1.7, 1.0, fair)), mix(0.35, 0.55, fair), mix(1.9, 1.45, fair));
        // locks, a finger wide, long down the head
        float near = clamp(1.4 - length(view_pos) / 9.0, 0.0, 1.0);
        float lock = near > 0.0 ? (rp_noise(vec3(rest.x * 95.0, rest.y * 14.0, rest.z * 95.0)) - 0.5) * near : 0.0;
        s.normal = rp_bump(view_pos, normal, ((t.r - broad) * 0.0022 + lock * 0.0034) * near);
        s.albedo = base * lit * mix(1.0, clamp(broad / 0.43, 0.6, 1.4), 0.4) * (1.0 + lock * 0.45) * mix(0.45, 1.05, smoothstep(0.0, 0.5, mark.y));
        s.rough = 0.78;
        s.spec = 0.16;
        s.light = base * 0.10;
    } else if (kind == RP_SHOE) {
        // (white leather gives back three quarters of the light, or its shape is lost in the sun)
        s.albedo = base * 0.74 * clamp(mark.x, 0.55, 1.15);
        s.rough = 0.66;
        s.spec = 0.28;
        if (mark.z > 0.5) {
            // sneaker, leather shoe, mary jane, combat boot, platform boot: sole, seams and laces by where it is on the foot (metres)
            int shoe = int(code.x + 0.5);
            int c = int(round(code.y));
            vec3 sole = vec3(float((c >> 16) & 255), float((c >> 8) & 255), float(c & 255)) / 255.0;
            sole *= sole;
            float side = abs(uv.x);
            float along = uv.y * 0.28;
            float y = rest.y;
            float line = shoe == 0 ? 0.023 + 0.010 * smoothstep(0.90, 1.0, uv.y) : shoe == 1 ? 0.013 : shoe == 2 ? 0.010 : shoe == 3 ? 0.027 : 0.047;
            float near = clamp(2.0 - length(view_pos) / 4.0, 0.0, 1.0);
            float up = smoothstep(line + 0.012, line + 0.022, y);
            float seam = 0.0;
            float high = 0.0;
            bool laced = shoe == 0 || shoe == 1 || shoe == 3;
            float from = shoe == 3 ? 0.40 : 0.44;
            float to = shoe == 1 ? 0.60 : 0.70;
            float cap = shoe == 1 ? 0.232 : 0.236;
            if (near > 0.0) {
                if (shoe < 4) {
                    // the toe's cap, the heel's, and where the upper meets the sole
                    seam = max(rp_line(along - cap - side * side * 14.0, 0.0008), rp_line(along - 0.055 - (y - line) * 0.35, 0.0008) * step(0.012, side)) * up;
                }
                if (laced) {
                    float zone = smoothstep(from - 0.01, from, uv.y) * smoothstep(to + 0.01, to, uv.y) * up;
                    float tongue = zone * (1.0 - smoothstep(0.0100, 0.0115, side));
                    seam = max(seam, rp_line(side - 0.022, 0.0008) * zone);
                    float t = abs(fract(uv.y / 0.042 + side * 14.0) - 0.5);
                    float lace = zone * smoothstep(0.27, 0.19, t) * (1.0 - smoothstep(0.0165, 0.0180, side));
                    float hole = zone * (1.0 - smoothstep(0.0018, 0.0028, length(vec2(side - 0.0180, (abs(fract(uv.y / 0.042 + 0.252) - 0.5)) * 0.0118))));
                    vec3 string = shoe == 0 ? mix(vec3(0.62, 0.61, 0.58), sole, 0.25) : base * 0.35 + 0.004;
                    s.albedo *= 1.0 - 0.45 * tongue * near;
                    s.albedo = mix(s.albedo, string, lace * near);
                    s.albedo *= 1.0 - 0.75 * hole * (1.0 - lace) * near;
                    high += lace * 0.0022;
                }
                s.albedo *= 1.0 - 0.55 * seam * near;
                high -= seam * 0.0008;
                // it creases where the foot bends
                float bend = rp_spot(vec2(uv.y, 0.0), vec2(0.70, 0.0), vec2(0.07, 1.0)) * up;
                high += rp_noise(vec3(along * 260.0, uv.x * 45.0, 1.0)) * 0.0009 * bend;
                s.albedo *= 1.0 + 0.10 * (rp_noise(rest * 90.0) - 0.5);
            }
            float aa = max(fwidth(y), 0.0006);
            float low = 1.0 - smoothstep(line - aa * 0.5, line + aa * 0.5, y);
            // the edge of the sole: a groove round it, the tread dark under it
            float tread = 1.0 - smoothstep(0.0050, 0.0050 + aa, y);
            float groove = rp_line(y - line * 0.72, 0.0007) * near;
            s.albedo = mix(s.albedo, mix(sole * 0.80 * (1.0 - 0.35 * groove), sole * 0.45, tread), low);
            s.albedo *= mix(0.72, 1.0, smoothstep(0.0, 0.004 + aa, abs(y - line)));
            // street dust comes up from the ground
            s.albedo = mix(s.albedo, vec3(0.16, 0.14, 0.12), 0.22 * smoothstep(0.045, 0.0, y) * rp_noise(rest * 60.0));
            s.rough = mix(shoe == 1 || shoe == 2 ? 0.36 : shoe == 0 ? 0.72 : 0.50, 0.85, low);
            s.spec = mix(shoe == 0 ? 0.25 : 0.40, 0.2, low);
            if (near > 0.0) {
                s.normal = rp_bump_by(view_pos, normal, vec2(dFdx(high), dFdy(high)) * near);
            }
        }
    } else if (kind == RP_SHELL) {
        bool dull = mark.y > 1.5;
        bool visor = !dull && mark.y > 0.5;
        s.rough = dull ? 0.85 : visor ? 0.07 : 0.24;
        s.spec = dull ? 0.2 : 0.5;
    }
    return s;
}
#endif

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

uniform sampler2DArray real_faces : source_color, filter_linear_mipmap, repeat_disable;   // woman, man, dark woman, dark man
uniform vec3 real_face_mean[4];                                                             // each one's cheeks, linear
uniform sampler2DArray real_hair : filter_linear_mipmap, repeat_disable;                  // r light and dark, a cover
uniform sampler2DArray real_brows : filter_linear_mipmap, repeat_disable;                 // a woman's, a man's, the lashes
uniform sampler2D real_moves : filter_nearest, repeat_disable;                            // a column a vertex, a row a move (RealBody.Morphs)

varying flat int v_real;
varying vec3 v_mark;

float rp_seed(vec2 code) {
    return float((int(round(code.y)) >> 4) & 255) / 255.0 + face_mood.w;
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
    w[2] = clamp(jaw, 0.0, 1.0);
    // everybody's resting mouth is a little different
    w[3] = clamp(smile + (kind == 0 && smile > -0.05 ? 0.10 + 0.25 * fract(seed * 7.3) : 0.0), 0.0, 1.0);
    w[4] = clamp(-smile, 0.0, 1.0);
    wide += 0.5 * (fract(seed * 13.7) - 0.5);
    brow += 0.10 + 0.5 * (fract(seed * 5.9) - 0.5);
    w[5] = clamp(wide, 0.0, 1.0);
    w[6] = clamp(-wide, 0.0, 1.0);
    w[7] = clamp(brow, 0.0, 1.0);
    w[8] = clamp(-brow, 0.0, 1.0);
    vec3 o = vec3(0.0);
    for (int i = 0; i < 9; i++) {
        if (w[i] > 0.002) {
            o += texelFetch(real_moves, ivec2(col, i), 0).xyz * w[i];
        }
    }
    vec3 n = vec3(mark.yz, 1.0 - abs(mark.y) - abs(mark.z));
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
    bool gone;
};

float rp_spot(vec2 uv, vec2 at, vec2 size) {
    vec2 d = (vec2(uv.x, 0.512 + abs(uv.y - 0.512)) - at) / size;
    return exp(-dot(d, d));
}

RpSurface rp_surface(int kind, vec3 mark, vec3 base, vec3 view_pos, vec3 normal, vec2 uv, vec2 code, vec3 rest) {
    RpSurface s;
    s.albedo = base;
    s.normal = normal;
    s.light = vec3(0.0);
    s.rough = 0.9;
    s.spec = 0.25;
    s.rim = 0.0;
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
            int layer = clamp(int(floor((uv.x + 0.5) / 2.0)), 0, 3);
            vec2 at = vec2(uv.x - 2.0 * float(layer), uv.y);
            vec3 pic = clamp(texture(real_faces, vec3(at, float(layer))).rgb / max(real_face_mean[layer], vec3(0.01)), 0.0, 1.9);
            // the picture is the face's: down the neck and round the back it gives way to the figure's own skin
            float share = smoothstep(1.575, 1.615, rest.y) * smoothstep(-0.015, 0.035, -rest.z);
            s.albedo = base * mix(vec3(1.0), pic, share);
            int hi = int(round(code.y));
            float blush = clamp(face_mood.x + float((int(round(face_extra.y)) & 1)), 0.0, 1.0);
            s.albedo = mix(s.albedo, s.albedo * vec3(1.25, 0.62, 0.60), blush * 0.75 * rp_spot(at, vec2(0.655, 0.615), vec2(0.055, 0.040)));
            float lips = rp_spot(at, vec2(0.787, 0.512), vec2(0.040, 0.036));
            int stick = (hi >> 21) & 3;
            if (stick > 0) {
                vec3 col = stick == 1 ? vec3(0.055, 0.008, 0.020) : stick == 2 ? vec3(0.42, 0.018, 0.022) : vec3(0.36, 0.045, 0.110);
                s.albedo = mix(s.albedo, col, smoothstep(0.42, 0.72, lips) * share);
            }
            int shadow = (hi >> 17) & 3;
            if (shadow > 0) {
                s.albedo = mix(s.albedo, FACE_SHADOW[(hi >> 19) & 3], 0.6 * share * rp_spot(at, vec2(0.545, 0.567), vec2(0.022, 0.034)));
            }
            if ((hi & 1) == 1) {
                float f = smoothstep(0.80, 0.90, rp_noise(vec3(at * vec2(230.0, 460.0), 3.0)));
                s.albedo = mix(s.albedo, s.albedo * vec3(0.66, 0.50, 0.42), f * share * rp_spot(at, vec2(0.63, 0.575), vec2(0.045, 0.060)));
            }
            if (((hi >> 1) & 1) == 1) {
                // a day's beard: the jaw, the chin and over the lip
                float jaw = smoothstep(0.69, 0.78, at.x) * (1.0 - smoothstep(0.42, 0.72, lips)) * smoothstep(0.23, 0.17, abs(at.y - 0.512));
                s.albedo *= mix(vec3(1.0), vec3(0.70, 0.71, 0.75) * (0.88 + 0.24 * rp_noise(vec3(at * vec2(300.0, 600.0), 1.0))), jaw * share * 0.8);
            }
            // the turned-in edge of the lips is lip as well, never the pale skin the picture has there
            s.albedo = mix(s.albedo, min(s.albedo, base * vec3(0.86, 0.52, 0.48)), smoothstep(0.45, 0.75, lips));
            s.rough = mix(0.52, 0.46, smoothstep(0.4, 0.7, lips));
        } else {
            s.rough = 0.55;
        }
        s.spec = 0.38;
        // the blood under it shows where the light ends
        s.light = base * vec3(0.30, 0.065, 0.032);
        if (length(view_pos) < 12.0) {
            s.albedo *= 0.95 + 0.10 * rp_noise(rest * 34.0);
        }
    } else if (kind == RP_EYE) {
        vec3 d = normalize(mark);
        float seed = rp_seed(code);
        vec2 gaze = clamp(face_eyes.zw + face_idle * face_glance(seed, TIME), -1.0, 1.0);
        // the viewer's right is the figure's left: -x of the mesh, which faces -z
        vec3 to = normalize(vec3(-gaze.x * 0.42, -gaze.y * 0.30, -1.0));
        float a = acos(clamp(dot(d, to), -1.0, 1.0));
        vec3 white = mix(vec3(0.64, 0.61, 0.585), vec3(0.50, 0.27, 0.23), smoothstep(0.62, 1.0, abs(d.x)) * 0.5);
        float ang = atan(dot(d, vec3(0.0, 1.0, 0.0)) - to.y, d.x - to.x);
        float fibre = 0.72 + 0.56 * rp_noise(vec3(ang * 9.0, a * 5.0, 2.0));
        // (a dark iris still shows a little brown round its pupil)
        vec3 iris = (base * 1.5 + vec3(0.018, 0.012, 0.008)) * fibre * mix(1.35, 0.85, smoothstep(0.22, 0.50, a));
        iris *= 1.0 - 0.6 * smoothstep(0.43, 0.52, a);
        float aa = max(fwidth(a), 0.01);
        // a few pixels of eye: one of them must not be all white, or all highlight
        float small = smoothstep(0.12, 0.45, aa);
        s.albedo = mix(iris, white, smoothstep(0.50 - aa, 0.50 + aa, a));
        s.albedo = mix(vec3(0.004), s.albedo, smoothstep(0.205 - aa, 0.205 + aa, a));
        // the upper lid's shade on the ball
        s.albedo *= mix(0.62, 1.0, smoothstep(0.50, 0.08, d.y));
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
        s.spec = 0.4 * open;
    } else if (kind == RP_BROW) {
        int layer = clamp(int(floor((uv.x + 0.5) / 2.0)), 0, 2);
        vec4 t = texture(real_brows, vec3(uv.x - 2.0 * float(layer), uv.y, float(layer)));
        // lashes thin out with distance, or they close over the eye as one dark bar
        float small = layer == 2 ? clamp(length(fwidth(uv)) * 40.0, 0.0, 0.5) : 0.0;
        // a brow seen from the side or from far is a smaller picture with its gaps averaged in: keep as much of it
        vec2 px = max(abs(dFdx(uv)), abs(dFdy(uv))) * vec2(textureSize(real_brows, 0).xy);
        float thin = layer < 2 ? clamp(log2(max(max(px.x, px.y), 1.0)) * 0.07, 0.0, 0.23) : 0.0;
        s.gone = t.a < 0.35 + small - thin || layer < 2 && (int(round(face_extra.y)) & 256) != 0;
        s.albedo = base * (0.7 + 0.6 * t.r);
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
        s.albedo = base * 0.78 * clamp(mark.x, 0.25, 1.25);
        s.rough = mark.y > 0.5 ? 0.88 : 0.68;
        s.spec = 0.25;
    } else if (kind == RP_SHELL) {
        bool dull = mark.y > 1.5;
        bool visor = !dull && mark.y > 0.5;
        s.rough = dull ? 0.85 : visor ? 0.07 : 0.24;
        s.spec = dull ? 0.2 : 0.5;
    }
    return s;
}
#endif

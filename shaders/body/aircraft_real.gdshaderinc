// The airports' aircraft in the realistic styles (#3351, src/Avatar/Fleet/FleetMeshBuilder.Real.cs): smooth meshes, and all that is painted or
// let into the skin (windows, windscreen, doors, joints, colours, dirt) drawn here from metres along and round the hull, each line fading into
// the paint as it gets thinner than a pixel. One material for a type in an airline's colours, set once.
//   COLOR.rgb  the paint; COLOR.a the kind, fifteenths (Airframe in AirframeMesh.cs)
//   hull       UV metres behind the nose, height as on the constant part; UV2 metres to the left, height above the ground there (level aircraft)
//   panels     UV metres along the span, share of the chord; UV2 the chord in metres, 1 above, -1 below, 0 a fin
//   cowl, spinner, blades   UV share of the length (blades: of the radius), turn 0..1; UV2 length and radius
#include "res://shaders/common/curvature.gdshaderinc"
#include "res://shaders/common/real_lacquer.gdshaderinc"

global uniform float world_night;

uniform vec3 belly_colour = vec3(0.3);
uniform vec3 line_colour = vec3(0.5);
uniform vec3 rear_colour = vec3(0.5);
// under this height the belly's colour; the line between two (equal: none)
uniform float belly_y = -100.0;
uniform vec2 line_y = vec2(0.0);
// behind x + y * height the fin's colour (x over 1000: none)
uniform vec2 rear = vec2(1e5, 0.0);
// the windows: middles' heights of both decks (under -50: none), first and last metres behind the nose; pitch, width, height
uniform vec4 windows = vec4(-100.0, -100.0, 0.0, 0.0);
uniform vec3 window = vec3(0.533, 0.24, 0.35);
// doors and hatches: metres behind the nose, side (1 left, -1 right, 0 both), half width, 1 with a window; from which height to which
const int MOST_DOORS = 16;
uniform int doors = 0;
uniform vec4 door[MOST_DOORS];
uniform vec2 door_y[MOST_DOORS];
// the radome's joint behind the tip; the middle's height, half height; behind this no panes of the flight deck
uniform vec4 nose = vec4(0.95, 3.8, 2.07, 3.0);
// the flight deck's panes on one side, the front one first: four corners each against the clock, metres behind the tip and above the middle; the
// corners' radius and the dark surround's width; a line that cuts a corner off the last (FleetShape.Nose.cs)
uniform int panes = 0;
uniform vec2 deck_pane[12];
uniform vec2 pane_look = vec2(0.045, 0.0);
uniform vec4 pane_cut = vec4(0.0);
// the nose wheel's bay: from, to behind the nose, half width
uniform vec3 bay = vec3(0.0);
uniform float hull_length = 37.0;
// how much the cabin is lit by night: hardly when it stands closed, full while people board, dimmed for take-off and landing (AirTrafficView)
instance uniform float cabin_light : hint_range(0.0, 1.0) = 0.6;

varying flat int v_kind;

float hash1(float n) { return fract(sin(n * 12.9898) * 43758.5453); }
float hash2(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
float noise2(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash2(i), hash2(i + vec2(1.0, 0.0)), f.x), mix(hash2(i + vec2(0.0, 1.0)), hash2(i + vec2(1.0, 1.0)), f.x), f.y);
}
// how much of a pixel `w` wide lies inside
float inside(float sd, float w) { return clamp(0.5 - sd / w, 0.0, 1.0); }
// how much of it a line `wide` metres at distance `d` covers
float line(float d, float wide, float w) { return clamp((wide * 0.5 - abs(d)) / w + 0.5, 0.0, 1.0) * min(1.0, wide / w); }
float box(vec2 p, vec2 half_, float r) {
    vec2 q = abs(p) - half_ + r;
    return length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - r;
}
float side_of(vec2 p, vec2 a, vec2 b) { vec2 e = b - a; return dot(p - a, vec2(-e.y, e.x)) / length(e); }
// a four-cornered pane with round corners, its corners against the clock (x to the right, y up)
float quad(vec2 p, vec2 a, vec2 b, vec2 c, vec2 d, float r) {
    float s1 = -side_of(p, a, b) + r, s2 = -side_of(p, b, c) + r, s3 = -side_of(p, c, d) + r, s4 = -side_of(p, d, a) + r;
    vec2 u = max(vec2(max(s1, s3), max(s2, s4)), vec2(0.0));
    return length(u) + min(max(max(s1, s3), max(s2, s4)), 0.0) - r;
}

void vertex() {
    v_kind = int(COLOR.a * 15.0 + 0.5);
    POSITION = PROJECTION_MATRIX * CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
}

void fragment() {
    vec3 paint = COLOR.rgb;
    float glass = 0.0, glow = 0.0, groove = 0.0, bare = 0.0, dark = 0.0;
    vec3 n = normalize(NORMAL);
    bool lacquer = v_kind <= 3;

    if (v_kind == 0) {
        float along = UV.x, y = UV.y, left = UV2.x, high = UV2.y;
        float wx = max(fwidth(along), 1e-4), wy = max(fwidth(y), 1e-4), w = max(wx, wy);
        float side = left >= 0.0 ? 1.0 : -1.0;
        float around = (y - nose.y) / nose.z;
        // the airline's colours
        paint = mix(paint, line_colour, inside(max(line_y.x - y, y - line_y.y), wy) * step(0.01, line_y.y - line_y.x));
        paint = mix(paint, belly_colour, inside(y - belly_y, wy));
        float behind = along - rear.x - rear.y * y;
        paint = mix(paint, rear_colour, inside(-behind, max(fwidth(behind), 1e-4)));
        // joints of the panels: rings, and laps along the hull
        float ring = clamp(1.55 * nose.z, 1.9, 5.0);
        groove = line(mod(along - nose.x + ring * 0.5, ring) - ring * 0.5, 0.008, wx) * step(0.5 * nose.x, along);
        groove = max(groove, 0.8 * line(abs(abs(around) - 0.56) * nose.z, 0.006, wy) * step(nose.w, along));
        // doors and hatches
        bool near_door = false;
        for (int i = 0; i < doors; i++) {
            vec4 d = door[i];
            float off = abs(along - d.x);
            if (d.w > 0.5 && off < d.z + window.y * 0.5 + 0.12) near_door = true;
            if (off > d.z + 0.4 || d.y * side < -0.5) continue;
            vec2 y01 = door_y[i];
            vec2 p = vec2(along - d.x, y - 0.5 * (y01.x + y01.y));
            float sd = box(p, vec2(d.z, 0.5 * (y01.y - y01.x)), 0.1);
            // the joints of the hull stop at its frame
            groove = max(groove * (1.0 - inside(sd, w)), line(sd, 0.018, w));
            if (d.w > 0.5) {
                float pane = box(vec2(p.x, y - windows.x), vec2(0.075, 0.11), 0.07);
                glass = max(glass, inside(pane, w));
                // the worn plate under the sill
                dark = max(dark, 0.85 * inside(box(vec2(p.x, y - y01.x + 0.05), vec2(d.z + 0.06, 0.035), 0.03), w));
                // the handle in its dish
                groove = max(groove, 0.5 * line(box(vec2(p.x + d.z * 0.5, y - windows.x + 0.42), vec2(0.11, 0.045), 0.02), 0.012, w));
            } else groove = max(groove, 0.5 * line(box(vec2(p.x, y - y01.x - 0.16), vec2(0.09, 0.05), 0.02), 0.012, w));
        }
        // the cabin's windows
        for (int deck = 0; deck < 2; deck++) {
            float mid = deck == 0 ? windows.x : windows.y;
            float from = windows.z + (deck == 0 ? 0.0 : 1.5), to = windows.w - (deck == 0 ? 0.0 : 3.0);
            if (mid < -50.0 || abs(y - mid) > window.z + wy || along < from - 0.4 || along > to + 0.4 || deck == 0 && near_door) continue;
            float number = clamp(floor((along - from) / window.x + 0.5), 0.0, floor((to - from) / window.x + 0.01));
            vec2 p = vec2(along - from - number * window.x, y - mid);
            float sd = box(p, window.yz * 0.5, window.y * 0.42);
            float pane = inside(sd, w);
            // so far that a window is less than a pixel: the band they are together
            float blur = smoothstep(0.25, 0.7, wx / window.x);
            pane = mix(pane, inside(abs(p.y) - window.z * 0.5, wy) * window.y / window.x * 0.9, blur);
            groove = max(groove, 0.35 * line(sd - 0.028, 0.012, w) * (1.0 - blur));
            glass = max(glass, pane);
            // a blind drawn down here and there, a lamp behind the others by night
            float who = hash1(number + 57.0 * side + 131.0 * float(deck));
            float blind = step(0.72, who) * step(window.z * (0.5 - (who - 0.72) * 3.2), p.y) * (1.0 - blur);
            glass -= pane * blind * 0.8;
            paint = mix(paint, vec3(0.34, 0.33, 0.31), pane * blind);
            glow = max(glow, pane * (1.0 - blind) * (0.35 + 0.65 * hash1(number * 3.1 + side)));
        }
        // the flight deck
        if (along < nose.w) {
            vec2 at = vec2(along, high - nose.y);
            float sd = 100.0;
            float round_all = 100.0;
            for (int i = 0; i < panes; i++) {
                float one = quad(at, deck_pane[i * 4], deck_pane[i * 4 + 1], deck_pane[i * 4 + 2], deck_pane[i * 4 + 3], pane_look.x);
                if (i == panes - 1 && pane_cut != vec4(0.0)) one = max(one, -side_of(at, pane_cut.xy, pane_cut.zw));
                // the front ones meet at a post in the middle
                if (i == 0) one = max(one, 0.03 - abs(left));
                sd = min(sd, one);
                // the surround goes round them in one line, without a notch where two meet
                float near = max(0.45 - abs(round_all - one), 0.0) / 0.45;
                round_all = min(round_all, one) - near * near * 0.1125;
            }
            float ws = max(max(fwidth(high), wx), 1e-4);
            glass = max(glass, inside(sd, ws));
            groove = max(groove, 0.75 * inside(sd - 0.03, ws));
            // some wear a dark surround
            paint = mix(paint, vec3(0.012), inside(round_all - pane_look.y, ws) * step(0.05, pane_look.y));
            // the radome's joint
            groove = max(groove, line(along - nose.x, 0.008, wx));
        }
        // the nose wheel's bay and its doors' joint
        if (bay.z > 0.0 && around < -0.4) {
            float sd = box(vec2(along - 0.5 * (bay.x + bay.y), left), vec2(0.5 * (bay.y - bay.x), bay.z), 0.04);
            float wb = max(wx, max(fwidth(left), 1e-4));
            groove = max(groove, line(sd, 0.02, wb));
            dark = max(dark, inside(box(vec2(along - mix(bay.x, bay.y, 0.72), left), vec2(0.22 * (bay.y - bay.x), bay.z * 0.85), 0.03), wb));
        }
        // grime drawn back along the belly, most behind the wing; the wash streaks it down the side
        float under = smoothstep(0.1, -0.9, around);
        float streak = noise2(vec2(along * 0.35, y * 9.0)) * 0.6 + noise2(vec2(along * 1.7, y * 23.0)) * 0.4;
        paint *= 1.0 - under * (0.05 + 0.2 * streak * smoothstep(0.3, 0.75, along / hull_length)) * vec3(0.85, 0.95, 1.1);
        // the sheets between the frames are not quite flat: it is in what they mirror
        float fade = clamp(1.0 - w * 4.0, 0.0, 1.0);
        n = normalize(n + (VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz * (noise2(vec2(along * 1.9, y * 2.3)) - 0.5) * 0.012 * fade);
    } else if (v_kind == 1) {
        float span = UV.x, chord = UV2.x, f = UV.y;
        float wf = max(fwidth(f) * chord, 1e-4), ws = max(fwidth(span), 1e-4), back = f * chord;
        float edge_ = UV2.y == 0.0 ? 0.035 : 0.075;
        bare = inside(back - edge_ * chord, wf);
        groove = line(back - edge_ * chord, 0.01, wf);
        if (UV2.y != 0.0) {
            groove = max(groove, line(back - (UV2.y > 0.0 ? 0.17 : 0.13) * chord, 0.016, wf));
            groove = max(groove, 0.6 * line(back - 0.60 * chord, 0.008, wf));
            // oil and dust drawn back from the joints
            float streak = noise2(vec2(span * 5.0, f * 2.0)) * noise2(vec2(span * 17.0, f * 3.0));
            paint *= 1.0 - 0.28 * streak * smoothstep(0.1, 0.9, f);
        }
        float rib = 2.3;
        groove = max(groove, 0.55 * line(mod(span + rib * 0.5, rib) - rib * 0.5, 0.008, ws) * step(edge_, f));
    } else if (v_kind == 2) {
        float back = UV.x * UV2.x, wb = max(fwidth(back), 1e-4), turn = UV.y, r = UV2.y * 6.2832;
        // (across the seam of the turn a pixel is as wide as beside it)
        float wt = max(fwidth(fract(turn + 0.25)), 1e-5);
        wt = min(wt, max(fwidth(turn), 1e-5)) * r;
        groove = max(line(back - 0.27 * UV2.x, 0.012, wb), line(back - 0.55 * UV2.x, 0.014, wb));
        float half_turn = abs(fract(turn + 0.5) - 0.5);   // 0 at the top, .5 underneath
        groove = max(groove, step(0.27, UV.x) * line((half_turn - 0.485) * r, 0.012, wt));
        groove = max(groove, step(0.27, UV.x) * step(UV.x, 0.55) * line((half_turn - 0.06) * r, 0.012, wt));
        paint *= 1.0 - 0.16 * smoothstep(0.35, 0.5, half_turn) * noise2(vec2(back * 0.8, turn * 60.0));
    }

    float grooves = clamp(groove, 0.0, 1.0);
    ALBEDO = paint;
    if (lacquer) {
        // (an apron's concrete is paler than a road: a white belly stays nearly white)
        vec3 c = lacquer_albedo_over(paint, n, VIEW, INV_VIEW_MATRIX, 0.6);
        c *= 1.0 - 0.72 * grooves;
        c = mix(c, vec3(0.62, 0.63, 0.65), bare);
        c = mix(c, vec3(0.012, 0.014, 0.018), clamp(glass, 0.0, 1.0));
        ALBEDO = mix(c, vec3(0.01), dark);
        ROUGHNESS = mix(0.3, 0.06, clamp(glass, 0.0, 1.0));
        METALLIC = mix(0.0, 0.95, bare) * (1.0 - clamp(glass, 0.0, 1.0));
        SPECULAR = 0.5 * (1.0 - dark);
        CLEARCOAT = (1.0 - bare) * (1.0 - clamp(glass, 0.0, 1.0)) * (1.0 - grooves) * (1.0 - dark);
        CLEARCOAT_ROUGHNESS = LACQUER_COAT_ROUGHNESS + 0.03;
        // a fin is one nearly flat face: under the coat the sun's gleam lay over all of it, and a red one was pink
        if (v_kind == 1 && UV2.y == 0.0) {
            CLEARCOAT *= 0.15;
            ROUGHNESS = mix(0.55, ROUGHNESS, bare);
            SPECULAR *= mix(0.45, 1.0, bare);
        }
        EMISSION = vec3(1.0, 0.74, 0.44) * glow * smoothstep(0.35, 0.9, world_night) * 0.75 * cabin_light;
    } else if (v_kind == 4) {
        ROUGHNESS = 0.17;
        METALLIC = 1.0;
    } else if (v_kind == 5) {
        ROUGHNESS = 0.4;
        METALLIC = 0.85;
    } else if (v_kind == 6) {
        ALBEDO = max(paint, vec3(0.016, 0.0155, 0.015));
        ROUGHNESS = 0.85;
        SPECULAR = 0.3;
    } else if (v_kind == 7) {
        ROUGHNESS = 1.0;
        SPECULAR = 0.05;
    } else if (v_kind == 8) {
        // the fan: broad blades one behind the other, each twisted towards its tip
        float count = 22.0, turn = UV.y * count + UV.x * 1.6, at = fract(turn);
        float wide = clamp(fwidth(UV.y * count) , 0.0, 1.0);
        wide = min(wide, clamp(fwidth(fract(UV.y + 0.25) * count), 0.0, 1.0));
        float shade = mix(smoothstep(0.0, 0.12, at) * (0.35 + 0.65 * at), 0.55, smoothstep(0.25, 0.8, wide));
        ALBEDO = vec3(0.085, 0.088, 0.096) * shade * mix(0.6, 1.0, UV.x);
        AO = 0.45;   // (the sky reaches it through the mouth only)
        AO_LIGHT_AFFECT = 0.4;
        ROUGHNESS = 0.35;
        METALLIC = 0.6;
    } else if (v_kind == 9) {
        // the painted curl one sees turn
        float curl = abs(fract(UV.y - UV.x * 0.85 + 0.5) - 0.5);
        float white = inside(curl - 0.075, max(fwidth(UV.x) * 0.85, 0.01)) * smoothstep(0.12, 0.2, UV.x) * smoothstep(0.92, 0.84, UV.x);
        ALBEDO = mix(paint, vec3(0.75), white);
        ROUGHNESS = 0.45;
    } else if (v_kind == 11) {
        // an intake's lining: less of the sky reaches it towards the fan
        ROUGHNESS = 0.7;
        SPECULAR = 0.3;
        AO = mix(1.0, 0.4, smoothstep(0.04, 0.22, UV.x));
        AO_LIGHT_AFFECT = 0.3;
    } else {
        ALBEDO = vec3(0.012, 0.014, 0.018);
        ROUGHNESS = 0.05;
    }
    NORMAL = n;
}

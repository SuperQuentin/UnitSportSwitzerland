// Vehicles in the realistic styles (#2733, HumanMeshBuilder.VehicleMaterial): lacquer under a clear coat, chrome and bare
// metal, tyres, trim and painted panes, told apart by the colours the builders use (real_figure). Cartoon and PS1 draw the
// same meshes with the figures' shaders. World position only for the Earth's curve: no texture, no pattern to swim.

#include "res://shaders/common/curvature.gdshaderinc"
#include "res://shaders/common/real_figure.gdshaderinc"
#include "res://shaders/common/real_lacquer.gdshaderinc"

varying flat int v_kind;   // 0 lacquer, 1 bright metal, 2 dull metal, 3 rubber and black trim, 4 pane, 5 cabin cloth, 6 a lamp, 7 inside an airliner, 8 paint with no clear coat
varying flat int v_flat;

const vec3 VEHICLE_CHROME[3] = {
    vec3(0.7106, 0.7293, 0.7874), vec3(0.6383, 0.6739, 0.7106), vec3(0.5705, 0.6038, 0.6559)
};
const vec3 VEHICLE_METAL[8] = {
    vec3(0.2633, 0.2738, 0.3185), vec3(0.3424, 0.3547, 0.3931), vec3(0.4770, 0.4770, 0.5071), vec3(0.1473, 0.1549, 0.1706),
    vec3(0.1706, 0.1789, 0.1960), vec3(0.4480, 0.4624, 0.4770), vec3(0.3424, 0.3672, 0.3931), vec3(0.3185, 0.3424, 0.3672)
};
const vec3 VEHICLE_PANE[6] = {
    vec3(0.0946, 0.1626, 0.2530), vec3(0.0397, 0.0637, 0.0946), vec3(0.0331, 0.0509, 0.0732), vec3(0.0153, 0.0220, 0.0363),
    vec3(0.0331, 0.0470, 0.0732), vec3(0.0100, 0.0134, 0.0196)
};
const vec3 VEHICLE_CLOTH[5] = {
    vec3(0.0174, 0.0153, 0.0153), vec3(0.0196, 0.0331, 0.0835), vec3(0.0331, 0.0397, 0.0732), vec3(0.2140, 0.1960, 0.1706),
    vec3(0.0397, 0.0470, 0.0732)
};

// a lit tube is brighter than a white wall in the sun through the window
const float LAMP_GAIN = 1.6;
// inside an airliner (Finish.Cabin): the ceiling's strips light it evenly, day and night, and the windows a little by day
const vec3 CABIN_WHITE = vec3(1.0, 0.96, 0.89);
const float CABIN_LIGHT = 0.9;
const vec3 CABIN_PLASTIC = vec3(0.74, 0.73, 0.70);
global uniform vec3 world_sky;

int vehicle_kind(vec3 c) {
    // the blacks: tyres 0.07, trim 0.06 (sRGB); a black car's lacquer starts at 0.1
    if (max(c.r, max(c.g, c.b)) < 0.0092) return 3;
    for (int i = 0; i < 3; i++) if (real_is(c, VEHICLE_CHROME[i])) return 1;
    for (int i = 0; i < 8; i++) if (real_is(c, VEHICLE_METAL[i])) return 2;
    for (int i = 0; i < 6; i++) if (real_is(c, VEHICLE_PANE[i])) return 4;
    for (int i = 0; i < 5; i++) if (real_is(c, VEHICLE_CLOTH[i])) return 5;
    return 0;
}

void vertex() {
    // Finish.Lamp (18) in the alpha, as the figures' shader reads it
    int finish = int(round((1.0 - COLOR.a) * 255.0));
    v_kind = finish == 18 ? 6 : finish == 19 ? 7 : finish == 20 ? 8 : vehicle_kind(COLOR.rgb);
    v_flat = real_flat(NORMAL) ? 1 : 0;
    POSITION = PROJECTION_MATRIX * CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz);
}

void fragment() {
    vec3 n = real_facet(VERTEX, NORMAL, v_flat == 1);
    NORMAL = n;
    ALBEDO = COLOR.rgb;
    if (v_kind == 0) {
        ALBEDO = lacquer_albedo(COLOR.rgb, n, VIEW, INV_VIEW_MATRIX);
        // the flakes under the lacquer spread the sun, the lacquer over them mirrors the sky
        ROUGHNESS = LACQUER_ROUGHNESS;
        METALLIC = LACQUER_METALLIC;
        SPECULAR = 0.5;
        CLEARCOAT = 1.0;
        CLEARCOAT_ROUGHNESS = LACQUER_COAT_ROUGHNESS;
    } else if (v_kind == 1) {
        ROUGHNESS = 0.14;
        METALLIC = 1.0;
    } else if (v_kind == 2) {
        ROUGHNESS = 0.38;
        METALLIC = 0.85;
    } else if (v_kind == 3) {
        // rubber is a dusty grey-black, not the builder's near nothing
        ALBEDO = max(COLOR.rgb, vec3(0.016, 0.0155, 0.015));
        ROUGHNESS = 0.82;
        SPECULAR = 0.35;
    } else if (v_kind == 4) {
        ALBEDO = COLOR.rgb * 0.35;
        ROUGHNESS = 0.04;
        SPECULAR = 0.9;
    } else if (v_kind == 6) {
        ALBEDO = vec3(0.0);
        EMISSION = COLOR.rgb * LAMP_GAIN;
        ROUGHNESS = 0.5;
    } else if (v_kind == 7) {
        // walls, bins, ceiling and covers are off-white plastic, whatever tone Cartoon gives them; the darker colours cloth and carpet
        float tone = dot(COLOR.rgb, vec3(0.2126, 0.7152, 0.0722));
        float plastic = smoothstep(0.20, 0.28, tone);
        ALBEDO = mix(COLOR.rgb * 1.6, CABIN_PLASTIC * (0.75 + 0.7 * tone) * mix(vec3(1.0), COLOR.rgb / max(tone, 0.01), 0.25), plastic);
        ROUGHNESS = mix(0.92, 0.45, plastic);
        SPECULAR = mix(0.2, 0.5, plastic);
        // (by the aircraft's own up: it climbs and banks)
        float up = dot(n, normalize((VIEW_MATRIX * vec4(MODEL_MATRIX[1].xyz, 0.0)).xyz));
        vec3 lamps = CABIN_WHITE * CABIN_LIGHT;
        IRRADIANCE = vec4(lamps * (0.88 + 0.17 * up) + world_sky * 0.12 * (1.0 - 0.5 * abs(up)), 1.0);
        RADIANCE = vec4(lamps * 0.55, 1.0);
    } else if (v_kind == 8) {
        // (the ground's share of what it mirrors as on a car, but no bright sky along a flat side)
        ALBEDO = lacquer_albedo(COLOR.rgb, n, VIEW, INV_VIEW_MATRIX);
        ROUGHNESS = 0.55;
        SPECULAR = 0.35;
    } else {
        ROUGHNESS = 0.92;
        SPECULAR = 0.2;
    }
}

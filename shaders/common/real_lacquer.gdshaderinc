// The lacquer of vehicles in the realistic styles (#2733, #310): body/vehicle_real and the cars' shut lines share it, so
// a line faded into the paint is the paint.
#ifndef COMMON_REAL_LACQUER
#define COMMON_REAL_LACQUER

// The colour under the clear coat. What mirrors the ground gives back less light than what mirrors the sky: along a car's
// side the road darkens the lower half and the horizon draws a soft line, most of all at a glancing look. `n` and `to_eye`
// are in view space, `inv_view` takes them to the world.
// `ground` is how pale the ground is: 0 asphalt, 1 as bright as the sky.
vec3 lacquer_albedo_over(vec3 colour, vec3 n, vec3 to_eye, mat4 inv_view, float ground) {
    // the whitest lacquer gives back some 0.7 of the light, the builders' near all of it
    vec3 c = colour * mix(1.0, 0.76, smoothstep(0.35, 0.9, dot(colour, vec3(0.2126, 0.7152, 0.0722))));
    float up = (inv_view * vec4(reflect(-to_eye, n), 0.0)).y;
    float glancing = pow(1.0 - clamp(dot(n, to_eye), 0.0, 1.0), 3.0);
    return c * mix(1.0 - mix(0.2, 0.5, glancing) * (1.0 - ground), 1.0, smoothstep(-0.3, 0.06, up));
}

vec3 lacquer_albedo(vec3 colour, vec3 n, vec3 to_eye, mat4 inv_view) {
    return lacquer_albedo_over(colour, n, to_eye, inv_view, 0.0);
}

#define LACQUER_ROUGHNESS 0.42
#define LACQUER_METALLIC 0.25
#define LACQUER_COAT_ROUGHNESS 0.06
#endif

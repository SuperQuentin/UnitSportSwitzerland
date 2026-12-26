// Written by tools/trees/trees.py: the realistic trees in the order of Terrain/TreeKinds.
// spruce, larch, arolla, beech, maple, lime, fruit, shrub
const float SPECIES_GIRTH[8] = float[](0.260, 0.260, 0.260, 0.260, 0.400, 0.380, 0.340, 0.420);
// light through a leaf, how much one tree differs from the next, how much its outline does, the bark's and the leaves' colour over their pictures
const float SPECIES_THROUGH[8] = float[](0.400, 1.050, 0.330, 1.000, 0.950, 1.050, 0.950, 0.950);
const float SPECIES_VARY[8] = float[](0.800, 0.750, 0.650, 0.700, 0.800, 0.700, 0.750, 0.800);
const float SPECIES_SHAPE[8] = float[](0.500, 0.500, 0.600, 0.900, 1.000, 1.000, 1.000, 1.000);
const vec3 SPECIES_BARK[8] = vec3[](vec3(0.85, 1.02, 1.12), vec3(1.00, 1.10, 1.15), vec3(0.95, 1.10, 1.20), vec3(1.25, 1.28, 1.25), vec3(1.05, 1.00, 0.92), vec3(0.85, 0.82, 0.78), vec3(0.80, 0.74, 0.68), vec3(0.90, 0.85, 0.78));
const vec3 SPECIES_LEAF[8] = vec3[](vec3(1.11, 0.93, 0.76), vec3(1.16, 0.95, 0.75), vec3(1.13, 0.93, 0.73), vec3(1.10, 0.90, 0.82), vec3(1.12, 0.90, 0.80), vec3(1.08, 0.88, 0.80), vec3(1.08, 0.92, 0.85), vec3(1.10, 0.90, 0.82));
// each shape's reach from its trunk over its height, two a species
const float TREE_RADIUS[16] = float[](0.1489, 0.1344, 0.1998, 0.1510, 0.2224, 0.2007, 0.2896, 0.3265, 0.3953, 0.4645, 0.3275, 0.3489, 0.3815, 0.3984, 0.7757, 0.7746);
// the impostor sheet: trees across and down, pictures round a tree, the air left round each (tools/trees/bake)
const ivec2 TREE_SHEET = ivec2(4, 4);
const int TREE_AZIMUTHS = 8;
const float TREE_MARGIN = 1.05;

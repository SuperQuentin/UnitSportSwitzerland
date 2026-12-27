using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using Part = UnitSport.Terrain.StopFurniture.Part;

namespace UnitSport.Terrain;

/// <summary>A Swiss street light (#2252), by the kind of place it lights (<see cref="SettlementClass"/>).</summary>
public enum StreetLightPiece : byte
{
    /// <summary>A city street's 8 m anthracite pole with one LED head on a short arm over the road.</summary>
    CityLed,
    /// <summary>The city pole with a second, lower head over the sidewalk behind it.</summary>
    CityTwin,
    /// <summary>A residential street's 6 m pole, its LED head on a short bent arm.</summary>
    ResidentialLed,
    /// <summary>A suburb's 4.5 m post-top lantern.</summary>
    SuburbPost,
    /// <summary>A village's 7.5 m tapered concrete pole with a sloping arm and a small head.</summary>
    VillageConcrete,
    /// <summary>A mountain village's 6.5 m wooden pole with a small head on a steel bracket.</summary>
    MountainWood,
    /// <summary>An old town's black wall arm with a round lantern, 4.5 m up a facade.</summary>
    OldTownBracket,
    /// <summary>An old town's cast-iron candelabra with a lantern on top (wider streets and squares).</summary>
    OldTownCandelabra,
    /// <summary>An old town's pendant lamp hung on a cable from facade to facade across a lane.</summary>
    OldTownCable,
    /// <summary>
    /// A town street's LED head on an anthracite arm 6 m up a facade: where the sidewalk is too narrow for a pole and no lamp
    /// reaches (#2307, a centre's 1.2 m sidewalks).
    /// </summary>
    CityWall,
    /// <summary>
    /// Ontario (#2470): the lit lens of a cobra head on a wooden pole's davit (<see cref="OntarioFurniture"/>'s
    /// <c>WoodPoleLight</c>, 8 m), and its pool. The pole is the furniture's, placed by the build; this piece is its lens alone.
    /// </summary>
    CobraDavit,
    /// <summary>Ontario (#2470): the lit lens of a cobra head on a galvanised steel arm (9.1 m), and its pool; the pole is the furniture's.</summary>
    CobraSteel,
}

/// <summary>
/// One street light standing in a tile (tile-local): its foot (a pole's on the sidewalk or verge, a bracket's at the foot of
/// its wall, a cable's at the foot of its first wall), <see cref="Front"/> the way its head reaches (towards the road; out of
/// the wall; along the cable to the far wall), <see cref="Span"/> a cable's length, and the pool of light it throws: its
/// middle on the ground, the street's way there (<see cref="Along"/>, unit, horizontal) and the ground's grade along it.
/// <see cref="Narrow"/>: it lights a narrow lane, a footway or a wall's foot (#2389), so its pool is smaller, tighter and dimmer
/// (<see cref="StreetLights.NarrowPool"/>). <see cref="Deck"/>: it stands on a bridge's deck (#2340), so its pool is not seen
/// from under the bridge.
/// </summary>
public readonly record struct StreetLight(StreetLightPiece Piece, Vector3 Foot, Vector3 Front, float Span, Vector3 Pool, Vector3 Along, float Grade,
    bool Narrow = false, bool Deck = false);

/// <summary>
/// Swiss street lights (#2252, S1 of the street life epic #2250): a family per kind of place, after the Bern lighting
/// guideline (warm white, 2700-3000 K; streets lit from 8 m at most, residential streets 6 m, old-town lanes by wall arms and
/// cables, historic lanterns kept) and the Zurich old town's round lanterns on cast candelabra and wall arms. Each piece is a
/// <see cref="StopFurniture.Part"/> list (origin at its foot, x right, y up, +Z the way its head reaches), its lens parts
/// marked by alpha 1 (the prop shader's lamp mask: dark by day, its warm white at night, out with the Morgestraich). A tile's
/// lights are drawn by <see cref="Build"/> into one prop mesh per building cell plus their pools of light, and collided
/// by <see cref="CollisionFaces"/> (the poles). Nothing here runs per frame. Placement: <see cref="StreetLightPlan"/>.
/// Notes: <c>docs/notes/world/street-lights.md</c>.
/// </summary>
public static class StreetLights
{
    // ---- colours (sRGB; alpha 0 a body, 1 a lens) -------------------------------------------------

    private static Color Body(float r, float g, float b) => new(r, g, b, 0f);

    private static readonly Color Anthracite = Body(0.22f, 0.23f, 0.25f), Steel = Body(0.52f, 0.54f, 0.56f),
        Concrete = Body(0.64f, 0.63f, 0.60f), ConcreteDark = Body(0.52f, 0.51f, 0.49f), Wood = Body(0.38f, 0.29f, 0.20f),
        WoodDark = Body(0.29f, 0.22f, 0.15f), Iron = Body(0.08f, 0.09f, 0.09f), Cable = Body(0.10f, 0.10f, 0.11f),
        Head = Body(0.40f, 0.42f, 0.44f);

    /// <summary>The lamps' warm white (2700-3000 K, Bern's rule), as a lens (alpha 1).</summary>
    public static readonly Color Warm = new(1.0f, 0.83f, 0.58f, 1f);

    /// <summary>
    /// Ontario's LED cobra heads' neutral white (#2470): 4000 K, the province's municipal standard (Oakville's and Barrie's
    /// street-lighting specs; the MTO's draft caps LED highway lighting at 4000 K), as a lens (alpha 1).
    /// </summary>
    public static readonly Color Led = new(1.0f, 0.93f, 0.84f, 1f);

    /// <summary>The colour a piece's lens and pool light in.</summary>
    public static Color Lamp(StreetLightPiece piece) => piece is StreetLightPiece.CobraDavit or StreetLightPiece.CobraSteel ? Led : Warm;

    // ---- dimensions (m) ---------------------------------------------------------------------------

    /// <summary>Light-point heights: a main street's head (Bern: at most 8 m), a residential street's (at most 6 m), a suburb's post top.</summary>
    public const float CityHeight = 8f, ResidentialHeight = 6f, PostHeight = 4.5f, VillageHeight = 7.5f, WoodHeight = 6.5f;

    /// <summary>An old town's wall arm (its lantern's hook) and a cable's ends on the walls, and the pendant's drop below them (Bern: lanes at most 8 m).</summary>
    public const float BracketHeight = 4.6f, CableHeight = 7.4f, CableSag = 0.45f, PendantDrop = 0.6f;

    /// <summary>The candelabra's lantern top.</summary>
    public const float CandelabraHeight = 4.3f;

    /// <summary>A facade's LED arm (its head).</summary>
    public const float WallHeight = 6f;

    /// <summary>How far each piece's head reaches from its foot along <see cref="StreetLight.Front"/> (pools sit under it).</summary>
    public static float Reach(StreetLightPiece piece) => piece switch
    {
        StreetLightPiece.CityLed or StreetLightPiece.CityTwin => 1.35f,
        StreetLightPiece.ResidentialLed => 0.75f,
        StreetLightPiece.VillageConcrete => 1.45f,
        StreetLightPiece.MountainWood => 1.0f,
        StreetLightPiece.OldTownBracket => 1.0f,
        StreetLightPiece.CityWall => 1.3f,
        StreetLightPiece.CobraDavit or StreetLightPiece.CobraSteel => OntarioFurniture.LensCentre(davit: false).Z,
        _ => 0f,
    };

    /// <summary>The radius of a piece's pool of light on the ground (about its head's height).</summary>
    public static float PoolRadius(StreetLightPiece piece) => piece switch
    {
        StreetLightPiece.CityLed or StreetLightPiece.CityTwin => 9f,
        StreetLightPiece.ResidentialLed => 7f,
        StreetLightPiece.SuburbPost => 5.5f,
        StreetLightPiece.VillageConcrete => 7.5f,
        StreetLightPiece.MountainWood => 6.5f,
        StreetLightPiece.OldTownBracket => 5.5f,
        StreetLightPiece.OldTownCandelabra => 5f,
        StreetLightPiece.CityWall => 6.5f,
        StreetLightPiece.CobraDavit => 9f,
        StreetLightPiece.CobraSteel => 10f,
        _ => 7f,
    };

    /// <summary>
    /// A pole lamp's pool (a head on an arm over the road): across the street <see cref="PoolAcross"/> of its radius, along it
    /// 1.5 times that, so the lit patch reads as a stretch of the road; and its middle past the head toward the carriageway by
    /// <see cref="PoolOut"/> of the across radius, as a street luminaire throws most of its light forward onto the road.
    /// </summary>
    public const float PoolAcross = 0.8f, PoolStretch = 1.5f, PoolOut = 0.45f;

    /// <summary>
    /// A narrow street's pool (#2389): this share of the piece's radius and of its brightness, and the tight falloff (vertex
    /// alpha 0: brightness squared toward its rim) where a wide street's pool falls off softly (alpha 1). One lamp in a 4 m
    /// lane lit it from wall to wall, flat and orange (the S12 look audit, Lutry and Nyon's station footway).
    /// </summary>
    public const float NarrowPool = 0.65f, NarrowStrength = 0.55f;

    /// <summary>Whether a piece's head reaches out over the road on an arm (its pool shaped and pushed onto the road).</summary>
    public static bool ArmHead(StreetLightPiece piece) => Reach(piece) > 0f && piece != StreetLightPiece.OldTownBracket;

    /// <summary>The middle of a light's pool on the ground, from its foot and the way its head reaches.</summary>
    public static Vector3 PoolCentre(StreetLightPiece piece, Vector3 foot, Vector3 front) =>
        foot + front * (Reach(piece) + (ArmHead(piece) ? PoolOut * PoolAcross * PoolRadius(piece) : 0f));

    /// <summary>Whether a piece stands on the ground on a pole (collided), not on a wall or a cable.</summary>
    public static bool OnPole(StreetLightPiece piece) => piece is not (StreetLightPiece.OldTownBracket or StreetLightPiece.OldTownCable
        or StreetLightPiece.CityWall or StreetLightPiece.CobraDavit or StreetLightPiece.CobraSteel);

    /// <summary>A pole's collision column: its side at the foot and its height.</summary>
    public static (float Side, float Height) Column(StreetLightPiece piece) => piece switch
    {
        StreetLightPiece.CityLed or StreetLightPiece.CityTwin => (0.22f, CityHeight),
        StreetLightPiece.ResidentialLed => (0.16f, ResidentialHeight),
        StreetLightPiece.SuburbPost => (0.14f, PostHeight),
        StreetLightPiece.VillageConcrete => (0.24f, VillageHeight),
        StreetLightPiece.MountainWood => (0.24f, WoodHeight),
        StreetLightPiece.OldTownCandelabra => (0.34f, CandelabraHeight),
        _ => (0f, 0f),
    };

    private static readonly Part[][] All = Enum.GetValues<StreetLightPiece>().Select(p => Build(p, 10f)).ToArray();

    /// <summary>The parts of a piece (a cable's at a 10 m span; <see cref="PartsOf"/> for another).</summary>
    public static IReadOnlyList<Part> Parts(StreetLightPiece piece) => All[(int)piece];

    /// <summary>The parts of a light: a cable's for its own span, every other piece's shared list.</summary>
    public static IReadOnlyList<Part> PartsOf(in StreetLight light) =>
        light.Piece == StreetLightPiece.OldTownCable ? Build(light.Piece, light.Span) : All[(int)light.Piece];

    private static Part[] Build(StreetLightPiece piece, float span)
    {
        var p = new List<Part>();
        switch (piece)
        {
            case StreetLightPiece.CityLed: CityPole(p, twin: false); break;
            case StreetLightPiece.CityTwin: CityPole(p, twin: true); break;
            case StreetLightPiece.ResidentialLed: Residential(p); break;
            case StreetLightPiece.SuburbPost: Post(p); break;
            case StreetLightPiece.VillageConcrete: Village(p); break;
            case StreetLightPiece.MountainWood: Mountain(p); break;
            case StreetLightPiece.OldTownBracket: Bracket(p); break;
            case StreetLightPiece.OldTownCandelabra: Candelabra(p); break;
            case StreetLightPiece.OldTownCable: CableSpan(p, span); break;
            case StreetLightPiece.CityWall: Wall(p); break;
            case StreetLightPiece.CobraDavit: p.Add(new Part(OntarioFurniture.LensCentre(davit: true), OntarioFurniture.LensSize, Led)); break;
            case StreetLightPiece.CobraSteel: p.Add(new Part(OntarioFurniture.LensCentre(davit: false), OntarioFurniture.LensSize, Led)); break;
        }
        return p.ToArray();
    }

    /// <summary>A round pole as stacked square boxes narrowing from <paramref name="foot"/> to <paramref name="top"/> wide.</summary>
    private static void Tapered(List<Part> p, float y0, float height, float foot, float top, Color colour, int pieces = 3)
    {
        for (int k = 0; k < pieces; k++)
        {
            float a = y0 + height * k / pieces, b = y0 + height * (k + 1) / pieces;
            float w = foot + (top - foot) * (k + 0.5f) / pieces;
            p.Add(new Part(new Vector3(0, (a + b) * 0.5f, 0), new Vector3(w, b - a, w), colour));
        }
    }

    /// <summary>An arm from (0, <paramref name="y0"/>, 0) to (0, <paramref name="y1"/>, <paramref name="z1"/>): one box along it.</summary>
    private static void Arm(List<Part> p, float y0, float y1, float z1, float thick, Color colour)
    {
        float dy = y1 - y0, len = MathF.Sqrt(dy * dy + z1 * z1);
        // a turn about x tips +Z down: an arm rising towards +Z turns by minus its angle
        p.Add(new Part(new Vector3(0, (y0 + y1) * 0.5f, z1 * 0.5f), new Vector3(thick, thick, len), colour, Pitch: -MathF.Atan2(dy, z1)));
    }

    /// <summary>A flat LED head at (0, y, z): its shell and the lens underneath.</summary>
    private static void LedHead(List<Part> p, float y, float z, float length, float width)
    {
        p.Add(new Part(new Vector3(0, y, z), new Vector3(width, 0.08f, length), Head));
        p.Add(new Part(new Vector3(0, y - 0.045f, z), new Vector3(width * 0.8f, 0.015f, length * 0.8f), Warm));
    }

    private static void CityPole(List<Part> p, bool twin)
    {
        p.Add(new Part(new Vector3(0, 0.25f, 0), new Vector3(0.30f, 0.5f, 0.30f), Anthracite));   // the door box at its foot
        Tapered(p, 0.5f, CityHeight - 0.6f, 0.17f, 0.10f, Anthracite);
        Arm(p, CityHeight - 0.15f, CityHeight + 0.05f, 1.0f, 0.07f, Anthracite);
        LedHead(p, CityHeight + 0.05f, 1.35f, 0.70f, 0.32f);
        if (!twin) return;
        // the sidewalk's own head, lower, reaching back over the walkway
        // nearly level where it meets the head: 1.2 cm over the head's underside where it enters, its end 1 cm under the head's top
        // (#2310: rising more steeply, it ran 6 mm off one or the other)
        Arm(p, 4.43f, 4.505f, -0.7f, 0.05f, Anthracite);
        LedHead(p, 4.5f, -0.85f, 0.45f, 0.22f);
    }

    private static void Residential(List<Part> p)
    {
        Tapered(p, 0, ResidentialHeight - 0.2f, 0.13f, 0.08f, Steel);
        Arm(p, ResidentialHeight - 0.35f, ResidentialHeight, 0.55f, 0.06f, Steel);
        LedHead(p, ResidentialHeight, 0.75f, 0.50f, 0.24f);
    }

    private static void Post(List<Part> p)
    {
        Tapered(p, 0, PostHeight - 0.45f, 0.12f, 0.09f, Anthracite, pieces: 2);
        // a round post-top lantern: a collar, the lit cylinder, the hat
        p.Add(new Part(new Vector3(0, PostHeight - 0.42f, 0), new Vector3(0.16f, 0.06f, 0.16f), Anthracite));
        p.Add(new Part(new Vector3(0, PostHeight - 0.22f, 0), new Vector3(0.30f, 0.34f, 0.30f), Warm));
        p.Add(new Part(new Vector3(0, PostHeight - 0.02f, 0), new Vector3(0.46f, 0.06f, 0.46f), Anthracite));
        p.Add(new Part(new Vector3(0, PostHeight + 0.04f, 0), new Vector3(0.24f, 0.06f, 0.24f), Anthracite));
    }

    private static void Village(List<Part> p)
    {
        // a square tapered concrete mast, its weathered foot, a sloping steel arm, a small head
        p.Add(new Part(new Vector3(0, 0.3f, 0), new Vector3(0.25f, 0.6f, 0.25f), ConcreteDark));
        Tapered(p, 0.6f, VillageHeight - 0.5f, 0.23f, 0.13f, Concrete);
        Arm(p, VillageHeight - 0.5f, VillageHeight, 1.25f, 0.06f, Steel);
        LedHead(p, VillageHeight, 1.45f, 0.48f, 0.22f);
    }

    private static void Mountain(List<Part> p)
    {
        Tapered(p, 0, WoodHeight + 0.4f, 0.24f, 0.17f, Wood, pieces: 4);
        p.Add(new Part(new Vector3(0, 0.2f, 0), new Vector3(0.26f, 0.4f, 0.26f), WoodDark));   // the tarred foot
        // a steel bracket clamped to the pole, a small head under a little hat
        p.Add(new Part(new Vector3(0, WoodHeight - 0.25f, 0.13f), new Vector3(0.18f, 0.25f, 0.06f), Steel));
        Arm(p, WoodHeight - 0.3f, WoodHeight, 0.9f, 0.05f, Steel);
        p.Add(new Part(new Vector3(0, WoodHeight + 0.06f, 1.0f), new Vector3(0.36f, 0.06f, 0.36f), Head));
        p.Add(new Part(new Vector3(0, WoodHeight - 0.06f, 1.0f), new Vector3(0.24f, 0.18f, 0.24f), Warm));
    }

    /// <summary>A round old-town lantern hanging from (0, <paramref name="top"/>, <paramref name="z"/>): its hook, cap, lit glass and finial.</summary>
    private static void Lantern(List<Part> p, float top, float z, float scale = 1f)
    {
        p.Add(new Part(new Vector3(0, top - 0.06f * scale, z), new Vector3(0.05f, 0.12f * scale, 0.05f), Iron));
        p.Add(new Part(new Vector3(0, top - 0.16f * scale, z), new Vector3(0.40f * scale, 0.08f * scale, 0.40f * scale), Iron));
        p.Add(new Part(new Vector3(0, top - 0.24f * scale, z), new Vector3(0.28f * scale, 0.08f * scale, 0.28f * scale), Iron));
        p.Add(new Part(new Vector3(0, top - 0.47f * scale, z), new Vector3(0.30f * scale, 0.38f * scale, 0.30f * scale), Warm));
        p.Add(new Part(new Vector3(0, top - 0.70f * scale, z), new Vector3(0.20f * scale, 0.08f * scale, 0.20f * scale), Iron));
        p.Add(new Part(new Vector3(0, top - 0.78f * scale, z), new Vector3(0.06f, 0.08f * scale, 0.06f), Iron));
    }

    private static void Bracket(List<Part> p)
    {
        // the wall plate, the arm out from the wall with its scroll brace, the lantern at its end
        p.Add(new Part(new Vector3(0, BracketHeight - 0.15f, 0.02f), new Vector3(0.14f, 0.55f, 0.04f), Iron));
        p.Add(new Part(new Vector3(0, BracketHeight, 0.5f), new Vector3(0.05f, 0.05f, 1.0f), Iron));
        Arm(p, BracketHeight - 0.40f, BracketHeight, 0.6f, 0.035f, Iron);
        p.Add(new Part(new Vector3(0, BracketHeight + 0.06f, 0.92f), new Vector3(0.05f, 0.12f, 0.05f), Iron));
        Lantern(p, BracketHeight, 1.0f);
    }

    private static void Wall(List<Part> p)
    {
        // the wall plate, the arm rising a little out from the wall, the flat head at its end
        p.Add(new Part(new Vector3(0, WallHeight - 0.2f, 0.03f), new Vector3(0.16f, 0.4f, 0.06f), Anthracite));
        Arm(p, WallHeight - 0.25f, WallHeight, 1.0f, 0.06f, Anthracite);
        LedHead(p, WallHeight, Reach(StreetLightPiece.CityWall), 0.55f, 0.26f);
    }

    private static void Candelabra(List<Part> p)
    {
        // the cast foot, the fluted shaft, the collar, the lantern standing on it
        p.Add(new Part(new Vector3(0, 0.25f, 0), new Vector3(0.34f, 0.5f, 0.34f), Iron));
        p.Add(new Part(new Vector3(0, 0.55f, 0), new Vector3(0.24f, 0.1f, 0.24f), Iron));
        Tapered(p, 0.6f, CandelabraHeight - 1.5f, 0.14f, 0.10f, Iron, pieces: 2);
        p.Add(new Part(new Vector3(0, CandelabraHeight - 0.88f, 0), new Vector3(0.22f, 0.08f, 0.22f), Iron));
        p.Add(new Part(new Vector3(0, CandelabraHeight - 0.62f, 0), new Vector3(0.30f, 0.42f, 0.30f), Warm));
        p.Add(new Part(new Vector3(0, CandelabraHeight - 0.37f, 0), new Vector3(0.42f, 0.08f, 0.42f), Iron));
        p.Add(new Part(new Vector3(0, CandelabraHeight - 0.28f, 0), new Vector3(0.28f, 0.1f, 0.28f), Iron));
        p.Add(new Part(new Vector3(0, CandelabraHeight - 0.12f, 0), new Vector3(0.06f, 0.24f, 0.06f), Iron));
    }

    /// <summary>A cable from wall to wall <paramref name="span"/> apart along +Z, sagging to the pendant at its middle.</summary>
    private static void CableSpan(List<Part> p, float span)
    {
        // the eyes on the walls
        p.Add(new Part(new Vector3(0, CableHeight, 0.04f), new Vector3(0.08f, 0.08f, 0.08f), Iron));
        p.Add(new Part(new Vector3(0, CableHeight, span - 0.04f), new Vector3(0.08f, 0.08f, 0.08f), Iron));
        // the two halves of the cable, each a few straight pieces of its catenary-like sag
        const int pieces = 6;
        for (int k = 0; k < pieces; k++)
        {
            float t0 = (float)k / pieces, t1 = (float)(k + 1) / pieces;
            float y0 = CableHeight - 4 * CableSag * t0 * (1 - t0), y1 = CableHeight - 4 * CableSag * t1 * (1 - t1);
            float z0 = span * t0, z1 = span * t1, len = MathF.Sqrt((z1 - z0) * (z1 - z0) + (y1 - y0) * (y1 - y0));
            p.Add(new Part(new Vector3(0, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f), new Vector3(0.02f, 0.02f, len), Cable,
                Pitch: MathF.Atan2(y0 - y1, z1 - z0)));
        }
        // the pendant: a hanger, a wide flat shade, its lit underside
        float top = CableHeight - CableSag, mid = span * 0.5f;
        p.Add(new Part(new Vector3(0, top - PendantDrop * 0.5f, mid), new Vector3(0.03f, PendantDrop, 0.03f), Cable));
        p.Add(new Part(new Vector3(0, top - PendantDrop - 0.05f, mid), new Vector3(0.62f, 0.12f, 0.62f), Anthracite));
        p.Add(new Part(new Vector3(0, top - PendantDrop - 0.12f, mid), new Vector3(0.50f, 0.02f, 0.50f), Warm));
    }

    /// <summary>The height of a cable's pendant head above its feet.</summary>
    public const float PendantHeight = CableHeight - CableSag - PendantDrop - 0.12f;

    // ---- a tile's mesh ----------------------------------------------------------------------------

    /// <summary>A tile's street lights drawn: per building cell (<see cref="BuildingOcclusion.Cells"/>², by foot), the lights and their pools.</summary>
    public sealed record CellMeshes(PierMeshBuilder.MeshData?[] Lights, PoolData?[] Pools);

    /// <summary>A cell's pools: flat quads, UV -1..1 across each, the lamps' colour.</summary>
    public sealed record PoolData(Vector3[] Vertices, Color[] Colors, Vector2[] Uvs, int[] Indices);

    /// <summary>
    /// The lights' parts in one list per cell, and a quad under each for its pool, with the street trees' pits (#2289,
    /// <see cref="PitParts"/>) in the same cells; null when there are none.
    /// </summary>
    public static CellMeshes? Build(IReadOnlyList<StreetLight> lights, IReadOnlyList<StreetTree>? trees = null, float sink = 0.4f)
    {
        if (lights.Count == 0 && (trees == null || !trees.Any(t => t.Pit != TreePit.None))) return null;
        int cells = BuildingOcclusion.Cells;
        float cellM = 1000f / cells;
        var verts = new List<Vector3>?[cells * cells];
        var cols = new List<Color>?[cells * cells];
        var idx = new List<int>?[cells * cells];
        var pv = new List<Vector3>?[cells * cells];
        var pc = new List<Color>?[cells * cells];
        var pu = new List<Vector2>?[cells * cells];
        var pi = new List<int>?[cells * cells];
        foreach (var l in lights)
        {
            int c = Math.Clamp((int)(l.Foot.X / cellM), 0, cells - 1) + Math.Clamp((int)(l.Foot.Z / cellM), 0, cells - 1) * cells;
            var v = verts[c] ??= new(); var col = cols[c] ??= new(); var ix = idx[c] ??= new();
            var front = l.Front;
            var right = new Vector3(front.Z, 0, -front.X);   // a viewer facing the head has x on their right
            foreach (var part in PartsOf(l)) Box(v, col, ix, part, l.Foot, right, front, OnPole(l.Piece) ? sink : 0f);
            Pool(pv[c] ??= new(), pc[c] ??= new(), pu[c] ??= new(), pi[c] ??= new(), l);
        }
        if (trees != null)
            foreach (var t in trees)
            {
                if (t.Pit == TreePit.None || float.IsNaN(t.Y)) continue;
                int c = Math.Clamp((int)(t.X / cellM), 0, cells - 1) + Math.Clamp((int)(t.Z / cellM), 0, cells - 1) * cells;
                var v = verts[c] ??= new(); var col = cols[c] ??= new(); var ix = idx[c] ??= new();
                var front = new Vector3(t.AlongX, 0, t.AlongZ);
                if (front.LengthSquared() < 0.5f) front = Vector3.Forward;
                var right = new Vector3(front.Z, 0, -front.X);
                foreach (var part in PitParts(t.Pit)) Box(v, col, ix, part, new Vector3(t.X, t.Y, t.Z), right, front, 0f);
            }
        var meshes = new PierMeshBuilder.MeshData?[cells * cells];
        var pools = new PoolData?[cells * cells];
        for (int c = 0; c < meshes.Length; c++)
        {
            if (verts[c] is { } v) meshes[c] = new PierMeshBuilder.MeshData(v.ToArray(), cols[c]!.ToArray(), idx[c]!.ToArray());
            if (pv[c] is { } q) pools[c] = new PoolData(q.ToArray(), pc[c]!.ToArray(), pu[c]!.ToArray(), pi[c]!.ToArray());
        }
        return new CellMeshes(meshes, pools);
    }

    // ---- tree pits (#2289) ------------------------------------------------------------------------

    private static readonly Color GrateIron = Body(0.15f, 0.15f, 0.16f), GrateRib = Body(0.27f, 0.27f, 0.28f),
        Soil = Body(0.30f, 0.22f, 0.15f), Granite = Body(0.66f, 0.64f, 0.60f);

    private static readonly Part[] GrateParts = BuildPit(TreePit.Grate), SoilParts = BuildPit(TreePit.Soil);

    /// <summary>
    /// A tree pit's parts round its trunk, flush on the sidewalk (feet at its top, in the kerb's frame): a grate is an iron plate
    /// in a frame with ribs round the trunk's opening; a soil pit a square of earth behind a low granite edging.
    /// </summary>
    public static IReadOnlyList<Part> PitParts(TreePit pit) => pit switch
    {
        TreePit.Grate => GrateParts,
        TreePit.Soil => SoilParts,
        _ => Array.Empty<Part>(),
    };

    private static Part[] BuildPit(TreePit pit)
    {
        float s = StreetTreeLayout.PitSize, half = s * 0.5f;
        var p = new List<Part>();
        if (pit == TreePit.Grate)
        {
            // the plate's top just under the ribs (0.023 m): flush with them, its sides fought the frame's outer faces (#2310)
            p.Add(new Part(new Vector3(0, 0.011f, 0), new Vector3(s, 0.022f, s), GrateIron));
            // the frame and two rings of ribs, the trunk's opening bare
            foreach (float r in (ReadOnlySpan<float>)[half - 0.04f, 0.46f, 0.30f])
            {
                float w = r == half - 0.04f ? 0.08f : 0.05f;
                p.Add(new Part(new Vector3(0, 0.03f, r), new Vector3(r * 2 + w, 0.014f, w), GrateRib));
                p.Add(new Part(new Vector3(0, 0.03f, -r), new Vector3(r * 2 + w, 0.014f, w), GrateRib));
                p.Add(new Part(new Vector3(r, 0.03f, 0), new Vector3(w, 0.014f, r * 2 - w), GrateRib));
                p.Add(new Part(new Vector3(-r, 0.03f, 0), new Vector3(w, 0.014f, r * 2 - w), GrateRib));
            }
        }
        else
        {
            p.Add(new Part(new Vector3(0, 0.008f, 0), new Vector3(s - 0.16f, 0.016f, s - 0.16f), Soil));
            p.Add(new Part(new Vector3(0, 0.05f, half - 0.06f), new Vector3(s, 0.10f, 0.12f), Granite));
            p.Add(new Part(new Vector3(0, 0.05f, -half + 0.06f), new Vector3(s, 0.10f, 0.12f), Granite));
            p.Add(new Part(new Vector3(half - 0.06f, 0.05f, 0), new Vector3(0.12f, 0.10f, s - 0.24f), Granite));
            p.Add(new Part(new Vector3(-half + 0.06f, 0.05f, 0), new Vector3(0.12f, 0.10f, s - 0.24f), Granite));
        }
        return p.ToArray();
    }

    /// <summary>The trunks of the street trees in pits (#2289): a column each, collided like a lamp's pole.</summary>
    public static Vector3[] TrunkFaces(IReadOnlyList<StreetTree> trees, float sink = 0.4f)
    {
        var faces = new List<Vector3>();
        foreach (var t in trees)
        {
            if (!t.Collides || float.IsNaN(t.Y)) continue;
            float side = Math.Clamp(t.Height * 0.03f, 0.25f, 0.6f);
            StopFurniture.CollisionBox(new Part(new Vector3(0, 1.5f, 0), new Vector3(side, 3f, side), Colors.White),
                new Vector3(t.X, t.Y, t.Z), Vector3.Forward, Vector3.Right, sink, faces);
        }
        return faces.ToArray();
    }

    /// <summary>A light's pool: a quad under its head (an oval for an arm's head, <see cref="ArmHead"/>), tilted with the street's grade, its corners' UV at ±1.</summary>
    private static void Pool(List<Vector3> v, List<Color> c, List<Vector2> uv, List<int> ix, in StreetLight l)
    {
        float r = PoolRadius(l.Piece) * (l.Narrow ? NarrowPool : 1f);
        // an arm's head lights an oval stretch of the road; a lantern on a post or a wall a round patch
        float rAcross = ArmHead(l.Piece) ? r * PoolAcross : r, rAlong = ArmHead(l.Piece) ? rAcross * PoolStretch : r;
        var along = l.Along;
        var across = new Vector3(-along.Z, 0, along.X);
        var up = Vector3.Up * l.Grade * rAlong;   // along the street the ground climbs by its grade
        int start = v.Count;
        foreach (var (a, b) in (ReadOnlySpan<(float, float)>)[(-1, -1), (1, -1), (1, 1), (-1, 1)])
        {
            v.Add(l.Pool + along * (a * rAlong) + up * a + across * (b * rAcross));
            // alpha: 0 a narrow pool, 1 a wide one; a deck's a quarter in from either (the shader reads both)
            c.Add((Lamp(l.Piece).SrgbToLinear() * (l.Narrow ? NarrowStrength : 1f)) with { A = (l.Narrow ? 0f : 1f) + (l.Deck ? (l.Narrow ? 0.25f : -0.25f) : 0f) });
            uv.Add(new Vector2(a, b));
        }
        ix.Add(start); ix.Add(start + 1); ix.Add(start + 2);
        ix.Add(start); ix.Add(start + 2); ix.Add(start + 3);
    }

    /// <summary>
    /// A box mapped from a piece's frame (x right, y up, z front) to <paramref name="foot"/>: StopFurniture's mapping, its
    /// colour linear with the lamp mask kept in alpha. A part standing on the ground runs <paramref name="sink"/> below it.
    /// </summary>
    private static void Box(List<Vector3> verts, List<Color> cols, List<int> idx, Part part, Vector3 foot, Vector3 right, Vector3 front, float sink)
    {
        var h = part.Size * 0.5f;
        var centre = part.Centre;
        if (sink > 0f && centre.Y - h.Y <= 0.001f)
        {
            centre.Y -= sink * 0.5f;
            h.Y += sink * 0.5f;
        }
        var turn = part.Turn;
        var colour = part.Colour.SrgbToLinear() with { A = part.Colour.A };
        Vector3 Map(Vector3 q) => foot + right * q.X + Vector3.Up * q.Y + front * q.Z;
        ReadOnlySpan<(Vector3 N, Vector3 U, Vector3 V)> faces =
        [
            (Vector3.Right, Vector3.Back, Vector3.Up), (Vector3.Left, Vector3.Forward, Vector3.Up),
            (Vector3.Up, Vector3.Right, Vector3.Forward), (Vector3.Down, Vector3.Right, Vector3.Back),
            (Vector3.Back, Vector3.Left, Vector3.Up), (Vector3.Forward, Vector3.Right, Vector3.Up),
        ];
        foreach (var (n, u, w) in faces)
        {
            float hn = Mathf.Abs(n.Dot(h)), hu = Mathf.Abs(u.Dot(h)), hv = Mathf.Abs(w.Dot(h));
            var c = n * hn;
            int start = verts.Count;
            foreach (var (a, b) in (ReadOnlySpan<(float, float)>)[(-1, -1), (1, -1), (1, 1), (-1, 1)])
            {
                verts.Add(Map(centre + turn * (c + u * (a * hu) + w * (b * hv))));
                cols.Add(colour);
            }
            idx.Add(start); idx.Add(start + 2); idx.Add(start + 1);
            idx.Add(start); idx.Add(start + 3); idx.Add(start + 2);
        }
    }

    /// <summary>The poles' collision: one column box each from <paramref name="sink"/> below the foot to the pole's height (players, vehicles and bots).</summary>
    public static Vector3[] CollisionFaces(IReadOnlyList<StreetLight> lights, float sink = 0.4f)
    {
        var faces = new List<Vector3>();
        foreach (var l in lights)
        {
            if (!OnPole(l.Piece)) continue;
            var (side, height) = Column(l.Piece);
            var right = new Vector3(l.Front.Z, 0, -l.Front.X);
            StopFurniture.CollisionBox(new Part(new Vector3(0, height * 0.5f, 0), new Vector3(side, height, side), Colors.White),
                l.Foot, l.Front, right, sink, faces);
        }
        return faces.ToArray();
    }

    // ---- nodes ------------------------------------------------------------------------------------

    /// <summary>The shared pool material (additive, at night only).</summary>
    public static ShaderMaterial PoolMaterial() =>
        new() { Shader = GD.Load<Shader>("res://shaders/street_light_pool.gdshader") };

    /// <summary>The lamps' prop material: the style's, steady (no flicker), lit at night by <c>glow_base</c>.</summary>
    public static ShaderMaterial LampMaterial()
    {
        var m = Styles.StyleKit.Material(Styles.MaterialRole.Prop);
        m.SetShaderParameter("flicker", 0f);
        m.SetShaderParameter("glow_base", 2.2f);
        return m;
    }

    /// <summary>A cell's mesh: its lights with <paramref name="lamp"/> and their pools with <paramref name="pool"/>, two surfaces.</summary>
    public static ArrayMesh? CellMesh(PierMeshBuilder.MeshData? lights, PoolData? pools, Material lamp, Material? pool)
    {
        if (lights == null) return null;
        var mesh = ChunkNode.ToPropMesh(lights, lamp);
        if (pools != null && pool != null)
        {
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = pools.Vertices;
            arrays[(int)Mesh.ArrayType.Color] = pools.Colors;
            arrays[(int)Mesh.ArrayType.TexUV] = pools.Uvs;
            arrays[(int)Mesh.ArrayType.Index] = pools.Indices;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, pool);
        }
        return mesh;
    }

    private static Material? _lamp;
    private static ShaderMaterial? _pool;

    /// <summary>One piece as a node (the model viewer): its mesh, its pool under it.</summary>
    public static MeshInstance3D Node(StreetLightPiece piece, float span = 10f)
    {
        var front = Vector3.Back;
        var foot = Vector3.Zero;
        var light = piece == StreetLightPiece.OldTownCable
            ? new StreetLight(piece, foot, front, span, foot + front * span * 0.5f, Vector3.Right, 0)
            : new StreetLight(piece, foot, front, 0, PoolCentre(piece, foot, front), Vector3.Right, 0);
        var cells = Build([light])!;
        int c = Array.FindIndex(cells.Lights, m => m != null);
        return new MeshInstance3D
        {
            Name = piece.ToString(),
            Mesh = CellMesh(cells.Lights[c], cells.Pools[c], _lamp ??= LampMaterial(), _pool ??= PoolMaterial()),
        };
    }

    /// <summary>A cobra head's lit lens and pool on the Ontario furniture pole that carries it (the viewer).</summary>
    private static Node3D Cobra(StreetLightPiece piece)
    {
        var root = new Node3D { Name = piece.ToString() };
        // the pole as the world sets it, its foot buried: its underside would lie in the pool's quad on the ground (#2548)
        var pole = OntarioFurniture.PlacedNode(piece == StreetLightPiece.CobraDavit ? OntarioPiece.WoodPoleLight : OntarioPiece.LightSingle);
        pole.Position = Vector3.Down * OntarioFurniture.Sink;
        root.AddChild(pole);
        root.AddChild(Node(piece));
        return root;
    }

    [Showcase("World", "Street lights")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        foreach (var piece in Enum.GetValues<StreetLightPiece>())
            if (piece is StreetLightPiece.CobraDavit or StreetLightPiece.CobraSteel)
                yield return (piece.ToString(), () => Cobra(piece));   // the lens and pool on their Ontario pole
            else if (piece != StreetLightPiece.OldTownCable) yield return (piece.ToString(), () => Node(piece));
        yield return ("OldTownCable (8 m lane)", () => Node(StreetLightPiece.OldTownCable, 8f));
        yield return ("OldTownCable (14 m street)", () => Node(StreetLightPiece.OldTownCable, 14f));
        // a lane between two walls: two brackets staggered and a cable across
        yield return ("Old town lane", () =>
        {
            var root = new Node3D { Name = "OldTownLane" };
            var a = Node(StreetLightPiece.OldTownBracket);
            a.Position = new Vector3(-4, 0, 0);
            a.RotationDegrees = new Vector3(0, 90, 0);   // out of the west wall, towards +X
            root.AddChild(a);
            var b = Node(StreetLightPiece.OldTownBracket);
            b.Position = new Vector3(4, 0, 12);
            b.RotationDegrees = new Vector3(0, -90, 0);
            root.AddChild(b);
            var cable = Node(StreetLightPiece.OldTownCable, 8f);
            cable.Position = new Vector3(-4, 0, 6);
            cable.RotationDegrees = new Vector3(0, 90, 0);
            root.AddChild(cable);
            return root;
        });
    }
}

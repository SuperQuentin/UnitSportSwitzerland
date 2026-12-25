using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The street signs (#2462) in the model viewer: a corner block where two streets meet, each street's name on its wall
/// and the house numbers by the doors, in Geneva's, Vaud's and the Swiss plates; and a junction where a one-way street
/// starts and another ends. Placed by the game's own plan (<see cref="StreetSignPlan"/>) from a made-up junction and
/// addresses, drawn by its builder. The block stands in the south-east corner of the junction at the origin.
/// </summary>
public static class StreetSignShowcase
{
    private const float Ground = 500f, Middle = 500f;

    [Showcase("Terrain", "Street signs")]
    private static IEnumerable<(string, Func<Node3D>)> Samples()
    {
        yield return ("Geneva corner, two streets and numbers", () => Corner("GE", "Rue de la Navigation", "Rue de Berne", "12", "14bis"));
        yield return ("Vaud corner, a long name", () => Corner("VD", "Avenue de la Confédération", "Chemin des Bruyères", "3", "5"));
        yield return ("Zürich corner", () => Corner("ZH", "Seefeldstrasse", "Kreuzstrasse", "41", "43"));
        // #2771: two official languages, and a name too long for one line
        yield return ("Biel/Bienne corner, both languages", () => Corner("BE", "Salzhausstrasse / Rue de la Gabelle", "Fischerweg / Chemin des Pêcheurs", "7", "9"));
        yield return ("Lausanne corner, the longest name", () => Corner("VD", "Chemin Général Charles-Jules-Guiguer-de-Prangins", "Chemin des Bruyères", "2", "4"));
        yield return ("One-way street starts, another ends", OneWays);
        // the zone signs (#2523): each panel, then a junction where a side street enters a zone
        yield return ("Zone panels, German", () => Panels(""));
        yield return ("Zone panels, French (Vaud)", () => Panels("VD"));
        yield return ("Zone 30 entry at a side street", () => ZoneJunction(RoadZone.Zone30, ""));
        yield return ("Begegnungszone at a side street (Geneva)", () => ZoneJunction(RoadZone.Encounter, "GE"));
        yield return ("Fussgängerzone at a side street", () => ZoneJunction(RoadZone.Pedestrian, ""));
    }

    /// <summary>Every zone sign side by side, entries in front, ends behind them.</summary>
    private static Node3D Panels(string canton)
    {
        var posts = new List<PostSign>();
        for (int k = (int)StreetSignKind.Zone30; k <= (int)StreetSignKind.Urban50End; k++)
        {
            int i = k - (int)StreetSignKind.Zone30;
            posts.Add(new PostSign((StreetSignKind)k, new Vector3(Middle + (i / 2 - 2) * 1.2f, Ground, Middle + (i % 2) * 1.5f), new Vector3(0, 0, -1)));
        }
        var node = new Node3D();
        var plates = StyleKit.Material(MaterialRole.Prop);
        plates.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(plates);
        if (StreetSignBuilder.Build([], [], posts, PlateStyle.Of(canton), plates, ShopSignAtlas.Material(node)) is { } signs)
        {
            signs.Position = new Vector3(-Middle, -Ground, -Middle);
            node.AddChild(signs);
        }
        return node;
    }

    /// <summary>A main road east-west (no zone, 50) and a side street going south into a zone: its entry and its end.</summary>
    private static Node3D ZoneJunction(RoadZone zone, string canton)
    {
        var side = Seg(new(0, 0), new(0, 24), 0);
        side = Zoned(side, zone, 30);
        var roads = Roads(Zoned(Seg(new(-24, 0), new(0, 0), 0), RoadZone.None, 50), Zoned(Seg(new(0, 0), new(24, 0), 0), RoadZone.None, 50), side);
        return Scene(canton, roads, [], null, []);
    }

    private static RoadSegment Zoned(RoadSegment s, RoadZone zone, byte kmh) => new()
    {
        Class = s.Class, Width = s.Width, Points = s.Points,
        Attributes = s.Attributes with { Zone = zone, SpeedForward = kmh, SpeedBackward = kmh },
    };

    /// <summary>A block in the corner of two streets, a door on each front, the names on the walls by the corner.</summary>
    private static Node3D Corner(string canton, string east, string south, string numberEast, string numberSouth)
    {
        var roads = Roads(Seg(new(0, 0), new(16, 0), 0), Seg(new(0, 0), new(0, 16), 0), Seg(new(0, 0), new(-16, 0), 0));
        var block = Box(5, 5, 15, 15, 8, 7);
        var addresses = new AddressTile
        {
            Streets = [east, south],
            Entrances =
            [
                new Entrance(7, 0, numberEast, Middle + 10, Middle + 5),
                new Entrance(7, 1, numberSouth, Middle + 5, Middle + 11),
            ],
        };
        var doors = new[]
        {
            new DoorSpot(0, new Vector3(Middle + 10, Ground, Middle + 4.97f), new Vector3(0, 0, -1), 1.2f, 2.3f) { Kind = BuildingKind.Apartment },
            new DoorSpot(0, new Vector3(Middle + 4.97f, Ground, Middle + 11), new Vector3(-1, 0, 0), 1.2f, 2.3f) { Kind = BuildingKind.Apartment, Slot = 1 },
        };
        return Scene(canton, roads, [block], addresses, doors);
    }

    /// <summary>A junction: a one-way street leaving east (its sign), one coming in from the north and ending (no entry).</summary>
    private static Node3D OneWays()
    {
        var roads = Roads(Seg(new(0, 0), new(16, 0), +1), Seg(new(0, -16), new(0, 0), +1), Seg(new(0, 0), new(-16, 0), 0));
        return Scene("", roads, [], null, []);
    }

    private static Node3D Scene(string canton, RoadTile roads, List<Building> buildings, AddressTile? addresses, DoorSpot[] doors)
    {
        var node = new Node3D();
        var shift = new Vector3(-Middle, -Ground, -Middle);
        if (buildings.Count > 0)
        {
            var tile = new BuildingTile { Id = new TileId(2500, 1118), Buildings = buildings };
            var material = StyleKit.Material(MaterialRole.Building);
            FogUniforms.Apply(material);
            node.AddChild(new MeshInstance3D { Mesh = ChunkNode.ToArrayMesh(BuildingMeshBuilder.Build(tile, doors, StyleKit.Detail)!, material), Position = shift });
        }
        var signDoors = doors.Select(d => new SignDoor(d.Index, d.Position, d.Outward, d.Width, d.Height, d.Slot == 0, d.Vehicle)).ToArray();
        var grids = StreetSignBuilder.GridsOf(buildings);
        var names = StreetSignPlan.Names(roads, buildings, addresses, signDoors, grids);
        var numbers = StreetSignPlan.Numbers(buildings, addresses, signDoors, grids);
        var posts = StreetSignPlan.OneWays(roads);
        posts.AddRange(StreetSignPlan.Zones(roads));
        var plates = StyleKit.Material(MaterialRole.Prop);
        plates.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(plates);
        if (StreetSignBuilder.Build(names, numbers, posts, PlateStyle.Of(canton), plates, ShopSignAtlas.Material(node)) is { } signs)
        {
            signs.Position = shift;
            node.AddChild(signs);
        }
        // the carriageways, flat grey, so the corner reads as one
        var road = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.43f, 0.45f) };
        node.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(32, 0.05f, 7f) }, MaterialOverride = road, Position = new Vector3(0, -0.03f, 0) });
        node.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(7f, 0.05f, 32) }, MaterialOverride = road, Position = new Vector3(0, -0.03f, 0) });
        return node;
    }

    private static RoadSegment Seg(Vector2 a, Vector2 b, sbyte oneWay) => new()
    {
        Class = RoadClass.Minor, Width = 7f,
        Points = [Middle + a.X, Ground, Middle + a.Y, Middle + b.X, Ground, Middle + b.Y],
        Attributes = new RoadAttributes(Flags: RoadAttrFlags.Urban, OneWay: oneWay),
    };

    private static RoadTile Roads(params RoadSegment[] segs) => new()
    {
        Segments = segs.ToList(),
        Junctions =
        [
            new RoadJunction
            {
                Vertices = [Middle - 3.5f, Ground, Middle - 3.5f, Middle + 3.5f, Ground, Middle - 3.5f, Middle + 3.5f, Ground, Middle + 3.5f, Middle - 3.5f, Ground, Middle + 3.5f],
                Indices = [0, 1, 2, 0, 2, 3],
            },
        ],
    };

    /// <summary>A flat-roofed block from (x0, z0) to (x1, z1) off the junction, <paramref name="h"/> high.</summary>
    private static Building Box(float x0, float z0, float x1, float z1, float h, uint egid)
    {
        x0 += Middle; x1 += Middle; z0 += Middle; z1 += Middle;
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) => t.AddRange([a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z]);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }
        Vector3 P(float x, float y, float z) => new(x, Ground + y, z);
        Quad(P(x0, 0, z0), P(x1, 0, z0), P(x1, h, z0), P(x0, h, z0));
        Quad(P(x1, 0, z0), P(x1, 0, z1), P(x1, h, z1), P(x1, h, z0));
        Quad(P(x1, 0, z1), P(x0, 0, z1), P(x0, h, z1), P(x1, h, z1));
        Quad(P(x0, 0, z1), P(x0, 0, z0), P(x0, h, z0), P(x0, h, z1));
        Quad(P(x0, h, z0), P(x1, h, z0), P(x1, h, z1), P(x0, h, z1));
        return new Building { Kind = BuildingKind.Apartment, Egid = egid, YearBuilt = 1905, Floors = 5, MinY = Ground, MaxY = Ground + h, Triangles = t.ToArray() };
    }
}

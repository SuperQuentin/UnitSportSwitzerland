using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Street ground detail (#2276) for the model viewer (--models, docs/notes/avatar/model-viewer.md): hand-made tiles
/// drawn by the game's own <see cref="RoadMeshBuilder"/> and road shader, so what shows is what the tiles get: an old
/// town's lanes (setts, paved sidewalks, covers and grates: an old town's settlement map, S1's class, #2296), a town street (asphalt, covers in its lanes, grates at its kerbs) and a square's paving.
/// </summary>
public static class StreetGroundShowcase
{
    [Showcase("World", "Street ground")]
    private static IEnumerable<(string, Func<Node3D>)> Grounds() =>
    [
        ("Old town lanes (setts, paved sidewalks)", () => Scene(OldTown(), SettlementClass.OldTown)),
        ("Town street (covers, grates)", () => Scene(TownStreet(), SettlementClass.CityCentre)),
        ("Square (paving stones)", () => Scene(Square(), SettlementClass.CityCentre)),
    ];

    private const float X0 = 450f, Z0 = 450f;

    private static readonly RoadSide Walk = new(SidewalkDm: 18, KerbCm: 12);

    private static RoadSegment Street(RoadClass cls, float width, bool sidewalks, Vector2 a, Vector2 b)
    {
        int n = Math.Max(1, (int)(a.DistanceTo(b) / 5f));
        var p = new float[(n + 1) * 3];
        for (int i = 0; i <= n; i++)
        {
            var q = a.Lerp(b, i / (float)n);
            p[i * 3] = q.X; p[i * 3 + 1] = 0f; p[i * 3 + 2] = q.Y;
        }
        return new RoadSegment
        {
            Class = cls, Surface = RoadSurface.Paved, Width = width, Points = p,
            Attributes = new RoadAttributes(Flags: RoadAttrFlags.Urban, Left: sidewalks ? Walk : default, Right: sidewalks ? Walk : default),
        };
    }

    /// <summary>Ten parallel lanes 15 m apart over 160 m: some 1600 m of narrow street round the middle cell.
    /// Parallel, never crossing: crossing ribbons without a junction would overlap and fight.</summary>
    private static RoadTile OldTown()
    {
        var segs = new List<RoadSegment>();
        for (int k = 0; k < 10; k++)
        {
            float o = k * 15f;
            segs.Add(k % 2 == 0
                ? Street(RoadClass.Minor, 4.5f, true, new(X0, Z0 + o), new(X0 + 160f, Z0 + o))
                : Street(RoadClass.Lane, 3.5f, true, new(X0, Z0 + o), new(X0 + 160f, Z0 + o)));
        }
        return Tile(segs.ToArray());
    }

    private static RoadTile TownStreet() => Tile(Street(RoadClass.Road, 7f, true, new(X0, Z0), new(X0 + 80f, Z0)));

    private static RoadTile Square() => Tile(Street(RoadClass.Square, 14f, false, new(X0, Z0), new(X0 + 30f, Z0)));

    private static RoadTile Tile(params RoadSegment[] segments) => new() { Id = new TileId(0, 0), Segments = [.. segments] };

    private static Node3D Scene(RoadTile tile, SettlementClass place)
    {
        var root = new Node3D();
        var material = StyleKit.Material(MaterialRole.Road);
        FogUniforms.Apply(material);
        if (RoadMeshBuilder.Build(tile, null, StyleKit.Detail, (_, _) => 0f, SettlementMap.Uniform(tile.Id, place)) is { } data)
            root.AddChild(new MeshInstance3D { Mesh = ChunkNode.ToArrayMesh(data, material) });
        // the model at the viewer's origin
        foreach (var child in root.GetChildren().OfType<Node3D>()) child.Position = new Vector3(-X0, 0, -Z0);
        return root;
    }
}

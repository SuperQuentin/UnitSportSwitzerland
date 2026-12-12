using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Road bridges (#2194) for the model viewer (--models, docs/notes/avatar/model-viewer.md): hand-made
/// tiles drawn by the game's own <see cref="RoadMeshBuilder"/> over a little ground of their own, so
/// the piers and abutments have something to stand on.
/// </summary>
public static class BridgeShowcase
{
    [Showcase("Terrain", "Bridge")]
    private static IEnumerable<(string, Func<Node3D>)> Bridges() =>
    [
        // the two carriageways' decks side by side, 1.4 m between their paved edges (TLM's shifted pair), over a valley
        ("Motorway viaduct, twin decks", () => Scene(TwinViaduct(), Valley(bank: 20.5f, depth: 18f, length: 150f))),
        // a road over a motorway: a pier in the median, abutments on the banks of the cutting
        ("Overpass over a motorway", () => Scene(Overpass(), Flat)),
        ("Ramp bridge, curved", () => Scene(Ramp(), Valley(bank: 6f, depth: 3f, length: 60f))),
        ("Road bridge over a stream", () => Scene(RoadBridge(), Valley(bank: 6.5f, depth: 5f, length: 40f))),
    ];

    private const float X0 = 400f, Z0 = 500f;

    private static RoadSegment Line(RoadClass cls, float width, RoadFlags flags, sbyte oneWay, params Vector3[] pts)
    {
        var p = new float[pts.Length * 3];
        for (int i = 0; i < pts.Length; i++) { p[i * 3] = pts[i].X; p[i * 3 + 1] = pts[i].Y; p[i * 3 + 2] = pts[i].Z; }
        return new RoadSegment
        {
            Class = cls, Surface = RoadSurface.Paved, Flags = flags, Width = width, Points = p,
            Attributes = new RoadAttributes(OneWay: oneWay, Layer: (sbyte)((flags & RoadFlags.Bridge) != 0 ? 1 : 0)),
        };
    }

    /// <summary>A straight line from a to b, a point every 5 m, at height y.</summary>
    private static Vector3[] Straight(Vector2 a, Vector2 b, float y)
    {
        int n = Math.Max(1, (int)(a.DistanceTo(b) / 5f));
        return [.. Enumerable.Range(0, n + 1).Select(i => { var p = a.Lerp(b, i / (float)n); return new Vector3(p.X, y, p.Y); })];
    }

    private static RoadTile TwinViaduct()
    {
        const float Half = 10.5f * 0.5f + 0.7f;   // the centres 11.9 m apart
        const float Len = 150f, Y = 24f;
        return Tile(
            Line(RoadClass.Motorway, 10.5f, RoadFlags.Bridge | RoadFlags.Divided, 1, Straight(new(X0, Z0 - Half), new(X0 + Len, Z0 - Half), Y)),
            Line(RoadClass.Motorway, 10.5f, RoadFlags.Bridge | RoadFlags.Divided, 1, Straight(new(X0 + Len, Z0 + Half), new(X0, Z0 + Half), Y)));
    }

    private static RoadTile Overpass()
    {
        const float Y = 6.9f;
        // the motorway below, at grade, along z, a 3.75 m median (ASTRA 11001: 3 m standard); the road across it along x
        return Tile(
            Line(RoadClass.Major, 9f, RoadFlags.Bridge, 0, Straight(new(X0, Z0), new(X0 + 60f, Z0), Y)),
            Line(RoadClass.Motorway, 10.5f, RoadFlags.Divided, 1, Straight(new(X0 + 30f - 7.125f, Z0 - 60f), new(X0 + 30f - 7.125f, Z0 + 60f), 0f)),
            Line(RoadClass.Motorway, 10.5f, RoadFlags.Divided, 1, Straight(new(X0 + 30f + 7.125f, Z0 + 60f), new(X0 + 30f + 7.125f, Z0 - 60f), 0f)));
    }

    private static RoadTile Ramp()
    {
        // a quarter turn of 60 m radius, rising off the ground and back
        var pts = Enumerable.Range(0, 25).Select(i =>
        {
            float a = i / 24f * Mathf.Pi * 0.5f;
            return new Vector3(X0 + 60f * Mathf.Sin(a), 9f, Z0 + 60f - 60f * Mathf.Cos(a));
        }).ToArray();
        return Tile(Line(RoadClass.Ramp, 5.8f, RoadFlags.Bridge | RoadFlags.Divided, 1, pts));
    }

    private static RoadTile RoadBridge() =>
        Tile(Line(RoadClass.Road, 6f, RoadFlags.Bridge, 0, Straight(new(X0, Z0), new(X0 + 40f, Z0), 8f)));

    private static RoadTile Tile(params RoadSegment[] segments) => new() { Id = new TileId(0, 0), Segments = [.. segments] };

    private static readonly BridgeBuilder.GroundAt Flat = (_, _) => 0f;

    /// <summary>A valley across x, <paramref name="length"/> wide: its banks at <paramref name="bank"/>, its floor <paramref name="depth"/> below them.</summary>
    private static BridgeBuilder.GroundAt Valley(float bank, float depth, float length) => (x, z) =>
        bank - depth * Mathf.Sin(Math.Clamp((x - X0) / length, 0f, 1f) * Mathf.Pi);

    private static Node3D Scene(RoadTile tile, BridgeBuilder.GroundAt ground)
    {
        var root = new Node3D();
        var material = StyleKit.Material(MaterialRole.Road);
        FogUniforms.Apply(material);
        if (RoadMeshBuilder.Build(tile, null, StyleKit.Detail, ground) is { } data)
            root.AddChild(new MeshInstance3D { Mesh = ChunkNode.ToArrayMesh(data, material) });
        root.AddChild(Ground(tile, ground));
        // the model at the viewer's origin
        foreach (var child in root.GetChildren().OfType<Node3D>()) child.Position = new Vector3(-X0, 0, -Z0);
        return root;
    }

    /// <summary>The sample's ground, a 3 m grid of grass round the bridges, a little over the viewer's own floor.</summary>
    private static MeshInstance3D Ground(RoadTile tile, BridgeBuilder.GroundAt ground)
    {
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (var seg in tile.Segments.Where(s => (s.Flags & RoadFlags.Bridge) != 0))
            for (int i = 0; i < seg.PointCount; i++)
            {
                minX = Math.Min(minX, seg.Points[i * 3]); maxX = Math.Max(maxX, seg.Points[i * 3]);
                minZ = Math.Min(minZ, seg.Points[i * 3 + 2]); maxZ = Math.Max(maxZ, seg.Points[i * 3 + 2]);
            }
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetColor(new Color(0.42f, 0.56f, 0.30f));
        const float Step = 3f;
        for (float x = minX - 15f; x < maxX + 15f; x += Step)
            for (float z = minZ - 20f; z < maxZ + 20f; z += Step)
            {
                Vector3 P(float px, float pz) => new(px, ground(px, pz) + 0.03f, pz);
                st.AddVertex(P(x, z)); st.AddVertex(P(x + Step, z)); st.AddVertex(P(x, z + Step));
                st.AddVertex(P(x + Step, z)); st.AddVertex(P(x + Step, z + Step)); st.AddVertex(P(x, z + Step));
            }
        st.GenerateNormals();
        return new MeshInstance3D
        {
            Mesh = st.Commit(),
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled },
        };
    }
}

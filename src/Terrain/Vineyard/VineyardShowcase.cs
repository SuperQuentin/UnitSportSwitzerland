using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Village;

namespace UnitSport.Terrain.Vineyard;

/// <summary>The vineyards' pieces in the model viewer (#2530): the vine row module, a parcel of rows, terrace walls and steps.</summary>
public static class VineyardShowcase
{
    private static Material Prop()
    {
        var material = UnitSport.Styles.StyleKit.Material(UnitSport.Styles.MaterialRole.Prop);
        material.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(material);
        return material;
    }

    private static Node3D Rows(int rows, float length, float spacing, float grade)
    {
        var list = new List<VineRow>();
        for (int r = 0; r < rows; r++)
        {
            float z = (r - (rows - 1) * 0.5f) * spacing;
            int n = Math.Max(1, (int)MathF.Round(length / VineyardPlan.ModuleM));
            for (int m = 0; m < n; m++)
            {
                float x0 = -length * 0.5f + m * length / n, x1 = x0 + length / n;
                // a slope down +Z: each row a step lower, level along itself
                float y = -z * grade;
                list.Add(new VineRow(new Vector3(x0, y, z), new Vector3(x1, y, z), (byte)(r * 37 + m * 11), (r + m) % 2 == 1));
            }
        }
        var cells = VineyardBuilder.Pack(list);
        var root = new Node3D();
        UnitSport.Styles.RealPlants.Prepare();
        foreach (var multi in VineyardBuilder.MultiMeshes(cells, Prop(), UnitSport.Styles.RealPlants.Vines?[0].Mesh))
            if (multi != null) root.AddChild(new MultiMeshInstance3D { Multimesh = multi });
        return root;
    }

    private static Node3D Pieces(Action<VillagePieces.Geo> draw)
    {
        var g = new VillagePieces.Geo { Collision = false };
        draw(g);
        if (g.Indices.Count == 0) return new Node3D();
        return new MeshInstance3D { Mesh = ChunkNode.ToPropMesh(new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray()), Prop()) };
    }

    /// <summary>A wall or steps as the applied style builds them.</summary>
    private static Node3D Masonry(Action<VillagePieces.Geo> draw, Action<RealGeo> real)
    {
        UnitSport.Styles.RealPlants.Prepare();
        if (!UnitSport.Styles.RealPlants.On) return Pieces(draw);
        var r = RealGeo.New();
        real(r);
        return new MeshInstance3D { Mesh = r.Onto(null) };
    }

    /// <summary>A curved terrace wall, its foot on a lower terrace and its top on the next.</summary>
    private static TerraceWall Wall(float length, float tall)
    {
        int n = 7;
        var front = new Vector2[n];
        var back = new Vector2[n];
        var foot = new float[n];
        var top = new float[n];
        for (int i = 0; i < n; i++)
        {
            float x = -length * 0.5f + i * length / (n - 1);
            float bend = 0.04f * x * x / length;
            front[i] = new Vector2(x, bend);
            back[i] = new Vector2(x, bend - 1.4f);
            foot[i] = -0.1f * x / length;
            top[i] = foot[i] + tall + 0.15f * MathF.Sin(i);
        }
        return new TerraceWall(front, back, foot, top);
    }

    [Showcase("Vineyard")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Models()
    {
        yield return ("Vine row module", () => Rows(1, VineyardPlan.ModuleM, 1.7f, 0f));
        yield return ("Vine rows on a slope", () => Rows(8, 18f, 1.7f, 0.35f));
        yield return ("Terrace wall (Lavaux)", () => Masonry(g => VineyardPieces.Wall(g, Wall(10f, 2.2f), valais: false), r => VineyardPieces.RealWall(r, Wall(10f, 2.2f), valais: false)));
        yield return ("Terrace wall (Valais)", () => Masonry(g => VineyardPieces.Wall(g, Wall(10f, 3.2f), valais: true), r => VineyardPieces.RealWall(r, Wall(10f, 3.2f), valais: true)));
        var steps = new VineSteps(Vector2.Zero, 0f, new Vector2(1, 0), 5f, 2.2f, 1.2f);
        yield return ("Steps up a vineyard path", () => Masonry(g => VineyardPieces.Steps(g, steps), r => VineyardPieces.RealSteps(r, steps)));
    }
}

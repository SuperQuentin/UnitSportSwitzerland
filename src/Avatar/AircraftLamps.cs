using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// An aircraft's lamps as points of light (#2927, <c>shaders/aircraft_lamp.gdshader</c>): a few pixels across from afar whatever the lens, dim
/// by day, and a landing light only from in front. One mesh per kind and one material for every aircraft; nothing is set while they fly.
/// </summary>
public static class AircraftLamps
{
    public enum Kind { Red, Green, White, Beacon, Strobe, Landing }

    private static readonly ArrayMesh?[] Meshes = new ArrayMesh?[6];
    private static ShaderMaterial? _material;

    /// <summary>A lamp of its own node, its beam (a landing light's) along −Z and a little down, as an aircraft's nose points.</summary>
    public static MeshInstance3D Make(Kind kind, string name, Vector3 at = default) => new()
    {
        Name = name, Position = at, Mesh = Meshes[(int)kind] ??= Build(kind), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        MaterialOverride = _material ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/aircraft_lamp.gdshader") },
    };

    private static ArrayMesh Build(Kind kind)
    {
        var (colour, px) = kind switch
        {
            Kind.Red => (new Color(1f, 0.1f, 0.08f), 4f),
            Kind.Green => (new Color(0.1f, 1f, 0.2f), 4f),
            Kind.White => (new Color(1f, 1f, 0.95f), 4f),
            Kind.Beacon => (new Color(1f, 0.1f, 0.08f), 5f),
            Kind.Strobe => (new Color(1f, 1f, 1f), 7f),
            _ => (new Color(1f, 0.97f, 0.88f), 15f),
        };
        var corners = new Vector2[] { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) };
        // nose up on the glide path or level on the runway: the beam meets the ground some way ahead
        var beam = new Vector3(0f, -0.07f, -1f).Normalized();
        var what = new Vector2(kind == Kind.Landing ? 1f : 0f, px);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[4];
        arrays[(int)Mesh.ArrayType.Normal] = new[] { beam, beam, beam, beam };
        arrays[(int)Mesh.ArrayType.Color] = new[] { colour, colour, colour, colour };
        arrays[(int)Mesh.ArrayType.TexUV] = corners;
        arrays[(int)Mesh.ArrayType.TexUV2] = new[] { what, what, what, what };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 0, 2, 3 };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        // its corners are only spread on the screen: the box it is looked for in
        mesh.CustomAabb = new Aabb(-Vector3.One, Vector3.One * 2f);
        return mesh;
    }
}

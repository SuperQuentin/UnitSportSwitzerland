using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Village;

namespace UnitSport.Terrain;

/// <summary>The sidewalk clutter's pieces in the model viewer (#2297), one by one, built as the game builds them.</summary>
public static class StreetClutterShowcase
{
    /// <summary>One piece under the style kit's prop material (vertex colours, both faces), as a tile's clutter cell draws it.</summary>
    public static ArrayMesh Mesh(ClutterKind kind, int variant = 0, UnitSport.Terrain.Format.StreetLook look = UnitSport.Terrain.Format.StreetLook.Swiss)
    {
        var g = new VillagePieces.Geo { Collision = false };
        StreetClutter.Emit(g, new ClutterItem(kind, Vector3.Zero, Vector3.Back, variant, look));
        if (g.Indices.Count == 0) return new ArrayMesh();
        var material = UnitSport.Styles.StyleKit.Material(UnitSport.Styles.MaterialRole.Prop);
        material.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(material);
        return ChunkNode.ToPropMesh(new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray()), material);
    }

    /// <summary>Every piece, each variant that looks different.</summary>
    [Showcase("World", "Sidewalk clutter")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Pieces()
    {
        Node3D M(ClutterKind k, int v = 0) => new MeshInstance3D { Mesh = Mesh(k, v) };
        yield return ("Bench", () => M(ClutterKind.Bench));
        yield return ("Litter bin (green)", () => M(ClutterKind.CityBin));
        yield return ("Litter bin (grey)", () => M(ClutterKind.CityBin, 1));
        yield return ("Robidog", () => M(ClutterKind.Robidog));
        yield return ("Bike rack (empty)", () => M(ClutterKind.BikeRack, 0));
        // three bikes (v % 4 == 3) on different spots and paints
        yield return ("Bike rack (three bikes)", () => M(ClutterKind.BikeRack, 3 | (0 << 2) | (1 << 4) | (2 << 6) | (1 << 8) | (2 << 11) | (3 << 14)));
        yield return ("Bollard (steel)", () => M(ClutterKind.Bollard));
        yield return ("Bollard (concrete)", () => M(ClutterKind.Bollard, 3));
        yield return ("Planter (trough)", () => M(ClutterKind.Planter));
        yield return ("Planter (round)", () => M(ClutterKind.Planter, 1));
        yield return ("Poster column", () => M(ClutterKind.PosterColumn, 1234));
        yield return ("Advertising pillar", () => M(ClutterKind.AdPillar, 5));
        yield return ("Utility cabinet", () => M(ClutterKind.Cabinet));
        yield return ("Post box", () => M(ClutterKind.PostBox));
        // Ontario's own (#3336)
        const UnitSport.Terrain.Format.StreetLook ontario = UnitSport.Terrain.Format.StreetLook.Ontario;
        yield return ("Post box (Ontario)", () => new MeshInstance3D { Mesh = Mesh(ClutterKind.PostBox, 0, ontario) });
        yield return ("Utility cabinet (Ontario)", () => new MeshInstance3D { Mesh = Mesh(ClutterKind.Cabinet, 0, ontario) });
        yield return ("Bike corral (#2374)", Corral);
    }

    /// <summary>
    /// A bike corral (#2374): a parallel kerbside bay given to bicycles, its asphalt and yellow outline (the road paint draws these in
    /// the game, with the bike symbol) and the two racks <see cref="BikeCorrals"/> stands in it, the street toward +Z.
    /// </summary>
    private static Node3D Corral()
    {
        var roads = new UnitSport.Terrain.Format.RoadTile
        {
            Segments = [new UnitSport.Terrain.Format.RoadSegment { Class = UnitSport.Terrain.Format.RoadClass.Minor, Width = 6f, Points = [-20, 0, 4.2f, 20, 0, 4.2f] }],
        };
        roads.Parking.Add(new UnitSport.Terrain.Format.ParkingBay(0, 0, 0, Mathf.Pi / 2, UnitSport.Terrain.Format.ParkingBayKind.Bicycle,
            UnitSport.Terrain.Format.ParkingBayFlags.Kerbside | UnitSport.Terrain.Format.ParkingBayFlags.Parallel | UnitSport.Terrain.Format.ParkingBayFlags.Blocked,
            UnitSport.Terrain.Format.ParkingZone.White));
        var items = new List<ClutterItem>();
        BikeCorrals.AddTo(items, roads);
        var g = new VillagePieces.Geo { Collision = false };
        var asphalt = new Color(0.32f, 0.32f, 0.34f);
        var yellow = new Color(0.95f, 0.78f, 0.1f);
        g.Box(new Vector3(0, -0.05f, 0), new Vector3(6.5f, 0.1f, 2.6f), asphalt);
        // the outline 0.15 m inside the bay (5.5 x 2.0 m), 0.10 m wide
        const float hx = 2.75f - 0.15f, hz = 1.0f - 0.15f, w = 0.1f;
        g.Box(new Vector3(0, 0.005f, -hz), new Vector3(2 * hx, 0.01f, w), yellow);
        g.Box(new Vector3(0, 0.005f, hz), new Vector3(2 * hx, 0.01f, w), yellow);
        g.Box(new Vector3(-hx, 0.005f, 0), new Vector3(w, 0.01f, 2 * hz), yellow);
        g.Box(new Vector3(hx, 0.005f, 0), new Vector3(w, 0.01f, 2 * hz), yellow);
        foreach (var it in items) StreetClutter.Emit(g, it with { Variant = it.Variant | 3 });
        var material = UnitSport.Styles.StyleKit.Material(UnitSport.Styles.MaterialRole.Prop);
        material.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(material);
        return new MeshInstance3D { Mesh = ChunkNode.ToPropMesh(new PierMeshBuilder.MeshData(g.Vertices.ToArray(), g.Colors.ToArray(), g.Indices.ToArray()), material) };
    }
}

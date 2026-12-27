using Godot;
using UnitSport.Avatar;
using UnitSport.Items;

namespace UnitSport.Airports.Passenger;

/// <summary>A player's own bag as it lies on a reclaim belt (#2935), life size, in the colour of its item: on its back, the straps
/// under it, its top towards -Z. Its middle is at the origin, its underside at height 0.</summary>
public static class BeltBagMesh
{
    private static readonly Dictionary<ItemId, ArrayMesh> s_made = [];

    public static ArrayMesh Of(ItemId id)
    {
        if (s_made.TryGetValue(id, out var made)) return made;
        // wide, thick, long
        var size = id switch
        {
            ItemId.BeltPouch => new Vector3(0.30f, 0.10f, 0.16f),
            ItemId.Handbag => new Vector3(0.36f, 0.14f, 0.28f),
            ItemId.HikingPack => new Vector3(0.36f, 0.26f, 0.66f),
            _ => new Vector3(0.32f, 0.20f, 0.46f),
        };
        var cloth = ItemDefs.Get(id)?.Tint ?? new Color(0.3f, 0.35f, 0.4f);
        Color dark = cloth.Darkened(0.45f), light = cloth.Lightened(0.18f), web = new(0.13f, 0.13f, 0.15f), buckle = new(0.6f, 0.62f, 0.65f);
        var s = new MeshScratch();
        s.RoundedBox(new Vector3(0, size.Y / 2, 0), size, cloth);
        if (id is ItemId.BeltPouch or ItemId.Handbag)
        {
            // a flap, and the strap laid beside it
            s.Box(new Vector3(0, size.Y + 0.002f, -size.Z * 0.18f), new Vector3(size.X * 0.92f, 0.012f, size.Z * 0.6f), dark);
            s.Box(new Vector3(0, size.Y + 0.01f, size.Z * 0.1f), new Vector3(0.04f, 0.01f, 0.03f), buckle);
            foreach (float x in new[] { -1f, 1f }) s.Tube(new Vector3(x * size.X * 0.4f, size.Y * 0.6f, -size.Z / 2), new Vector3(x * 0.05f, 0.02f, -size.Z / 2 - 0.13f), 0.011f, web);
            s.Tube(new Vector3(-0.05f, 0.02f, -size.Z / 2 - 0.13f), new Vector3(0.05f, 0.02f, -size.Z / 2 - 0.13f), 0.011f, web);
        }
        else
        {
            // the lid, the pocket, the straps over both, the harness at the sides, the handle at the top
            s.RoundedBox(new Vector3(0, size.Y * 0.56f, -size.Z / 2 + 0.05f), new Vector3(size.X * 1.04f, size.Y * 1.06f, 0.14f), dark);
            s.RoundedBox(new Vector3(0, size.Y + 0.02f, size.Z * 0.16f), new Vector3(size.X * 0.72f, 0.07f, size.Z * 0.42f), light);
            foreach (float x in new[] { -1f, 1f })
            {
                s.Box(new Vector3(x * size.X * 0.27f, size.Y + 0.058f, size.Z * 0.16f), new Vector3(0.022f, 0.006f, size.Z * 0.42f), web);
                s.Box(new Vector3(x * size.X * 0.27f, size.Y + 0.063f, size.Z * 0.08f), new Vector3(0.034f, 0.01f, 0.03f), buckle);
                s.Tube(new Vector3(x * size.X * 0.3f, 0.02f, -size.Z * 0.3f), new Vector3(x * (size.X / 2 + 0.05f), 0.02f, 0), 0.02f, web);
                s.Tube(new Vector3(x * (size.X / 2 + 0.05f), 0.02f, 0), new Vector3(x * size.X * 0.4f, 0.02f, size.Z * 0.42f), 0.013f, web);
            }
            s.Tube(new Vector3(-0.05f, size.Y * 0.3f, -size.Z / 2 - 0.015f), new Vector3(0.05f, size.Y * 0.3f, -size.Z / 2 - 0.015f), 0.01f, web);
        }
        // the airline's paper tag, white with its bars
        var tag = new Vector3(size.X * 0.3f, size.Y * (id is ItemId.BeltPouch or ItemId.Handbag ? 1 : 1.09f) + 0.01f, -size.Z / 2 + 0.05f);
        s.Box(tag, new Vector3(0.05f, 0.002f, 0.14f), new Color(0.95f, 0.95f, 0.93f));
        for (int i = 0; i < 4; i++) s.Box(tag + new Vector3(0, 0.0015f, -0.045f + i * 0.014f), new Vector3(0.036f, 0.001f, 0.006f), web);
        return s_made[id] = s.Build();
    }

    [Core.Showcase("Airport", "Bag on the belt")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> All() =>
        new[] { ItemId.BeltPouch, ItemId.Handbag, ItemId.Backpack, ItemId.HikingPack }.Select(id => ($"{id}", (Func<Node3D>)(() => new MeshInstance3D { Mesh = Of(id), MaterialOverride = ItemDefs.Material })));
}

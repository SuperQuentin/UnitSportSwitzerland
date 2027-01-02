using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.World.Energy;

namespace UnitSport.Trailer;

/// <summary>
/// The props a film script can stand in a scene (#3571), the game's own builders under one name each and one size:
/// a thing's largest side is <c>metres</c> at scale 1, its lowest point at its origin.
/// </summary>
public static class ScriptProps
{
    private sealed record Entry(string Name, string Description, float Metres, Func<Node3D> Build, RideKind Vehicle = RideKind.OnFoot);

    private static Entry Thing(string name, ItemId id, float metres, string description) =>
        new(name, description, metres, () => WorkshopSet.Item(id, Vector3.Zero, 1f, 0f));

    private static Entry Piece(string name, FurnitureType type, float w, float d, float h, float metres, string description, int look = 0) =>
        new(name, description, metres, () => WorkshopSet.Furniture(type, Vector3.Zero, w, d, h, look));

    private static Entry Placed(string name, PlacedKind kind, float metres, string description) => new(name, description, metres, () =>
        PlacedObjects.VisualOf(new PlacedObject(0, kind, "", GlobalPos.FromLv95(0, 0, 0), Quaternion.Identity,
            kind == PlacedKind.Campfire ? Crafting.CampfireClock.Lit(World.WorldClock.EnvNow) : ""))
        ?? new Node3D());

    private static Entry Parked(string name, RideKind kind, float metres, string description) =>
        new(name, description, metres, () => new Node3D(), kind);

    private static Node3D House(float lights)
    {
        var house = SolarHouse.Build();
        house.SetBattery(0f);
        house.Show(new EnergyState(0, 0, 0, 0, 0, 0, lights, 0), 0);
        return house;
    }

    private static readonly Entry[] All =
    [
        new("house", "a cut-away house with solar panels, lamps off", 0.95f, () => House(0f)),
        new("house-lit", "the same house with its lights on", 0.95f, () => House(1f)),
        new("solar-panel", "one photovoltaic module", 0.6f, SolarMeshes.Module),
        new("inverter", "a solar inverter", 0.42f, SolarMeshes.Inverter),
        new("battery", "a home battery cabinet", 0.55f, () => SolarMeshes.Battery()),
        new("electricity-meter", "an electricity meter", 0.4f, SolarMeshes.Meter),
        new("car-charger", "a wall box for an electric car", 0.45f, SolarMeshes.Charger),
        new("sun", "a little sun with rays", 0.32f, SolarProps.Sun),
        new("coin", "a gold coin", 0.18f, SolarProps.Coin),
        new("cross", "a red cross: no, wrong, cut off", 0.3f, SolarProps.Cross),
        new("energy-cube", "a glowing amber cube: a portion of energy", 0.14f, SolarProps.Cube),
        Piece("washing-machine", FurnitureType.WashingMachine, 0.6f, 0.6f, 0.85f, 0.62f, "a washing machine"),
        Piece("dryer", FurnitureType.Dryer, 0.6f, 0.6f, 0.85f, 0.62f, "a tumble dryer"),
        Piece("fridge", FurnitureType.Fridge, 0.6f, 0.65f, 1.8f, 0.8f, "a fridge"),
        Piece("stove", FurnitureType.Stove, 0.6f, 0.6f, 0.9f, 0.6f, "a kitchen stove"),
        Piece("tv", FurnitureType.Tv, 1.1f, 0.15f, 0.65f, 0.6f, "a television"),
        Piece("radiator", FurnitureType.Heater, 0.8f, 0.12f, 0.6f, 0.55f, "a radiator"),
        Piece("coffee-machine", FurnitureType.CoffeeMachine, 0.3f, 0.4f, 0.4f, 0.35f, "a coffee machine"),
        Piece("bed", FurnitureType.Bed, 1f, 2f, 0.55f, 0.8f, "a bed"),
        Piece("plant", FurnitureType.PlantBig, 0.55f, 0.55f, 1.25f, 0.6f, "a potted plant", look: 0x10),
        Thing("radio", ItemId.Radio, 0.34f, "a radio"),
        Thing("apple", ItemId.Apple, 0.18f, "an apple"),
        Thing("cheese", ItemId.Cheese, 0.3f, "a piece of cheese"),
        Thing("chocolate", ItemId.Chocolate, 0.3f, "a bar of chocolate"),
        Thing("bread", ItemId.Bread, 0.32f, "a loaf of bread"),
        Thing("water-bottle", ItemId.WaterBottle, 0.32f, "a water bottle"),
        Thing("francs", ItemId.Francs, 0.28f, "Swiss francs"),
        Thing("car-battery", ItemId.CarBattery, 0.36f, "a car battery"),
        Thing("fondue-pot", ItemId.FonduePot, 0.38f, "a fondue pot"),
        Thing("torch", ItemId.Torch, 0.34f, "a burning torch"),
        Thing("swiss-flag", ItemId.SwissFlag, 0.6f, "a small Swiss flag"),
        Thing("plush-cow", ItemId.PlushCow, 0.42f, "a plush cow"),
        Thing("plush-marmot", ItemId.PlushMarmot, 0.42f, "a plush marmot"),
        Thing("lampion", ItemId.Lampion, 0.4f, "a paper lantern"),
        Thing("birthday-cake", ItemId.BirthdayCake, 0.36f, "a birthday cake"),
        Thing("cardboard-box", ItemId.CardboardBox, 0.45f, "a cardboard box"),
        Thing("telescope", ItemId.Telescope, 0.6f, "a telescope"),
        Thing("backpack", ItemId.Backpack, 0.45f, "a backpack"),
        Thing("firewood", ItemId.Firewood, 0.4f, "firewood"),
        Thing("coal", ItemId.Coal, 0.3f, "coal"),
        Thing("electronics", ItemId.Electronics, 0.3f, "a circuit board"),
        Thing("alphorn", ItemId.Alphorn, 1.2f, "an alphorn"),
        Placed("campfire", PlacedKind.Campfire, 0.8f, "a burning campfire"),
        Placed("flag", PlacedKind.Flag, 1.6f, "a planted Swiss flag"),
        Placed("trampoline", PlacedKind.Trampoline, 1.4f, "a trampoline"),
        Parked("car", (RideKind)CarCatalog.First, 4.2f, "a parked car (outdoors)"),
        Parked("road-bike", RideKind.RoadBike, 1.8f, "a parked road bicycle (outdoors)"),
        Parked("motorbike", (RideKind)MotorbikeCatalog.First, 2.1f, "a parked motorbike (outdoors)"),
    ];

    /// <summary>The vehicle a catalogue name parks; <see cref="RideKind.OnFoot"/>: not a vehicle.</summary>
    public static RideKind VehicleOf(string name) => All.First(e => e.Name == name).Vehicle;

    private static IReadOnlyList<CatalogueProp>? _catalogue;

    /// <summary>Names, descriptions and sizes (width, height, depth in metres at scale 1): what a script may use.</summary>
    public static IReadOnlyList<CatalogueProp> Catalogue => _catalogue ??= All.Select(e =>
    {
        if (e.Vehicle != RideKind.OnFoot) return new CatalogueProp(e.Name, e.Description, [e.Metres], OutdoorsOnly: true);
        var node = Make(e.Name);
        var size = Bounds(node, Transform3D.Identity)?.Size ?? Vector3.Zero;
        node.Free();
        return new CatalogueProp(e.Name, e.Description,
            [Math.Round(size.X, 2), Math.Round(size.Y, 2), Math.Round(size.Z, 2)]);
    }).ToList();

    /// <summary>A prop at its catalogue size, standing on the returned node's origin, centred on it.</summary>
    public static Node3D Make(string name)
    {
        var entry = All.First(e => e.Name == name);
        var holder = new Node3D { Name = name };
        var raw = entry.Build();
        holder.AddChild(raw);
        if (Bounds(raw, raw.Transform) is not { } box) return holder;
        float s = entry.Metres / Mathf.Max(box.Size.X, Mathf.Max(box.Size.Y, box.Size.Z));
        var foot = box.GetCenter() with { Y = box.Position.Y };
        raw.Transform = new Transform3D(Basis.Identity.Scaled(Vector3.One * s), -foot * s) * raw.Transform;
        return holder;
    }

    /// <summary>The box round the meshes of <paramref name="node"/> and its children, in the space <paramref name="at"/> maps it to.</summary>
    private static Aabb? Bounds(Node node, Transform3D at)
    {
        Aabb? box = node is MeshInstance3D { Mesh: { } mesh, Visible: true } ? at * mesh.GetAabb() : null;
        foreach (var child in node.GetChildren())
        {
            var inside = child is Node3D n ? at * n.Transform : at;
            if (Bounds(child, inside) is { } b) box = box is { } a ? a.Merge(b) : b;
        }
        return box;
    }
}

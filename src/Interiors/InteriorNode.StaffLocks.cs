using Godot;
using UnitSport.Core;

namespace UnitSport.Interiors;

/// <summary>
/// What shows a staff door's lock (#3301): on the public side, beside the leaf, a card reader with a light (red while
/// locked, green while it opens) or a brass key plate. Built once; the light only changes its material.
/// </summary>
public partial class InteriorNode
{
    private const float LockHeight = 1.1f;
    private static readonly BoxMesh ReaderPlate = new() { Size = new Vector3(0.08f, 0.13f, 0.02f) };
    private static readonly BoxMesh ReaderLamp = new() { Size = new Vector3(0.03f, 0.012f, 0.02f) };
    private static readonly BoxMesh ReaderPad = new() { Size = new Vector3(0.05f, 0.055f, 0.02f) };
    private static readonly BoxMesh KeyPlate = new() { Size = new Vector3(0.06f, 0.11f, 0.014f) };
    private static readonly CylinderMesh KeyBarrel = new() { TopRadius = 0.017f, BottomRadius = 0.017f, Height = 0.012f, RadialSegments = 8, Rings = 1 };
    private static readonly BoxMesh KeySlot = new() { Size = new Vector3(0.004f, 0.018f, 0.002f) };
    private static readonly StandardMaterial3D DarkPlate = Flat(new Color(0.16f, 0.17f, 0.2f)), Pad = Flat(new Color(0.55f, 0.58f, 0.62f)),
        Brass = Flat(new Color(0.79f, 0.62f, 0.25f)), Hole = Flat(new Color(0.08f, 0.07f, 0.06f));
    private static readonly StandardMaterial3D Red = Lamp(new Color(0.95f, 0.12f, 0.1f)), Green = Lamp(new Color(0.15f, 0.95f, 0.3f));

    private readonly Dictionary<int, (MeshInstance3D Lamp, bool Green)> _readers = new();

    private static StandardMaterial3D Flat(Color c) => new() { AlbedoColor = c, Roughness = 0.7f };
    private static StandardMaterial3D Lamp(Color c) => new() { AlbedoColor = c, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };

    private static MeshInstance3D Part(Node3D to, Mesh mesh, Material material, Vector3 at, float tilt = 0)
    {
        var part = new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = at, Rotation = new Vector3(tilt, 0, 0) };
        to.AddChild(part);
        return part;
    }

    /// <summary>The lock's parts round the origin on the wall's face, +Z out of the wall; the reader's lamp, or null for a key plate.</summary>
    private static MeshInstance3D? BuildLock(Node3D to, DoorLock kind)
    {
        if (kind == DoorLock.Card)
        {
            // the pad and the lamp stand 1 cm proud of the plate (general/zfight)
            Part(to, ReaderPlate, DarkPlate, new Vector3(0, 0, 0.01f));
            Part(to, ReaderPad, Pad, new Vector3(0, -0.02f, 0.02f));
            return Part(to, ReaderLamp, Red, new Vector3(0, 0.04f, 0.02f));
        }
        Part(to, KeyPlate, Brass, new Vector3(0, 0, 0.007f));
        Part(to, KeyBarrel, Brass, new Vector3(0, 0.01f, 0.02f), Mathf.Pi / 2);
        Part(to, KeySlot, Hole, new Vector3(0, 0.01f, 0.027f));
        return null;
    }

    /// <summary>Hangs a staff door's reader or key plate beside its doorway (<paramref name="doorway"/>: sill, Z to the public side).</summary>
    private void AddStaffLock(int door, InnerDoorPlan d, Transform3D doorway, int side)
    {
        var at = new Node3D { Name = $"StaffLock{door}", Transform = doorway * new Transform3D(Basis.Identity, new Vector3(side * (d.Width / 2 + InteriorGenerator.LockOff), LockHeight, 0.07f)) };
        AddChild(at);
        if (BuildLock(at, d.Lock) is { } lamp) _readers[door] = (lamp, false);
    }

    /// <summary>A card reader's light; nothing for a door without one.</summary>
    public void SetReader(int door, bool green)
    {
        if (!_readers.TryGetValue(door, out var r) || r.Green == green) return;
        r.Lamp.MaterialOverride = green ? Green : Red;
        _readers[door] = (r.Lamp, green);
    }

    [Showcase("Interiors", "Staff door locks")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseStaffLocks()
    {
        foreach (var kind in new[] { DoorLock.Card, DoorLock.Key })
            yield return (kind == DoorLock.Card ? "Card reader" : "Key lock", () =>
            {
                var n = new Node3D();
                BuildLock(n, kind);
                return n;
            });
    }
}

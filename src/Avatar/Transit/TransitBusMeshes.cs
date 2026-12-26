using Godot;
using UnitSport.Player;

namespace UnitSport.Avatar.Transit;

/// <summary>
/// The meshes <see cref="TransitBuses"/> adds to the walkable bus (#2071): the sign plates and a trolleybus's roof (its traction
/// kit, the poles' bases and the hooks they rest on), and the far model, a few boxes in one surface. Built once per kind, section
/// and livery. Every box is placed in node space (-Z forward); <see cref="MeshScratch.Build()"/> turns its authored +Z half a turn.
/// </summary>
public static class TransitBusMeshes
{
    private static readonly Color Plate = new(0.05f, 0.05f, 0.06f);
    private static readonly Color Kit = new(0.6f, 0.62f, 0.64f);
    private static readonly Color FarGlass = new(0.2f, 0.25f, 0.3f);
    private static readonly Color Dark = new(0.08f, 0.08f, 0.09f);

    /// <summary>The sign plates: how deep, the side one's width, the rear one's width and height above the road.</summary>
    public const float PlateDepth = 0.02f, SideWidth = 1.5f, RearWidth = 1.6f, RearY = 2.72f;

    /// <summary>The trolleybus's traction kit on the front section's roof: from and to (m behind the front), its top.</summary>
    public const float KitFrom = 2.5f, KitTo = 7.2f, KitTop = 3.5f;

    /// <summary>The side sign's plate: metres behind the front (the first window behind the front door), height, its face's x.</summary>
    public static (float At, float Y, float X) SidePlate(TransitVehicleSpec spec) => (2.75f, 2.775f, spec.Width * 0.5f + PlateDepth);

    /// <summary>A box at a node-space centre.</summary>
    private static void Box(MeshScratch m, Vector3 centre, Vector3 size, Color colour) => m.Box(new Vector3(-centre.X, centre.Y, -centre.Z), size, colour);

    /// <summary>The plates and the trolleybus's roof, in the rig's space of the section (origin under its centre of mass, <paramref name="cg"/> behind its front).</summary>
    public static ArrayMesh Extras(TransitVehicleKind kind, TransitVehicleSpec spec, HeavyLook look, int section, float cg)
    {
        var m = new MeshScratch();
        float hw = spec.Width * 0.5f, length = spec.SectionLengths[section];
        if (section == 0)
        {
            var (at, y, x) = SidePlate(spec);
            Box(m, new Vector3(x - PlateDepth * 0.5f, y, -cg + at), new Vector3(PlateDepth, 0.26f, SideWidth), Plate);
        }
        if (section == spec.SectionLengths.Length - 1)
            Box(m, new Vector3(0f, RearY, length - cg + PlateDepth * 0.5f), new Vector3(RearWidth, 0.3f, PlateDepth), Plate);
        if (kind == TransitVehicleKind.Trolleybus18 && section == 0)
        {
            float roof = spec.Height;
            // the traction kit's fairing (inverter, braking resistors) over the air conditioning, its grey lid
            float z0 = -cg + KitFrom, z1 = -cg + KitTo;
            Box(m, new Vector3(0f, (roof + KitTop - 0.04f) * 0.5f, (z0 + z1) * 0.5f), new Vector3(2.1f, KitTop - 0.04f - roof, z1 - z0), look.Paint);
            Box(m, new Vector3(0f, KitTop - 0.02f, (z0 + z1) * 0.5f), new Vector3(2.0f, 0.04f, z1 - z0 - 0.1f), Kit);
            foreach (float bx in new[] { -TransitBusPoles.BaseX, TransitBusPoles.BaseX })
            {
                // the pole's spring base on the kit, the pivot at its top
                float bz = -cg + TransitBusPoles.BaseAt;
                Box(m, new Vector3(bx, (KitTop + TransitBusPoles.BaseY) * 0.5f, bz + 0.1f), new Vector3(0.26f, TransitBusPoles.BaseY - KitTop, 0.5f), Kit);
                // the hook the pole rests in when down: a post off the roof, a cradle, a prong each side
                float hz = bz + TransitBusPoles.HookAt;
                float cradle = TransitBusPoles.BaseY - TransitBusPoles.Radius;
                Box(m, new Vector3(bx, (roof + cradle) * 0.5f, hz), new Vector3(0.05f, cradle - roof, 0.05f), Dark);
                Box(m, new Vector3(bx, cradle - 0.015f, hz), new Vector3(0.18f, 0.03f, 0.06f), Dark);
                foreach (float e in new[] { -1f, 1f })
                    Box(m, new Vector3(bx + e * 0.075f, cradle + 0.04f, hz), new Vector3(0.025f, 0.11f, 0.06f), Dark);
            }
        }
        return m.Build();
    }

    /// <summary>
    /// The far model of a section, centred on its middle: the skirt between the wheel arches, the belt, a dark window band, the
    /// band over it, the roof; the wheels as dark blocks; the bellows on an articulated rear; a trolleybus's kit. One surface.
    /// </summary>
    public static ArrayMesh Far(TransitVehicleKind kind, TransitVehicleSpec spec, HeavyLook look, int section, SectionSpec s)
    {
        if (CarMeshBuilder.RealBodies) return RealFar(kind, look, section, s);
        var m = new MeshScratch();
        float length = spec.SectionLengths[section], w = spec.Width, h = spec.Height, front = -length * 0.5f;
        bool bellows = section > 0;
        float from = bellows ? 0.9f : 0f;
        void Along(float a0, float a1, float y0, float y1, float width, Color colour)
        {
            if (a1 - a0 < 0.01f) return;
            Box(m, new Vector3(0f, (y0 + y1) * 0.5f, front + (a0 + a1) * 0.5f), new Vector3(width, y1 - y0, a1 - a0), colour);
        }
        // the skirt, cut round the arches; the wheels in them
        var arches = s.Axles.Select(a => (a.At - Tyre.Radius(a.Tyre), a.At + Tyre.Radius(a.Tyre))).OrderBy(c => c.Item1).ToList();
        float at = from;
        foreach (var (a0, a1) in arches)
        {
            Along(at, a0, 0.3f, 0.95f, w, look.Lower);
            at = a1;
        }
        Along(at, length, 0.3f, 0.95f, w, look.Lower);
        foreach (var a in s.Axles)
        {
            float r = Tyre.Radius(a.Tyre);
            // the wheel in its arch, 6 cm in from the body side: the arch reads as a recess
            Along(a.At - r, a.At + r, 0f, 0.95f, w - 0.12f, Dark);
        }
        Along(from, length, 0.95f, 1.05f, w, look.Paint);
        // the window band, the windscreen on the head
        // a white core with the glass on its sides and front, short of the rear's engine bay
        Along(from + 0.02f, length - 0.02f, 1.05f, 2.6f, w - 0.04f, look.Paint);
        bool last = section == spec.SectionLengths.Length - 1;
        Along(section == 0 ? 0f : from + 0.15f, last ? length - 1.2f : length - 0.15f, 1.05f, 2.6f, w, FarGlass);
        Along(from, length, 2.6f, h - 0.17f, w, look.Accent);
        Along(from, length, h - 0.17f, h, w - 0.04f, look.Paint);
        if (bellows) Along(0f, from, 0.35f, h - 0.1f, w - 0.15f, Dark);
        if (kind == TransitVehicleKind.Trolleybus18 && section == 0) Along(KitFrom, KitTo, h, KitTop, 2.1f, look.Paint);
        else Along(length * 0.3f, length * 0.3f + 2.6f, h, h + 0.14f, 1.9f, look.Paint);
        return m.Build();
    }

    /// <summary>The realistic styles' far model (#2967): the same skin shut, its panes dark, its lamps white and red, the wheels in it.</summary>
    private static ArrayMesh RealFar(TransitVehicleKind kind, HeavyLook look, int section, SectionSpec s)
    {
        var src = TransitBuses.Walked(kind);
        var shape = BusMeshBuilder.RealShape(src with { Look = look }, section, 0f) with { Cg = s.Length * 0.5f };
        if (kind == TransitVehicleKind.Trolleybus18 && section == 0) shape = shape with { PodFrom = KitFrom, PodLength = KitTo - KitFrom, PodHeight = KitTop - s.Height };
        return RealBus.ClosedMesh(shape, RealFineness.Far);
    }
}

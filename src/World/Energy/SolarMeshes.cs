using System;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Styles;

namespace UnitSport.World.Energy;

/// <summary>
/// The solar equipment of a home (#3123), real-world metres, facing +Z. Each stands on its lowest point at the origin,
/// centred in X and Z (the charger's: its hanging cable). <see cref="SolarHouse"/> uses the same builders scaled down and
/// passes a bigger <c>lift</c>, the depth of one layer on a face, so the layers stay more than 8 mm apart at its scale.
/// </summary>
public static class SolarMeshes
{
    private const float Lift = 0.01f;

    private static readonly Color Silver = new("b8bec8"), Cell = new("0f1c46"), CellTwo = new("14255a");
    private static readonly Color Casing = new("d4d8de"), Fin = new("8d939c"), Screen = new("1c2a33"), Dark = new("23282c");
    private static readonly Color White = new("e9eaee"), Slot = new("22262b"), MeterGrey = new("a4acba"), Lcd = new("bfe6c4");
    private static readonly Color Red = new("c02d22"), Black = new("17191c"), Charcoal = new("20242c"), PlugGrey = new("d9dce2");

    private static StandardMaterial3D? _barOn, _barOff;

    private static StandardMaterial3D Flat(Color colour) => new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = colour };

    private static MeshInstance3D Part(string name, MeshScratch s, Material? material = null) =>
        new() { Name = name, Mesh = s.BuildMeshSpace(), MaterialOverride = material ?? HumanMeshBuilder.Material() };

    [Showcase("Energy", "PV module")]
    public static Node3D Module() => Module(Lift, cols: 6, rows: 10, gap: 0.012f);

    /// <summary>The panel's cells have their own material, child "Cells": the house brightens them with the sun.</summary>
    internal static Node3D Module(float lift, int cols, int rows, float gap)
    {
        const float w = 1.13f, h = 1.76f, depth = 0.035f, rim = 0.035f;
        var root = new Node3D { Name = "Module" };
        var frame = new MeshScratch();
        frame.Box(new Vector3(0, h * 0.5f, -depth * 0.5f), new Vector3(w, h, depth), Silver);
        float front = lift;   // half through the back plate: its face stands one lift out
        foreach (float x in new[] { -1f, 1f })
            frame.Box(new Vector3(x * (w - rim) * 0.5f, h * 0.5f, front), new Vector3(rim, h, 2 * lift), Silver);
        foreach (float y in new[] { rim * 0.5f, h - rim * 0.5f })
            frame.Box(new Vector3(0, y, front), new Vector3(w - 2 * rim, rim, 2 * lift), Silver);
        root.AddChild(Part("Frame", frame));

        var cells = new MeshScratch();
        float cw = (w - 2 * rim - gap * (cols + 1)) / cols, ch = (h - 2 * rim - gap * (rows + 1)) / rows;
        for (int i = 0; i < cols; i++)
            for (int j = 0; j < rows; j++)
                cells.Box(new Vector3(-w * 0.5f + rim + gap + cw * 0.5f + i * (cw + gap), rim + gap + ch * 0.5f + j * (ch + gap), lift * 0.5f),
                    new Vector3(cw, ch, lift), (i + j) % 2 == 0 ? Cell : CellTwo);
        root.AddChild(Part("Cells", cells, StyleKit.Figure(new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
            Roughness = 1f,
        })));
        return root;
    }

    [Showcase("Energy", "Inverter")]
    public static Node3D Inverter() => Inverter(Lift);

    internal static Node3D Inverter(float lift)
    {
        const float w = 0.5f, h = 0.45f, d = 0.2f, gland = 0.06f;
        var root = new Node3D { Name = "Inverter" };
        var s = new MeshScratch();
        float mid = gland + h * 0.5f, face = d * 0.5f;
        s.Box(new Vector3(0, mid, 0), new Vector3(w, h, d), Casing);
        for (int i = 0; i < 8; i++)
            foreach (float x in new[] { -1f, 1f })
                s.Box(new Vector3(x * (w * 0.5f + 0.0125f), gland + 0.06f + i * 0.048f, -0.01f), new Vector3(0.025f, 0.022f, d * 0.7f), Fin);
        float screenY = gland + 0.3f;
        s.Box(new Vector3(0, screenY, face), new Vector3(0.24f, 0.14f, 2 * lift), Screen);
        for (int i = 0; i < 5; i++)
        {
            float bar = 0.025f + i * 0.018f;
            s.Box(new Vector3(-0.072f + i * 0.036f, screenY - 0.055f + bar * 0.5f, face + lift * 1.5f), new Vector3(0.024f, bar, lift), EnergyFlow.Amber);
        }
        s.Box(new Vector3(0, gland + 0.12f, face), new Vector3(0.36f, 0.018f, 2 * lift), EnergyFlow.Amber);
        float[] at = { -0.15f, -0.07f, 0.07f, 0.15f };
        for (int i = 0; i < at.Length; i++)
        {
            s.Tube(new Vector3(at[i], gland - 0.03f, 0), new Vector3(at[i], gland, 0), 0.024f, Dark, 8);
            s.Tube(new Vector3(at[i], 0, 0), new Vector3(at[i], gland - 0.03f, 0), 0.013f, i < 2 ? Red : Black, 8);
        }
        root.AddChild(Part("Body", s));
        return root;
    }

    [Showcase("Energy", "Battery")]
    private static Node3D BatteryShowcase() => Battery();

    public static Node3D Battery(float charge = 0.8f) => Battery(charge, Lift);

    internal static Node3D Battery(float charge, float lift)
    {
        const float w = 0.6f, h = 1.2f, d = 0.25f, plinth = 0.04f;
        var root = new Node3D { Name = "Battery" };
        var s = new MeshScratch();
        s.Box(new Vector3(0, (h + plinth) * 0.5f, 0), new Vector3(w, h - plinth, d), White);
        s.Box(new Vector3(0, plinth * 0.5f, -0.01f), new Vector3(w - 0.04f, plinth, d - 0.02f), Dark);
        s.Box(new Vector3(0, 0.66f, d * 0.5f), new Vector3(0.17f, 0.82f, 2 * lift), Slot);
        root.AddChild(Part("Cabinet", s));

        var bar = new BoxMesh { Size = new Vector3(0.12f, 0.13f, lift) };
        for (int i = 0; i < EnergyFlow.BarCount; i++)
            root.AddChild(new MeshInstance3D { Name = $"Bar{i}", Mesh = bar, Position = new Vector3(0, 0.355f + i * 0.152f, d * 0.5f + lift * 1.5f) });
        SetCharge(root, charge);
        return root;
    }

    /// <summary>Lights the bars of a <see cref="Battery(float)"/> for <paramref name="charge"/> 0..1.</summary>
    internal static void SetCharge(Node3D battery, float charge)
    {
        _barOn ??= Flat(EnergyFlow.Green);
        _barOff ??= Flat(new Color("3b424a"));
        int lit = EnergyFlow.Bars(charge);
        for (int i = 0; i < EnergyFlow.BarCount; i++)
        {
            var bar = battery.GetChild<MeshInstance3D>(i + 1);
            var material = i < lit ? _barOn : _barOff;
            if (bar.MaterialOverride != material) bar.MaterialOverride = material;
        }
    }

    [Showcase("Energy", "Meter")]
    public static Node3D Meter() => Meter(Lift);

    internal static Node3D Meter(float lift)
    {
        const float w = 0.25f, h = 0.35f, d = 0.1f, gland = 0.05f;
        var root = new Node3D { Name = "Meter" };
        var s = new MeshScratch();
        float face = d * 0.5f;
        s.Box(new Vector3(0, gland + h * 0.5f, 0), new Vector3(w, h, d), MeterGrey);
        s.Box(new Vector3(0, gland + 0.245f, face), new Vector3(0.18f, 0.11f, 2 * lift), Dark);
        s.Box(new Vector3(0, gland + 0.245f, face + lift * 1.5f), new Vector3(0.162f, 0.085f, lift), Lcd);
        foreach (var (x, colour) in new[] { (-0.045f, Red), (0.045f, Black) })
            s.Tube(new Vector3(x, gland + 0.1f, face), new Vector3(x, gland + 0.1f, face + 2 * lift), 0.022f, colour, 12);
        foreach (float x in new[] { -0.07f, 0f, 0.07f })
            s.Tube(new Vector3(x, 0, 0), new Vector3(x, gland, 0), 0.018f, Black, 8);
        root.AddChild(Part("Body", s));
        root.AddChild(new Label3D
        {
            Name = "Reading",
            Text = "kWh 4128",
            PixelSize = 0.00042f,
            FontSize = 72,
            OutlineSize = 0,
            Modulate = new Color("10241a"),
            Position = new Vector3(0, gland + 0.245f, face + lift * 2.3f),
        });
        return root;
    }

    [Showcase("Energy", "Charger")]
    public static Node3D Charger()
    {
        const float w = 0.3f, h = 0.45f, d = 0.12f, bottom = 0.46f;
        var root = new Node3D { Name = "Charger" };
        var s = new MeshScratch();
        float face = d * 0.5f, mid = bottom + h * 0.5f;
        s.Box(new Vector3(0, mid, 0), new Vector3(w, h, d), Charcoal);
        s.Box(new Vector3(0, bottom + h - 0.055f, face), new Vector3(0.15f, 0.022f, 2 * Lift), EnergyFlow.Green);
        s.Ring(new Vector3(0, mid - 0.04f, face + Lift * 0.5f), Vector3.Back, 0.072f, 0.098f, Lift, White, 32);
        root.AddChild(Part("Body", s));

        // the cable: out of the bottom, round its loop, up to the plug beside the box
        var c = new MeshScratch();
        Vector3[] way =
        {
            new(0.07f, bottom, 0), new(0.13f, 0.34f, 0.02f), new(0.19f, 0.19f, 0.03f), new(0.15f, 0.06f, 0.03f), new(0.04f, 0.015f, 0.03f),
            new(-0.09f, 0.03f, 0.03f), new(-0.18f, 0.12f, 0.03f), new(-0.22f, 0.26f, 0.03f), new(-0.22f, 0.4f, 0.02f),
        };
        // a Catmull-Rom curve through the points, in short pieces
        var last = way[0];
        for (int i = 0; i + 1 < way.Length; i++)
            for (int k = 1; k <= 5; k++)
            {
                var p = way[i].CubicInterpolate(way[i + 1], way[Math.Max(i - 1, 0)], way[Math.Min(i + 2, way.Length - 1)], k / 5f);
                c.Tube(last, p, 0.015f, Black, 8);
                last = p;
            }
        c.Box(new Vector3(-0.22f, 0.47f, 0.02f), new Vector3(0.075f, 0.14f, 0.065f), PlugGrey);
        c.Box(new Vector3(-0.22f, 0.556f, 0.02f), new Vector3(0.05f, 0.032f, 0.045f), Dark);
        root.AddChild(Part("Cable", c));
        return root;
    }
}

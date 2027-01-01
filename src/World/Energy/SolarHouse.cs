using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.World.Energy;

/// <summary>
/// The cutaway solar house of the explainer film (#3123, docs/notes/world/solar-home.md): a table model, origin at the centre of
/// its base, open toward +Z, 0.95 m wide, 0.55 deep, about 0.75 high with its power pole. Everything is built once;
/// <see cref="Show"/> only moves shader uniforms, visibility and material colours.
/// </summary>
public sealed partial class SolarHouse : Node3D
{
    private static readonly Color Lawn = new("5d9c48"), Stone = new("8c8f94"), Cream = new("d8ccae"), Warm = new("e8c993"), Utility = new("aab0ba");
    private static readonly Color Wood = new("b98650"), Roof = new("c8452f"), RoofDark = new("a83826"), Timber = new("6e4a2c"), Sofa = new("7a4a40");
    private static readonly Color Cushion = new("8f5a4d"), Metal = new("3a3f45"), Cabinet = new("5a3c28"), Fridge = new("eef0f2"), Dark = new("20242a");

    private static readonly StringName ColourName = "colour", PhaseName = "phase", StrengthName = "strength";

    // the house's inner faces and floors, m
    private const float Left = -0.435f, Right = 0.265f, Back = -0.19f, Front = 0.1f;
    private const float Ground = 0.03f, FloorBottom = 0.275f, FloorTop = 0.29f, Eaves = 0.49f, Ridge = 0.685f;
    /// <summary>The living floor and the roof's front stop short of the open side, so neither hides a room from a camera above the table.</summary>
    private const float FloorFront = -0.07f, RidgeZ = -0.065f, EaveFront = 0.115f, EaveBack = -0.215f;
    /// <summary>The plane the cables run in, just off the back wall, behind the devices' faces.</summary>
    private const float CableZ = -0.17f;
    private const float BatteryScale = 0.16f, InverterScale = 0.24f, MeterScale = 0.3f, PanelScale = 0.108f;
    /// <summary>One layer on a face, m in the house: the scan's 8 mm and a little more.</summary>
    private const float Layer = 0.009f;
    private const float LampX = -0.14f, TvX = 0.035f, PoleZ = 0f;

    private enum Line { Solar, Battery, House, Grid }

    private readonly ShaderMaterial[] _lines = new ShaderMaterial[4];
    private readonly float[] _strength = { -1f, -1f, -1f, -1f };
    private readonly Color[] _colour = new Color[4];
    private readonly List<StandardMaterial3D> _cells = new();
    private Node3D _battery = null!;
    private readonly List<Node3D> _batteryCables = new();
    private StandardMaterial3D _shade = null!, _screen = null!;
    private OmniLight3D _lamp = null!;
    private float _lights = -1f, _sun = -1f;

    public static SolarHouse Build()
    {
        var house = new SolarHouse { Name = "SolarHouse" };
        house.Shell();
        house.Furnish();
        house.Devices();
        house.Cables();
        house.Show(default, 0);
        return house;
    }

    /// <summary>Draws <paramref name="state"/> at <paramref name="time"/> s; the same inputs give the same picture.</summary>
    public void Show(in EnergyState state, double time)
    {
        bool charging = EnergyFlow.Charging(state);
        var source = EnergyFlow.HouseSource(state);
        float phase = EnergyFlow.BeadPhase(time);
        Flow(Line.Solar, state.Solar, EnergyFlow.Amber, phase);
        Flow(Line.Battery, charging ? state.ToBattery : state.FromBattery, charging ? EnergyFlow.Amber : EnergyFlow.Green, charging ? phase : -phase);
        Flow(Line.House, source == PowerSource.None ? 0f : state.House, EnergyFlow.ColourOf(source), phase);
        var (grid, export) = EnergyFlow.GridFlow(state);
        Flow(Line.Grid, grid, export ? EnergyFlow.Amber : EnergyFlow.GridBlue, export ? -phase : phase);
        SolarMeshes.SetCharge(_battery, state.Charge);

        float lights = Mathf.Clamp(state.Lights, 0f, 1f);
        if (lights != _lights)
        {
            _lights = lights;
            _shade.AlbedoColor = new Color("b9ad93").Lerp(new Color("fff0b8"), lights);
            _screen.AlbedoColor = new Color("1d252f").Lerp(new Color("86cdf6"), lights);
            _lamp.Visible = lights > 0f;
            _lamp.LightEnergy = 0.45f * lights;
        }
        float sun = Mathf.Clamp(state.Sun, 0f, 1f);
        if (sun != _sun)
        {
            _sun = sun;
            var sheen = new Color(0.04f, 0.09f, 0.22f) * sun;
            foreach (var m in _cells) m.Emission = sheen with { A = 1f };
        }
    }

    /// <summary>The home battery and its cable: 0 hides them (a home without one), 1 is in place (between, its size as it pops in).</summary>
    public void SetBattery(float size)
    {
        _battery.Visible = size > 0f;
        if (size > 0f) _battery.Scale = Vector3.One * (BatteryScale * size);
        foreach (var cable in _batteryCables) cable.Visible = size > 0f;
    }

    /// <summary>Where the battery's top front is, in the house.</summary>
    public static readonly Vector3 BatteryAt = new(-0.235f, Ground, Back + 0.25f * BatteryScale * 0.5f);

    /// <summary>The battery's scale in the house.</summary>
    public const float BatterySize = BatteryScale;

    private void Flow(Line line, float strength, Color colour, float phase)
    {
        int i = (int)line;
        var material = _lines[i];
        strength = EnergyFlow.Flows(strength) ? Mathf.Min(strength, 1f) : 0f;
        if (strength != _strength[i]) material.SetShaderParameter(StrengthName, _strength[i] = strength);
        if (colour != _colour[i]) material.SetShaderParameter(ColourName, _colour[i] = colour);
        material.SetShaderParameter(PhaseName, phase);
    }

    // ---- the building ----------------------------------------------------------------------

    private void Add(string name, MeshScratch s) =>
        AddChild(new MeshInstance3D { Name = name, Mesh = s.BuildMeshSpace(), MaterialOverride = HumanMeshBuilder.Material() });

    private static void Block(MeshScratch s, float x0, float y0, float z0, float x1, float y1, float z1, Color colour) =>
        s.Box(new Vector3(x0 + x1, y0 + y1, z0 + z1) * 0.5f, new Vector3(x1 - x0, y1 - y0, z1 - z0), colour);

    private void Shell()
    {
        var s = new MeshScratch();
        const float wall = 0.02f, outerBack = Back - 0.012f;
        Block(s, -0.475f, 0, -0.275f, 0.475f, 0.018f, 0.275f, Lawn);
        Block(s, Left - wall, 0.018f, outerBack, Right + wall, Ground, Front, Stone);
        Block(s, Left, Ground, outerBack, Right, FloorBottom, Back, Utility);
        Block(s, Left, FloorBottom, outerBack, Right, FloorTop, FloorFront, Wood);
        Block(s, Left, FloorTop, outerBack, Right, Eaves, Back, Warm);
        Block(s, Left - wall, Ground, outerBack, Left, Eaves, Front, Cream);
        Block(s, Right, Ground, outerBack, Right + wall, Eaves, Front, Cream);
        // the gables, under the roof
        foreach (float x in new[] { Left - wall, Right })
            s.Loft(new[]
            {
                new Vector3[] { new(x, Eaves, outerBack), new(x, Eaves, Front), new(x, Ridge - 0.014f, RidgeZ) },
                new Vector3[] { new(x + wall, Eaves, outerBack), new(x + wall, Eaves, Front), new(x + wall, Ridge - 0.014f, RidgeZ) },
            }, new[] { Cream, Cream, Cream }, Cream);
        // the roof's two slopes and its ridge, the front one carrying the panels
        float width = Right - Left + 0.08f, centre = (Left + Right) * 0.5f;
        float rise = Ridge - Eaves;
        foreach (float eaveZ in new[] { EaveFront, EaveBack })
        {
            float run = eaveZ - RidgeZ;
            s.Box(new Vector3(centre, Eaves + rise * 0.5f, RidgeZ + run * 0.5f), new Vector3(width, 0.018f, Mathf.Sqrt(rise * rise + run * run)),
                run > 0 ? Roof : RoofDark, new Basis(Vector3.Right, Mathf.Atan2(rise, run)));
        }
        s.Tube(new Vector3(centre - width * 0.5f, Ridge + 0.004f, RidgeZ), new Vector3(centre + width * 0.5f, Ridge + 0.004f, RidgeZ), 0.014f, RoofDark, 8);
        float pitch = Mathf.Atan2(rise, EaveFront - RidgeZ), slope = Mathf.Sqrt(rise * rise + (EaveFront - RidgeZ) * (EaveFront - RidgeZ));
        // a chimney behind the ridge
        Block(s, -0.34f, 0.59f, -0.14f, -0.29f, 0.72f, -0.1f, Stone);
        Block(s, -0.35f, 0.72f, -0.15f, -0.28f, 0.735f, -0.09f, Metal);
        // the power pole and its cross arm
        s.Tube(new Vector3(0.425f, 0.018f, PoleZ), new Vector3(0.425f, 0.74f, PoleZ), 0.014f, 0.009f, Timber, 8);
        Block(s, 0.385f, 0.705f, PoleZ - 0.01f, 0.465f, 0.72f, PoleZ + 0.01f, Timber);
        foreach (float x in new[] { 0.393f, 0.457f })
            s.Tube(new Vector3(x, 0.72f, PoleZ), new Vector3(x, 0.738f, PoleZ), 0.007f, Cream, 8);
        Add("Shell", s);

        var normal = new Vector3(0, Mathf.Cos(pitch), Mathf.Sin(pitch));
        var tilt = new Basis(Vector3.Right, pitch - Mathf.Pi * 0.5f);
        var up = tilt * Vector3.Up;
        float panel = 1.13f * PanelScale, gap = (width - 0.02f - 6 * panel) / 5f;
        float foot = (slope - 1.76f * PanelScale) * 0.5f;
        var eave = new Vector3(0, Eaves, EaveFront);
        for (int i = 0; i < 6; i++)
        {
            var module = SolarMeshes.Module(Layer / PanelScale, cols: 3, rows: 5, gap: 0.045f);
            var at = eave + up * foot + normal * (0.009f + Layer + 0.035f * PanelScale);
            at.X = centre - width * 0.5f + 0.01f + panel * 0.5f + i * (panel + gap);
            module.Transform = new Transform3D(tilt.Scaled(Vector3.One * PanelScale), at);
            var cells = module.GetNode<MeshInstance3D>("Cells").MaterialOverride as StandardMaterial3D;
            cells!.EmissionEnabled = true;
            _cells.Add(cells);
            AddChild(module);
        }
    }

    private void Furnish()
    {
        var s = new MeshScratch();
        // the sofa
        Block(s, -0.4f, FloorTop, -0.19f, -0.22f, FloorTop + 0.04f, -0.09f, Sofa);
        Block(s, -0.4f, FloorTop + 0.04f, -0.19f, -0.22f, FloorTop + 0.1f, -0.155f, Sofa);
        foreach (float x in new[] { -0.4f, -0.245f })
            Block(s, x, FloorTop + 0.04f, -0.155f, x + 0.025f, FloorTop + 0.068f, -0.09f, Sofa);
        foreach (float x in new[] { -0.373f, -0.309f })
            Block(s, x, FloorTop + 0.04f, -0.155f, x + 0.062f, FloorTop + 0.058f, -0.095f, Cushion);
        // the floor lamp's foot and pole
        s.Tube(new Vector3(LampX, FloorTop, CableZ + 0.02f), new Vector3(LampX, FloorTop + 0.008f, CableZ + 0.02f), 0.025f, Metal, 12);
        s.Tube(new Vector3(LampX, FloorTop, CableZ + 0.02f), new Vector3(LampX, FloorTop + 0.095f, CableZ + 0.02f), 0.005f, Metal, 8);
        // the TV on its cabinet
        Block(s, TvX - 0.065f, FloorTop, -0.19f, TvX + 0.065f, FloorTop + 0.042f, -0.13f, Cabinet);
        Block(s, TvX - 0.012f, FloorTop + 0.042f, -0.175f, TvX + 0.012f, FloorTop + 0.055f, -0.155f, Dark);
        Block(s, TvX - 0.066f, FloorTop + 0.055f, -0.175f, TvX + 0.066f, FloorTop + 0.14f, -0.157f, Dark);
        // the fridge: freezer door over the fridge door
        Block(s, -0.41f, Ground, -0.19f, -0.31f, 0.21f, -0.11f, Fridge);
        Block(s, -0.41f, 0.152f, -0.11f - Layer, -0.31f, 0.155f, -0.11f + Layer, Metal);
        foreach (float y in new[] { 0.11f, 0.163f })
            Block(s, -0.33f, y, -0.11f, -0.323f, y + 0.03f, -0.11f + Layer, Metal);
        Add("Furniture", s);

        _shade = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        _screen = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        AddChild(new MeshInstance3D
        {
            Name = "LampShade",
            Mesh = new CylinderMesh { TopRadius = 0.022f, BottomRadius = 0.04f, Height = 0.048f, RadialSegments = 12, Rings = 0 },
            MaterialOverride = _shade,
            Position = new Vector3(LampX, FloorTop + 0.11f, CableZ + 0.02f),
        });
        AddChild(new MeshInstance3D
        {
            Name = "Screen",
            Mesh = new BoxMesh { Size = new Vector3(0.116f, 0.069f, 2 * Layer) },
            MaterialOverride = _screen,
            Position = new Vector3(TvX, FloorTop + 0.0975f, -0.157f),
        });
        AddChild(_lamp = new OmniLight3D
        {
            Name = "LampLight",
            Position = new Vector3(LampX, FloorTop + 0.11f, -0.07f),
            LightColor = new Color(1f, 0.76f, 0.42f),
            OmniRange = 0.34f,
            LightSpecular = 0f,
        });
    }

    private void Devices()
    {
        void Place(Node3D device, float scale, float x, float y, float depth)
        {
            device.Scale = Vector3.One * scale;
            device.Position = new Vector3(x, y, Back + depth * scale * 0.5f);
            AddChild(device);
        }
        _battery = SolarMeshes.Battery(0f, Layer / BatteryScale);
        Place(_battery, BatteryScale, BatteryAt.X, Ground, 0.25f);
        Place(SolarMeshes.Inverter(Layer / InverterScale), InverterScale, -0.04f, 0.06f, 0.2f);
        Place(SolarMeshes.Meter(Layer / MeterScale), MeterScale, 0.18f, 0.07f, 0.1f);
    }

    // ---- the cables ------------------------------------------------------------------------

    private void Cables()
    {
        var shader = GD.Load<Shader>("res://shaders/energy_flow.gdshader");
        for (int i = 0; i < _lines.Length; i++) _lines[i] = new ShaderMaterial { Shader = shader };
        static Vector3 W(float x, float y) => new(x, y, CableZ);

        // roof: out from under the eave, down the back wall, into the inverter's top
        float proud = EaveFront + 0.016f;
        Cable(Line.Solar, 0f, new(0.125f, Eaves + 0.03f, proud), new(0.125f, Eaves - 0.018f, proud), new(0.125f, Eaves - 0.018f, CableZ),
            W(0.125f, 0.212f), W(-0.012f, 0.212f), W(-0.012f, 0.17f));
        // inverter to battery
        Cable(Line.Battery, 0f, W(-0.085f, 0.12f), W(-0.205f, 0.12f));

        // the house trunk: up from the inverter, one branch to the fridge, one through the floor to the lamp and the TV
        float junction = Cable(Line.House, 0f, W(-0.078f, 0.17f), W(-0.078f, 0.237f));
        Cable(Line.House, junction, W(-0.078f, 0.237f), W(-0.36f, 0.237f), W(-0.36f, 0.2f));
        float split = Cable(Line.House, junction, W(-0.078f, 0.237f), W(-0.078f, Upstairs));
        Cable(Line.House, split, W(-0.078f, Upstairs), W(LampX, Upstairs));
        Cable(Line.House, split, W(-0.078f, Upstairs), W(TvX - 0.05f, Upstairs));

        // the grid: from the pole's arm, sagging to the gable wall, along the wall to the meter, the meter to the inverter
        float wall = Cable(Line.Grid, 0f, new(0.393f, 0.728f, PoleZ), new(0.365f, 0.49f, -0.06f), new(0.335f, 0.31f, -0.13f),
            W(0.3f, 0.23f), W(0.27f, 0.222f));
        float meter = Cable(Line.Grid, wall, W(0.27f, 0.222f), W(0.18f, 0.222f), W(0.18f, 0.175f));
        Cable(Line.Grid, meter, W(0.155f, 0.12f), W(0.01f, 0.12f));
    }

    private const float Upstairs = FloorTop + 0.03f;

    /// <summary>
    /// A cable through <paramref name="way"/> in the direction its power runs, its beads starting <paramref name="from"/> m along the
    /// line; returns where it ends along it, for a branch to carry on from.
    /// </summary>
    private float Cable(Line line, float from, params Vector3[] way)
    {
        var mesh = Tube(way, from, out float end);
        var cable = new MeshInstance3D
        {
            Name = $"Cable{line}",
            Mesh = mesh,
            MaterialOverride = _lines[(int)line],
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            // the beads swell past the mesh's box
            ExtraCullMargin = 0.02f,
        };
        AddChild(cable);
        if (line == Line.Battery) _batteryCables.Add(cable);
        return end;
    }

    private const float CableRadius = 0.0075f, Bend = 0.016f, Step = 0.003f;
    private const int Sides = 8;

    /// <summary>A tube along <paramref name="way"/>, its corners rounded, a ring every few mm (the shader swells them); UV.x metres.</summary>
    private static ArrayMesh Tube(Vector3[] way, float from, out float end)
    {
        var path = new List<Vector3> { way[0] };
        for (int i = 1; i < way.Length - 1; i++)
        {
            var into = way[i - 1] - way[i];
            var on = way[i + 1] - way[i];
            var a = way[i] + into.Normalized() * Mathf.Min(Bend, into.Length() * 0.5f);
            var b = way[i] + on.Normalized() * Mathf.Min(Bend, on.Length() * 0.5f);
            for (int k = 0; k <= 6; k++)
            {
                float t = k / 6f;
                path.Add(a.Lerp(way[i], t).Lerp(way[i].Lerp(b, t), t));
            }
        }
        path.Add(way[^1]);

        var points = new List<Vector3> { path[0] };
        for (int i = 1; i < path.Count; i++)
        {
            var (a, b) = (path[i - 1], path[i]);
            int parts = Math.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / Step));
            for (int k = 1; k <= parts; k++)
                if (a.Lerp(b, (float)k / parts) is var p && p.DistanceSquaredTo(points[^1]) > 1e-8f)
                    points.Add(p);
        }

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float along = from;
        // one frame carried down the path, so the tube never twists
        var side = Vector3.Zero;
        for (int i = 0; i < points.Count; i++)
        {
            var tangent = (points[Math.Min(i + 1, points.Count - 1)] - points[Math.Max(i - 1, 0)]).Normalized();
            if (i == 0) side = tangent.Cross(Mathf.Abs(tangent.Z) < 0.9f ? Vector3.Back : Vector3.Up);
            side = (side - tangent * side.Dot(tangent)).Normalized();
            if (i > 0) along += points[i].DistanceTo(points[i - 1]);
            var other = tangent.Cross(side);
            for (int k = 0; k < Sides; k++)
            {
                float a = Mathf.Tau * k / Sides;
                var n = side * Mathf.Cos(a) + other * Mathf.Sin(a);
                st.SetNormal(n);
                st.SetUV(new Vector2(along, 0));
                st.AddVertex(points[i] + n * CableRadius);
            }
        }
        for (int i = 0; i + 1 < points.Count; i++)
            for (int k = 0; k < Sides; k++)
            {
                int p = i * Sides + k, q = i * Sides + (k + 1) % Sides;
                // clockwise from outside is Godot's front
                foreach (int index in stackalloc[] { p, p + Sides, q, q, p + Sides, q + Sides }) st.AddIndex(index);
            }
        ShowcaseTrace.Mark();
        end = along;
        return st.Commit();
    }

    // ---- the viewer ------------------------------------------------------------------------

    private static SolarHouse Shown(EnergyState state)
    {
        var house = Build();
        house.Show(state, 1.0);
        return house;
    }

    [Showcase("Energy", "Solar house - day, charging")]
    private static Node3D Day() => Shown(new(Solar: 1f, ToBattery: 0.8f, FromBattery: 0f, House: 0.6f, Grid: 0f, Charge: 0.6f, Lights: 0.3f, Sun: 1f));

    [Showcase("Energy", "Solar house - night, battery")]
    private static Node3D Night() => Shown(new(Solar: 0f, ToBattery: 0f, FromBattery: 0.7f, House: 0.7f, Grid: 0f, Charge: 0.7f, Lights: 1f, Sun: 0f));

    [Showcase("Energy", "Solar house - night, grid")]
    private static Node3D FromGrid() => Shown(new(Solar: 0f, ToBattery: 0f, FromBattery: 0f, House: 0.7f, Grid: 0.7f, Charge: 0f, Lights: 1f, Sun: 0f));
}

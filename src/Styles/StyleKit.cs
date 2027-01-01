using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.Styles;

/// <summary>
/// How finely the mesh builders work for a style: rounder tubes, more segments, overhangs. Tile
/// builds carry it to their builders, which only implement <see cref="Low"/> so far.
/// </summary>
public enum MeshDetail
{
    /// <summary>Every builder as it is: PS1's.</summary>
    Low,
    High,
}

/// <summary>What a world material is for. Each style answers with its own shader, or borrows one.</summary>
public enum MaterialRole
{
    Terrain,
    Road,
    Building,
    /// <summary>The 3D trees near the camera.</summary>
    Tree,
    /// <summary>The camera-facing billboard trees beyond <see cref="StyleKit.TreeNear"/>.</summary>
    TreeFar,
    Water,
    /// <summary>Occasion decor and creatures.</summary>
    Prop,
    Interior,
    /// <summary>Rooms that stand in place in the world and see its sun: an airport's terminals and bridges (#3349). Lit in the realistic styles, <see cref="Interior"/> in the others.</summary>
    Terminal,
    /// <summary>The GPX track ribbon.</summary>
    Path,
    /// <summary>Falling snow.</summary>
    Precip,
    /// <summary>
    /// Dressed figures, with their clothes' finishes (<c>Avatar/HumanMeshBuilder.FigureMaterial</c>);
    /// shaded like <see cref="StyleKit.Figure"/>'s plain ones.
    /// </summary>
    Figure,
    /// <summary>The panes of a shop's or a venue's glazed front (<c>Interiors/VenueFront</c>).</summary>
    ShopGlass,
    /// <summary>Vehicles' bodies (<c>Avatar/HumanMeshBuilder.VehicleMaterial</c>): the figures' shaders until a style has its own.</summary>
    Vehicle,
    /// <summary>The vehicles that wear the plain material in PS1 and Cartoon (traffic, trains, helicopters): <c>VehicleMaterial(plain: true)</c>.</summary>
    VehiclePlain,
    /// <summary>Lift stations and pylons (<c>World/Ropeways/LiftMesh</c>, #3383): each vertex carries its surface (CUSTOM0.x) and UVs in metres.</summary>
    Ropeway,
    /// <summary>Lift cables (<c>World/Ropeways/LiftWorks</c>): strips turned to the eye, never thinner than a pixel.</summary>
    RopewayCable,
}

/// <summary>
/// Hands out the world materials for the current <see cref="VisualStyle"/>.
///
/// <para>
/// Each style names a parent, and a role a style has no shader for resolves through the chain
/// Realistic+ → Realistic− → Cartoon and PS1 → Cartoon. Cartoon is the base and the default: the
/// only complete style, with every role. A new visual is built once, in the base, and the other
/// styles borrow it until they get their own. <c>--style-report</c> lists what each style borrows.
/// </para>
/// </summary>
public static partial class StyleKit
{
    /// <summary>
    /// The style the player chose: the setting, or <c>/style</c>'s choice for this session. The
    /// world shows it from the next <see cref="Restyle"/>.
    /// </summary>
    public static VisualStyle Style => _session ?? GameSettings.Current.VisualStyle;

    private static VisualStyle? _session;

    /// <summary>The style a new player starts in (#849), and what an unknown <c>--style</c> name gives.</summary>
    public const VisualStyle Default = VisualStyle.Cartoon;

    /// <summary>
    /// Switches style for this session only, without saving it (<c>/style</c>): the saved setting
    /// is the settings menu's, and a test run's command-line overrides must not be written over it.
    /// </summary>
    public static void Choose(VisualStyle style)
    {
        _session = style;
        Chosen?.Invoke();
        ChoiceChanged?.Invoke();
    }

    /// <summary>
    /// The settings menu's choice: saved with the settings (the menu commits them, and
    /// <c>GameSettings.Changed</c> restyles the world), and it ends any <c>/style</c> choice.
    /// </summary>
    public static void ChooseSetting(VisualStyle style)
    {
        _session = null;
        var s = GameSettings.Current;
        // Realistic+ is on trial until it is kept in a game that runs on Forward+ (#2940)
        s.StyleTrial = StyleTrial.AfterChoice(s.StyleTrial, s.VisualStyle, style, OnForwardPlus);
        s.VisualStyle = style;
    }

    /// <summary>The styles the settings menu offers: those with a look of their own so far.</summary>
    public static readonly VisualStyle[] MenuStyles =
        [VisualStyle.Ps1, VisualStyle.Cartoon, VisualStyle.RealisticLow, VisualStyle.RealisticHigh];

    /// <summary>Whether a style needs the Forward+ renderer, which Godot only picks at startup.</summary>
    public static bool NeedsForwardPlus(VisualStyle style) => Pick(style, l => l.Effects).Value;

    /// <summary>Whether this run is on Forward+ (<c>--rendering-method forward_plus</c>).</summary>
    public static bool OnForwardPlus => RenderingServer.GetCurrentRenderingMethod() == "forward_plus";

    /// <summary>
    /// Whether this run is on the Mobile renderer: a phone's or a standalone headset's tiled GPU, where the draw
    /// order decides what early depth rejection saves (<see cref="CoverFirst"/>, #1112, #1216).
    /// </summary>
    public static bool OnMobileRenderer => RenderingServer.GetCurrentRenderingMethod() == "mobile";

    /// <summary>"PS1", "Cartoon", "Realistic−", "Realistic+": for menus.</summary>
    public static string Label(VisualStyle style) => style switch
    {
        VisualStyle.Ps1 => "PS1",
        VisualStyle.Cartoon => "Cartoon",
        VisualStyle.RealisticLow => "Realistic−",
        _ => "Realistic+",
    };

    /// <summary>Raised by <see cref="Choose"/>: the client world restyles itself. Main thread.</summary>
    public static event System.Action? Chosen;

    /// <summary>
    /// Raised by <see cref="Choose"/> for what is not the world (the render scale, which is style
    /// dependent): a listener on <see cref="Chosen"/> would make <see cref="HasWorld"/> true.
    /// </summary>
    public static event System.Action? ChoiceChanged;

    /// <summary>Whether a client world is listening for <see cref="Chosen"/>.</summary>
    public static bool HasWorld => Chosen != null;

    /// <summary>
    /// The style the kit hands out and the world shows: <see cref="Style"/> as of the last
    /// <see cref="Restyle"/>, so a material made between a settings change and the restyle still
    /// matches the others.
    /// </summary>
    public static VisualStyle Applied => _applied ??= Style;

    private static VisualStyle? _applied;

    /// <summary>For a check on the main thread: what is built from now on is built as in this style; no material changes.</summary>
    internal static void Pretend(VisualStyle style) => _applied = style;
    private static bool _appliedLean;
    private static int _appliedSplits;

    /// <summary>The style a style borrows from; null for the base.</summary>
    public static VisualStyle? Parent(VisualStyle style) => style switch
    {
        VisualStyle.RealisticHigh => VisualStyle.RealisticLow,
        VisualStyle.RealisticLow => VisualStyle.Cartoon,
        VisualStyle.Ps1 => VisualStyle.Cartoon,
        _ => null,
    };

    private const VisualStyle Base = VisualStyle.Cartoon;

    /// <summary>Each style's own shaders. The base must have every role (<see cref="Report"/> checks).</summary>
    private static readonly Dictionary<VisualStyle, Dictionary<MaterialRole, string>> Shaders = new()
    {
        [VisualStyle.Ps1] = new()
        {
            [MaterialRole.Terrain] = "res://shaders/ps1_terrain.gdshader",
            [MaterialRole.Road] = "res://shaders/ps1_road.gdshader",
            [MaterialRole.Building] = "res://shaders/ps1_building.gdshader",
            [MaterialRole.Tree] = "res://shaders/ps1_tree.gdshader",
            [MaterialRole.TreeFar] = "res://shaders/ps1_treefar.gdshader",
            [MaterialRole.Water] = "res://shaders/ps1_water.gdshader",
            [MaterialRole.Prop] = "res://shaders/ps1_prop.gdshader",
            [MaterialRole.Ropeway] = "res://shaders/ps1_prop.gdshader",
            [MaterialRole.Interior] = "res://shaders/ps1_interior.gdshader",
            [MaterialRole.Terminal] = "res://shaders/ps1_interior.gdshader",
            [MaterialRole.Path] = "res://shaders/ps1_path.gdshader",
            [MaterialRole.Figure] = "res://shaders/avatar.gdshader",
            [MaterialRole.Vehicle] = "res://shaders/avatar.gdshader",
            [MaterialRole.VehiclePlain] = "res://shaders/ps1_vehicle_plain.gdshader",
        },
        // interiors are unshaded in every style (rooms float in the dark under the terrain, out of
        // the sun) but lit by the hour and finished like the style (#388); the snow is unshaded
        // and the same in every style
        [VisualStyle.Cartoon] = new()
        {
            [MaterialRole.Precip] = "res://shaders/snowfall.gdshader",
            [MaterialRole.Interior] = "res://shaders/cartoon_interior.gdshader",
            [MaterialRole.Terminal] = "res://shaders/cartoon_interior.gdshader",
            [MaterialRole.Terrain] = "res://shaders/cartoon_terrain.gdshader",
            [MaterialRole.Road] = "res://shaders/cartoon_road.gdshader",
            [MaterialRole.Building] = "res://shaders/cartoon_building.gdshader",
            [MaterialRole.Tree] = "res://shaders/cartoon_tree.gdshader",
            [MaterialRole.TreeFar] = "res://shaders/cartoon_treefar.gdshader",
            [MaterialRole.Water] = "res://shaders/cartoon_water.gdshader",
            [MaterialRole.Prop] = "res://shaders/cartoon_prop.gdshader",
            [MaterialRole.Ropeway] = "res://shaders/cartoon_prop.gdshader",
            [MaterialRole.RopewayCable] = "res://shaders/ropeway_cable.gdshader",   // every style's
            [MaterialRole.Path] = "res://shaders/cartoon_path.gdshader",
            [MaterialRole.Figure] = "res://shaders/cartoon_avatar.gdshader",
            [MaterialRole.Vehicle] = "res://shaders/cartoon_avatar.gdshader",
            [MaterialRole.VehiclePlain] = "res://shaders/cartoon_vehicle_plain.gdshader",
            [MaterialRole.ShopGlass] = "res://shaders/shop_glass.gdshader",   // PS1's too
        },
        // path and snowfall are Cartoon's
        [VisualStyle.RealisticLow] = new()
        {
            [MaterialRole.Interior] = "res://shaders/real_interior.gdshader",
            [MaterialRole.Terminal] = "res://shaders/real_terminal.gdshader",
            [MaterialRole.Terrain] = "res://shaders/real_terrain.gdshader",
            [MaterialRole.Road] = "res://shaders/real_road.gdshader",
            [MaterialRole.Building] = "res://shaders/real_building.gdshader",
            [MaterialRole.Tree] = "res://shaders/real_tree.gdshader",
            [MaterialRole.TreeFar] = "res://shaders/real_treefar.gdshader",
            [MaterialRole.Water] = "res://shaders/real_water.gdshader",
            [MaterialRole.Figure] = "res://shaders/real_avatar.gdshader",
            [MaterialRole.Vehicle] = "res://shaders/real_vehicle.gdshader",
            [MaterialRole.VehiclePlain] = "res://shaders/real_vehicle.gdshader",
            [MaterialRole.Prop] = "res://shaders/real_prop.gdshader",
            [MaterialRole.Ropeway] = "res://shaders/real_prop.gdshader",   // until the lifts get their own (CUSTOM0.x)
            [MaterialRole.ShopGlass] = "res://shaders/real_shop_glass.gdshader",
        },
        [VisualStyle.RealisticHigh] = new(),
    };

    /// <summary>Which style's shader a role resolves to in <paramref name="style"/>, and its path.</summary>
    public static (VisualStyle From, string Path) Resolve(VisualStyle style, MaterialRole role)
    {
        for (VisualStyle? s = style; s is { } at; s = Parent(at))
            if (Shaders[at].TryGetValue(role, out var path))
                return (at, path);
        throw new KeyNotFoundException($"the base style has no {role} shader");
    }

    /// <summary>
    /// A new material for <paramref name="role"/> in the applied style, with the style's own
    /// settings for that role already applied. The kit keeps a weak hold on it, so
    /// <see cref="Restyle"/> can move it to another style in place. Main thread.
    /// </summary>
    public static ShaderMaterial Material(MaterialRole role)
    {
        var m = new ShaderMaterial();
        Configure(m, role, Applied);
        lock (Live)
        {
            Live.RemoveAll(l => !l.Material.TryGetTarget(out _));
            Live.Add((new System.WeakReference<ShaderMaterial>(m), role));
        }
        return m;
    }

    /// <summary>
    /// Whether the roads, buildings and water draw before the ground (#1112): on the Mobile renderer (#1216), whose
    /// tiled GPUs shade every opaque pixel that is not rejected by depth first; a desktop GPU sorts by depth anyway.
    /// Settable to measure it (<c>--hidetoggle @order</c>), which moves every live material of those roles at once.
    /// </summary>
    public static bool CoverFirst
    {
        get => _coverFirst;
        set
        {
            _coverFirst = value;
            lock (Live)
                foreach (var (weak, role) in Live)
                    if (role is MaterialRole.Road or MaterialRole.Building or MaterialRole.Water && weak.TryGetTarget(out var m))
                        m.RenderPriority = value ? -1 : 0;
        }
    }
    private static bool _coverFirst = OnMobileRenderer;

    /// <summary>
    /// Measuring only (<c>--hidetoggle @plainground</c>, #1112): every live ground material on the cheapest shader
    /// there is (unshaded vertex colour) and back, to tell what the ground's shading costs from what its triangles do.
    /// </summary>
    public static void PlainGround(bool on)
    {
        var plain = GD.Load<Shader>("res://shaders/debug_plain_terrain.gdshader");
        lock (Live)
            foreach (var (weak, role) in Live)
                if (role == MaterialRole.Terrain && weak.TryGetTarget(out var m))
                {
                    if (on) { if (m.Shader != plain) { m.SetMeta(PlainWas, m.Shader); m.Shader = plain; } }
                    else if (m.HasMeta(PlainWas)) { m.Shader = m.GetMeta(PlainWas).As<Shader>(); m.RemoveMeta(PlainWas); }
                }
    }
    private static readonly StringName PlainWas = "plain_was";
    private static readonly StringName WorldAmbient = "world_ambient";

    /// <summary>Every material handed out that is still alive, and its role.</summary>
    private static readonly List<(System.WeakReference<ShaderMaterial> Material, MaterialRole Role)> Live = new();

    /// <summary>
    /// Moves the world to <see cref="Style"/>: every live material gets that style's shader for
    /// its role and its settings, in place, so every mesh using it changes at once. Godot keeps a
    /// material's parameters across a shader change, so what the game pushed into it (fog, the
    /// sightline cut, occupancy, open doors) carries over. The rest of the world follows from
    /// <c>ClientWorld.ApplyStyle</c>: environment, sun, and the terrain's rings and mesh detail.
    /// False when the world already shows <see cref="Style"/>. Main thread.
    /// </summary>
    public static bool Restyle()
    {
        // the Detail preset also picks shaders (Very low's lighter variants) and the sun's cascades (#1216)
        bool lean = GameSettings.Lean;
        int splits = ShadowSplits;
        if (_applied == Style && _appliedLean == lean && _appliedSplits == splits) return false;
        _applied = Style;
        _appliedLean = lean;
        _appliedSplits = splits;
        lock (Live)
        {
            Live.RemoveAll(l => !l.Material.TryGetTarget(out _));
            foreach (var (weak, role) in Live)
                if (weak.TryGetTarget(out var m))
                    Configure(m, role, Applied);
        }
        lock (Figures)
        {
            Figures.RemoveAll(f => !f.Material.TryGetTarget(out _));
            foreach (var (weak, plain) in Figures)
                if (weak.TryGetTarget(out var m))
                    Shade(m, plain);
        }
        lock (Panes)
            foreach (var weak in Panes)
                if (weak.TryGetTarget(out var m))
                    Mirror(m);
        Avatar.SkinnedFigure.Restyled();
        return true;
    }

    // --- avatars, vehicles, birds and items ----------------------------------------------------

    /// <summary>What a figure material was built with, for PS1 and for going back to it.</summary>
    private readonly record struct PlainFigure(BaseMaterial3D.DiffuseModeEnum Diffuse,
        BaseMaterial3D.SpecularModeEnum Specular, float Roughness, bool Rim, float RimAmount, float RimTint, bool Solid = false);

    private static readonly List<(System.WeakReference<StandardMaterial3D> Material, PlainFigure Plain)> Figures = new();

    /// <summary>
    /// The vertex-coloured standard material of avatars, vehicles, birds and items
    /// (<c>Avatar/HumanMeshBuilder.Material</c>), and any other lit solid built as a plain
    /// <see cref="StandardMaterial3D"/> (the title diorama, build debris, soot, crate planks: #1068),
    /// shaded for the applied style: PS1's as built, Cartoon's with a toon diffuse and a rim.
    /// Kept like the shader materials, so a restyle reaches it. Pass it fresh, never a duplicate of
    /// a shaded one: what it is given is its plain look. Any thread (mesh builders make figures on
    /// workers).
    /// </summary>
    public static StandardMaterial3D Figure(StandardMaterial3D m)
    {
        var plain = new PlainFigure(m.DiffuseMode, m.SpecularMode, m.Roughness, m.RimEnabled, m.Rim, m.RimTint);
        lock (Figures)
        {
            Figures.RemoveAll(f => !f.Material.TryGetTarget(out _));
            Figures.Add((new System.WeakReference<StandardMaterial3D>(m), plain));
        }
        Shade(m, plain);
        return m;
    }

    /// <summary>
    /// The plain standard material of a solid object that is not a figure (a smoke cloud, a
    /// fishing float, a bus-stop sign): unshaded in PS1 as such things always were, lit and shaded
    /// like a <see cref="Figure"/> in the lit styles, so it does not glow in a sunlit world (#1069).
    /// Kept and restyled live like a figure. Glows, signs that light themselves, beams, screens,
    /// debug and UI stay unshaded on their own material. Any thread.
    /// </summary>
    public static StandardMaterial3D Solid(StandardMaterial3D m)
    {
        var plain = new PlainFigure(m.DiffuseMode, m.SpecularMode, m.Roughness, m.RimEnabled, m.Rim, m.RimTint, Solid: true);
        lock (Figures)
        {
            Figures.RemoveAll(f => !f.Material.TryGetTarget(out _));
            Figures.Add((new System.WeakReference<StandardMaterial3D>(m), plain));
        }
        Shade(m, plain);
        return m;
    }

    /// <summary>
    /// A vehicle's see-through glass: as built in every style, with what the pane mirrors added over it in the realistic
    /// ones (#2733). Kept and restyled live like a figure. Any thread.
    /// </summary>
    public static StandardMaterial3D Glass(StandardMaterial3D m)
    {
        lock (Panes)
        {
            Panes.RemoveAll(p => !p.TryGetTarget(out _));
            Panes.Add(new System.WeakReference<StandardMaterial3D>(m));
        }
        Mirror(m);
        return m;
    }

    private static readonly List<System.WeakReference<StandardMaterial3D>> Panes = new();
    private static readonly System.Lazy<ShaderMaterial> Sheen = new(() => new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/real_glass_sheen.gdshader") });

    private static void Mirror(StandardMaterial3D m) => m.NextPass = StyleFinish == Finish.Realistic ? Sheen.Value : null;

    private static void Shade(StandardMaterial3D m, PlainFigure plain)
    {
        if (plain.Solid)
            m.ShadingMode = StyleFinish == Finish.Flat ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel;
        if (StyleFinish == Finish.Realistic)
        {
            // one material for paint, cloth and skin alike: a compromise until the builders give
            // each its own surface
            m.DiffuseMode = plain.Diffuse;
            m.SpecularMode = BaseMaterial3D.SpecularModeEnum.SchlickGgx;
            m.Roughness = 0.55f;
            m.RimEnabled = false;
            return;
        }
        if (StyleFinish == Finish.Cartoon)
        {
            m.DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Toon;
            m.SpecularMode = BaseMaterial3D.SpecularModeEnum.Toon;
            m.Roughness = 0.9f;
            m.RimEnabled = true;
            m.Rim = 0.35f;
            m.RimTint = 0.6f;
            return;
        }
        m.DiffuseMode = plain.Diffuse;
        m.SpecularMode = plain.Specular;
        m.Roughness = plain.Roughness;
        m.RimEnabled = plain.Rim;
        m.Rim = plain.RimAmount;
        m.RimTint = plain.RimTint;
    }

    private static void Configure(ShaderMaterial m, MaterialRole role, VisualStyle style)
    {
        var (from, path) = Resolve(style, role);
        // Very low's own variant where a style has one (#1112, any device since #1216): no discard (it turned a
        // Quest's early depth rejection off), no read of the scene's depth, a lighter finish (NO_DISCARD, STANDALONE)
        if (GameSettings.Lean && path.Replace(".gdshader", "_standalone.gdshader") is var standalone
            && ResourceLoader.Exists(standalone))
            path = standalone;
        // a phone's own variant where a style has one (#2159): Cartoon's full building shader does not link on an
        // Adreno 630's driver, and the error it raised on a worker thread could hang the game
        else if (Core.Platform.IsMobile && path.Replace(".gdshader", "_mobile.gdshader") is var mobile
            && ResourceLoader.Exists(mobile))
            path = mobile;
        if (role == MaterialRole.Terrain && Core.CmdArgs.Has("--plainterrain")) path = "res://shaders/debug_plain_terrain.gdshader";
        if (role == MaterialRole.Terrain && Core.CmdArgs.Has("--litterrain")) path = "res://shaders/debug_lit_terrain.gdshader";
        if (role == MaterialRole.Terrain && Core.CmdArgs.Int("--terrainvariant") is int tv) path = $"res://shaders/debug_terrain_variant_{tv}.gdshader";
        var shader = GD.Load<Shader>(path);
#if DEBUG
        shader = LookLab.Override(path) ?? shader;
#endif
        if (m.Shader != shader) m.Shader = shader;
        // PS1's finish (shaders/common/retro.gdshaderinc) belongs to PS1: off wherever another
        // style draws with a PS1 body, borrowed or wrapped
        if (HasUniform(shader, "retro")) m.SetShaderParameter("retro", style == VisualStyle.Ps1);
        // the Mobile renderer (#1112, #1216): the trees' dissolve discards, which turns a tiled GPU's early depth
        // rejection off for every draw after it, so they go last (opaque draws sort by priority first)
        if (OnMobileRenderer && role is MaterialRole.Tree or MaterialRole.TreeFar) m.RenderPriority = 2;
        // and what covers the ground goes before it: the roads on it, the buildings in front of it and the (opaque)
        // water over the lake bed, so the ground's costly pixels under them are rejected instead of shaded twice
        if (CoverFirst && role is MaterialRole.Road or MaterialRole.Building or MaterialRole.Water) m.RenderPriority = -1;
        switch (role)
        {
            case MaterialRole.Tree:
                m.SetShaderParameter("tree_lod", TreeLod);
                m.SetShaderParameter("tree_near", TreeNear);
                m.SetShaderParameter("tree_fade", TreeFade);
                if (HasUniform(shader, "mid_near")) TreeLevels(m);
                break;
            case MaterialRole.TreeFar:
                m.SetShaderParameter("tree_near", TreeNear);
                m.SetShaderParameter("tree_fade", TreeFade);
                break;
            // rooms light themselves; the lit styles' street is lit by Godot's sun and ambient,
            // brighter than albedo at noon, so a room keeps up with it (#388)
            case MaterialRole.Interior or MaterialRole.Terminal:
                m.SetShaderParameter("light_gain", InteriorLightGain(style));
                break;
            // the water's own screen-space reflections (#299): where the style has Forward+'s effects
            case MaterialRole.Water when HasUniform(shader, "ssr_steps"):
                m.SetShaderParameter("ssr_steps", EffectsOn && GameSettings.Current.RealReflections ? WaterSteps : 0);
                m.SetShaderParameter("sky_drawn", WaterSky);
                break;
        }
        // the realistic shaders' textures, wherever they are drawn (Realistic+ borrows them)
        if (from == VisualStyle.RealisticLow)
            foreach (var (name, file) in RealTextures(role))
                if (ResourceLoader.Exists(file))
                    m.SetShaderParameter(name, GD.Load<Texture>(file));
        if (from == VisualStyle.RealisticLow && role == MaterialRole.Figure) Avatar.Real.RealPeople.Apply(m, half: !EffectsOn);
        // the ground's materials, in two arrays; the light version at half size
        if (from == VisualStyle.RealisticLow && role == MaterialRole.Terrain) RealGround.Apply(m, half: !EffectsOn);
        // the streets' and buildings' materials, in two arrays; the light version at half size
        if (from == VisualStyle.RealisticLow && role is (MaterialRole.Road or MaterialRole.Building)) RealTowns.Apply(m, half: !EffectsOn);
#if DEBUG
        LookLab.Apply(m, role);
#endif
        // last, so the style's parameters are set and kept for when the override goes
        if (_debugShader != null) m.Shader = _debugShader;
    }

#if DEBUG
    /// <summary>Every live material set up again for the applied style: <see cref="LookLab"/> changed something. Main thread.</summary>
    internal static void Reconfigure()
    {
        lock (Live)
            foreach (var (weak, role) in Live)
                if (weak.TryGetTarget(out var m))
                    Configure(m, role, Applied);
        ReconfigureOwned();
    }

    /// <summary><c>/style reload [folder]</c>: the live materials' shaders, read again from disk (<see cref="LookLab"/>).</summary>
    internal static string ReloadShaders(string? root, string? only)
    {
        var paths = new List<string>();
        foreach (var role in System.Enum.GetValues<MaterialRole>()) paths.Add(Resolve(Applied, role).Path);
        if (StyleFinish == Finish.Realistic) paths.AddRange(["res://shaders/real_sky.gdshader", "res://shaders/real_sky_low.gdshader"]);
        lock (Owned) foreach (var (_, path) in Owned) paths.Add(path);
        string said = LookLab.Reload(paths, root, only);
        Reconfigure();
        if (_realSky != null) _realSky.Shader = SkyShader();
        return said;
    }
#endif

    private static Shader? _debugShader;

    /// <summary>The applied style's gain on a terminal hall's light: what <c>HallLight</c> gives the people in it.</summary>
    public static float HallGain => InteriorLightGain(Applied);

    /// <summary>A room's exposure next to the style's sunlit street (calibrated by eye, #388).</summary>
    private static float InteriorLightGain(VisualStyle style) => Pick(style, l => l.Finish).Value switch
    {
        Finish.Realistic => 1.35f,
        Finish.Cartoon => 1.15f,
        _ => 1.0f,
    };

    /// <summary>
    /// Draws every world material with <paramref name="shader"/> instead of its style's (the debug
    /// menu's clay and vertex-colour views, #339), or with its own again when null. In place, like
    /// <see cref="Restyle"/>, so materials made meanwhile follow too. Main thread.
    /// </summary>
    public static void OverrideShader(Shader? shader)
    {
        if (shader == _debugShader) return;
        _debugShader = shader;
        lock (Live)
        {
            Live.RemoveAll(l => !l.Material.TryGetTarget(out _));
            foreach (var (weak, role) in Live)
                if (weak.TryGetTarget(out var m))
                    Configure(m, role, Applied);
        }
    }

    private static bool HasUniform(Shader shader, string name)
    {
        foreach (var u in shader.GetShaderUniformList())
            if (u.AsGodotDictionary()["name"].AsString() == name)
                return true;
        return false;
    }

    // --- the rest of a style's look ------------------------------------------------------------
    // Beyond its shaders, a style decides its environment, whether there is a sun, and the
    // terrain's geometry. Each item walks the fallback chain on its own, like the roles.

    /// <summary>A style's look beyond its shaders; null borrows the parent's.</summary>
    private sealed record Look(MeshDetail? Detail = null, int? FinestStride = null, bool? Sun = null, Finish? Finish = null,
        float? TreeNear = null, bool? Effects = null, bool? Photos = null, float? GroundErrorPx = null);

    /// <summary>
    /// A style's finish outside its shaders: how its sky, ambient light and haze are made and
    /// driven through the day, and how avatars and vehicles are shaded (<see cref="Figure"/>).
    /// </summary>
    private enum Finish
    {
        /// <summary>PS1: a flat background colour, ambient light for the avatars only, plain figures.</summary>
        Flat,
        /// <summary>A gradient sky, filmic tonemap, cool blue shade, strong aerial haze; toon figures.</summary>
        Cartoon,
        /// <summary>A sky that scatters the sun's light and lights the scene (#2731), haze, glow; PBR figures.</summary>
        Realistic,
    }

    private static readonly Dictionary<VisualStyle, Look> Looks = new()
    {
        [VisualStyle.Ps1] = new(MeshDetail.Low, Sun: false, Finish: Finish.Flat, GroundErrorPx: 0f),
        [VisualStyle.Cartoon] = new(MeshDetail.High, FinestStride: 1, Sun: true, Finish: Finish.Cartoon, TreeNear: 220f,
            Effects: false, Photos: false, GroundErrorPx: 1f),
        // Textures carry the surface detail, so 2 m quads underfoot rather than 1 m: the
        // prototype's biggest geometry lever (Realistic-, Riddes, M1 Pro: ~25 -> 11-20 ms)
        // ...and 3D trees to 45 m only: one is 3-6k triangles against Cartoon's 50-120, drawn again for the shadows,
        // and the far ones are pictures of the same trees
        [VisualStyle.RealisticLow] = new(FinestStride: 2, Finish: Finish.Realistic, TreeNear: 45f, GroundErrorPx: 1f),
        // Realistic- plus Forward+'s effects and the SWISSIMAGE drape
        [VisualStyle.RealisticHigh] = new(TreeNear: 95f, Effects: true, Photos: true, GroundErrorPx: 0.5f),
    };

    /// <summary>An item of <paramref name="style"/>'s look, and the style it comes from.</summary>
    private static (T Value, VisualStyle From) Pick<T>(VisualStyle style, System.Func<Look, T?> item) where T : struct
    {
        for (VisualStyle? s = style; s is { } at; s = Parent(at))
            if (item(Looks[at]) is { } value)
                return (value, at);
        throw new KeyNotFoundException($"the base style has no {typeof(T).Name} in its look");
    }

    /// <summary>How finely the applied style's tile meshes are built.</summary>
    public static MeshDetail Detail => Pick(Applied, l => l.Detail).Value;

    /// <summary>
    /// The finest terrain stride the applied style draws, in metres: no LOD ring is finer
    /// (<see cref="Terrain.LodPolicy.Create"/>).
    /// </summary>
    public static int FinestStride => Pick(Applied, l => l.FinestStride).Value;

    /// <summary>
    /// How far off, in pixels of the picture, the applied style may draw the Earth's near ground to save triangles
    /// (<see cref="Terrain.Earth.LeafLods"/>, #2732); 0: every leaf whole at any distance. A phone keeps Cartoon at 0: it has
    /// its own older levels and the jittered colours (#3115).
    /// </summary>
    public static float GroundErrorPx => Pick(Applied, l => l.GroundErrorPx) is var (px, from)
        && from == VisualStyle.Cartoon && Core.Platform.IsMobile ? 0f : px;

    /// <summary>Whether the applied style lights the world with a real sun (a shadowed <see cref="DirectionalLight3D"/>).</summary>
    public static bool HasSun => Pick(Applied, l => l.Sun).Value;

    /// <summary>Whether the applied style drapes the SWISSIMAGE photos over its terrain (<c>Terrain/PhotoLayer</c>).</summary>
    public static bool HasPhotos => Pick(Applied, l => l.Photos).Value;

    /// <summary>
    /// Whether the applied style's screen-space and volumetric effects are on: the style asks for
    /// them and this run is on Forward+. On Mobile a Realistic+ choice draws as Realistic−, and so
    /// does VR: each effect runs once an eye, at a headset's resolution (#1036).
    /// </summary>
    public static bool EffectsOn => Pick(Applied, l => l.Effects).Value && OnForwardPlus && !XR.XrSession.Active;

    /// <summary>"--sdfgi": global illumination in Realistic+, to look into it only: it turns shade black (docs/notes/styles/realistic-plus.md).</summary>
    private static readonly bool Sdfgi = CmdArgs.Has("--sdfgi");

    private static Finish StyleFinish => Pick(Applied, l => l.Finish).Value;

    // --- names ---------------------------------------------------------------------------------

    /// <summary>What <c>--style</c> and <c>/style</c> take: the short names first, then the long ones.</summary>
    public static readonly (string Name, VisualStyle Style)[] Names =
    [
        ("ps1", VisualStyle.Ps1),
        ("cartoon", VisualStyle.Cartoon),
        ("real-", VisualStyle.RealisticLow),
        ("real+", VisualStyle.RealisticHigh),
        ("realistic-", VisualStyle.RealisticLow),
        ("realistic+", VisualStyle.RealisticHigh),
    ];

    public static bool TryParse(string text, out VisualStyle style)
    {
        foreach (var (name, s) in Names)
            if (string.Equals(name, text.Trim(), System.StringComparison.OrdinalIgnoreCase))
            {
                style = s;
                return true;
            }
        style = Default;
        return false;
    }

    /// <summary>"ps1", "cartoon", "real-", "real+".</summary>
    public static string NameOf(VisualStyle style) => System.Array.Find(Names, n => n.Style == style).Name;

    // --- trees -------------------------------------------------------------------------------
    // Forest tiles hold up to 60k trees. Beyond TreeNear a tree is a camera-facing billboard,
    // inside it the 3D tree, crossfaded per tree with a dither.

    /// <summary>Whether far trees are billboards. "--tree-lod off" keeps every tree 3D, as before.</summary>
    public static bool TreeLod { get; } = CmdArgs.Value("--tree-lod") is not ("off" or "0" or "false");

    /// <summary>
    /// Where the 3D trees hand over to billboards in the applied style, in metres (PS1 and Cartoon
    /// 220, the realistic styles their setting's, <see cref="RealTreeNear"/>). "--tree-near m" overrides it in every style.
    /// </summary>
    public static float TreeNear => TreeNearArg ?? (StyleFinish == Finish.Realistic ? RealTreeNear : Pick(Applied, l => l.TreeNear).Value);

    /// <summary>Whether the trees are Realistic−'s cheap ones: also for a Realistic+ choice drawn without its effects (<see cref="EffectsOn"/>).</summary>
    private static bool LightTrees => StyleFinish == Finish.Realistic && !EffectsOn;

    private static readonly float? TreeNearArg = CmdArgs.Float("--tree-near");

    /// <summary>
    /// Visibility range for a whole tile's 3D tree MultiMesh, whose trees lie in
    /// <paramref name="bounds"/>: Godot measures it to the AABB's centre, so this is the per-tree
    /// range, its crossfade and the half-diagonal. The height counts: a mountain tile's bounds
    /// reach from the valley floor to the summit, and its centre is far above a valley camera.
    /// </summary>
    public static float TreeNearRange(Aabb bounds) => TreeNear + TreeFade + bounds.Size.Length() * 0.5f;

    /// <summary>The crossfade's width, the tree shaders' <c>tree_fade</c>: short where the far trees are pictures of the near ones (#2734).</summary>
    private static float TreeFade => StyleFinish == Finish.Realistic ? TreeNear * 0.17f : 40f;

    /// <summary>How far any 3D tree can show: the handover plus its crossfade (<c>Terrain/NearTrees</c>).</summary>
    public static float TreeReach => TreeNear + TreeFade;

    /// <summary>
    /// The billboard material the tile builds put their far trees in; null leaves every tree 3D.
    /// Set on the main thread before the first tile builds, read by the build workers.
    /// </summary>
    public static ShaderMaterial? TreeFarMaterial { get; set; }

    // --- --style-report ------------------------------------------------------------------------

    public static bool ReportRequested => CmdArgs.Has("--style-report");

    /// <summary>
    /// <c>--style-report</c>: every role each style borrows, and from which style. Fails if the
    /// base misses a role or a listed shader does not exist. Returns the exit code.
    /// </summary>
    public static int Report()
    {
        int failures = 0;
        if (Looks[Base] is not { Detail: not null, FinestStride: not null, Sun: not null, Finish: not null, TreeNear: not null,
            Effects: not null, Photos: not null, GroundErrorPx: not null })
        {
            GD.PrintErr($"[style-report] FAIL: the base style {Base} has an incomplete look");
            failures++;
        }
        foreach (var role in System.Enum.GetValues<MaterialRole>())
        {
            if (!Shaders[Base].ContainsKey(role))
            {
                GD.PrintErr($"[style-report] FAIL: the base style {Base} has no {role} shader");
                failures++;
            }
        }
        foreach (var (style, id, path) in ModelCatalog.All())
            if (!ResourceLoader.Exists(path))
            {
                GD.PrintErr($"[style-report] FAIL: {style} {id}: {path} does not exist");
                failures++;
            }
        foreach (var (style, roles) in Shaders)
            foreach (var (role, path) in roles)
                if (!ResourceLoader.Exists(path))
                {
                    GD.PrintErr($"[style-report] FAIL: {style} {role}: {path} does not exist");
                    failures++;
                }
        if (failures == 0)
        {
            foreach (var style in System.Enum.GetValues<VisualStyle>())
            {
                var borrowed = new List<string>();
                foreach (var role in System.Enum.GetValues<MaterialRole>())
                {
                    var (from, _) = Resolve(style, role);
                    if (from != style) borrowed.Add($"{role}<-{from}");
                }
                void LookItem<T>(string name, System.Func<Look, T?> item) where T : struct
                {
                    var (_, from) = Pick(style, item);
                    if (from != style) borrowed.Add($"{name}<-{from}");
                }
                LookItem("detail", l => l.Detail);
                LookItem("finest-stride", l => l.FinestStride);
                LookItem("sun", l => l.Sun);
                LookItem("finish", l => l.Finish);
                LookItem("tree-near", l => l.TreeNear);
                LookItem("effects", l => l.Effects);
                LookItem("photos", l => l.Photos);
                // a model id no style down the chain has is the base's builder: the base's own
                foreach (var id in ModelCatalog.Ids)
                    if (ModelCatalog.Resolve(style, id) is { } model && model.From != style) borrowed.Add($"{id}<-{model.From}");
                    else if (ModelCatalog.Resolve(style, id) == null && style != Base) borrowed.Add($"{id}<-builder");
                GD.Print($"[style-report] {style}: {(borrowed.Count == 0 ? "complete" : $"borrows {borrowed.Count}: {string.Join(" ", borrowed)}")}");
            }
        }
        GD.Print($"RESULT {(failures == 0 ? "PASS" : $"FAIL ({failures})")}");
        return failures == 0 ? 0 : 1;
    }
}

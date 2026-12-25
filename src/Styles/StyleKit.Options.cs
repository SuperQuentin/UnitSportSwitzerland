using Godot;
using UnitSport.Core;

namespace UnitSport.Styles;

/// <summary>
/// The realistic styles' graphics options that are not light (#2791, docs/notes/styles/realistic-options.md): trees, water
/// and texture filtering, put on the live materials and the view as the settings change. The light's are in
/// <see cref="ApplyEffects"/>; nothing here reaches Cartoon or PS1.
/// </summary>
public static partial class StyleKit
{
    private static readonly StringName PTreeNear = "tree_near", PShadowSprays = "shadow_sprays", PWaterSteps = "ssr_steps";

    /// <summary>The steps of the water's own search for what it mirrors, with Reflections on.</summary>
    private const int WaterSteps = 24;

    /// <summary>The realistic styles' 3D tree distance; Realistic− no further than its budget of 95 m.</summary>
    private static float RealTreeNear => EffectsOn ? GameSettings.Current.RealTreeReachM
        : Mathf.Min(GameSettings.Current.RealTreeReachM, Pick(Applied, l => l.TreeNear).Value);

    /// <summary>Whether the 3D trees near the camera cast shadows in the applied style.</summary>
    public static bool TreeShadows => StyleFinish != Finish.Realistic || GameSettings.Current.RealTreeShadows != EffectLevel.Off;

    /// <summary>The share of its sprays a tree casts its shadow with (<c>body/tree_real</c>).</summary>
    private static float ShadowSprays => GameSettings.Current.RealTreeShadows == EffectLevel.High ? 0.5f : 0.25f;

    private static (float Near, float Sprays, int Water) _realOptions;

    /// <summary>The live tree and water materials as the settings have them; nothing when they are already.</summary>
    private static void ApplyRealOptions()
    {
        var want = (TreeNear, ShadowSprays, EffectsOn && GameSettings.Current.RealReflections ? WaterSteps : 0);
        if (_realOptions == want) return;
        _realOptions = want;
        lock (Live)
            foreach (var (weak, role) in Live)
            {
                if (role is not (MaterialRole.Tree or MaterialRole.TreeFar or MaterialRole.Water) || !weak.TryGetTarget(out var m)) continue;
                if (role == MaterialRole.Water) m.SetShaderParameter(PWaterSteps, want.Item3);
                else m.SetShaderParameter(PTreeNear, want.Item1);
                if (role == MaterialRole.Tree) m.SetShaderParameter(PShadowSprays, want.Item2);
            }
    }

    private static bool _filtered;

    /// <summary>The main view's texture filtering in the realistic styles; the project's own again in the others.</summary>
    private static void ApplyFiltering()
    {
        bool real = StyleFinish == Finish.Realistic;
        if (!real && !_filtered) return;
        _filtered = real;
        if ((Engine.GetMainLoop() as SceneTree)?.Root is not { } view) return;
        view.AnisotropicFilteringLevel = real ? GameSettings.Current.RealAnisotropy switch
        {
            16 => Viewport.AnisotropicFiltering.Anisotropy16X,
            8 => Viewport.AnisotropicFiltering.Anisotropy8X,
            4 => Viewport.AnisotropicFiltering.Anisotropy4X,
            2 => Viewport.AnisotropicFiltering.Anisotropy2X,
            _ => Viewport.AnisotropicFiltering.Disabled,
        } : (Viewport.AnisotropicFiltering)ProjectSettings.GetSettingWithOverride("rendering/textures/default_filters/anisotropic_filtering_level").AsInt32();
    }
}

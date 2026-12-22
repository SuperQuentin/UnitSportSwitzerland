using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// A fursuit's colours and paint layers as the figure shader sees them (#2178): a tiny float texture (8 x 4, layout in
/// <c>shaders/body/avatar.gdshaderinc</c>) on a <b>material variant</b> of the figure material, cached per suit, so figures in the
/// same suit share it and the shared <see cref="HumanMeshBuilder.FigureMaterial"/> is never touched (perf-shared-materials).
/// Changing a layer or a colour rewrites the texture (<see cref="Update"/>) and rebuilds nothing: a suit's skinned mesh is keyed
/// without them (<see cref="Fursuit.ShapeKey"/>).
/// <para>
/// A mesh that cannot take a variant (a driver baked into a vehicle's mesh, a passenger merged into a bus) draws with the shared
/// material: its fur is in the suit's base colours (the vertex colours carry them), without the paint layers.
/// </para>
/// </summary>
public static class FursuitPaint
{
    public const int Width = 8, Height = 4;
    /// <summary>The shader's own region for a digitigrade suit's socks (<c>fur_covers</c>): never in a suit's code, <see cref="FursuitRegion"/> is what is saved.</summary>
    private const int DigiSock = 32;
    public static readonly StringName Param = "fur_paint";
    private static readonly Dictionary<Fursuit, ShaderMaterial> Variants = new();

    /// <summary>
    /// The material of <paramref name="suit"/>: a variant of the figure material in the applied style (it follows a style change
    /// with every other figure material), one per suit, built on first use.
    /// </summary>
    public static ShaderMaterial MaterialFor(Fursuit suit)
    {
        if (Variants.TryGetValue(suit, out var m)) return m;
        // a full cache is emptied, not evicted by age: a figure keeps the material it was given
        if (Variants.Count >= 96) Variants.Clear();
        return Variants[suit] = Create(suit);
    }

    /// <summary>
    /// A material of its own for <paramref name="suit"/>, not cached: the builder's live preview, whose suit changes under it
    /// (<see cref="Update"/>) while every other figure keeps its cached one.
    /// </summary>
    public static ShaderMaterial Create(Fursuit suit)
    {
        var m = Styles.StyleKit.Material(Styles.MaterialRole.Figure);
        m.SetShaderParameter(Param, ImageTexture.CreateFromImage(Bake(suit)));
        return m;
    }

    /// <summary>Rewrites <paramref name="material"/>'s texture for <paramref name="suit"/> (a material from <see cref="Create"/> or <see cref="MaterialFor"/>): no mesh is rebuilt.</summary>
    public static void Update(ShaderMaterial material, Fursuit suit)
    {
        if (material.GetShaderParameter(Param).As<ImageTexture>() is { } tex) tex.Update(Bake(suit));
        else material.SetShaderParameter(Param, ImageTexture.CreateFromImage(Bake(suit)));
    }

    /// <summary>The suit's texture as an image (see the shader for the layout).</summary>
    public static Image Bake(Fursuit suit)
    {
        var img = Image.CreateEmpty(Width, Height, false, Image.Format.Rgbaf);
        for (int i = 0; i < Fursuit.MaxLayers; i++)
        {
            if (i >= suit.Layers.Count) continue;   // all zero: the layer is not there
            var l = suit.Layers[i];
            var c = l.Colour.ToColor();
            img.SetPixel(i, 0, new Color(c.R, c.G, c.B, 1f));
            // a digitigrade leg's socks go down over the paw and fade out over the hock (#2342): a hard edge there cuts the leg into a column and a pad
            bool sock = suit.Legs == FursuitLegs.Digitigrade && l is { Region: FursuitRegion.Legs, Pattern: FursuitPattern.Tips };
            img.SetPixel(i, 1, new Color(sock ? DigiSock : (int)l.Region, (int)l.Pattern, l.Size, l.Offset));
            img.SetPixel(i, 2, new Color(l.Mirror ? 1f : 0f, 0, 0, 0));
        }
        foreach (var (slot, rgb) in new[] { (0, suit.Main), (1, suit.Secondary), (2, suit.Accent), (3, suit.Pads) })
        {
            var c = rgb.ToColor();
            img.SetPixel(slot, 3, new Color(c.R, c.G, c.B, 1f));
        }
        var (eyeY, eyeX) = HumanMeshBuilder.FurFace(suit);
        img.SetPixel(4, 3, new Color(eyeY, eyeX, 0f, 1f));
        var (root, length) = HumanMeshBuilder.FurTail(suit);
        img.SetPixel(5, 3, new Color(root.X, root.Y, root.Z, length));
        return img;
    }
}

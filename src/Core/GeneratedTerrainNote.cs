using System;
using Godot;
using UnitSport.Terrain;

namespace UnitSport.Core;

/// <summary>
/// A faint "generated terrain" line in the corner while the ground under the camera is generated
/// rather than surveyed (<see cref="FallbackChunkSource"/>). Only a note, not a tint on the world:
/// the blend exists so the border cannot be seen, and marking the ground would draw it back in.
/// Hidden during a video export. Under the Earth frame the ground is the leaves' (#2440): the note asks them instead, since
/// the Swiss tile under a camera abroad is always the fill's.
/// </summary>
public partial class GeneratedTerrainNote : CanvasLayer
{
    private readonly ChunkManager _chunks;
    private readonly WorldOrigin _origin;
    private Label _label = null!;
    private readonly Func<Vector3, bool>? _earthGenerated;
    private double _sinceCheck = double.MaxValue;

    /// <param name="earthGenerated">Under the Earth frame: whether the leaf under a point is the fill's rather than the region's.</param>
    public GeneratedTerrainNote(ChunkManager chunks, WorldOrigin origin, Func<Vector3, bool>? earthGenerated = null)
    {
        _chunks = chunks;
        _origin = origin;
        _earthGenerated = earthGenerated;
    }

    public override void _Ready()
    {
        Name = "GeneratedTerrainNote";
        Layer = 9;   // under the HUD's 10
        _label = new Label
        {
            Text = "generated terrain",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Modulate = new Color(1, 1, 1, 0.55f),
            Visible = false,
        };
        _label.AddThemeFontSizeOverride("font_size", 12);
        _label.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.6f));
        // the UI lays out at a fixed BaseWidth x BaseHeight (content scale, stretch mode "canvas_items")
        _label.Position = new Vector2(10, GameSettings.BaseHeight - 26);
        AddChild(_label);
    }

    public override void _Process(double delta)
    {
        _sinceCheck += delta;
        if (_sinceCheck < 0.5) return;
        _sinceCheck = 0;

        var camera = GetViewport().GetCamera3D();
        _label.Visible = camera != null && !_chunks.OfflineMode
            && (_earthGenerated is { } generated
                ? generated(camera.GlobalPosition)
                : _chunks.Visible && _chunks.IsGenerated(_origin.TileAt(camera.GlobalPosition)));
    }
}

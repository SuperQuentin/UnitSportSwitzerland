using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Steamers;

/// <summary>
/// The line and destination on a timetabled steamer (#379), on every peer: a board on each paddle box, "N4 → Corsier GE", from
/// the steamer's transit record (#2105: its line and next landing) and the line file every peer has. Set when a record changes,
/// never per frame; a <see cref="Label3D"/> drawn to <see cref="Range"/> m.
/// </summary>
public partial class SteamerSigns : Node
{
    public const float Range = 400f;
    private readonly Dictionary<string, (TransitLine Line, int[] Base)> _lines = new();
    private TransitService? _service;

    public SteamerSigns() => Name = "SteamerSigns";

    public override void _Ready()
    {
        try
        {
            var lines = CmdArgs.Value("--steamer-lines") is { } file
                ? TransitLineFile.FromJson(File.ReadAllText(file)).Lines
                : TransitLineFile.Load(TerrainPaths.FindChunkDir());
            foreach (var l in lines.Where(l => l.Mode == TransitMode.Boat))
            {
                var b = new int[l.Patterns.Count];
                for (int p = 1; p < b.Length; p++) b[p] = b[p - 1] + l.Patterns[p - 1].Stops.Count;
                _lines[SteamerService.ServiceName(l)] = (l, b);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException) { }
        if (_lines.Count == 0) { SetProcess(false); return; }
        CallDeferred(MethodName.Hook);
    }

    private void Hook()
    {
        _service = TransitService.Instance;
        if (_service != null) _service.RecordChanged += Changed;
    }

    public override void _ExitTree()
    {
        if (_service != null) _service.RecordChanged -= Changed;
    }

    /// <summary>The sign's words for a record: the number, an arrow, the landing the run is bound for (its pattern's headsign).</summary>
    public static string Text(TransitLine line, int[] patternBase, int nextStop)
    {
        int p = 0;
        for (int i = 0; i < patternBase.Length; i++) if (nextStop >= patternBase[i]) p = i;
        string to = line.Patterns[p].Headsign.Replace(" (lac)", "", StringComparison.Ordinal);
        return $"{line.Number}  →  {to}";
    }

    private void Changed(string key)
    {
        if (_service?.RecordOf(key) is not { Kind: TransitKind.Steamer } record) return;
        if (!_lines.TryGetValue(record.Line, out var line)) return;
        // the host's body, named as its deck key (bots and the player live in different containers offline): its drawn ride carries the boards
        FootPlayer? host = null;
        foreach (var n in GetTree().GetNodesInGroup(FootPlayer.Group))
            if (n is FootPlayer p && p.Name == key) { host = p; break; }
        if (host?.Visual is not { } visual) return;
        string text = Text(line.Line, line.Base, record.NextStop);
        foreach (float side in (ReadOnlySpan<float>)[1f, -1f])
        {
            string name = side > 0 ? "LineSignPort" : "LineSignStarboard";
            if (visual.GetNodeOrNull<Label3D>(name) is not { } label)
            {
                label = Styles.ZoomRanges.Track(new Label3D
                {
                    Name = name, FontSize = 96, PixelSize = 0.012f, OutlineSize = 18, Modulate = Colors.White,
                    OutlineModulate = new Color(0.07f, 0.16f, 0.36f), Shaded = false, DoubleSided = false,
                    VisibilityRangeEnd = Range,
                });
                // on the paddle box's face, outboard, its text read from the side
                label.Position = BoatMeshBuilder.Flip(new Vector3(side * (SteamerMeshBuilder.BoxOut + 0.06f), SteamerMeshBuilder.BoxTop - 1.1f,
                    SteamerMeshBuilder.Z(SteamerMeshBuilder.FunnelAt)));
                label.RotationDegrees = new Vector3(0, side > 0 ? 90f : -90f, 0);
                visual.AddChild(label);
            }
            if (label.Text != text) label.Text = text;
        }
    }
}

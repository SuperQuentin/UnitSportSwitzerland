using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using Part = UnitSport.Terrain.StopFurniture.Part;

namespace UnitSport.World.Stops;

/// <summary>
/// A stop's totem (#2071, after TPG's): a column with the operator's colour band on top, the stop's name, the badges of the
/// lines serving it in their colours, the paper timetable in its case (<see cref="StopTimes.Paper"/>) and, at a busy stop, the
/// countdown display (<see cref="CountdownBoard"/>). Facing +Z, origin at its foot. Built once per stop from its
/// <see cref="StopBoard"/>: one mesh (the column, band and badges) and <see cref="Label3D"/>s for the text, drawn only near
/// (<see cref="TextRange"/>). Nothing changes per frame; the countdown redraws once a minute.
/// </summary>
public partial class StopTotem : Node3D
{
    /// <summary>The column's width and depth, and its top (m).</summary>
    public const float Width = 0.46f, Depth = 0.12f, Top = 2.8f;

    /// <summary>The name and badges read from this far (m); the paper timetable's small print from <see cref="PaperRange"/>.</summary>
    public const float TextRange = 60f, PaperRange = 25f;

    private const float Face = Depth * 0.5f, Layer = StopFurniture.Layer;

    private static readonly Color Column = new(0.90f, 0.90f, 0.88f), Base = new(0.30f, 0.31f, 0.33f),
        Frame = new(0.24f, 0.25f, 0.27f), Paper = new(0.97f, 0.97f, 0.94f), Ink = new(0.08f, 0.08f, 0.09f);

    public StopBoard Board { get; }

    /// <summary>The countdown, at a busy stop (<see cref="StopBoard.Display"/>).</summary>
    public CountdownBoard? Countdown { get; }

    public StopTotem(StopBoard board, Func<double>? clock = null)
    {
        Board = board;
        Name = "StopTotem";
        var parts = new List<Part>();
        var labels = new List<Label3D>();
        Layout(board, parts, labels);
        var body = new MeshInstance3D { Name = "Column", Mesh = StopFurniture.Build(parts) };
        StopFurniture.Paint(body);
        AddChild(body);
        foreach (var l in labels) AddChild(l);
        if (board.Display)
        {
            Countdown = new CountdownBoard(board, clock) { Position = new Vector3(0, DisplayY, Face) };
            AddChild(Countdown);
        }
    }

    public StopTotem() : this(StopTimes.Sample()) { }

    /// <summary>The display's middle over the foot (m), at a busy stop.</summary>
    public const float DisplayY = 2.17f;

    private static void Layout(StopBoard board, List<Part> parts, List<Label3D> labels)
    {
        // the column on its plinth, the operator's band on top
        parts.Add(new(new Vector3(0, 0.04f, 0), new Vector3(Width + 0.06f, 0.08f, Depth + 0.06f), Base));
        parts.Add(new(new Vector3(0, 1.32f, 0), new Vector3(Width, 2.48f, Depth), Column));
        var band = OperatorColour(board.Operator);
        parts.Add(new(new Vector3(0, 2.68f, 0), new Vector3(Width, 0.24f, Depth + 0.01f), band));
        if (board.Platform.Length > 0)
        {
            // the platform's letter in a white square on the band's right
            parts.Add(new(new Vector3(Width * 0.5f - 0.07f, 2.68f, Face + 0.005f + Layer * 0.5f), new Vector3(0.09f, 0.09f, Layer), Column));
            labels.Add(Text(board.Platform, new Vector3(Width * 0.5f - 0.07f, 2.68f, Face + 0.007f + Layer), 0.07f, Ink, TextRange, bold: true));
        }

        // the stop's name under the band, shrunk to fit the column
        labels.Add(Text(board.Name, new Vector3(0, 2.49f, Face + 0.004f), Mathf.Min(0.065f, 1.8f * (Width - 0.04f) / Math.Max(1, board.Name.Length)),
            Ink, TextRange, bold: true));

        // the line badges, five a row, under the display at a busy stop, else under the name
        float badgesY = board.Display ? 1.82f : 2.3f;
        const float bw = 0.075f, bh = 0.055f, gap = 0.012f;
        const int perRow = 5;
        for (int i = 0; i < board.Lines.Length; i++)
        {
            int row = i / perRow, col = i % perRow;
            int inRow = Math.Min(perRow, board.Lines.Length - row * perRow);
            float x = (col - (inRow - 1) * 0.5f) * (bw + gap);
            var at = new Vector3(x, badgesY - row * (bh + gap), Face + 0.006f);
            var line = board.Lines[i];
            parts.Add(new(at, new Vector3(bw, bh, 0.008f), Hex(line.Colour, band)));
            labels.Add(Text(line.Number, at + new Vector3(0, 0, 0.006f), 0.042f / Math.Max(1, (line.Number.Length + 1) / 2), Hex(line.TextColour, Colors.White), TextRange, bold: true));
        }

        // the paper timetable in its case: a header, then a row per line and destination
        var paper = StopTimes.Paper(board);
        float caseTop = board.Display ? 1.62f : 2.12f, caseH = 0.66f;
        float cy = caseTop - caseH * 0.5f;
        parts.Add(new(new Vector3(0, cy, Face + 0.012f), new Vector3(0.40f, caseH, 0.024f), Frame));
        parts.Add(new(new Vector3(0, cy, Face + 0.024f + Layer * 0.5f), new Vector3(0.36f, caseH - 0.04f, Layer), Paper));
        float z = Face + 0.026f + Layer;   // the print, 2 mm over the sheet
        labels.Add(Text("Abfahrt · Départ · Partenza", new Vector3(0, caseTop - 0.05f, z), 0.018f, Ink, PaperRange, bold: true));
        float rowH = Math.Min(0.07f, (caseH - 0.12f) / Math.Max(1, paper.Count));
        for (int i = 0; i < paper.Count; i++)
        {
            var (line, destination, minutes) = paper[i];
            float y = caseTop - 0.1f - rowH * (i + 0.5f);
            parts.Add(new(new Vector3(-0.15f, y, z - 0.002f + Layer * 0.5f), new Vector3(0.04f, rowH * 0.6f, Layer), Hex(line.Colour, band)));
            labels.Add(Text(line.Number, new Vector3(-0.15f, y, z + Layer), rowH * 0.36f, Hex(line.TextColour, Colors.White), PaperRange, bold: true));
            labels.Add(Text(destination, new Vector3(-0.12f, y + rowH * 0.16f, z), rowH * 0.28f, Ink, PaperRange, HorizontalAlignment.Left));
            labels.Add(Text(minutes, new Vector3(-0.12f, y - rowH * 0.18f, z), rowH * 0.24f, Ink, PaperRange, HorizontalAlignment.Left));
        }
    }

    /// <summary>An operator's band: TPG's red-orange, PostAuto's yellow, SBB's red; others a dark blue-grey.</summary>
    public static Color OperatorColour(string op) => op.Trim().ToLowerInvariant() switch
    {
        "tpg" => new Color(0.89f, 0.27f, 0.13f),
        "postauto" or "carpostal" or "autopostale" => new Color(0.99f, 0.80f, 0.02f),
        "sbb" or "cff" or "ffs" => new Color(0.85f, 0.05f, 0.10f),
        "vbz" or "zvv" => new Color(0.0f, 0.36f, 0.66f),
        "tl" => new Color(0.0f, 0.45f, 0.75f),
        _ => new Color(0.22f, 0.27f, 0.34f),
    };

    /// <summary>A GTFS colour (<c>#RRGGBB</c> or <c>RRGGBB</c>), or <paramref name="fallback"/> when it is missing or not one.</summary>
    public static Color Hex(string? colour, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(colour)) return fallback;
        string c = colour.Trim();
        if (!c.StartsWith('#')) c = "#" + c;
        return Color.HtmlIsValid(c) ? Color.FromHtml(c) : fallback;
    }

    /// <summary>
    /// A text on the totem's face, facing +Z: <paramref name="height"/> metres a line, drawn to <paramref name="range"/> m, left
    /// aligned from <paramref name="at"/> or centred on it.
    /// </summary>
    internal static Label3D Text(string text, Vector3 at, float height, Color colour, float range,
        HorizontalAlignment align = HorizontalAlignment.Center, bool bold = false)
    {
        const int size = 48;
        return Styles.ZoomRanges.Track(new Label3D
        {
            Text = text, FontSize = size, PixelSize = height / size, Modulate = colour, OutlineSize = 0,
            Font = bold ? Ui.UiTheme.Bold : Ui.UiTheme.Font,
            HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center,
            DoubleSided = false, Position = at, VisibilityRangeEnd = range,
        });
    }

    [Showcase("World", "Stop totem")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        yield return ("Busy stop, countdown", () => new StopTotem(StopTimes.Sample(display: true), () => 12 * 3600 + 42 * 60 + 10));
        yield return ("Quiet stop", () => new StopTotem(StopTimes.Sample(display: false) with
        {
            Name = "Troinex, Saussac", Platform = "",
            Lines = [StopTimes.Sample().Lines[0]],
            Times = [StopTimes.Sample().Times[0]],
        }));
        yield return ("PostAuto stop", () => new StopTotem(new StopBoard("Champex-Lac, Poste", "", "PostAuto",
            [new LineBadge("211", "#FFCC00", "#000000")],
            [new StopLineTimes(new LineBadge("211", "#FFCC00", "#000000"), "Orsières, gare", [10 * 60.0, 40 * 60.0])], Display: false)));
    }
}

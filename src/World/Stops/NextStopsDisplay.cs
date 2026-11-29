using Godot;
using UnitSport.Core;

namespace UnitSport.World.Stops;

/// <summary>
/// What a vehicle's next-stops display shows (#2071, after TPG's): the line, where it goes, the next stops with their minutes,
/// the last stop with its minutes and its connections, and the clock.
/// </summary>
public sealed record NextStopsView(LineBadge Line, string Destination, (string Name, int Minutes)[] Next,
    (string Name, int Minutes, LineBadge[] Connections) Last, string Clock, string Operator = "")
{
    /// <summary>A trip of TPG's 44 towards Troinex (the user's reference picture), for the model viewer and checks.</summary>
    public static NextStopsView Sample() => new(
        new LineBadge("44", "#00A6A0", "#FFFFFF"), "Troinex, ville",
        [("Troinex, mairie", 11), ("Troinex, Saussac", 12), ("Troinex, Pont-de-Drize", 13)],
        ("Carouge, Tours", 22,
        [
            new LineBadge("11", "#4E9DD6", "#FFFFFF"), new LineBadge("21", "#8A1C3C", "#FFFFFF"),
            new LineBadge("22", "#7A4AA0", "#FFFFFF"), new LineBadge("23", "#C24E9C", "#FFFFFF"),
            new LineBadge("41", "#3FBF9F", "#FFFFFF"), new LineBadge("45", "#00A0C6", "#FFFFFF"),
        ]),
        "13:01", "tpg");
}

/// <summary>
/// A vehicle's next-stops screen (#2071): a <see cref="SubViewport"/> laid out once with controls (the line's square, the
/// destination band, three stops down a line, the terminus with its connections, the clock) and drawn into a texture on a
/// quad only when <see cref="Show"/> is given something new (<see cref="SubViewport.UpdateMode.Once"/>): a stop passed, a
/// minute gone. Nothing is laid out or drawn per frame. Facing +Z, centred on its origin, <see cref="Width"/> wide.
/// Fitted into the drivable bus and tram cabins once a timetabled vehicle can be ridden (#2062).
/// </summary>
public partial class NextStopsDisplay : Node3D
{
    public const int PixelsWide = 800, PixelsHigh = 450;
    public const float Width = 0.64f;

    private static readonly Color Rows = new(0.83f, 0.95f, 0.94f), LastRow = new(0.94f, 0.91f, 0.78f),
        Ink = new(0.12f, 0.12f, 0.14f), Dim = new(0.38f, 0.40f, 0.42f), Bezel = new(0.08f, 0.08f, 0.09f);

    private readonly SubViewport _viewport;
    private readonly ColorRect _lineBox, _band;
    private readonly Label _lineNumber, _destination, _clock, _lastName, _lastMinutes;
    private readonly Label[] _names = new Label[3], _mins = new Label[3];
    private readonly HBoxContainer _connections;
    private NextStopsView? _shown;

    /// <summary>How many times the screen was drawn (checks: once per change).</summary>
    public int Draws { get; private set; }

    public NextStopsDisplay()
    {
        Name = "NextStops";
        _viewport = new SubViewport
        {
            Size = new Vector2I(PixelsWide, PixelsHigh), Disable3D = true, TransparentBg = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            // its 2D in its own pixels, whatever scale the window's UI runs at
            Size2DOverride = new Vector2I(PixelsWide, PixelsHigh), Size2DOverrideStretch = true,
        };
        AddChild(_viewport);
        var root = new Control { Size = new Vector2(PixelsWide, PixelsHigh) };
        _viewport.AddChild(root);
        root.AddChild(new ColorRect { Color = Rows, Size = new Vector2(PixelsWide, PixelsHigh) });

        // the top: the line's square, the destination band, the clock in a white tab
        const float top = 130;
        _lineBox = new ColorRect { Position = Vector2.Zero, Size = new Vector2(150, top) };
        root.AddChild(_lineBox);
        _lineNumber = Text(root, new Vector2(0, 0), new Vector2(150, top), 84, Colors.White, HorizontalAlignment.Center, bold: true);
        _band = new ColorRect { Position = new Vector2(150, 0), Size = new Vector2(PixelsWide - 150, top) };
        root.AddChild(_band);
        _destination = Text(root, new Vector2(176, 6), new Vector2(PixelsWide - 300, top - 12), 48, Colors.White, HorizontalAlignment.Left, bold: true);
        _destination.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        root.AddChild(new ColorRect { Color = Colors.White, Position = new Vector2(PixelsWide - 116, 8), Size = new Vector2(104, 42) });
        _clock = Text(root, new Vector2(PixelsWide - 116, 8), new Vector2(104, 42), 30, Ink, HorizontalAlignment.Center, bold: true);

        // the route line down the left, a ring per stop
        const float lineX = 150, rowH = 70;
        root.AddChild(new ColorRect { Color = Ink, Position = new Vector2(lineX - 4, top), Size = new Vector2(8, rowH * 3 + 40) });
        for (int i = 0; i < 3; i++)
        {
            float y = top + rowH * i + 4;
            root.AddChild(Ring(new Vector2(lineX, y + rowH * 0.5f), Ink, Rows));
            _mins[i] = Text(root, new Vector2(20, y), new Vector2(lineX - 46, rowH), 32, Dim, HorizontalAlignment.Right);
            _names[i] = Text(root, new Vector2(lineX + 26, y), new Vector2(PixelsWide - lineX - 40, rowH), 36, Ink, HorizontalAlignment.Left);
        }
        // the terminus: its own band, its minutes, its name, its connections under it
        float lastY = top + rowH * 3 + 4;
        root.AddChild(new ColorRect { Color = LastRow, Position = new Vector2(0, lastY), Size = new Vector2(PixelsWide, PixelsHigh - lastY) });
        root.AddChild(new ColorRect { Color = Ink, Position = new Vector2(lineX - 4, lastY), Size = new Vector2(8, 30) });
        root.AddChild(Ring(new Vector2(lineX, lastY + 34), Ink, Ink));
        _lastMinutes = Text(root, new Vector2(20, lastY + 6), new Vector2(lineX - 46, 56), 32, Dim, HorizontalAlignment.Right);
        _lastName = Text(root, new Vector2(lineX + 26, lastY + 6), new Vector2(PixelsWide - lineX - 40, 56), 38, Ink, HorizontalAlignment.Left, bold: true);
        _connections = new HBoxContainer { Position = new Vector2(lineX + 26, lastY + 60) };
        _connections.AddThemeConstantOverride("separation", 6);
        root.AddChild(_connections);

        // the screen on a quad, in a dark bezel
        var quad = new MeshInstance3D
        {
            Name = "Screen",
            Mesh = new QuadMesh { Size = new Vector2(Width, Width * PixelsHigh / PixelsWide) },
            Position = new Vector3(0, 0, 0.011f),
        };
        AddChild(quad);
        var bezel = new MeshInstance3D
        {
            Name = "Bezel",
            Mesh = new BoxMesh { Size = new Vector3(Width + 0.04f, Width * PixelsHigh / PixelsWide + 0.04f, 0.02f) },
            MaterialOverride = Styles.StyleKit.Solid(new StandardMaterial3D { AlbedoColor = Bezel }),
        };
        AddChild(bezel);
        _quad = quad;
        Show(NextStopsView.Sample());
    }

    private readonly MeshInstance3D _quad;

    public override void _Ready()
    {
        // the screen lights itself: unshaded, the viewport's picture as it is
        _quad.MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoTexture = _viewport.GetTexture(),
        };
    }

    /// <summary>Shows <paramref name="view"/>; draws the screen once, and only if it differs from what is shown.</summary>
    public void Show(NextStopsView view)
    {
        if (_shown is { } s && Same(s, view)) return;
        _shown = view;
        var lineColour = StopTotem.Hex(view.Line.Colour, Ink);
        _lineBox.Color = lineColour;
        _band.Color = view.Operator.Length > 0 ? StopTotem.OperatorColour(view.Operator) : lineColour.Darkened(0.2f);
        _lineNumber.Text = view.Line.Number;
        _lineNumber.AddThemeColorOverride("font_color", StopTotem.Hex(view.Line.TextColour, Colors.White));
        _destination.Text = view.Destination;
        _clock.Text = view.Clock;
        for (int i = 0; i < 3; i++)
        {
            bool has = i < view.Next.Length;
            _names[i].Text = has ? view.Next[i].Name : "";
            _mins[i].Text = has ? $"{view.Next[i].Minutes}'" : "";
        }
        _lastName.Text = view.Last.Name;
        _lastMinutes.Text = $"{view.Last.Minutes}'";
        foreach (var c in _connections.GetChildren()) { _connections.RemoveChild(c); c.QueueFree(); }
        foreach (var badge in view.Last.Connections) _connections.AddChild(Badge(badge));
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        Draws++;
    }

    private static bool Same(NextStopsView a, NextStopsView b) =>
        a.Line == b.Line && a.Destination == b.Destination && a.Clock == b.Clock && a.Operator == b.Operator
        && a.Last.Name == b.Last.Name && a.Last.Minutes == b.Last.Minutes && a.Last.Connections.SequenceEqual(b.Last.Connections)
        && a.Next.SequenceEqual(b.Next);

    private static Label Text(Control parent, Vector2 at, Vector2 size, int fontSize, Color colour, HorizontalAlignment align, bool bold = false)
    {
        var l = new Label
        {
            Position = at, Size = size, HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center,
            ClipText = true,
        };
        l.AddThemeFontOverride("font", bold ? Ui.UiTheme.Bold : Ui.UiTheme.Font);
        l.AddThemeFontSizeOverride("font_size", fontSize);
        l.AddThemeColorOverride("font_color", colour);
        parent.AddChild(l);
        return l;
    }

    /// <summary>A stop's ring on the route line: a dark disc with a lighter middle (filled for the terminus).</summary>
    private static Control Ring(Vector2 centre, Color edge, Color middle)
    {
        var ring = new Panel { Position = centre - new Vector2(14, 14), Size = new Vector2(28, 28) };
        ring.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = middle, BorderColor = edge, BorderWidthLeft = 5, BorderWidthRight = 5, BorderWidthTop = 5, BorderWidthBottom = 5,
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14, CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
        });
        return ring;
    }

    /// <summary>A connection's badge: its number on its colour, rounded as TPG prints them.</summary>
    private static Control Badge(LineBadge line)
    {
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(40, 30) };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = StopTotem.Hex(line.Colour, Ink),
            CornerRadiusTopLeft = 15, CornerRadiusTopRight = 15, CornerRadiusBottomLeft = 15, CornerRadiusBottomRight = 15,
            ContentMarginLeft = 6, ContentMarginRight = 6,
        });
        var l = new Label { Text = line.Number, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        l.AddThemeFontOverride("font", Ui.UiTheme.Bold);
        l.AddThemeFontSizeOverride("font_size", 20);
        l.AddThemeColorOverride("font_color", StopTotem.Hex(line.TextColour, Colors.White));
        panel.AddChild(l);
        return panel;
    }

    [Showcase("World", "Next-stops display")]
    public static Node3D ShowcaseDisplay() => new NextStopsDisplay();
}

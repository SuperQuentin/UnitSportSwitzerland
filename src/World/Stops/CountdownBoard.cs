using System.Text;
using Godot;
using UnitSport.Terrain;
using Part = UnitSport.Terrain.StopFurniture.Part;

namespace UnitSport.World.Stops;

/// <summary>
/// A busy stop's countdown display (#2071, TPG's red LED board): line, destination and minutes for the next
/// <see cref="Rows"/> departures, the clock under them. The waits are minutes to go on the shared clock (<c>Net.ClockSync.SimNow</c>,
/// #2064's buses' own); the clock is the sky's time (<c>WorldClock.CurrentHour</c>), never the shared clock's time of day (the
/// user's decision, Nov 29). It redraws its text only when either minute changes, and only while a camera is within
/// <see cref="Range"/>: a check twice a second, no allocation between redraws. Origin at the column's face, the board standing
/// proud of it, facing +Z.
/// </summary>
public partial class CountdownBoard : Node3D
{
    public const int Rows = 4;
    public const float Range = 60f, Width = 0.66f, Height = 0.44f, Depth = 0.1f;

    private static readonly Color Housing = new(0.16f, 0.17f, 0.19f), Screen = new(0.05f, 0.04f, 0.04f),
        Led = new(1.0f, 0.22f, 0.12f);

    private readonly StopBoard _board;
    private readonly Func<double> _clock, _skyHour;
    private readonly Label3D _lines, _destinations, _minutes, _footer;
    private readonly Departure[] _next = new Departure[Rows];
    private readonly StringBuilder _a = new(), _b = new(), _c = new();
    private long _shownMinute = long.MinValue, _shownSkyMinute = long.MinValue;
    private double _check;

    /// <summary>The text as last drawn (checks): lines, destinations, minutes, footer.</summary>
    public (string Lines, string Destinations, string Minutes, string Footer) Shown => (_lines.Text, _destinations.Text, _minutes.Text, _footer.Text);

    /// <summary>How many times the text was redrawn (checks: once a minute, never per frame).</summary>
    public int Redraws { get; private set; }

    public CountdownBoard(StopBoard board, Func<double>? clock = null, Func<double>? skyHour = null)
    {
        _board = board;
        _clock = clock ?? (() => Net.ClockSync.SimNow);
        // the clock on the board is the wall's where it stands (#2216): the camera's, as every board drawn is near it
        _skyHour = skyHour ?? (() => WorldClock.LocalHour);
        Name = "Countdown";
        var body = new MeshInstance3D { Name = "Housing", Mesh = Mesh };
        StopFurniture.Paint(body);
        AddChild(body);
        float z = Depth + StopFurniture.Layer + 0.002f, left = -Width * 0.5f + 0.05f, top = Height * 0.5f - 0.05f;
        float row = (Height - 0.16f) / Rows;
        _lines = Led3D(new Vector3(left, top, z), row, HorizontalAlignment.Left);
        _destinations = Led3D(new Vector3(left + 0.07f, top, z), row, HorizontalAlignment.Left);
        _minutes = Led3D(new Vector3(Width * 0.5f - 0.05f, top, z), row, HorizontalAlignment.Right);
        _footer = Led3D(new Vector3(0, -Height * 0.5f + 0.06f, z), row * 0.8f, HorizontalAlignment.Center);
        _footer.VerticalAlignment = VerticalAlignment.Center;
        foreach (var l in new[] { _lines, _destinations, _minutes, _footer }) AddChild(l);
    }

    public CountdownBoard() : this(StopTimes.Sample()) { }

    /// <summary>Whether a bus run runs (#2064's service by the sky's hour at its start): the countdown skips one thinned at night.</summary>
    private static readonly Func<int, int, double, bool> Runs = static (_, trip, runStart) => BusService.Runs(trip, WorldClock.LocalOf(Traffic.BusSkyHourAt(runStart)));

    private long SkyMinute() => (long)Math.Floor(_skyHour() * 60.0);

    private static ArrayMesh? _mesh;

    /// <summary>The housing and its dark screen, shared by every board.</summary>
    private static ArrayMesh Mesh => _mesh ??= StopFurniture.Build(new Part[]
    {
        new(new Vector3(0, 0, Depth * 0.5f), new Vector3(Width, Height, Depth), Housing),
        new(new Vector3(0, -0.01f, Depth + StopFurniture.Layer * 0.5f), new Vector3(Width - 0.06f, Height - 0.08f, StopFurniture.Layer), Screen),
    });

    private static Label3D Led3D(Vector3 at, float row, HorizontalAlignment align) => Styles.ZoomRanges.Track(new Label3D
    {
        FontSize = 48, PixelSize = row * 0.62f / 48f, Modulate = Led, OutlineSize = 0, Font = Ui.UiTheme.Bold,
        HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Top, LineSpacing = 48 * 0.38f,
        DoubleSided = false, Position = at, VisibilityRangeEnd = Range,
    });

    public override void _Ready() => Redraw(_clock());

    public override void _Process(double delta)
    {
        _check -= delta;
        if (_check > 0) return;
        _check = 0.5;
        double now = _clock();
        if (StopTimes.Minute(now) == _shownMinute && SkyMinute() == _shownSkyMinute) return;
        if (GetViewport()?.GetCamera3D() is { } cam && cam.GlobalPosition.DistanceSquaredTo(GlobalPosition) > Range * Range) return;
        Redraw(now);
    }

    /// <summary>Draws the next departures at <paramref name="now"/> (clock seconds): the only place the text changes.</summary>
    public void Redraw(double now)
    {
        _shownMinute = StopTimes.Minute(now);
        int n = StopTimes.Next(_board, now, _next, Runs);
        _a.Clear(); _b.Clear(); _c.Clear();
        for (int i = 0; i < n; i++)
        {
            var t = _board.Times[_next[i].Times];
            if (i > 0) { _a.Append('\n'); _b.Append('\n'); _c.Append('\n'); }
            _a.Append(t.Line.Number);
            _b.Append(t.Destination.ToUpperInvariant());
            // the line's live delay (#2105 B3): its vehicles on the boarding contract say how late they run
            double late = TransitService.Instance?.LineDelay(t.Line.Number) ?? 0;
            int m = StopTimes.MinutesTo(now, _next[i].At + late);
            // a vehicle within the minute shows as arriving, as TPG's board does
            if (m == 0) _c.Append('>'); else _c.Append(m).Append('\'');
        }
        _lines.Text = _a.ToString();
        _destinations.Text = _b.ToString();
        _minutes.Text = _c.ToString();
        _shownSkyMinute = SkyMinute();
        _footer.Text = StopTimes.HourClock(_skyHour());
        Redraws++;
    }
}

using System.Globalization;
using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Ui;

namespace UnitSport.ShootingRange;

/// <summary>
/// What is called out on the range while a programme is shot (#2499), as text at the top of the view: the command in the region's language with its English beside it, then the time
/// (<see cref="RangeCalls"/>). Inside the sight's tube too, clear of the target. Drawn again only when what is called changes.
/// </summary>
public partial class RangeCallBoard : Control
{
    private string _local = "", _english = "";
    private int _seconds;
    private bool _count;
    private string _big = "";

    /// <summary>What is being called (checks).</summary>
    public string Text => !Visible ? "" : _english.Length > 0 ? $"{_local} ({_english})" : _big;

    public RangeCallBoard()
    {
        Name = "RangeCallBoard";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;
    }

    public void Close()
    {
        if (Visible) Visible = false;
        (_local, _english, _seconds, _big) = ("", "", 0, "");
    }

    /// <summary>A command; nothing for an empty one.</summary>
    public void Command((string Local, string English) call)
    {
        if (call.Local.Length == 0)
        {
            Close();
            return;
        }
        if (ReferenceEquals(call.Local, _local) && Visible && _seconds == 0) return;
        (_local, _english, _seconds, _big) = (call.Local, call.English, 0, call.Local);
        Visible = true;
        QueueRedraw();
    }

    /// <summary>The time called: the seconds gone, or the last ones counted down.</summary>
    public void Time(int seconds, bool count)
    {
        if (seconds <= 0)
        {
            Close();
            return;
        }
        if (Visible && seconds == _seconds && count == _count) return;
        (_local, _english, _seconds, _count) = ("", "", seconds, count);
        _big = count ? seconds.ToString(CultureInfo.InvariantCulture) : seconds.ToString(CultureInfo.InvariantCulture) + " s";
        Visible = true;
        QueueRedraw();
    }

    public override void _Draw()
    {
        const int big = 32;
        float w = Math.Max(UiTheme.Bold.GetStringSize(_big, HorizontalAlignment.Left, -1, big).X, _english.Length > 0 ? UiTheme.Font.GetStringSize(_english, HorizontalAlignment.Left, -1, UiTheme.FontBody).X : 0) + 48;
        var box = new Rect2((Size.X - w) / 2, Size.Y * 0.09f, w, _english.Length > 0 ? 70 : 50);
        DrawRect(box, UiTheme.Glass);
        DrawRect(new Rect2(box.Position, new Vector2(w, 3)), _count && _seconds > 0 ? UiTheme.Bad : UiTheme.Amber);
        DrawString(UiTheme.Bold, box.Position + new Vector2(0, 37), _big, HorizontalAlignment.Center, w, big, UiTheme.Text);
        if (_english.Length > 0) DrawString(UiTheme.Font, box.Position + new Vector2(0, 59), _english, HorizontalAlignment.Center, w, UiTheme.FontBody, UiTheme.TextDim);
    }
}

/// <summary>The result sheet after a programme (#2499): the points of every stage, the zeros, passed or not, the distinction, and that it is a recreation. Names in plain text, no federation's or army's sign.</summary>
public partial class RangeResultSheet : Control
{
    private const float Width = 460, Pad = 22, Row = 22;
    private readonly StyleBoxFlat _glass = UiTheme.GlassPanel(0.92f, 10, 10);
    private readonly List<(string Left, string Right, int Size, Color Colour, bool Bold)> _rows = new();
    private RunState? _run;
    private bool _wanted;

    public string Text => Visible ? string.Join(" | ", _rows.Select(r => r.Right.Length > 0 ? $"{r.Left}: {r.Right}" : r.Left)) : "";

    public RangeResultSheet()
    {
        Name = "RangeResultSheet";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;
    }

    /// <summary>The sheet of a finished programme; null takes it away.</summary>
    public void Show(RunState? run, StreetLanguage language)
    {
        _wanted = run != null;
        if (run == null || ReferenceEquals(run, _run))
        {
            Visible = _wanted;
            return;
        }
        _run = run;
        var p = run.Programme;
        _rows.Clear();
        string name = p.Name(language);
        _rows.Add((name, $"{p.DistanceM} m", UiTheme.FontHeading, UiTheme.Text, true));
        _rows.Add((language == StreetLanguage.English ? "Result" : p.English, "", UiTheme.FontSmall, UiTheme.TextDim, false));
        for (int i = 0; i < p.Stages.Length; i++)
            _rows.Add(($"{i + 1}.  {p.Stages[i].Describe()}", $"{run.Points[i]} of {p.Stages[i].Most}", UiTheme.FontBody, UiTheme.Text, false));
        _rows.Add(("Total", $"{run.Total} of {p.Most}", UiTheme.FontHeading, UiTheme.Amber, true));
        _rows.Add(("Zeros", run.Zeros.ToString(CultureInfo.InvariantCulture), UiTheme.FontBody, UiTheme.Text, false));
        bool? passed = p.Passed(run.Total, run.Zeros);
        if (passed is { } ok)
            _rows.Add((ok ? "Passed" : "Not passed", $"from {p.Pass} points, {p.MostZeros} zeros at most", UiTheme.FontBody, ok ? UiTheme.Good : UiTheme.Bad, true));
        var award = p.Award(run.Total, run.Figures);
        string limits = p.Wreath > 0 ? $"card from {p.Card}, wreath from {p.Wreath}{(p.FigureWreath ? $" or {p.Shots} on the bust" : "")}" : $"card from {p.Card}";
        _rows.Add((award switch { ProgrammeAward.Wreath => "Wreath", ProgrammeAward.Card => "Recognition card", _ => "No distinction" }, limits, UiTheme.FontBody, award == ProgrammeAward.None ? UiTheme.TextDim : UiTheme.Good, true));
        _rows.Add(("A recreation for play, not an official result.", "", UiTheme.FontSmall, UiTheme.TextDim, false));
        Visible = true;
        QueueRedraw();
    }

    /// <summary>Out of the way while the eye is at the sight.</summary>
    public void Aside(bool aside)
    {
        bool on = _wanted && !aside;
        if (Visible != on) Visible = on;
    }

    public override void _Draw()
    {
        float height = Pad * 2 - 6;
        foreach (var r in _rows) height += r.Size + Row - 13;
        var box = new Rect2((Size.X - Width) / 2, (Size.Y - height) / 2, Width, height);
        DrawStyleBox(_glass, box);
        float x = box.Position.X + Pad, y = box.Position.Y + Pad - 6, w = Width - 2 * Pad;
        foreach (var r in _rows)
        {
            y += r.Size + Row - 13;
            var font = r.Bold ? UiTheme.Bold : UiTheme.Font;
            DrawString(font, new Vector2(x, y - 6), r.Left, HorizontalAlignment.Left, w, r.Size, r.Colour);
            // a limit beside a verdict is small print
            bool small = r.Bold && r.Size == UiTheme.FontBody;
            if (r.Right.Length > 0) DrawString(small ? UiTheme.Font : font, new Vector2(x, y - 6), r.Right, HorizontalAlignment.Right, w, small ? UiTheme.FontSmall : r.Size, small ? UiTheme.TextDim : r.Colour);
        }
    }
}

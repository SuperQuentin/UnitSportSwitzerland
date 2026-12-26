using System.Diagnostics;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>What a terminal's information is made for: whose flights, in what words and looks.</summary>
public sealed record InfoSetting(string Code, StreetLanguage[] Languages, AirportSignLook Look);

/// <summary>
/// A terminal's boards and signs (#2608), a child of its <see cref="TerminalBuilding"/> in the plan's frame. The signs are
/// worked out and set in letters on a worker, once; a board is one mesh, drawn again only when what it says has changed,
/// and only near the camera. Everybody's boards say the same: they are worked out from the flights, nothing is sent.
/// </summary>
public partial class TerminalInfo : Node3D
{
    /// <summary>A board is kept up to date within the first of the camera and drawn within the second, signs within the third, metres.</summary>
    public const float FreshM = 55, BoardM = 70, SignM = 95;
    /// <summary>One board is looked at this often, seconds: a hall of twenty is gone round in a second.</summary>
    private const double Every = 0.05;
    private const float CellM = 40;

    private sealed class Board
    {
        public required TerminalAnchor Anchor;
        public required InfoBoard What;
        public required Vector3 At;
        public MeshInstance3D? Node;
        public string Key = "";
        public double Looked;
    }

    public TerminalPlan Plan { get; private set; } = null!;
    public InfoSetting Setting { get; private set; } = null!;
    public InfoPlace Place { get; private set; } = null!;
    public WayPlan? Ways { get; private set; }
    /// <summary>Panels that cut into another, for the check.</summary>
    public List<string> Crossing { get; private set; } = [];

    private readonly List<Board> _boards = [];
    private readonly Queue<(Vector3 Middle, InfoMesh Mesh)> _toHang = new();
    private Task<(WayPlan Ways, List<(Vector3, InfoMesh)> Cells, List<string> Crossing)>? _job;
    private readonly Dictionary<FlightDirection, (double At, FlightPlanBook Book, InfoSheet Sheet)> _tables = [];
    private Task<InfoMesh>? _letters;
    private Board? _lettersFor;
    private double _next;

    /// <summary>Times a board was drawn, and the main thread's longest step here, ms: for the checks.</summary>
    public int Drawn { get; private set; }
    public double WorstMs { get; set; }
    public double StepMs { get; private set; }
    public bool Ready => _job == null && _toHang.Count == 0;
    /// <summary>The moment the boards tell instead of the flights' own clock, for a check's pictures; null in the game.</summary>
    public DateTime? At { get; set; }

    /// <summary>Whether a board near a point of the world has no words yet: for the pictures.</summary>
    public bool Waits(Vector3 world, float within) { var eye = ToLocal(world); return !Ready || _boards.Exists(b => b.Node == null && b.At.DistanceTo(eye) < within); }

    public static TerminalInfo Create(TerminalPlan plan, InfoSetting setting)
    {
        InfoMesh.Warm();
        var node = new TerminalInfo { Name = "Info", Plan = plan, Setting = setting };
        node.Place = InfoPlace.Of(plan);
        foreach (var a in plan.Of(AnchorKind.Board))
        {
            node._boards.Add(new Board { Anchor = a, What = InfoBoard.Of(a.Ref), At = new Vector3(a.At.X, plan.Levels[a.Level].Y + a.Y, a.At.Y) });
        }
        node._job = TerminalBuilding.Aside(() => { var ways = new WayPlan(plan); var cells = Hang(ways, setting, out var crossing); return (ways, cells, crossing); });
        return node;
    }

    // ── signs ──

    private static List<(Vector3, InfoMesh)> Hang(WayPlan ways, InfoSetting setting, out List<string> crossing)
    {
        var plan = ways.Plan;
        var look = InfoLayout.Look.Of(setting.Look);
        var lang = setting.Languages;
        var cells = new Dictionary<(int, int, int), InfoMesh>();
        InfoMesh Cell(int level, Vector2 at)
        {
            var key = (level, (int)MathF.Floor(at.X / CellM), (int)MathF.Floor(at.Y / CellM));
            return cells.TryGetValue(key, out var m) ? m : cells[key] = new InfoMesh();
        }
        var panels = new InfoPanels(ways, lang);
        foreach (var s in ways.Signs) InfoLayout.Sign(Cell(s.Level, s.At), s, s.Behind >= 0 ? ways.Signs[s.Behind] : null, panels.Moved[s.Id], plan.Levels[s.Level].Y, lang, look);
        var hung = new List<(int Level, string Ref, Vector2 At, Vector2 Faces)>();
        foreach (var a in plan.Of(AnchorKind.Sign))
        {
            if (a.Ref is null or "barrier") continue;
            var faces = a.Frame.AxisZ;
            // an arrow hangs there already
            if (ways.Signs.Exists(s => s.Level == a.Level && s.At.DistanceTo(a.At) < (Math.Abs(s.Faces.Dot(faces)) > 0.7f ? 1.6f : 2.2f)) && !plan.Gates.Exists(g => g.Ref == a.Ref)) continue;
            // one name for the doors and the stairs side by side
            if (hung.Exists(n => n.Level == a.Level && n.Ref == a.Ref && n.Faces.Dot(faces) > 0.7f && n.At.DistanceTo(a.At) < 6)) continue;
            hung.Add((a.Level, a.Ref, a.At, faces));
            float floor = plan.Levels[a.Level].Y, ceiling = floor + plan.ClearAt(a.Zone, a.At), room = Math.Max(a.W, 1.4f) + 0.6f;
            string kind = a.Ref.StartsWith("to ", StringComparison.Ordinal) ? a.Ref[3..] : a.Ref;
            if (WordOf(kind) is { } word) Name(InfoWords.Of(word, lang[0]), lang.Length > 1 ? InfoWords.Of(word, lang[1]) : "", false);
            else if (plan.Gates.Exists(g => g.Ref == kind)) Name(kind, "", true);
            void Name(string first, string second, bool mark)
            {
                // (a gate's number has to be there; another name gives way to an arrow)
                var p = InfoLayout.PanelOf(a.Level, a.At, faces, floor + a.Y, room, first, second, mark);
                if (!mark && !panels.Free(p)) return;
                InfoLayout.Name(Cell(a.Level, a.At), a.At + panels.Hang(plan, p, false, $"name {first}"), faces, floor + a.Y, ceiling, room, first, second, mark, look);
            }
        }
        // the way out, over the street's doors
        foreach (var t in ways.Targets.Where(t => t.Kind == WayKind.Exit))
            foreach (var (level, at, faces) in t.Marks)
                if (faces is { } f)
                {
                    float floor = plan.Levels[level].Y;
                    int zone = plan.ZoneAt(level, at, patches: false);
                    InfoLayout.Name(Cell(level, at), at - f * 0.55f, f, floor + 2.7f, floor + (zone >= 0 ? plan.ClearAt(zone, at) : 4), 4, InfoWords.Of(InfoWord.Exit, lang[0]), lang.Length > 1 ? InfoWords.Of(InfoWord.Exit, lang[1]) : "", false, look);
                }
        crossing = panels.Crossing;
        return [.. cells.Where(c => !c.Value.Empty).Select(c => (new Vector3((c.Key.Item2 + 0.5f) * CellM, plan.Levels[c.Key.Item1].Y + 2, (c.Key.Item3 + 0.5f) * CellM), c.Value))];
    }

    /// <summary>What a door or a link of the plan is called: by its own name, else by what is behind it.</summary>
    private static InfoWord? WordOf(string name) => name switch
    {
        "security" => InfoWord.Security, "airside" => InfoWord.AllGates, "exit" => InfoWord.Reclaim, "customs" => InfoWord.Customs, "arrivals" => InfoWord.Exit,
        nameof(ZoneKind.PassportOut) or nameof(ZoneKind.PassportIn) or "passport" => InfoWord.PassportControl,
        nameof(ZoneKind.CheckIn) => InfoWord.CheckIn, nameof(ZoneKind.Reclaim) => InfoWord.Reclaim, nameof(ZoneKind.ArrivalsHall) => InfoWord.Arrivals,
        nameof(ZoneKind.Toilets) => InfoWord.Toilets, nameof(ZoneKind.Shop) or nameof(ZoneKind.DutyFree) => InfoWord.Shop, nameof(ZoneKind.Food) => InfoWord.Food,
        nameof(ZoneKind.Lounge) => InfoWord.Lounge, nameof(ZoneKind.Prayer) => InfoWord.Prayer, nameof(ZoneKind.KidsArea) => InfoWord.Kids, nameof(ZoneKind.Observation) => InfoWord.Observation,
        nameof(ZoneKind.TicketOffice) => InfoWord.Tickets, nameof(ZoneKind.CarRental) => InfoWord.CarRental, nameof(ZoneKind.Customs) => InfoWord.Customs,
        nameof(ZoneKind.Security) => InfoWord.Security, nameof(ZoneKind.Pier) or nameof(ZoneKind.GateLounge) or nameof(ZoneKind.BusGate) => InfoWord.Gates,
        nameof(ZoneKind.Staff) or nameof(ZoneKind.BaggageHall) => InfoWord.Staff, _ => null,
    };

    // ── boards ──

    public override void _Process(double delta)
    {
        long from = Stopwatch.GetTimestamp();
        Step();
        StepMs = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        WorstMs = Math.Max(WorstMs, StepMs);
    }

    private void Step()
    {
        if (_job is { IsCompleted: true } job)
        {
            _job = null;
            if (job.IsFaulted) GD.PushError($"[airport info] {Plan.Key}: {job.Exception!.InnerException}");
            else
            {
                Ways = job.Result.Ways;
                Crossing = job.Result.Crossing;
                foreach (var c in job.Result.Cells) _toHang.Enqueue(c);
                GD.Print($"[airport info] {Plan.Key}: {Ways.Signs.Count} signs, {_boards.Count} boards{(Ways.Notes.Count > 0 ? $"; {string.Join("; ", Ways.Notes.Take(3))}" : "")}");
            }
        }
        if (_toHang.TryDequeue(out var cell))
        {
            // (a range is measured to the middle of what hangs there)
            Piece("Signs", cell.Mesh, SignM);
            return;
        }
        double now = Core.GameClock.Now;
        if (_letters is { } set)
        {
            if (!set.IsCompleted) return;
            _letters = null;
            if (set.IsFaulted) { GD.PushError($"[airport info] {Plan.Key}: {set.Exception!.InnerException}"); return; }
            var b = _lettersFor!;
            if (b.Node == null) b.Node = Piece("Board", set.Result, BoardM);
            else b.Node.Mesh = set.Result.Commit(this);
            Drawn++;
            return;
        }
        if (now < _next || GetViewport()?.GetCamera3D() is not { } camera) return;
        _next = now + Every;
        var eye = ToLocal(camera.GlobalPosition);
        // the one longest not looked at, of those near
        Board? due = null;
        foreach (var b in _boards)
            if (b.At.DistanceSquaredTo(eye) < FreshM * FreshM && now - b.Looked > 1 && (due == null || b.Looked < due.Looked)) due = b;
        if (due == null || AirportFlights.Book(Setting.Code) is not { } book) return;
        due.Looked = now;
        var sheet = SheetOf(due, book, At ?? AirportFlights.Now, now);
        string key = sheet.Key();
        if (key == due.Key) return;
        due.Key = key;
        Draw(due, sheet);
    }

    private InfoSheet SheetOf(Board b, FlightPlanBook book, DateTime when, double now)
    {
        InfoSheet Sheet() => b.What.Sheet(book, Place, when, AirportFlights.Mode, Setting.Languages);
        // (the tables of a hall are all the same)
        if (b.What.Table is not { } way) return Sheet();
        if (_tables.TryGetValue(way, out var t) && t.Book == book && now - t.At < 1) return t.Sheet;
        var sheet = Sheet();
        _tables[way] = (now, book, sheet);
        return sheet;
    }

    /// <summary>Has a board's words set on a worker; <see cref="Step"/> hangs them when they are ready.</summary>
    private void Draw(Board b, InfoSheet sheet)
    {
        float w = b.Anchor.W, h = TerminalFootprint.BoardHeight(w);
        var f = b.Anchor.Frame;
        Vector3 V(Vector2 p, float y) => new(p.X, y, p.Y);
        var right = V(f.AxisX, 0);
        var face = new InfoMesh.Face(V(f.Out(new Vector2(-w / 2, 0.068f)), b.At.Y), right, Vector3.Up);
        _lettersFor = b;
        _letters = TerminalBuilding.Aside(() => { var mesh = new InfoMesh(); InfoLayout.Sheet(mesh, face, w, h, sheet); return mesh; });
    }

    private MeshInstance3D Piece(string name, InfoMesh mesh, float range)
    {
        var node = new MeshInstance3D { Name = name, Mesh = mesh.Commit(this), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = range };
        AddChild(node, forceReadableName: false);
        return Styles.ZoomRanges.Track(node);
    }

    // ── who hears what ──

    /// <summary>The hall a point of this world is in: its level and whose speakers are heard there; null outside and in rooms without any.</summary>
    public (int Level, InfoArea Area)? AreaAt(Vector3 world)
    {
        var p = ToLocal(world);
        if (p.Y < -1.5f || p.Y > Plan.Height + 1) return null;
        int level = -1;
        foreach (var l in Plan.Levels) if (l.Y <= p.Y + 0.6f && (level < 0 || l.Y > Plan.Levels[level].Y)) level = l.Index;
        if (level < 0) return null;
        int zone = Plan.ZoneAt(level, new Vector2(p.X, p.Z), patches: false);
        if (zone < 0) return null;
        return Plan.Zones[zone].Access switch
        {
            Access.Landside => (level, InfoArea.Landside), Access.Airside or Access.International => (level, InfoArea.Airside), Access.Arrived => (level, InfoArea.Reclaim), _ => null,
        };
    }
}

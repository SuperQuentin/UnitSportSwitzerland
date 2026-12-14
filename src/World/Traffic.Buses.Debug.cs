using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>
/// The timetabled buses' debug views (#2064, F9 → Traffic, <c>--debugview</c> / <c>/debug</c> words): <c>buslines</c> (every
/// line's route in its colour, the data's badly matched spans red/orange, the bus ways magenta, its stops as posts with names on the
/// side they serve), <c>timetable</c> (a label over each bus: line, trip, destination, next stop, lateness, state; a ghost where
/// the schedule puts each running trip, joined to its bus), <c>departures</c> (the nearest stop's next departures in the panel's
/// readout, relative times only). Drawn like the other traffic tools (an unshaded mesh over everything, rebuilt four times a
/// second, labels pooled). Docs: <c>docs/notes/world/traffic-buses.md</c>.
/// </summary>
public partial class Traffic
{
    public bool ShowBusLines { get; set; }
    public bool ShowBusTimetable { get; set; }
    public bool ShowBusDepartures { get; set; }
    /// <summary>The train lines' view (#76 T2, <c>trainlines</c>): <see cref="DrawTrainLines"/>.</summary>
    public bool ShowTrainLines { get; set; }

    /// <summary>How far from the view the lines' stops and the buses' labels are drawn (m).</summary>
    private const float BusDebugNear = 700f;

    private MeshInstance3D? _busDebug;
    private ImmediateMesh? _busDebugMesh;
    private readonly List<Label3D> _busLabels = new();
    private double _busDebugDue;
    private int _busLabelsUsed;

    /// <summary>What the views drew last (the debug check).</summary>
    public int BusDebugRibbons { get; private set; }
    public int BusDebugLabels { get; private set; }

    /// <summary>The worst arrival seen late (s), and when buses were put back on time (the stats line: the last 10 minutes).</summary>
    private double _busWorstLate;
    private readonly Queue<double> _busSnapTimes = new();

    /// <summary>A bus put back on its schedule (#2064): when, for the stats; and its ride, so its label says so for a while.</summary>
    private void NoteBusSnap(BusRide ride, double now)
    {
        _busSnapTimes.Enqueue(now);
        ride.SnappedAt = now;
    }

    /// <summary>An arrival this late (s): the stats line's worst.</summary>
    private void NoteBusArrival(double late) => _busWorstLate = Math.Max(_busWorstLate, late);

    /// <summary>Draws the views now (the debug check).</summary>
    public void DrawBusDebugNow()
    {
        _busDebugDue = 0;
        StepBusDebug(0);
    }

    private void StepBusDebug(double dt)
    {
        if (!ShowBusLines && !ShowBusTimetable && !ShowTrainLines)
        {
            if (_busDebug is not null) _busDebug.Visible = false;
            for (int i = 0; i < _busLabels.Count; i++) _busLabels[i].Visible = false;
            return;
        }
        if ((_busDebugDue -= dt) > 0) return;
        _busDebugDue = 0.25;
        if (_busDebug is null)
        {
            _busDebugMesh = new ImmediateMesh();
            _busDebug = new MeshInstance3D
            {
                Mesh = _busDebugMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled, RenderPriority = 10, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                },
            };
            AddChild(_busDebug);
        }
        _busDebug.Visible = true;
        _busDebug.Transform = Transform3D.Identity;
        var mesh = _busDebugMesh!;
        mesh.ClearSurfaces();
        mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        _busLabelsUsed = 0;
        int ribbons = 0;
        var view = Focus?.Invoke() ?? Vector3.Zero;
        double now = BusClock();
        if (ShowBusLines) ribbons += DrawBusLines(mesh, view);
        if (ShowBusTimetable) ribbons += DrawBusTimetable(mesh, view, now);
        if (ShowTrainLines) ribbons += DrawTrainLines(mesh, view, now);
        if (ribbons == 0) Ribbon(mesh, Vector3.Zero, Vector3.Zero, Colors.Transparent, 0f);
        mesh.SurfaceEnd();
        for (int i = _busLabelsUsed; i < _busLabels.Count; i++) _busLabels[i].Visible = false;
        (BusDebugRibbons, BusDebugLabels) = (ribbons, _busLabelsUsed);
    }

    // ---- buslines ----------------------------------------------------------------------

    private int DrawBusLines(ImmediateMesh mesh, Vector3 view)
    {
        int n = 0;
        var lift = Vector3.Up * 0.15f;
        // the bus lines and the tram lines (#2070) alike
        foreach (var lines in (ReadOnlySpan<IReadOnlyList<BusLine>>)[BusLines, TramLines])
        foreach (var line in lines)
        {
            var colour = LineColour(line);
            var tt = line.Timetable;
            Vector3 last = default;
            for (int i = 0; i < line.Route.Length; i++)
            {
                var p = _origin.ToWorld(line.Route[i]) + lift;
                if (i > 0 && (MathX.Flat(p - view).Length() < 4f * BusDebugNear || MathX.Flat(last - view).Length() < 4f * BusDebugNear))
                {
                    double d = line.RouteAt[i];
                    var c = line.BadSpans.FirstOrDefault(s => d >= s.From && d <= s.To) is { To: > 0 } bad
                        ? bad.Bridged ? new Color(1f, 0.6f, 0.1f) : new Color(1f, 0.15f, 0.1f) : colour;
                    Ribbon(mesh, last, p, c, 1.2f);
                    n++;
                }
                last = p;
            }
            // its stops: a post on the side it serves, its name
            for (int s = 0; s < tt.StopAt.Length; s++)
            {
                var (at, dir) = LinePoint(line, tt.StopAt[s]);
                if (MathX.Flat(at - view).Length() > BusDebugNear) continue;
                int side = s < line.StopSides.Length ? line.StopSides[s] : 1;
                var right = new Vector3(-dir.Z, 0f, dir.X).Normalized() * side;
                var post = at + right * 4f;
                Ribbon(mesh, at + lift, post + lift, colour, 0.6f);
                Ribbon(mesh, post, post + Vector3.Up * 6f, colour, 0.5f);
                n += 2;
                BusLabel(post + Vector3.Up * 7f, s < line.StopNames.Length ? line.StopNames[s] : $"stop {s}", colour, 40);
            }
            // where it starts: its number and destination
            var (start, _) = LinePoint(line, 0);
            if (MathX.Flat(start - view).Length() < 4f * BusDebugNear)
                BusLabel(start + Vector3.Up * 12f, $"{line.Number} → {line.Destination(-1)}", colour, 56);
        }
        // the bus ways: where the cars' graph does not follow a route (#2064); the tram ways, where the tram graph does not (#2070)
        foreach (var set in (ReadOnlySpan<LineSet>)[_busSet, _tramSet])
        foreach (var map in set.Maps)
            foreach (var way in map.Ways)
            {
                if (MathX.Flat(way.Points[0] - view).Length() > 4f * BusDebugNear) continue;
                for (int i = 0; i + 1 < way.Points.Length; i++, n++)
                    if (i % 2 == 0) Ribbon(mesh, way.Points[i] + lift * 1.2f, way.Points[i + 1] + lift * 1.2f, new Color(1f, 0.2f, 0.9f), 0.8f);
            }
        return n;
    }

    // ---- trainlines (#76 T2) -------------------------------------------------------------

    /// <summary>
    /// Each train line's mapped way in its colour (its legs, a pattern's pieces), its stops' boards as posts named with the stop
    /// and track, the stretches of its route no piece covers red, and over each timetabled train its line, trip, lateness and the
    /// aspect of the signal ahead.
    /// </summary>
    private int DrawTrainLines(ImmediateMesh mesh, Vector3 view, double now)
    {
        int n = 0;
        var lift = Vector3.Up * 0.6f;
        float far = 4f * BusDebugNear;
        foreach (var map in _trainSet.Maps)
        {
            var colour = LineColour(map.Line);
            foreach (var (e, _) in map.Legs)
            {
                if (MathX.Flat(e.Points[0] - view).Length() > far && MathX.Flat(e.Points[^1] - view).Length() > far) continue;
                for (int i = 0; i + 1 < e.Points.Length; i++, n++) Ribbon(mesh, e.Points[i] + lift, e.Points[i + 1] + lift, colour, 1.4f);
            }
            for (int s = 0; s < map.StopLane.Length; s++)
            {
                if (float.IsNaN(map.StopLane[s]) || map.LegAt(map.StopLane[s]) is not var (leg, arc)) continue;
                var (e, fwd) = map.Legs[leg];
                var (at, dir) = e.Sample(fwd ? arc : e.Length - arc);
                if (MathX.Flat(at - view).Length() > BusDebugNear) continue;
                if (!fwd) dir = -dir;
                // the board: a post with a bar across the track, the stop's name and track
                var across = new Vector3(-dir.Z, 0f, dir.X).Normalized() * 2.2f;
                Ribbon(mesh, at - across + lift, at + across + lift, colour, 0.5f);
                Ribbon(mesh, at + across, at + across + Vector3.Up * 5f, colour, 0.4f);
                n += 2;
                var line = map.Line;
                string track = s < line.StopTracks.Length && line.StopTracks[s].Length > 0 ? $" track {line.StopTracks[s]}" : "";
                BusLabel(at + across + Vector3.Up * 6f, $"{line.Number} {(s < line.StopNames.Length ? line.StopNames[s] : $"stop {s}")}{track}", colour, 34);
            }
        }
        // the route where no piece of its line covers it: red
        foreach (var line in TrainLines)
        {
            Vector3 last = default;
            for (int i = 0; i < line.Route.Length; i++)
            {
                var p = _origin.ToWorld(line.Route[i]) + lift;
                double d = line.RouteAt[i];
                bool mapped = _trainSet.Maps.Any(m => ReferenceEquals(m.Line, line) && m.TableLine.Count > 0 && d >= m.TableLine[0] && d <= m.TableLine[^1]);
                if (i > 0 && !mapped && MathX.Flat(p - view).Length() < far) { Ribbon(mesh, last, p, new Color(1f, 0.15f, 0.1f), 0.8f); n++; }
                last = p;
            }
        }
        foreach (var t in _trainSet.Vehicles)
        {
            if (MathX.Flat(t.Head - view).Length() > BusDebugNear) continue;
            var ride = t.Bus!;
            double late = BusLate(ride, now);
            string aspect = _signalLimit.TryGetValue(t, out float limit) ? limit < 0.5f ? "red ahead" : $"signal: {limit * 3.6f:F0} km/h" : "clear";
            BusLabel(t.Head + Vector3.Up * 7f, string.Format(CultureInfo.InvariantCulture, "{0} {1}  trip {2}\n{3:+0;-0;0} s  {4:F0} km/h  {5}",
                ride.Map.Line.Number, ride.Map.Line.Destination(ride.Run.Trip), ride.Run.Trip, late, t.Speed * 3.6f, aspect), LateColour(late), 32);
        }
        return n;
    }

    // ---- timetable ---------------------------------------------------------------------

    private int DrawBusTimetable(ImmediateMesh mesh, Vector3 view, double now) =>
        DrawTimetable(_busSet, mesh, view, now) + DrawTimetable(_tramSet, mesh, view, now) + DrawTimetable(_trainSet, mesh, view, now);

    /// <summary>One mode's labels and ghosts (the buses, the timetabled trams #2070: their trip keys are their own set's).</summary>
    private int DrawTimetable(LineSet set, ImmediateMesh mesh, Vector3 view, double now)
    {
        int n = 0;
        var heads = new Dictionary<long, Vector3>();
        foreach (var b in set.Vehicles)
        {
            var ride = b.Bus!;
            heads[ride.Key] = b.Head;
            if (MathX.Flat(b.Head - view).Length() > BusDebugNear) continue;
            var line = ride.Map.Line;
            var tt = line.Timetable;
            int next = Math.Min(ride.Next, tt.StopAt.Length - 1);
            double late = BusLate(ride, now);
            string state = !double.IsNaN(ride.SnappedAt) && now - ride.SnappedAt < 20 ? "snapped"
                : !double.IsNaN(ride.StandSince) ? now < tt.DepartAt(ride.Run, next) ? "waiting for departure" : "dwelling"
                : late > 5 ? "catching up" : "driving";
            string stop = next < line.StopNames.Length ? line.StopNames[next] : $"stop {next}";
            string text = string.Format(CultureInfo.InvariantCulture, "{0} {1}  trip {2}\nnext {3}\n{4:+0;-0;0} s  {5}",
                line.Number, line.Destination(ride.Run.Trip), ride.Run.Trip, stop, late, state);
            BusLabel(b.Head + Vector3.Up * 5.5f, text, LateColour(late), 32);
        }
        // the ghosts: where the schedule puts each running trip (spawned or not), joined to its bus
        foreach (var map in set.Maps)
        {
            map.Line.Timetable.Running(now, _busRuns);
            foreach (var run in _busRuns)
            {
                if (!BusService.Runs(run.Trip, BusLocalHourAt(map.Line.Timetable.ArriveAt(run, 0), map.Line))) continue;
                var place = map.Line.Timetable.Where(run, now);
                float front = map.LaneOf(place.Distance);
                if (float.IsNaN(front) || map.LegAt(front) is not var (leg, arc)) continue;
                var (e, fwd) = map.Legs[leg];
                var (at, _) = e.Sample(fwd ? arc : e.Length - arc);
                if (MathX.Flat(at - view).Length() > BusDebugNear) continue;
                var ghost = new Color(1f, 1f, 1f, 0.55f);
                Ribbon(mesh, at, at + Vector3.Up * 4f, ghost, 1.2f);
                n++;
                if (heads.TryGetValue(BusKey(map, run), out var head))
                {
                    Ribbon(mesh, at + Vector3.Up * 3f, head + Vector3.Up * 3f, ghost, 0.3f);
                    n++;
                }
                else BusLabel(at + Vector3.Up * 4.8f, $"{map.Line.Number} trip {run.Trip} (not spawned)", ghost, 28);
            }
        }
        return n;
    }

    /// <summary>How late a bus is now (s, negative early): against its next stop's arrival on the way, its departure standing there.</summary>
    private static double BusLate(BusRide ride, double now)
    {
        var tt = ride.Map.Line.Timetable;
        int next = Math.Min(ride.Next, tt.StopAt.Length - 1);
        return double.IsNaN(ride.StandSince) ? now - tt.ArriveAt(ride.Run, next) : Math.Max(0, now - tt.DepartAt(ride.Run, next));
    }

    /// <summary>Green within 30 s, amber within 90 s (the probe's N), red past it.</summary>
    private static Color LateColour(double late) =>
        late < 30 ? new Color(0.3f, 1f, 0.4f) : late < 90 ? new Color(1f, 0.8f, 0.2f) : new Color(1f, 0.3f, 0.25f);

    private static Color LineColour(BusLine line) =>
        line.Colour.Length == 7 && line.Colour[0] == '#' ? Color.FromHtml(line.Colour).Lightened(0.25f) : new Color(0.3f, 0.6f, 1f);

    /// <summary>Where <paramref name="along"/> metres along <paramref name="line"/>'s route lie in this frame, and its way there.</summary>
    private (Vector3 At, Vector3 Dir) LinePoint(BusLine line, double along)
    {
        int i = Array.BinarySearch(line.RouteAt, along);
        if (i < 0) i = ~i;
        i = Math.Clamp(i, 1, line.Route.Length - 1);
        var a = _origin.ToWorld(line.Route[i - 1]);
        var b = _origin.ToWorld(line.Route[i]);
        double span = line.RouteAt[i] - line.RouteAt[i - 1];
        float t = span > 1e-6 ? (float)Math.Clamp((along - line.RouteAt[i - 1]) / span, 0, 1) : 0f;
        var dir = MathX.Flat(b - a);
        return (a.Lerp(b, t), dir.LengthSquared() > 1e-6f ? dir.Normalized() : Vector3.Forward);
    }

    /// <summary>A pooled billboard label at <paramref name="at"/> (world), its text set only when it changes.</summary>
    private void BusLabel(Vector3 at, string text, Color colour, int size)
    {
        if (_busLabelsUsed == _busLabels.Count)
        {
            var made = new Label3D
            {
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FontSize = 32, PixelSize = 0.0011f,
                OutlineSize = 8, OutlineModulate = new Color(0f, 0f, 0f, 0.85f), RenderPriority = 11, OutlineRenderPriority = 10,
                Font = Ui.UiTheme.Bold, FixedSize = true,
            };
            AddChild(made);
            _busLabels.Add(made);
        }
        var label = _busLabels[_busLabelsUsed++];
        if (label.Text != text) label.Text = text;
        if (label.FontSize != size) label.FontSize = size;
        label.Modulate = colour;
        label.GlobalPosition = at;
        label.Visible = true;
    }

    // ---- the panel: departures and the stats line --------------------------------------------

    /// <summary>
    /// The debug panel's bus lines (#2064): with any bus view on, the stats (lines, trips running, buses, worst lateness, snaps in
    /// the last 10 minutes); with <c>departures</c>, the next departures at the stop nearest <paramref name="view"/>, in minutes
    /// from now (never a clock time: the timetable runs on the simulation's clock, the sky on its own).
    /// </summary>
    public string BusReadout(Vector3 view)
    {
        if (!ShowBusLines && !ShowBusTimetable && !ShowBusDepartures && !ShowTrainLines) return "";
        double now = BusClock();
        while (_busSnapTimes.Count > 0 && now - _busSnapTimes.Peek() > 600) _busSnapTimes.Dequeue();
        int Running(IReadOnlyList<BusLine> lines)
        {
            int running = 0;
            foreach (var line in lines)
            {
                line.Timetable.Running(now, _busRuns);
                foreach (var run in _busRuns)
                    if (BusService.Runs(run.Trip, BusLocalHourAt(line.Timetable.ArriveAt(run, 0), line))) running++;
            }
            return running;
        }
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"buses  {BusLines.Count} lines, {Running(BusLines)} trips running, {_buses.Count} buses ({BusesSpawned} spawned), worst {_busWorstLate:F0} s late, {_busSnapTimes.Count} put back in 10 min");
        if (TramLines.Count > 0)
            sb.Append(CultureInfo.InvariantCulture,
                $"\ntrams  {TramLines.Count} lines, {Running(TramLines)} trips running, {_tramSet.Vehicles.Count} timetabled trams ({TimedTramsSpawned} spawned, {TimedTramSnaps} put back)");
        if (TrainLines.Count > 0)
            sb.Append(CultureInfo.InvariantCulture,
                $"\ntrains {TrainLines.Count} lines, {_trainSet.Maps.Count} pieces mapped, {Running(TrainLines)} trips running, {_trainSet.Vehicles.Count} timetabled trains ({TimedTrainsSpawned} spawned, {TimedTrainSnaps} put back)");
        if (ShowBusDepartures) AppendDepartures(sb, view, now);
        return sb.ToString();
    }

    private void AppendDepartures(StringBuilder sb, Vector3 view, double now)
    {
        // the nearest stop of any line (a place several lines serve shows them all: by its name)
        string? name = null;
        float best = float.MaxValue;
        foreach (var lines in (ReadOnlySpan<IReadOnlyList<BusLine>>)[BusLines, TramLines, TrainLines])
        foreach (var line in lines)
            for (int s = 0; s < line.Timetable.StopAt.Length && s < line.StopNames.Length; s++)
            {
                float d = MathX.Flat(LinePoint(line, line.Timetable.StopAt[s]).At - view).Length();
                if (d < best) (best, name) = (d, line.StopNames[s]);
            }
        if (name is null) return;
        sb.Append(CultureInfo.InvariantCulture, $"\nstop   {name} ({best:F0} m)");
        var lateOf = new Dictionary<(BusLine, int, long), double>();
        foreach (var set in (ReadOnlySpan<LineSet>)[_busSet, _tramSet, _trainSet])
            foreach (var b in set.Vehicles) lateOf[(b.Bus!.Map.Line, b.Bus.Run.Trip, b.Bus.Run.Repeat)] = Math.Max(0, BusLate(b.Bus, now));
        var rows = new List<(double At, string Text)>();
        foreach (var lines in (ReadOnlySpan<IReadOnlyList<BusLine>>)[BusLines, TramLines, TrainLines])
        foreach (var line in lines)
        {
            int s = Array.IndexOf(line.StopNames, name);
            if (s < 0 || s == line.Timetable.StopAt.Length - 1) continue;   // (its terminus: nothing leaves from there on this line)
            var tt = line.Timetable;
            // the next hour of departures, both repeats a trip may be in
            for (int j = 0; j < tt.Trips.Count; j++)
                for (long r = (long)Math.Floor((now - tt.Trips[j].Depart[s]) / tt.Period); r <= (long)Math.Floor((now - tt.Trips[j].Depart[s]) / tt.Period) + 1; r++)
                {
                    var run = new BusRun(j, r);
                    double at = tt.DepartAt(run, s);
                    if (at < now - 30 || at > now + 3600 || !BusService.Runs(j, BusLocalHourAt(tt.ArriveAt(run, 0), line))) continue;
                    double late = lateOf.TryGetValue((line, j, r), out double l) ? l : 0;
                    int sched = (int)Math.Max(0, Math.Floor((at - now) / 60));
                    int expect = (int)Math.Max(0, Math.Floor((at + late - now) / 60));
                    rows.Add((at + late, string.Format(CultureInfo.InvariantCulture, "  {0,-4} {1,-26} in {2,2}'{3}", line.Number,
                        line.Destination(j), expect, expect != sched ? $"  (timetable {sched}')" : "")));
                }
        }
        foreach (var (_, text) in rows.OrderBy(x => x.At).Take(6)) sb.Append('\n').Append(text);
        if (rows.Count == 0) sb.Append("\n  no departure in the next hour");
    }
}

using Godot;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>
/// <c>--trafficcheck --at E,N --tracks --signals --trainlines [--seconds N]</c> (#76 T2): the timetabled trains round the point,
/// with the tracks' and signals' bars. No train is put on the rail by the probe: the lines' trips spawn where their timetable puts
/// them. It reads the trains' stop events: lateness at each departure, each arrival's head against its stop board, stops missed,
/// trains dropped stuck; and how each line mapped. Passes, beside the tracks' and signals' bars, when trains departed, their p95
/// lateness at departure is under <c>--late</c> s (60), every arrival stood within 2 m of its board, none was missed or stuck.
/// </summary>
public partial class TrafficProbe
{
    private readonly bool _trainLines = CmdArgs.Has("--trainlines");
    private readonly List<double> _trainDepartLate = new(), _trainArriveLate = new();
    private readonly List<float> _trainBoardOff = new();
    private int _trainMissed;
    private string _worstBoard = "";
    private bool _trainLinesLogged;
    private int _trainShotFrames;
    private bool _trainShotTaken, _linesShotTaken;

    /// <summary>
    /// Windowed <c>--trafficcheck,&lt;png&gt; ... --trainlines</c>: once a timetabled train stands at a stop, the camera ahead of it
    /// on its right, looking back along it (its front display and side), and after 20 still frames <c>&lt;png&gt;_train.png</c>.
    /// </summary>
    private void TrainShot()
    {
        if (_shot is null) return;
        // the F9 train lines view from above, from 60 s (#76 T2): its ribbons, boards and labels at the point
        if (!_linesShotTaken && _t >= 60)
        {
            _traffic.ShowTrainLines = true;
            var board = _traffic.TrainBoardNear(_at) ?? _at;
            var up = board + new Vector3(0f, 110f, 90f);
            _camera.GlobalTransform = new Transform3D(Player.Flyer.Orient(board - up, Vector3.Up, Vector3.Forward), up);
            if (_t < 63) return;
            string lines = _shot.Replace(".png", "_trainlines.png");
            _linesShotTaken = GetViewport().GetTexture().GetImage().SavePng(lines) == Error.Ok;
            _traffic.ShowTrainLines = false;
            GD.Print($"[trafficcheck] train lines view: {_traffic.BusDebugRibbons} ribbons, {_traffic.BusDebugLabels} labels; wrote {lines}");
            return;
        }
        if (_trainShotTaken || _traffic.WatchBus(_at, train: true) is not var (pos, dir, standing, stop)) return;
        if (!standing) { _trainShotFrames = 0; return; }
        var right = new Vector3(-dir.Z, 0f, dir.X).Normalized();
        var eye = pos + dir * 22f + right * 9f + Vector3.Up * 3.5f;
        _camera.GlobalTransform = new Transform3D(Player.Flyer.Orient(pos - dir * 25f + Vector3.Up * 2f - eye, Vector3.Up, Vector3.Forward), eye);
        if (++_trainShotFrames < 20) return;
        string file = _shot.Replace(".png", "_train.png");
        _trainShotTaken = GetViewport().GetTexture().GetImage().SavePng(file) == Error.Ok;
        GD.Print($"[trafficcheck] train at {stop}: wrote {file}");
    }

    private void TrainLinesSample()
    {
        _traffic.RecordBusEvents = true;
        foreach (var ev in _traffic.BusEvents)
        {
            if (!ev.Train) continue;
            switch (ev.Kind)
            {
                case Traffic.BusEventKind.Departed: _trainDepartLate.Add(ev.Late); break;
                case Traffic.BusEventKind.Missed:
                    if (_trainMissed++ < 8) GD.Print(FormattableString.Invariant($"[trafficcheck] train {ev.Line} trip {ev.Trip} missed stop {ev.Stop}"));
                    break;
                case Traffic.BusEventKind.Arrived:
                    _trainArriveLate.Add(ev.Late);
                    _trainBoardOff.Add(ev.Off);
                    if (Math.Abs(ev.Off) >= _trainBoardOff.Max(Math.Abs)) _worstBoard = FormattableString.Invariant($"{ev.Line} trip {ev.Trip} stop {ev.Stop}, {ev.Off:+0.00;-0.00} m");
                    GD.Print(FormattableString.Invariant($"[trafficcheck] train {ev.Line} trip {ev.Trip} at stop {ev.Stop}: {ev.Late:+0;-0} s, head {ev.Off:+0.00;-0.00} m from its board"));
                    break;
            }
        }
        _traffic.BusEvents.Clear();
        TrainShot();
        if (!_trainLinesLogged && _traffic.TrainPieces.Any())
        {
            _trainLinesLogged = true;
            foreach (var (line, piece, stops, of, legs, metres, stopped) in _traffic.TrainPieces)
                GD.Print(FormattableString.Invariant($"[trafficcheck] train line {line} piece {piece}: {stops} of {of} stops, {legs} legs, {metres:F0} m{(stopped is null ? "" : $", stopped: {stopped}")}"));
        }
    }

    private static double Percentile(List<double> values, double p)
    {
        if (values.Count == 0) return double.NaN;
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1)];
    }

    /// <summary>The train lines' line and bar.</summary>
    private bool TrainLinesReport()
    {
        double bar = CmdArgs.Double("--late") ?? 60;
        double p95 = Percentile(_trainDepartLate, 0.95);
        float worst = _trainBoardOff.Count == 0 ? float.NaN : _trainBoardOff.Max(Math.Abs);
        GD.Print(FormattableString.Invariant(
            $"[trafficcheck] train lines (#76 T2): {Traffic.TrainLines.Count} lines, {_traffic.TrainPieces.Count()} pieces mapped; {_traffic.TimedTrainsSpawned} trains spawned, {_traffic.TimedTrainsDropped} dropped ({_traffic.TimedTrainsStuck} stuck), {_traffic.TimedTrainSnaps} put back; {_trainArriveLate.Count} arrivals (p50 {Percentile(_trainArriveLate, 0.5):F0} s, p95 {Percentile(_trainArriveLate, 0.95):F0} s), {_trainDepartLate.Count} departures (p50 {Percentile(_trainDepartLate, 0.5):F0} s, p95 {p95:F0} s, bar {bar:F0} s), worst head {worst:F2} m from its board ({_worstBoard}), {_trainMissed} stops missed"));
        return _trainDepartLate.Count > 0 && p95 < bar && worst <= 2f && _trainMissed == 0 && _traffic.TimedTrainsStuck == 0;
    }
}

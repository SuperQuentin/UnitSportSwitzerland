using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.World;

// --carcount (#2717): every 10 s, the cars round the view, to compare a street's traffic before and after a change
public partial class Traffic
{
    private static readonly bool CarCountOn = CmdArgs.Has("--carcount");
    private double _carCountAt;

    /// <summary>Town cars placed, or taken away, where a focus could see them (#2717: both should stay 0).</summary>
    private int AppearedInView, VanishedInView;

    /// <summary>The longest spawn step (ms) since the last count (#2717: a town's burst must not make a tick jump).</summary>
    private double SpawnStepMs;

    /// <summary>Cars on the player's street within 150 m, every 2 s over the last 2 min (#2717, the count's median).</summary>
    private readonly int[] _onStreet = new int[60];
    private int _onStreetN;
    private double _onStreetAt, _passAt, _minuteAt;

    /// <summary>Of the 2 s samples, those with more than <see cref="QueueCount"/> cars standing within 150 m (#2717).</summary>
    private int _queueSamples, _samples, _standingMax;
    private const int QueueCount = 5;

    /// <summary>
    /// Cars coming past the focus (within <see cref="PassNear"/> m, once a second): whether each is near now and when it came
    /// past (#2717: a third time within <see cref="CircleWindow"/> s is a car circling the block).
    /// </summary>
    private readonly Dictionary<Vehicle, (bool Near, double First, double Second)> _passes = new();
    private readonly List<Vehicle> _passGone = new();
    private int _circling;
    private const float PassNear = 40f;
    /// <summary>A car has left only past this (#2717): one creeping in a queue across <see cref="PassNear"/> is not coming past again.</summary>
    private const float PassLeft = 55f;
    private const double CircleWindow = 120.0;

    private Vector3 _measuredFocus = new(float.NaN, 0f, 0f);
    private object? _measuredGraph;
    private (bool Found, Vector3 At, Vector3 Along) _measured;

    /// <summary>The measure's street (#2717), looked for again only once the focus moved 5 m or the graph changed: it walks the whole graph.</summary>
    private bool MeasuredStreet(Vector3 focus, out Vector3 at, out Vector3 along)
    {
        if (_measuredGraph != _roads || !(MathX.Flat(focus - _measuredFocus).Length() <= 5f))
        {
            bool found = StreetLine(focus, out var a, out var b);
            (_measured, _measuredFocus, _measuredGraph) = ((found, a, b), focus, _roads);
        }
        (at, along) = (_measured.At, _measured.Along);
        return _measured.Found;
    }

    /// <summary>
    /// The cars on the street the focus stands on (#2717): within 150 m ahead or behind, at most 12 m off the line of the
    /// nearest road and driving along it. -1 off any road.
    /// </summary>
    private int OnStreet(Vector3 focus)
    {
        if (!MeasuredStreet(focus, out var at, out var along)) return -1;
        int n = 0;
        foreach (var v in _cars)
        {
            var (head, dir) = v.Route.At(0);
            var off = MathX.Flat(head) - at;
            float ahead = off.Dot(along);
            if (Mathf.Abs(ahead) > 150f || (off - along * ahead).Length() > 12f) continue;
            if (Mathf.Abs(MathX.Flat(dir).Normalized().Dot(along)) < 0.7f) continue;
            n++;
        }
        return n;
    }

    /// <summary>Once a second (#2717): which cars came past the focus, and which came past a third time within the window.</summary>
    private void CountPasses(Vector3 focus)
    {
        double now = GameClock.Now;
        foreach (var v in _cars)
        {
            float dist = MathX.Flat(v.Head - focus).Length();
            _passes.TryGetValue(v, out var p);
            bool near = dist <= PassNear || (p.Near && dist <= PassLeft);
            if (near && !p.Near)
            {
                // it comes past: a third time within the window is a car circling the block
                if (p.First > 0 && p.Second > 0 && now - p.First <= CircleWindow)
                {
                    _circling++;
                    var off = MathX.Flat(v.Head - focus);
                    GD.Print($"[traffic] circling: a car past a third time at {off.X:F0},{-off.Y:F0} m from the view, passes at {p.First:F0}, {p.Second:F0} and {now:F0} s, {v.Speed:F1} m/s, age {now - v.SpawnedAt:F0} s");
                }
                p = p.First <= 0 ? (true, now, 0.0) : p.Second <= 0 ? (true, p.First, now) : (true, p.Second, now);
            }
            p.Near = near;
            _passes[v] = p;
        }
        _passGone.Clear();
        foreach (var v in _passes.Keys) if (!_cars.Contains(v)) _passGone.Add(v);
        foreach (var v in _passGone) _passes.Remove(v);
    }

    private bool _dumped;
    private readonly List<Vehicle> _standing = new();

    /// <summary>(#3411) How far from the view the long stands are watched (m), and how long a stand with no red ahead is too long (s).</summary>
    private const float StandReach = 300f, LongStand = 60f;
    private int _longStands, _looks;

    /// <summary>(#3411) A car standing <see cref="LongStand"/> s with no red ahead: where, and what holds it.</summary>
    private void LongStood(Vehicle v, Vector3 focus)
    {
        _longStands++;
        var (e, n) = _origin.ToLv95(v.Head);
        string ahead = v.LimitOther is { } o ? System.FormattableString.Invariant($", the car it follows {MathX.Flat(o.Head - v.Head).Length():F1} m ahead (red {o.AtRed}, room {o.RoomHeld}, gap {o.GapWaiting}/{o.GapHeld}, stands {o.StandNoRed:F0} s)") : "";
        GD.Print(System.FormattableString.Invariant($"[traffic] standing {LongStand:F0} s with no red ahead at {e:F0},{n:F0}, {MathX.Flat(v.Head - focus).Length():F0} m from the view: limited by {v.LimitBy}, room {v.RoomHeld}, gap {v.GapWaiting}/{v.GapHeld}, queued {v.Queued}, narrow {v.NarrowHeld}, yield {v.Yield}, to its line {(v.ToLine < float.MaxValue ? v.ToLine : -999):F1} m, on a {(v.Route.Edge.Path is not null ? "path" : v.Route.Edge.Transition is not null ? "transition" : "road")}, turn {v.Turn}{ahead}"));
    }
    private readonly HashSet<Vehicle> _atRed = new();
    private int _noReasonMax;

    /// <summary>Once, at 170 s (#2717, --carcount): the roads, the street line and every car within 150 m, relative to the focus
    /// (east, north), for a plan of where the cars stand and why.</summary>
    private void DumpRound(Vector3 focus)
    {
        if (_roads is null) return;
        var f = MathX.Flat(focus);
        var sb = new System.Text.StringBuilder();
        foreach (var e in _roads.Edges)
        {
            if (!NearAny(e, 200f)) continue;
            sb.Clear();
            sb.Append($"[traffic-dump] road {e.Class} {(e.Path is null ? "way" : "path")} {CarWeight(e):F1}:");
            foreach (var q in e.Points) sb.Append(System.FormattableString.Invariant($" {q.X - f.X:F1},{-(q.Z - f.Z):F1}"));
            GD.Print(sb.ToString());
        }
        if (StreetLine(focus, out var at, out var along))
            GD.Print(System.FormattableString.Invariant($"[traffic-dump] street {at.X - f.X:F1},{-(at.Z - f.Z):F1} along {along.X:F2},{-along.Z:F2}"));
        foreach (var v in _cars)
        {
            var (head, dir) = v.Route.At(0);
            if (MathX.Flat(head - focus).Length() > 150f) continue;
            GD.Print(System.FormattableString.Invariant($"[traffic-dump] car {head.X - f.X:F1},{-(head.Z - f.Z):F1} dir {dir.X:F2},{-dir.Z:F2} speed {v.Speed:F1} stuck {v.Stuck:F0} {v.Route.Edge.Class} {(v.Route.Edge.Path is null ? "way" : "path")} red {v.AtRed} queued {v.Queued} gap {v.GapWaiting}/{v.GapHeld} room {v.RoomHeld} narrow {v.NarrowHeld} hold {v.Holding} yield {v.Yield} age {_now - v.SpawnedAt:F0}"));
        }
    }

    private void PrintCarCount(Vector3 focus)
    {
        if (!CarCountOn) return;
        if (GameClock.Now >= _passAt)
        {
            _passAt = GameClock.Now + 1.0;
            CountPasses(focus);
        }
        if (GameClock.Now >= _onStreetAt)
        {
            _onStreetAt = GameClock.Now + 2.0;
            int n = OnStreet(focus);
            if (n >= 0) _onStreet[_onStreetN++ % _onStreet.Length] = n;
            // standing within 150 m, and of them the ones with no red light ahead (#2717: a queue at a red is right in a town;
            // one for a gap, room or stuck is not): at a red, or queued within 15 m (head to head) behind one that is, back along the queue
            // (#3411: out to StandReach, for the long stands at a green; the looks below count those within 150 m)
            _standing.Clear(); _atRed.Clear();
            foreach (var v in _cars)
                if (v.Speed < 0.5f && MathX.Flat(v.Head - focus).Length() <= StandReach)
                {
                    _standing.Add(v);
                    if (v.AtRed || v.TurningOnRed) _atRed.Add(v);
                }
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (var v in _standing)
                {
                    if (!v.Queued || _atRed.Contains(v)) continue;
                    var (head, dir) = v.Route.At(0);
                    foreach (var r in _atRed)
                    {
                        var off = MathX.Flat(r.Head - head);
                        if (off.Length() <= 15f && off.Dot(MathX.Flat(dir)) > 0f) { _atRed.Add(v); grew = true; break; }
                    }
                }
            }
            int standing = 0, noReason = 0;
            _looks++;
            foreach (var v in _standing)
            {
                bool noRed = !_atRed.Contains(v);
                if (MathX.Flat(v.Head - focus).Length() <= 150f) { standing++; if (noRed) noReason++; }
                // (#3411) a car standing with no red ahead, 2 s a look: past LongStand once, what holds it
                float was = v.StandNoRed;
                v.StandNoRed = noRed ? was + 2f : 0f;
                v.StandSeen = _looks;
                if (v.StandNoRed > LongStand && was <= LongStand) LongStood(v, focus);
            }
            foreach (var v in _cars) if (v.StandSeen != _looks) v.StandNoRed = 0f;
            _samples++;
            if (noReason > QueueCount) _queueSamples++;
            _standingMax = Math.Max(_standingMax, standing);
            _noReasonMax = Math.Max(_noReasonMax, noReason);
        }
        if (GameClock.Now >= _minuteAt)
        {
            if (_minuteAt > 0)
                GD.Print($"[traffic] in the last minute: {CountMinute()}, {_queueSamples} of {_samples} looks with more than {QueueCount} cars standing within 150 m with no red ahead (at most {_noReasonMax}; standing at all at most {_standingMax}), {_circling} cars past a third time within {CircleWindow:F0} s, {_longStands} cars standing over {LongStand:F0} s with no red ahead within {StandReach:F0} m; {OverlapSummary()}");
            _queueSamples = _samples = _standingMax = _noReasonMax = _circling = _longStands = 0;
            _minuteAt = GameClock.Now + 60.0;
        }
        if (GameClock.Now < _carCountAt) return;
        _carCountAt = GameClock.Now + 10.0;
        int have = Math.Min(_onStreetN, _onStreet.Length);
        var sorted = _onStreet[..have];
        Array.Sort(sorted);
        int street = sorted.Length > 0 ? _onStreet[(_onStreetN - 1) % _onStreet.Length] : -1;
        int median = sorted.Length > 0 ? sorted[sorted.Length / 2] : -1;
        int near = 0, near150 = 0, moving150 = 0, mid = 0;
        foreach (var v in _cars)
        {
            float d = MathX.Flat(v.Route.At(0).Pos - focus).Length();
            if (d <= 100f) near++;
            if (d <= 150f) { near150++; if (v.Speed > 1f) moving150++; }
            if (d <= 300f) mid++;
        }
        GD.Print($"[traffic] cars round the view at {GameClock.Now:F0} s: {near} within 100 m, {near150} within 150 m ({moving150} moving), {mid} within 300 m, {street} on the street (median {median} over {have * 2} s), {_cars.Count} in all{CountTown()}");
        if (!_dumped && GameClock.Now >= 170.0) { _dumped = true; DumpRound(focus); }
    }

    // ---- the branch's own part (#2717): the base tree's copy has these two as stubs ----

    private string CountMinute()
    {
        string s = $"{Removed[0]} cars taken away past the range, {Removed[1]} stuck, {Removed[2]} too many";
        Array.Clear(Removed);
        return s;
    }

    private string CountTown()
    {
        string s = $", x{PlaceFactor:F2}{(InTown ? $", town, {TownCulled} thinned, {AppearedInView} appeared and {VanishedInView} vanished in view" : "")}, longest spawn step {SpawnStepMs:F2} ms";
        SpawnStepMs = 0;
        return s;
    }
}

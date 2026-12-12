using Godot;

namespace UnitSport.World;

/// <summary>
/// The AI trains obey the rail signals (#2063 phase 6, <c>docs/plans/rail-network.md</c> 6): a train comes to a signal facing it
/// and may pass only once the track beyond is clear, its own route from the signal to the next signal of its direction (the
/// block as it will run it). Clear: it reserves its way from its head through that block (counted occupied for every other train)
/// until it clears the next signal. Not clear: it brakes to stand <see cref="StopShort"/> m before the signal, and every <see cref="RerouteSeconds"/> s
/// standing it chooses its way on beyond the signal again (another station track may be free); after <see cref="GiveUpSeconds"/> s
/// it leaves the world (two trains facing each other on a single track). Occupancy is by stretches of edges (metres along their
/// drawing), whichever way a train runs, so a single track's two directions shut each other out. The aspects (stop while any
/// train is on a block's tracks) feed <see cref="Rail.RailNetwork.AspectOf"/>. Cosmetic and per client, as the trains are.
/// </summary>
public partial class Traffic
{
    public const float SignalLook = 700f, StopShort = 20f, TrainBrake = 0.6f, GiveUpSeconds = 180f, RerouteSeconds = 6f, BlockPathMax = 3000f;
    private const double AspectSeconds = 0.5;

    /// <summary>A train's standing with the signals.</summary>
    private sealed class TrainSignals
    {
        public ulong Cleared;
        public readonly List<(LaneEdge Edge, float From, float To)> Reserved = new();
        public LaneGraph.RailSignalSite? Waiting;
        public float Wait, Retry;
        public ulong Overran;
    }

    private readonly Dictionary<Vehicle, TrainSignals> _trainSignals = new(ReferenceEqualityComparer.Instance);
    // what the trains hold, chained per edge: (from, to along the edge's drawing, the train, its units or its reservation, the next entry on the edge or -1)
    private readonly List<(float From, float To, Vehicle Train, bool Units, int Next)> _occ = new();
    private readonly Dictionary<LaneEdge, int> _occHead = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Vehicle, float> _signalLimit = new(ReferenceEqualityComparer.Instance);
    private readonly List<(LaneEdge Edge, float From, float To)> _blockPath = new();
    private readonly List<Vehicle> _gone = new();
    private readonly Dictionary<ulong, bool> _aspects = new();
    private double _aspectTimer;
    private Rail.RailNetwork? _railNet;

    /// <summary>The trains wanted, if not the settings' (3 or none): a probe's dense run (<c>--trafficcheck --trains N</c>).</summary>
    public int? TrainTarget { get; set; }

    /// <summary>Times a train came to stand at a red signal; times one moved on once it cleared; signals cleared for a train.</summary>
    public int HeldAtRed { get; private set; }
    public int MovedOn { get; private set; }
    public int SignalsCleared { get; private set; }
    /// <summary>Signals a train ran past unclear (it could not stop short: put on the rail just before one); trains that waited too long and left; spawns refused on a held track.</summary>
    public int PassedAtDanger { get; private set; }
    public int GaveUp { get; private set; }
    public int SpawnsRefused { get; private set; }
    /// <summary>Raised by one whenever an aspect changes (the debug view redraws).</summary>
    public int AspectVersion { get; private set; }

    /// <summary>The rail network view over this traffic's rails (#2063 phase 6): tracks, switches, stations, platforms, signals, blocks, aspects.</summary>
    public Rail.RailNetwork RailNet => _railNet ??= new Rail.RailNetwork(() => _rails, id => _aspects.TryGetValue(id, out bool stop) ? stop : null);

    /// <summary>Whether the signal shows stop (true), clear (false), or is not known here (null).</summary>
    public bool? SignalStop(ulong id) => _aspects.TryGetValue(id, out bool stop) ? stop : null;

    /// <summary>Each train's limit from the signal ahead, before the trains step; the aspects twice a second.</summary>
    private void SignalTrains(float dt)
    {
        _signalLimit.Clear();
        _occ.Clear();
        _occHead.Clear();
        var g = _rails;
        if (g is null || g.RailSignals.Count == 0)
        {
            _trainSignals.Clear();
            if (_aspects.Count > 0) { _aspects.Clear(); AspectVersion++; }
            return;
        }
        if (_trainSignals.Count > _trains.Count)
        {
            _gone.Clear();
            foreach (var t in _trainSignals.Keys) if (!_trains.Contains(t)) _gone.Add(t);
            foreach (var t in _gone) _trainSignals.Remove(t);
        }
        foreach (var t in _trains)
        {
            HoldUnits(t);
            if (_trainSignals.TryGetValue(t, out var st))
                foreach (var (e, a, b) in st.Reserved) Hold(e, a, b, t);
        }
        foreach (var t in _trains) Approach(g, t, dt);
        _railFor = null;

        _aspectTimer -= dt;
        if (_aspectTimer > 0) return;
        _aspectTimer = AspectSeconds;
        foreach (var b in g.RailBlocks)
        {
            bool stop = false;
            foreach (var (e, from, to) in b.Pieces)
                if (HeldBy(e, from, to, null)) { stop = true; break; }
            if (!_aspects.TryGetValue(b.Id, out bool was) || was != stop)
            {
                _aspects[b.Id] = stop;
                AspectVersion++;
            }
        }
    }

    /// <summary>The stretches a train's units stand on, from its head back past its last unit.</summary>
    private void HoldUnits(Vehicle t)
    {
        var legs = t.Route.Legs;
        float back = t.Offsets[^1] + (t.Halves is { } h ? h[^1] : TrainBogieHalf);
        int i = t.Route.Leg;
        float hi = Mathf.Min(t.Route.Arc, legs[i].Edge.Length);
        while (true)
        {
            var (e, fwd) = legs[i];
            float lo = Mathf.Max(0f, hi - back);
            Hold(e, fwd ? lo : e.Length - hi, fwd ? hi : e.Length - lo, t, units: true);
            back -= hi - lo;
            if (back <= 0f || i == 0) break;
            i--;
            hi = legs[i].Edge.Length;
        }
    }

    private void Hold(LaneEdge e, float from, float to, Vehicle t, bool units = false)
    {
        int next = _occHead.TryGetValue(e, out int head) ? head : -1;
        _occ.Add((from, to, t, units, next));
        _occHead[e] = _occ.Count - 1;
    }

    /// <summary>Whether a train other than <paramref name="self"/> (any, when null) holds part of the stretch.</summary>
    private bool HeldBy(LaneEdge e, float from, float to, Vehicle? self)
    {
        if (!_occHead.TryGetValue(e, out int i)) return false;
        for (; i >= 0; i = _occ[i].Next)
        {
            var o = _occ[i];
            if (!ReferenceEquals(o.Train, self) && o.From < to && o.To > from) return true;
        }
        return false;
    }

    private void Approach(LaneGraph g, Vehicle t, float dt)
    {
        if (!_trainSignals.TryGetValue(t, out var st)) _trainSignals[t] = st = new TrainSignals();
        _railFor = t;   // a timetabled train plans its line's legs (#76 T2)
        t.Route.Plan(SignalLook, NextRail);
        // never into the train ahead, signal or none (a track signalled only the other way, an older tile): stand FollowShort behind it
        if (TrainAhead(t) is { } gap)
            _signalLimit[t] = gap <= FollowShort ? 0f : Mathf.Sqrt(2f * TrainBrake * (gap - FollowShort));
        var (sig, dist, leg) = NextSignal(g, t);
        if (sig is null)
        {
            st.Waiting = null;
            st.Wait = 0;
            return;
        }
        if (sig.Id == st.Cleared) return;
        t.Route.Plan(dist + BlockPathMax, NextRail);
        PathFrom(g, t, sig, leg);
        if (PathFree(t))
        {
            st.Cleared = sig.Id;
            st.Reserved.Clear();
            // from its head on: the way up to this signal was the last block's, and replacing that reservation by the new block alone
            // let a train the other way clear into the stretch before the signal (two trains head-on on a station track)
            HeadToSignal(t, leg, sig, st.Reserved);
            st.Reserved.AddRange(_blockPath);
            foreach (var (e, a, b) in st.Reserved) Hold(e, a, b, t);   // the trains after it this tick see it held
            SignalsCleared++;
            if (st.Waiting is not null) MovedOn++;
            st.Waiting = null;
            st.Wait = st.Retry = 0;
            return;
        }
        // red: stand short of it
        float room = dist - StopShort;
        float red = room <= 0f ? 0f : Mathf.Sqrt(2f * TrainBrake * room);
        _signalLimit[t] = _signalLimit.TryGetValue(t, out float follow) ? Mathf.Min(follow, red) : red;
        if (dist < 1f && st.Overran != sig.Id)
        {
            st.Overran = sig.Id;   // put on the rail just before it: it stops there
            PassedAtDanger++;
        }
        if (t.Speed > 0.5f) return;
        if (!ReferenceEquals(st.Waiting, sig))
        {
            st.Waiting = sig;
            st.Wait = st.Retry = 0;
            HeldAtRed++;
        }
        st.Wait += dt;
        st.Retry += dt;
        if (st.Retry >= RerouteSeconds)
        {
            st.Retry = 0;
            // choose the way beyond the signal again: another station track may be free
            if (leg + 1 < t.Route.Legs.Count) t.Route.Legs.RemoveRange(leg + 1, t.Route.Legs.Count - leg - 1);
        }
        if (st.Wait > GiveUpSeconds && t.Stuck < 20f)
        {
            t.Stuck += 99f;
            GaveUp++;
        }
    }

    /// <summary>A train stands at least this far behind the one ahead on its way (m).</summary>
    public const float FollowShort = 30f;

    /// <summary>How far ahead on its legs, within <see cref="SignalLook"/> m, another train's units stand; null if none.</summary>
    private float? TrainAhead(Vehicle t)
    {
        var legs = t.Route.Legs;
        float before = 0f;
        for (int i = t.Route.Leg; i < legs.Count && before <= SignalLook; i++)
        {
            var (e, fwd) = legs[i];
            float start = i == t.Route.Leg ? t.Route.Arc : 0f, best = float.MaxValue;
            if (_occHead.TryGetValue(e, out int k))
                for (; k >= 0; k = _occ[k].Next)
                {
                    var o = _occ[k];
                    if (!o.Units || ReferenceEquals(o.Train, t)) continue;
                    float near = fwd ? o.From : e.Length - o.To, far = fwd ? o.To : e.Length - o.From;
                    if (far <= start) continue;   // behind the head
                    best = Mathf.Min(best, Mathf.Max(0f, near - start));
                }
            if (best < float.MaxValue) return before + best;
            before += e.Length - start;
        }
        return null;
    }

    /// <summary>The first signal facing the train on its legs within <see cref="SignalLook"/> m: the signal, how far, on which leg.</summary>
    private static (LaneGraph.RailSignalSite? Signal, float Dist, int Leg) NextSignal(LaneGraph g, Vehicle t)
    {
        var legs = t.Route.Legs;
        float before = 0f;
        for (int i = t.Route.Leg; i < legs.Count && before <= SignalLook; i++)
        {
            var (e, fwd) = legs[i];
            float start = i == t.Route.Leg ? t.Route.Arc : 0f;
            LaneGraph.RailSignalSite? best = null;
            float bestAt = float.MaxValue;
            if (g.SignalsOn.TryGetValue(e, out var on))
                foreach (var s in on)
                {
                    if (s.Forward != fwd) continue;
                    float at = s.TravelArc;
                    // a few metres' grace behind the head: a train standing just past its stop point still sees the signal
                    if (at > start - 3f && at < bestAt) (best, bestAt) = (s, at);
                }
            if (best is not null) return (best, before + bestAt - start, i);
            before += e.Length - start;
        }
        return (null, 0f, -1);
    }

    /// <summary>The train's way from <paramref name="sig"/> on its legs to the next signal facing it (or <see cref="BlockPathMax"/> m) into <see cref="_blockPath"/>.</summary>
    private void PathFrom(LaneGraph g, Vehicle t, LaneGraph.RailSignalSite sig, int leg)
    {
        _blockPath.Clear();
        var legs = t.Route.Legs;
        float run = 0f;
        for (int i = leg; i < legs.Count && run < BlockPathMax; i++)
        {
            var (e, fwd) = legs[i];
            float from = i == leg ? sig.TravelArc : 0f, to = e.Length;
            bool ends = false;
            if (g.SignalsOn.TryGetValue(e, out var on))
                foreach (var s in on)
                {
                    if (s.Forward != fwd || ReferenceEquals(s, sig)) continue;
                    float at = s.TravelArc;
                    if (at > from + 0.01f && at < to) { to = at; ends = true; }
                }
            _blockPath.Add((e, fwd ? from : e.Length - to, fwd ? to : e.Length - from));
            run += to - from;
            if (ends) break;
        }
    }

    /// <summary>The train's way from its head to <paramref name="sig"/> on leg <paramref name="leg"/>, as stretches along each edge's drawing.</summary>
    private static void HeadToSignal(Vehicle t, int leg, LaneGraph.RailSignalSite sig, List<(LaneEdge Edge, float From, float To)> into)
    {
        var legs = t.Route.Legs;
        for (int i = t.Route.Leg; i <= leg && i < legs.Count; i++)
        {
            var (e, fwd) = legs[i];
            float from = i == t.Route.Leg ? Mathf.Min(t.Route.Arc, e.Length) : 0f, to = i == leg ? sig.TravelArc : e.Length;
            if (to <= from) continue;
            into.Add((e, fwd ? from : e.Length - to, fwd ? to : e.Length - from));
        }
    }

    private bool PathFree(Vehicle t)
    {
        foreach (var (e, a, b) in _blockPath)
            if (HeldBy(e, a, b, t)) return false;
        return true;
    }

    /// <summary>
    /// Pairs of trains standing in one block now (the probe's measure, #2063 phase 6): two trains' units on one rail edge some block
    /// covers, with no signal on it between them. Trains on neighbouring edges are not compared.
    /// </summary>
    public int TrainsSharingABlock()
    {
        if (_rails is not { } g) return 0;
        int pairs = 0;
        foreach (var (e, head) in _occHead)
            for (int i = head; i >= 0; i = _occ[i].Next)
            {
                var a = _occ[i];
                if (!a.Units) continue;
                for (int j = a.Next; j >= 0; j = _occ[j].Next)
                {
                    var b = _occ[j];
                    if (!b.Units || ReferenceEquals(a.Train, b.Train)) continue;
                    if (!g.SignalledEdges.Contains(e)) continue;   // no signals here (an older tile): no blocks to share
                    float lo = Mathf.Min(a.To, b.To), hi = Mathf.Max(a.From, b.From);
                    bool between = false;
                    if (g.SignalsOn.TryGetValue(e, out var on))
                        foreach (var s in on)
                            if (s.Arc >= Mathf.Min(lo, hi) && s.Arc <= Mathf.Max(lo, hi)) { between = true; break; }
                    if (!between)
                    {
                        pairs++;
                        SharedAt = e.Sample((lo + hi) * 0.5f).Pos;
                        SharedWhy = FormattableString.Invariant(
                            $"edge {e.Length:F0} m running {e.Running}, {SharedTrain(a.Train, e)}; {SharedTrain(b.Train, e)}");
                    }
                }
            }
        return pairs;
    }

    /// <summary>
    /// The way on for an AI train (#2063 phase 6, plan 6): the legal moves (<see cref="LaneGraph.LegalMoves"/>); at a facing switch it
    /// keeps to a running line run its way (a track whose direction of running is the train's), and takes a station track (no
    /// direction: a platform track, a loop) half the time; a line run the other way only when nothing else leads on. A station track
    /// counts only if it leads on to a line run the train's way (<see cref="KeepsLeft"/>), where any option does: chosen switch by
    /// switch, a train took Lausanne's platform tracks whose only way out joins the other direction's line. Tiles without running
    /// directions keep the even choice.
    /// </summary>
    private (LaneEdge, bool)? NextTrainTrack(LaneGraph graph, (LaneEdge Edge, bool Forward) leg)
    {
        int arriving = graph.LegalMoves(leg, _nextOptions);
        if (arriving >= 0) SwitchMoves++;
        else if (arriving == -1) SwitchUnmatched++;
        int n = _nextOptions.Count;
        if (n <= 1) return n == 0 ? null : _nextOptions[0];
        // the ways that keep to the train's own line: those shown to (1) if any, else those the look could not settle (0); the
        // rest are dropped (#2191: a look out of reach counted as keeping, and in Lausanne's throat it ran out on most choices)
        int best = -1;
        _optionKeeps.Clear();
        foreach (var o in _nextOptions)
        {
            int keeps = KeepsLeft(graph, o);
            _optionKeeps.Add(keeps);
            best = Math.Max(best, keeps);
        }
        if (best >= 0)
        {
            for (int i = n - 1; i >= 0; i--)
                if (_optionKeeps[i] < best) _nextOptions.RemoveAt(i);
            n = _nextOptions.Count;
            if (n == 1) return _nextOptions[0];
        }
        else WrongWayChoice(leg, "every way on leads onto a line run the other way");
        int right = 0, free = 0;
        foreach (var (e, fwd) in _nextOptions)
            if (e.Running == 0) free++;
            else if (e.Running > 0 == fwd) right++;
        // the class to choose from: a station track half the time where both lead on, else the right way, else whatever does
        int pick = free > 0 && (right == 0 || _rng.Next(2) == 0) ? 0 : right > 0 ? 1 : 2;
        int count = pick == 0 ? free : pick == 1 ? right : n - free - right;
        int k = _rng.Next(count);
        foreach (var o in _nextOptions)
        {
            int cls = o.Edge.Running == 0 ? 0 : o.Edge.Running > 0 == o.Forward ? 1 : 2;
            if (cls == pick && k-- == 0) return o;
        }
        return _nextOptions[0];
    }

    private readonly List<int> _optionKeeps = new();

    /// <summary>
    /// Whether a train taking <paramref name="option"/> keeps to its own line (<see cref="LaneGraph.KeepsToLine"/>): 1 yes, 0 not
    /// known within the look (counted in <see cref="KeepLeftGaveUp"/>), -1 every way on runs into a line run the other way.
    /// </summary>
    private int KeepsLeft(LaneGraph graph, (LaneEdge Edge, bool Forward) option)
    {
        int keeps = graph.KeepsToLine(option, out _);
        if (keeps == 0) KeepLeftGaveUp++;
        return keeps;
    }

    /// <summary>#2191 diagnosis: <see cref="KeepsLeft"/> looks that ran out of reach and said yes; choices left only the wrong line.</summary>
    public int KeepLeftGaveUp { get; private set; }
    public int WrongWayChoices { get; private set; }
    /// <summary>The first few wrong-line choices, where and why (the probe prints them).</summary>
    public readonly List<string> TrainChoiceLog = new();

    private void WrongWayChoice((LaneEdge Edge, bool Forward) leg, string why)
    {
        WrongWayChoices++;
        if (TrainChoiceLog.Count >= 20) return;
        var end = leg.Forward ? leg.Edge.Points[^1] : leg.Edge.Points[0];
        var (e, n) = _origin.ToLv95(end);
        TrainChoiceLog.Add(FormattableString.Invariant(
            $"{e:F0},{n:F0} after an edge {leg.Edge.Length:F0} m running {leg.Edge.Running} {(leg.Forward ? "along" : "against")}: {why}"));
    }

    /// <summary>
    /// #2191 diagnosis: how the train whose head is at <paramref name="head"/> got there: its legs still held (oldest first), each
    /// edge's length, direction of running and whether the train runs it along or against its drawing.
    /// </summary>
    public string TrainWhy(Vector3 head)
    {
        foreach (var t in _trains)
        {
            if (t.Head.DistanceSquaredTo(head) > 0.01f) continue;
            var parts = new List<string>();
            for (int i = 0; i < t.Route.Legs.Count && i <= t.Route.Leg + 1; i++)
            {
                var (e, f) = t.Route.Legs[i];
                parts.Add(FormattableString.Invariant(
                    $"{(i == t.Route.Leg ? "*" : "")}{e.Length:F0}m r{e.Running}{(f ? "+" : "-")}{((e.Flags & UnitSport.Terrain.Format.RoadFlags.DoubleTrack) != 0 ? "D" : "")}"));
            }
            return FormattableString.Invariant(
                $"train {System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t) % 10000} came {t.Came} at {t.Speed * 3.6f:F0} km/h, arc {t.Route.Arc:F0}, legs {string.Join(" ", parts)}");
        }
        return "train ?";
    }

    /// <summary>A spawned train's head stands this far short of its signal (m).</summary>
    public const float SpawnShort = 60f;

    /// <summary>
    /// A train on signalled rails (#2063 phase 6): <see cref="SpawnShort"/> m before a signal in the spawn band facing it, on an edge
    /// nobody holds, so it enters the block as every train does; failing that a spot off the signalled track. False (the caller's
    /// spot anywhere) where the rails carry no signals.
    /// </summary>
    private bool SpawnTrainBySignal(Vector3 focus)
    {
        var g = _rails;
        if (g is not { RailSignals.Count: > 0 }) return false;
        for (int k = 0; k < 6; k++)
        {
            var s = g.RailSignals[_rng.Next(g.RailSignals.Count)];
            if (s.Edge is not { } e) continue;
            if (e.Running != 0 && e.Running > 0 != s.Forward) continue;   // a running line's signal for wrong-line trains: none start there
            float d = new Vector2(s.At.X - focus.X, s.At.Z - focus.Z).Length();
            if (d < TrainSpawnMin || d > TrainSpawnMax) continue;
            float at = s.TravelArc - SpawnShort;
            if (at < 5f) continue;
            if (HeldBy(e, 0f, e.Length, null)) { SpawnsRefused++; continue; }
            if (SpawnTrainOn(e, s.Forward ? at : e.Length - at, s.Forward)) _trains[^1].Came = "signal";
            return true;
        }
        if (g.RandomSpot(_rng, focus, TrainSpawnMin, TrainSpawnMax, _ => 1f) is var (edge, arc) && !g.SignalledEdges.Contains(edge))
            if (SpawnTrainOn(edge, arc)) _trains[^1].Came = "unsignalled";
        return true;
    }

    /// <summary>Where the probe last found two trains in one block (world space), and how each runs there.</summary>
    public Vector3 SharedAt { get; private set; }
    public string SharedWhy { get; private set; } = "";

    private string SharedTrain(Vehicle t, LaneEdge e)
    {
        bool? along = null;
        foreach (var (le, fwd) in t.Route.Legs) if (ReferenceEquals(le, e)) along = fwd;
        var st = _trainSignals.GetValueOrDefault(t);
        return FormattableString.Invariant(
            $"train {t.Id} {(along is null ? "?" : along.Value ? "along" : "against")} at {t.Speed * 3.6f:F0} km/h, cleared {(st?.Cleared ?? 0) % 100000}, waiting {(st?.Waiting is null ? "no" : "yes")}");
    }

    /// <summary>Whether a train may be put on <paramref name="edge"/>: nobody holds any of it (#2063 phase 6).</summary>
    private bool TrainSpawnClear(LaneEdge edge)
    {
        if (_rails is not { RailSignals.Count: > 0 }) return true;
        if (!HeldBy(edge, 0f, edge.Length, null)) return true;
        SpawnsRefused++;
        return false;
    }
}

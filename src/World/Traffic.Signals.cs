using Godot;

namespace UnitSport.World;

/// <summary>
/// The AI trains obey the rail signals (#2063 phase 6, <c>docs/plans/rail-network.md</c> 6): a train comes to a signal facing it
/// and may pass only once the track beyond is clear, its own route from the signal to the next signal of its direction (the
/// block as it will run it). Clear: it reserves that route (counted occupied for every other train) until it is cleared past the
/// next signal. Not clear: it brakes to stand <see cref="StopShort"/> m before the signal, and every <see cref="RerouteSeconds"/> s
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
        t.Route.Plan(SignalLook, NextRail);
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
            st.Reserved.AddRange(_blockPath);
            foreach (var (e, a, b) in _blockPath) Hold(e, a, b, t);   // the trains after it this tick see it held
            SignalsCleared++;
            if (st.Waiting is not null) MovedOn++;
            st.Waiting = null;
            st.Wait = st.Retry = 0;
            return;
        }
        // red: stand short of it
        float room = dist - StopShort;
        _signalLimit[t] = room <= 0f ? 0f : Mathf.Sqrt(2f * TrainBrake * room);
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

    private bool PathFree(Vehicle t)
    {
        foreach (var (e, a, b) in _blockPath)
            if (HeldBy(e, a, b, t)) return false;
        return true;
    }

    /// <summary>
    /// Pairs of trains standing in one block now (the probe's measure, #2063 phase 6): two trains' units on one rail edge with no
    /// signal on it between them. Trains on neighbouring edges are not compared.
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
                    float lo = Mathf.Min(a.To, b.To), hi = Mathf.Max(a.From, b.From);
                    bool between = false;
                    if (g.SignalsOn.TryGetValue(e, out var on))
                        foreach (var s in on)
                            if (s.Arc >= Mathf.Min(lo, hi) && s.Arc <= Mathf.Max(lo, hi)) { between = true; break; }
                    if (!between) pairs++;
                }
            }
        return pairs;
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

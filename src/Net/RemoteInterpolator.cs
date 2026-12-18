using System;
using Godot;
using UnitSport.Core;

namespace UnitSport.Net;

/// <summary>
/// Where to draw another player this frame, from the states their client sent.
///
/// <para>
/// Snapping a remote body to each update is what made a car at 150 km/h hop 0.7-2 m per packet
/// and freeze-then-jump whenever one was late. This keeps the last second of timestamped states
/// (the sender's own clock, so arrival jitter does not bend the timeline) and renders a little
/// behind the newest one, where there is always a state on either side to interpolate between.
/// Position is Hermite-interpolated with the sent velocities, so a car follows the curve it
/// actually drove, not the chords between samples. Past the newest state it extrapolates on
/// velocity for a short while; when the truth arrives the gap is eased away instead of snapped.
/// </para>
///
/// <para>
/// States are <see cref="GlobalPos"/>, never world space (#185): every peer has its own origin
/// and this one's moves while the states sit in the ring, so they are mapped to world space only
/// on the way out. The arithmetic is on offsets between neighbouring states, which stay small and
/// precise however far from anything the player is. Velocities are in the local east-up-south at each state and
/// headings from true north there, as the wire has them (#1503), which is what <see cref="GlobalPos"/>'s own maths
/// are in (#1502), so a <see cref="Sample"/>'s heading is turned into the caller's world by its frame at the drawn
/// place (<see cref="OriginFrame.WorldYaw(GlobalPos, float)"/>).
/// </para>
/// </summary>
public sealed class RemoteInterpolator
{
    private struct State { public double T; public GlobalPos P; public Vector3 V; public float Yaw; }

    private const int Capacity = 32;
    private readonly State[] _buf = new State[Capacity];
    private int _count, _head;   // _head = index of the newest

    /// <summary>Longest a body is carried on its last velocity when states stop arriving.</summary>
    public const float MaxExtrapolation = 0.25f;

    /// <summary>This body's own limit (<see cref="MaxExtrapolation"/> unless set): a race NPC's is longer (#159).</summary>
    public float MaxAhead = MaxExtrapolation;

    /// <summary>A jump beyond this is a teleport: snap, do not ease.</summary>
    public const float TeleportMetres = 25f;

    /// <summary>Faster than this (an orbit, #1430 H5: 7.7 km/s, 256 m between two states at 30 Hz) the teleport distance grows with the speed, m/s.</summary>
    public const float FastSpeed = 340f;

    /// <summary>
    /// How far a state may be from the one before it without being a teleport: <see cref="TeleportMetres"/>,
    /// plus twice the way it flew in the gap for a body faster than <see cref="FastSpeed"/> (nothing on the
    /// ground or in an airliner goes that fast, so they keep the fixed 25 m).
    /// </summary>
    /// <summary>
    /// What eases rather than snaps for this body now: <see cref="TeleportAfter"/> its newest state over one
    /// interval, or over <see cref="FastAhead"/> for a fast one (a sender's hitch at 7.7 km/s is hundreds of metres).
    /// </summary>
    private double Snap => _count > 0 ? TeleportAfter(_buf[_head].V, Math.Max(_interval, FastAhead)) : TeleportMetres;

    /// <summary>
    /// How long a body faster than <see cref="FastSpeed"/> is carried on its last velocity, s: an orbit is a coast,
    /// 4 m off its curve after a second, and at 0.25 s a hitch of the sender froze it and then jumped it 800 m.
    /// </summary>
    public const float FastAhead = 1f;

    public static double TeleportAfter(Vector3 velocity, double gap)
    {
        float speed = velocity.Length();
        return speed > FastSpeed ? TeleportMetres + 2 * speed * Math.Min(gap, 1.0) : TeleportMetres;
    }

    private double _offset = double.NaN;   // local clock − sender clock, as low as it has been seen
    private double _interval = 1.0 / 30.0;
    private Vector3 _error;                 // rendered − true, eased to zero after a correction
    private float _yawError;
    private GlobalPos _lastOut;
    private float _lastYaw;
    private bool _hasOut;

    /// <summary>How far behind the newest state it renders: enough to always have one ahead.</summary>
    public double Delay => Math.Clamp(1.6 * _interval + 0.02, 0.06, 0.4);

    /// <summary>
    /// How far behind the sender's present it renders now: <see cref="Delay"/>, but none for a body faster than
    /// <see cref="FastSpeed"/> (#1869). An orbit is a coast, carried on its last velocity 4 m off its curve after a second,
    /// so it is drawn where its sender is, not 60-400 ms behind: that was 0.5-3.8 km at 7.7 km/s, two saucers flying
    /// 16 m apart each saw the other kilometres back. A slower body keeps the delay: one state always ahead is what
    /// draws a car's curve, and 70 ms behind at 150 km/h is 3 m.
    /// </summary>
    private double Behind => _count > 0 && _buf[_head].V.LengthSquared() > FastSpeed * FastSpeed ? 0 : Delay;

    public bool HasData => _count > 0;

    /// <summary>The newest state's place, sender time and speed; null with none.</summary>
    public (GlobalPos P, double T, float Speed)? Newest => _count > 0 ? (_buf[_head].P, _buf[_head].T, _buf[_head].V.Length()) : null;


    /// <summary>Clears since start, for a probe's log (#1869).</summary>
    public int Clears { get; private set; }

    /// <summary>A probe's one-line view of the stream (#1869): states held, send interval, delay, newest speed, clears.</summary>
    public string Describe(double localTime) => _count == 0 ? "no states" : System.FormattableString.Invariant(
        $"{_count} states, interval {_interval * 1000:F0} ms, behind {Behind * 1000:F0} ms, newest {(localTime - _offset - _buf[_head].T) * 1000:F0} ms old, v {_buf[_head].V.Length():F0} m/s, {Clears} clears{(_before > 0 ? $", a teleport drawn in {(_cutT - (localTime - _lag)) * 1000:F0} ms" : "")}");

    /// <summary>Records a state the owner sent, stamped with the owner's clock: its velocity in the local east-up-south there and its yaw from true north (the wire's).</summary>
    public void Push(double senderTime, double localTime, GlobalPos position, Vector3 velocity, float yaw)
    {
        // another body's frame (#1852): nothing to ease from, the body is snapped there once (it happens far from anyone)
        if (_count > 0 && _buf[_head].P.Body != position.Body) { Clear(); _pending = false; _rebase = false; }
        else if (_hasOut && _lastOut.Body != position.Body) { _hasOut = false; _pending = false; _rebase = false; }
        if (_count > 0)
        {
            ref var newest = ref _buf[_head];
            if (senderTime <= newest.T) return;            // duplicate or out of order: unreliable channel
            double gap = senderTime - newest.T;
            if (gap < 1.0) _interval += (gap - _interval) * 0.1;
            if (position.DistanceTo(newest.P) > TeleportAfter(newest.V, gap))
            {
                // through a door (Door): drawn when its time comes; any other teleport starts over at once, clock and all
                if (_doorTurn != null) Cut(senderTime);
                else Clear();
            }
            _doorTurn = null;   // said for this state only
        }
        // The lowest (local − sender) seen is the path with no queueing on it; letting it creep up
        // slowly follows a clock that drifts, or a route that got permanently slower.
        double offset = localTime - senderTime;
        _offset = double.IsNaN(_offset) ? offset : Math.Min(offset, _offset + 0.0002);

        _head = (_head + 1) % Capacity;
        _buf[_head] = new State { T = senderTime, P = position, V = velocity, Yaw = yaw };
        if (_count < Capacity) _count++;
        else if (_before > 0 && --_before == 0) _cutT = double.NaN;   // the oldest written over was from before the cut
    }

    /// <summary>
    /// A walk through a street door at the sender's <paramref name="senderTime"/> (#2342: the interior lies far from the street, so
    /// it reads as a teleport): drawn when the render clock reaches it, as every other state is, the states before it kept until then.
    /// Cleared at once, the body jumped to the newest state the moment it arrived, a whole render delay ahead of where it was drawn
    /// (0.1-0.8 m on a walker, more after a stall, while the two sides of a door are one place). Only through a door (<see cref="Door"/>):
    /// any other teleport keeps the snap and the clock starting over.
    /// </summary>
    private void Cut(double senderTime)
    {
        Clears++;
        // a second one before the first is drawn: the first is let go (it is under a render delay old)
        if (_before > 0) { _count -= _before; _before = 0; }
        _before = _count;
        _cutT = senderTime;
        (_cutTurn, _doorTurn) = (_doorTurn, null);
    }

    /// <summary>States from before the pending cut, the oldest of the ring (0: none pending).</summary>
    private int _before;
    // through a door (Door): the turn of its map, which carries what is still being eased over to the other side
    private Basis? _doorTurn, _cutTurn;

    /// <summary>
    /// The next teleport is a walk through a door whose map turns by <paramref name="turn"/> (#2342, <c>FootPlayer.BridgeDoor</c>, which has given the
    /// state beyond it on this side too): the correction still being eased goes on over there, turned with it, instead of ending in a jump.
    /// </summary>
    public void Door(Basis turn) => _doorTurn = turn;
    private double _cutT = double.NaN;

    public void Clear()
    {
        Clears++;
        _before = 0;
        _cutT = double.NaN;
        _cutTurn = _doorTurn = null;
        _count = 0;
        _hasOut = false;
        _lag = double.NaN;
        _error = Vector3.Zero;
        _yawError = 0;
    }

    /// <summary>
    /// Another peer sends this body from now on (a race NPC handed to another client, #50): its
    /// clock has nothing to do with the last one, so the states and the clock estimate start
    /// over. The picture does not: the first new sample eases from where it was drawn.
    /// </summary>
    public void NewSender()
    {
        _count = 0;
        _before = 0;
        _cutT = double.NaN;
        _offset = double.NaN;
        _lag = double.NaN;
        _rebase = _hasOut;
    }

    private bool _rebase;
    private double _drawnAt = double.NaN;

    /// <summary>The position and yaw (from true north there) to draw at <paramref name="localTime"/>.</summary>
    public (GlobalPos Position, float Yaw) Sample(double localTime, float dt)
    {
        if (_count == 0) return (_lastOut, _lastYaw);
        // the time since this body was last drawn, on the clock it is drawn on: the caller's frame delta is not it when the frame
        // stood before the draw (Godot's stops at 8 physics steps, 133 ms, and a stall in the middle of a frame falls in the next
        // one's delta): a correction eased over a 133 ms delta 33 ms after the last draw showed 80 % of itself at once (#2342)
        if (!double.IsNaN(_drawnAt)) dt = (float)Math.Max(localTime - _drawnAt, 0);
        _drawnAt = localTime;
        double t = RenderTime(localTime, dt);
        if (_before > 0 && t >= _cutT)
        {
            // the render clock has reached the teleport: from here on the body is where it went, with nothing to ease (through a
            // door, the same easing on the other side)
            _count -= _before;
            _before = 0;
            _cutT = double.NaN;
            if (_cutTurn is { } turn) _error = turn * _error;
            else (_error, _yawError) = (Vector3.Zero, 0);
            _cutTurn = null;
        }
        var (p, yaw) = Raw(t);
        if (_rebase && _lastOut.DistanceTo(p) < Snap)
        {
            _error = _lastOut - p;
            _yawError = Mathf.AngleDifference(yaw, _lastYaw);
        }
        _rebase = false;
        _hasOut = true;
        // the correction a late or surprising state caused (Begin/EndCorrection) bleeds away
        // over ~100 ms instead of showing as a jump
        float k = Mathf.Exp(-12f * Mathf.Max(dt, 0f));
        _error *= k;
        _yawError *= k;

        var outP = p + _error;
        float outYaw = yaw + _yawError;
        _lastOut = outP;
        _lastYaw = outYaw;
        return (outP, outYaw);
    }

    /// <summary>Called when a new state arrives, before it is pushed: keeps the picture continuous.</summary>
    public void BeginCorrection(double localTime)
    {
        if (!_hasOut || _count == 0) return;
        double t = localTime - _lag;
        var (before, yawBefore) = Raw(t);
        _pendingT = t;
        _pendingP = before;
        _pendingYaw = yawBefore;
        _pending = true;
    }

    /// <summary>After the push: whatever the new state changed about "now" becomes easing error.</summary>
    public void EndCorrection()
    {
        if (!_pending) return;
        _pending = false;
        var (after, yawAfter) = Raw(_pendingT);
        var jump = _pendingP - after;
        if (jump.Length() < Snap)
        {
            _error += jump;
            _yawError += Mathf.AngleDifference(yawAfter, _pendingYaw);
        }
    }

    private bool _pending;
    private double _pendingT;
    private GlobalPos _pendingP;
    private float _pendingYaw;

    private double _lag = double.NaN;   // local − render time actually used, eased

    /// <summary>
    /// The render clock never jumps: when the clock estimate or the delay changes, playback runs
    /// at most 5% fast or slow until it has caught up. A jump in render time is a jump on screen.
    /// </summary>
    private double RenderTime(double localTime, float dt)
    {
        double want = _offset + Behind;
        if (double.IsNaN(_lag) || Math.Abs(want - _lag) > 0.5) _lag = want;
        else _lag += Math.Clamp(want - _lag, -0.05 * dt, 0.05 * dt);
        return localTime - _lag;
    }

    /// <summary>Where the body is at render time <paramref name="t"/>: before a pending cut, from the states before it only.</summary>
    private (GlobalPos, float) Raw(double t) =>
        _before > 0 && t < _cutT ? Raw(t, (_head - (_count - _before) + Capacity) % Capacity, _before) : Raw(t, _head, _count - _before);

    private (GlobalPos, float) Raw(double t, int head, int count)
    {
        ref var newest = ref _buf[head];
        if (t >= newest.T)
        {
            if (newest.V.LengthSquared() > FastSpeed * FastSpeed)
                return (newest.P + newest.V * (float)Math.Min(t - newest.T, Math.Max(MaxAhead, FastAhead)), newest.Yaw);
            float ahead = (float)Math.Min(t - newest.T, MaxAhead);
            // a long carry (a race NPC waiting for its handoff) eases off like a lift, to half its speed by the
            // end of it, instead of rolling on flat out and then stopping dead (#159)
            if (MaxAhead > MaxExtrapolation) ahead -= ahead * ahead / (4f * MaxAhead);
            return (newest.P + newest.V * ahead, newest.Yaw);
        }
        // walk back to the pair straddling t
        int i = head;
        for (int n = 1; n < count; n++)
        {
            int prev = (i - 1 + Capacity) % Capacity;
            ref var a = ref _buf[prev];
            ref var b = ref _buf[i];
            if (a.T <= t)
            {
                float span = (float)(b.T - a.T);
                float u = span > 1e-6f ? (float)((t - a.T) / span) : 1f;
                return (a.P + Hermite(b.P - a.P, a.V * span, b.V * span, u), Mathf.LerpAngle(a.Yaw, b.Yaw, u));
            }
            i = prev;
        }
        ref var oldest = ref _buf[i];
        return (oldest.P, oldest.Yaw);
    }

    /// <summary>The cubic Hermite from p0 to p0 + <paramref name="span"/>, as an offset from p0 (its weights sum to one).</summary>
    private static Vector3 Hermite(Vector3 span, Vector3 m0, Vector3 m1, float u)
    {
        float u2 = u * u, u3 = u2 * u;
        return span * (-2 * u3 + 3 * u2) + m0 * (u3 - 2 * u2 + u) + m1 * (u3 - u2);
    }

    /// <summary>
    /// Self-check (<c>--interestcheck</c>): a car at 150 and 300 km/h sent at 30 Hz with 60 ms of
    /// arrival jitter and 5% (then 20%) loss must be drawn with no step over 1.5 × v·dt at 60 fps
    /// and no freeze. It drives at LV95 E 3,600 km (#185), where a float would quantise the position
    /// to 25 cm, more than half a frame's step at 150 km/h. Then a wingsuit or the cargo plane at 80 m/s whose sender hitches, a third of a
    /// second of states lost at once now and then (#207): no snap, the catch-up eased (no step over 3.5 × v·dt).
    /// </summary>
    public static bool SelfCheck() => Run(42f, 0.05) & Run(83f, 0.05) & Run(42f, 0.2) & Run(80f, 0.03, 10, 3.5);

    private static bool Run(float v, double loss, int burst = 1, double maxRatio = 1.5)
    {
        int dropping = 0;
        var rng = new Random(7);
        var ip = new RemoteInterpolator();
        double send = 0, sendDt = 1.0 / 30.0, frameDt = 1.0 / 60.0;
        var inFlight = new System.Collections.Generic.List<(double Arrive, double T)>();
        double worstRatio = 0; int freezes = 0; GlobalPos? prev = null;
        var start = GlobalPos.FromLv95(3_600_000, 1_200_000, 600);
        for (double now = 0; now < 10; now += frameDt)
        {
            while (send <= now)
            {
                if (dropping == 0 && rng.NextDouble() < loss) dropping = burst;
                if (dropping > 0) dropping--;
                else inFlight.Add((send + 0.05 + rng.NextDouble() * 0.06, send));
                send += sendDt;
            }
            inFlight.Sort((x, y) => x.Arrive.CompareTo(y.Arrive));
            while (inFlight.Count > 0 && inFlight[0].Arrive <= now)
            {
                double t = inFlight[0].T;
                inFlight.RemoveAt(0);
                ip.BeginCorrection(now);
                ip.Push(t, now, start.Moved(v * t, 0), new Vector3(v, 0, 0), 0f);
                ip.EndCorrection();
            }
            if (!ip.HasData) continue;
            var (p, _) = ip.Sample(now, (float)frameDt);
            if (prev is { } q && now > 1)
            {
                float step = (float)p.DistanceTo(q);
                worstRatio = Math.Max(worstRatio, step / (v * frameDt));
                if (step < 0.05f * v * frameDt) freezes++;
            }
            prev = p;
        }
        bool ok = worstRatio < maxRatio && (freezes == 0 || burst > 1);
        string lost = burst > 1 ? $"{loss:P0} chance of losing {burst} states at once" : $"{loss:P0} loss";
        GD.Print($"[interp] {(ok ? "ok  " : "FAIL")} {v:F0} m/s, 30 Hz, jitter 60 ms, {lost}: worst step {worstRatio:F2}x v·dt, {freezes} freeze frames");
        return ok;
    }
}

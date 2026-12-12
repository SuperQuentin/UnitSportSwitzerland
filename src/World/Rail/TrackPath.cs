using Godot;

namespace UnitSport.World.Rail;

/// <summary>Which way a driven train takes the next facing switch ahead (#71): its straight route, or the branch on that side.</summary>
public enum RouteChoice : byte { Straight, Left, Right }

/// <summary>
/// A driven train's own route over an <see cref="ITrackNetwork"/> (#71): its legs in order, the head's place on them, grown ahead
/// through the switches as the driver set them and behind as it backs, trimmed beyond what the train and its look ahead need.
/// Moves both ways: <see cref="Advance"/> with a negative distance backs the head. Pure (no nodes), so tier 0 drives it.
/// </summary>
public sealed class TrackPath
{
    private readonly ITrackNetwork _net;
    private readonly List<TrackMove> _moves = new();

    /// <summary>The legs, rearmost first; the head is on <see cref="Leg"/>, <see cref="Arc"/> metres into it as it runs.</summary>
    public readonly List<TrackLeg> Legs = new();
    public int Leg { get; private set; }
    public float Arc { get; private set; }

    /// <summary>The next facing switch's setting; taken by the first switch planned past the head, then back to straight.</summary>
    public RouteChoice Choice { get; private set; }

    /// <summary>The switch each leg was entered through, parallel to <see cref="Legs"/> (role Plain and 0 where none).</summary>
    private readonly List<(SwitchRole Role, long Switch, float DivergingKmh)> _via = new();

    public TrackPath(ITrackNetwork net, TrackSpot at)
    {
        _net = net;
        Legs.Add(at.Leg);
        _via.Add((SwitchRole.Plain, 0, 0f));
        Arc = Mathf.Clamp(at.S, 0f, at.Leg.Piece.Length);
    }

    public ITrackPiece Piece => Legs[Leg].Piece;
    public bool Forward => Legs[Leg].Forward;

    /// <summary>
    /// The point and the direction of travel <paramref name="back"/> metres behind the head (negative: ahead), and the leg it lies
    /// on; clamped to the legs known (call <see cref="Ensure"/> first for a train's length behind and its look ahead).
    /// </summary>
    public (Vector3 Pos, Vector3 Dir, int Leg) At(float back)
    {
        int i = Leg;
        float s = Arc - back;
        while (s < 0 && i > 0) { i--; s += Legs[i].Piece.Length; }
        while (s > Legs[i].Piece.Length && i < Legs.Count - 1) { s -= Legs[i].Piece.Length; i++; }
        var (p, d) = Sample(Legs[i], Mathf.Clamp(s, 0f, Legs[i].Piece.Length));
        return (p, d, i);
    }

    /// <summary>A leg sampled <paramref name="s"/> metres from its start as it runs: the point and the direction of travel.</summary>
    public static (Vector3 Pos, Vector3 Dir) Sample(TrackLeg leg, float s)
    {
        float len = leg.Piece.Length;
        var (p, t) = leg.Piece.Sample(leg.Forward ? s : len - s);
        return (p, leg.Forward ? t : -t);
    }

    /// <summary>
    /// Moves the head <paramref name="distance"/> metres on (negative: back). Returns the distance actually moved: short of it at
    /// the end of the loaded track or a buffer stop, where the head stops.
    /// </summary>
    public float Advance(float distance)
    {
        float moved = 0f;
        Arc += distance;
        while (Arc > Legs[Leg].Piece.Length)
        {
            if (Leg + 1 >= Legs.Count && !GrowAhead())
            {
                float over = Arc - Legs[Leg].Piece.Length;
                Arc = Legs[Leg].Piece.Length;
                return distance - over;
            }
            Arc -= Legs[Leg].Piece.Length;
            Leg++;
        }
        while (Arc < 0f)
        {
            if (Leg == 0 && !GrowBehind())
            {
                float under = -Arc;
                Arc = 0f;
                return distance + under;
            }
            Leg--;
            Arc += Legs[Leg].Piece.Length;
        }
        moved = distance;
        return moved;
    }

    /// <summary>Knows the track <paramref name="ahead"/> metres before the head and <paramref name="behind"/> metres after it (as far as it goes).</summary>
    public void Ensure(float ahead, float behind)
    {
        float left = Legs[Leg].Piece.Length - Arc;
        for (int i = Leg + 1; i < Legs.Count; i++) left += Legs[i].Piece.Length;
        while (left < ahead && GrowAhead()) left += Legs[^1].Piece.Length;
        float back = Arc;
        for (int i = 0; i < Leg; i++) back += Legs[i].Piece.Length;
        while (back < behind && GrowBehind()) back += Legs[0].Piece.Length;
    }

    /// <summary>Drops legs wholly more than <paramref name="ahead"/> metres before or <paramref name="behind"/> after the head.</summary>
    public void Trim(float ahead, float behind)
    {
        float back = Arc;
        int keep = Leg;
        while (keep > 0 && back < behind) { keep--; back += Legs[keep].Piece.Length; }
        if (keep > 0) { Legs.RemoveRange(0, keep); _via.RemoveRange(0, keep); Leg -= keep; }
        float left = Legs[Leg].Piece.Length - Arc;
        int last = Leg;
        while (last + 1 < Legs.Count && left < ahead) { last++; left += Legs[last].Piece.Length; }
        if (last + 1 < Legs.Count) { Legs.RemoveRange(last + 1, Legs.Count - last - 1); _via.RemoveRange(last + 1, _via.Count - last - 1); }
    }

    /// <summary>
    /// Sets the next facing switch: the legs planned past the head's leg are dropped and planned again with it. The cars are all
    /// behind the head, so nothing under the train changes.
    /// </summary>
    public void SetChoice(RouteChoice choice)
    {
        if (choice == Choice) return;
        Choice = choice;
        if (Leg + 1 < Legs.Count) { Legs.RemoveRange(Leg + 1, Legs.Count - Leg - 1); _via.RemoveRange(Leg + 1, _via.Count - Leg - 1); }
    }

    /// <summary>
    /// A timetabled service's route (#76 T3): given the leg the path ends on and the moves off it, the move to take (its index),
    /// or -1 where the driver's <see cref="Choice"/> decides. Set or cleared through <see cref="SetFollow"/>.
    /// </summary>
    public Func<TrackLeg, List<TrackMove>, int>? Follow { get; private set; }

    /// <summary>Follows a service's route from the next leg on (the legs planned past the head's leg are planned again).</summary>
    public void SetFollow(Func<TrackLeg, List<TrackMove>, int>? follow)
    {
        Follow = follow;
        if (Leg + 1 < Legs.Count) { Legs.RemoveRange(Leg + 1, Legs.Count - Leg - 1); _via.RemoveRange(Leg + 1, _via.Count - Leg - 1); }
    }

    /// <summary>
    /// The facing switches ahead of the head within <paramref name="within"/> metres, on the legs planned: how far, which, and the
    /// route set (straight or diverging), with its diverging speed.
    /// </summary>
    public IEnumerable<(float Distance, long Switch, SwitchRole Role, float DivergingKmh)> SwitchesAhead(float within)
    {
        float d = Legs[Leg].Piece.Length - Arc;
        for (int i = Leg + 1; i < Legs.Count && d <= within; i++)
        {
            var (role, sw, kmh) = _via[i];
            if (role != SwitchRole.Plain) yield return (d, sw, role, kmh);
            d += Legs[i].Piece.Length;
        }
    }

    /// <summary>
    /// The line's limit the train must hold now (m/s), looking <paramref name="look"/> metres ahead: the least over the planned
    /// track of how fast it may still go to brake to each limit at <paramref name="decel"/> m/s², the train's length behind the head
    /// kept to the limits it is still on (<paramref name="length"/>). A diverging route counts its switch's speed over the
    /// train's length. <paramref name="fallback"/> where a piece knows no limit.
    /// </summary>
    public float Limit(float look, float length, float decel, Func<TrackLeg, float, float> fallback)
    {
        float best = float.MaxValue;
        // what is under the train now: from its rear to the head
        for (float b = 0f; b <= length; b += 10f)
        {
            var (_, _, i) = At(b);
            float s = Mathf.Clamp(Arc - b - Before(i), 0f, Legs[i].Piece.Length);
            best = Mathf.Min(best, LimitAt(Legs[i], s, fallback));
            if (_via[i].Role == SwitchRole.Diverging && _via[i].DivergingKmh > 0f && s < length) best = Mathf.Min(best, _via[i].DivergingKmh / 3.6f);
        }
        // ahead: the braking curve to each limit
        float d = -Arc;
        for (int i = Leg; i < Legs.Count; i++)
        {
            float len = Legs[i].Piece.Length;
            if (_via[i].Role == SwitchRole.Diverging && _via[i].DivergingKmh > 0f && i > Leg)
                best = Mathf.Min(best, Mathf.Sqrt(Sq(_via[i].DivergingKmh / 3.6f) + 2f * decel * Mathf.Max(0f, d)));
            for (float s = i == Leg ? Arc : 0f; s <= len; s += 20f)
            {
                float ahead = d + s;
                if (ahead > look) return best;
                float lim = LimitAt(Legs[i], s, fallback);
                best = Mathf.Min(best, Mathf.Sqrt(lim * lim + 2f * decel * Mathf.Max(0f, ahead)));
            }
            d += len;
        }
        return best;
    }

    /// <summary>The metres of the legs before leg <paramref name="i"/> up to the head's leg (so <c>Arc - b - Before(i)</c> is the place on leg i).</summary>
    private float Before(int i)
    {
        float sum = 0f;
        for (int k = i; k < Leg; k++) sum -= Legs[k].Piece.Length;
        return sum;
    }

    private static float LimitAt(TrackLeg leg, float s, Func<TrackLeg, float, float> fallback)
    {
        float along = leg.Forward ? s : leg.Piece.Length - s;
        float kmh = leg.Piece.LimitKmh(along);
        return kmh > 0f ? kmh / 3.6f : fallback(leg, s);
    }

    private static float Sq(float x) => x * x;

    /// <summary>
    /// The legs' ids, rearmost first, the lowest bit set where a leg runs against its piece's drawing (piece ids are even,
    /// <see cref="TrackIds.Piece"/>): what a remote peer resolves to pose the cars (#71).
    /// </summary>
    public void WriteIds(List<long> into)
    {
        into.Clear();
        foreach (var leg in Legs) into.Add(leg.Piece.Id | (leg.Forward ? 0L : 1L));
    }

    /// <summary>A route over the legs <paramref name="ids"/> name (<see cref="WriteIds"/>), resolved in <paramref name="net"/>; null if any is not loaded here.</summary>
    public static TrackPath? FromIds(ITrackNetwork net, long[] ids)
    {
        if (ids.Length == 0) return null;
        TrackPath? path = null;
        foreach (long id in ids)
        {
            if (!net.Resolve(id & ~1L, out var piece)) return null;
            var leg = new TrackLeg(piece, (id & 1L) == 0);
            if (path is null) path = new TrackPath(net, new TrackSpot(leg, 0f));
            else { path.Legs.Add(leg); path._via.Add((SwitchRole.Plain, 0, 0f)); }
        }
        return path;
    }

    /// <summary>
    /// Puts the head <paramref name="ahead"/> metres on from the point of the legs nearest <paramref name="at"/> (a remote copy's
    /// first car: the head is that car's middle plus its place in the train); false if no leg passes within <paramref name="within"/> m.
    /// </summary>
    public bool Project(Vector3 at, float ahead, float within)
    {
        float best = within * within;
        int bestLeg = -1;
        float bestS = 0f;
        for (int i = 0; i < Legs.Count; i++)
        {
            var leg = Legs[i];
            float len = leg.Piece.Length;
            for (float s = 0f; s <= len; s += 1f)
            {
                var (p, _) = Sample(leg, Mathf.Min(s, len));
                float d = new Vector2(p.X - at.X, p.Z - at.Z).LengthSquared();
                if (d < best) { best = d; bestLeg = i; bestS = s; }
            }
        }
        if (bestLeg < 0) return false;
        Leg = bestLeg;
        Arc = bestS;
        Advance(ahead);
        return true;
    }

    /// <summary>
    /// Where the head is as one number (#2135): metres from the start of the rearmost leg. With <see cref="WriteIds"/> it is the
    /// whole of a parked train's place on its track; <see cref="PlaceAt"/> puts it back.
    /// </summary>
    public float Along
    {
        get
        {
            float a = Arc;
            for (int i = 0; i < Leg; i++) a += Legs[i].Piece.Length;
            return a;
        }
    }

    /// <summary>Puts the head <paramref name="along"/> metres from the start of the rearmost leg (<see cref="Along"/>), clamped to the legs known.</summary>
    public void PlaceAt(float along)
    {
        int i = 0;
        float s = Mathf.Max(0f, along);
        while (i < Legs.Count - 1 && s > Legs[i].Piece.Length) { s -= Legs[i].Piece.Length; i++; }
        Leg = i;
        Arc = Mathf.Min(s, Legs[i].Piece.Length);
    }

    /// <summary>
    /// The same track the other way (#2135: a train driven from its far end): the legs in the other order, each run the other
    /// way, the head where the point <paramref name="back"/> metres behind this head is (the train's rear), the choice straight.
    /// The legs ahead of this head become legs behind the new one, so nothing under the train changes.
    /// </summary>
    public TrackPath Reversed(float back)
    {
        float total = 0f;
        foreach (var leg in Legs) total += leg.Piece.Length;
        float rear = Mathf.Max(0f, Along - back);
        var last = Legs[^1];
        var path = new TrackPath(_net, new TrackSpot(new TrackLeg(last.Piece, !last.Forward), 0f));
        for (int i = Legs.Count - 2; i >= 0; i--)
        {
            path.Legs.Add(new TrackLeg(Legs[i].Piece, !Legs[i].Forward));
            path._via.Add((SwitchRole.Plain, 0, 0f));
        }
        path.PlaceAt(total - rear);
        return path;
    }

    /// <summary>After the network was rebuilt: each leg's piece by its id again (a piece not loaded any more keeps its old geometry).</summary>
    public void Resolve()
    {
        for (int i = 0; i < Legs.Count; i++)
            if (_net.Resolve(Legs[i].Piece.Id, out var piece) && !ReferenceEquals(piece, Legs[i].Piece))
                Legs[i] = new TrackLeg(piece, Legs[i].Forward);
    }

    private bool GrowAhead()
    {
        _net.Next(Legs[^1], _moves);
        if (_moves.Count == 0) return false;
        int follow = Follow?.Invoke(Legs[^1], _moves) ?? -1;
        var move = follow >= 0 && follow < _moves.Count ? _moves[follow] : Pick(_moves, Legs[^1]);
        Legs.Add(move.Leg);
        _via.Add((move.Role, move.SwitchId, move.DivergingKmh));
        return true;
    }

    private bool GrowBehind()
    {
        // backing: the moves off the first leg's start, taken as the train came (the straight route where it is a switch)
        var first = Legs[0];
        _net.Next(new TrackLeg(first.Piece, !first.Forward), _moves);
        if (_moves.Count == 0) return false;
        var move = _moves[0];
        Legs.Insert(0, new TrackLeg(move.Leg.Piece, !move.Leg.Forward));
        _via.Insert(0, (SwitchRole.Plain, 0, 0f));
        // the leg that was first was entered through this switch, as the train runs
        _via[1] = (move.Role, move.SwitchId, move.DivergingKmh);
        Leg++;
        return true;
    }

    /// <summary>The move the driver set: straight unless the choice names a side and a branch lies on it (the choice is then spent).</summary>
    private TrackMove Pick(List<TrackMove> moves, TrackLeg from)
    {
        if (moves.Count == 1 || Choice == RouteChoice.Straight) return moves[0];
        var (_, dir) = Sample(from, from.Piece.Length);
        TrackMove? best = null;
        float bestSide = 0f;
        foreach (var m in moves)
        {
            var (_, d) = Sample(m.Leg, Mathf.Min(15f, m.Leg.Piece.Length));
            float side = dir.Cross(d).Y;   // + to the left
            if (Choice == RouteChoice.Left ? side > bestSide : side < bestSide) { best = m; bestSide = side; }
        }
        if (best is not { } chosen) return moves[0];
        Choice = RouteChoice.Straight;
        return chosen;
    }
}

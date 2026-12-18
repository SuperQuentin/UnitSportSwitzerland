using System;
using System.Collections.Generic;

namespace UnitSport.World.Rules;

// Plain C# (linked into the unit tests). The web sim has the same rule in tools/traffic-web/src/sim/turns.ts.

/// <summary>
/// Who goes next at a junction where drivers take turns (#2228, Ontario P5b): an all-way stop, the stop arms of a two-way
/// stop, and an uncontrolled junction under a profile whose minor four-way is "first to arrive"
/// (<c>docs/notes/world/ontario-driving-rules.md</c>).
///
/// <para>
/// The rule (HTA s. 135(2)-(3), 136(1)): a driver yields to anyone already in the junction on a crossing path; among those
/// waiting, the first to arrive (at an all-way stop: the first to stop at the line) goes first; two arriving within
/// <see cref="Tie"/> s of each other: the one on the left yields to the one on the right; neither on the other's right
/// (opposite arms): the one turning left yields (s. 141(5)). Movements that do not cross go together (opposite
/// throughs, two rights). Four arriving at once each have someone on their right: then the first of them by arrival
/// and id goes, so nobody waits for good.
/// </para>
///
/// <para>
/// One per junction. A mover registers when it arrives (<see cref="Arrive"/>), asks each tick (<see cref="MayGo"/>), says
/// when it has entered (<see cref="Enter"/>) and when it is clear (<see cref="Leave"/>). Paths cross by the caller's
/// <c>crosses(a, b)</c> (the geometry: the game's <c>ConflictPoints.Meet</c> or a shared exit). Directions are flat
/// headings into the junction, x east and y north (the game passes (X, −Z)).
/// </para>
/// </summary>
public sealed class JunctionTurns
{
    /// <summary>Two arriving this close together (s) arrived at the same time: the one on the right goes first.</summary>
    public const double Tie = 1.0;

    /// <summary>How far round (sine of the angle) another arm must lie to count as on one's right: 30° and more.</summary>
    private const double RightSine = 0.5;

    public enum Move : byte { Through, Right, Left }

    private sealed class Mover
    {
        public required int Id;
        public required int Path;
        public required double DirX, DirY;
        public required Move Move;
        public double Arrived, Seen;
        public bool Inside;
    }

    private readonly List<Mover> _movers = new();
    private readonly Func<int, int, bool> _crosses;

    /// <param name="crosses">Whether two of the junction's paths (by the caller's index) cross or meet: their movers may not be in it together.</param>
    public JunctionTurns(Func<int, int, bool> crosses) => _crosses = crosses;

    /// <summary>Movers registered (waiting or inside).</summary>
    public int Count => _movers.Count;

    /// <summary>Whether <paramref name="id"/> is registered.</summary>
    public bool Knows(int id) => Find(id) is not null;

    /// <summary>
    /// A mover arrives at <paramref name="now"/> (s): on <paramref name="path"/>, heading (<paramref name="dirX"/>,
    /// <paramref name="dirY"/>) into the junction, making <paramref name="move"/>. A second call keeps its first arrival.
    /// </summary>
    public void Arrive(int id, int path, double dirX, double dirY, Move move, double now)
    {
        if (Find(id) is { } known)
        {
            known.Path = path; known.Move = move; known.Seen = now;
            return;
        }
        double len = Math.Sqrt(dirX * dirX + dirY * dirY);
        if (len < 1e-9) (dirX, dirY, len) = (0, 1, 1);
        _movers.Add(new Mover { Id = id, Path = path, DirX = dirX / len, DirY = dirY / len, Move = move, Arrived = now, Seen = now });
    }

    /// <summary>The mover is in the junction now: the others on crossing paths wait for it to leave.</summary>
    public void Enter(int id)
    {
        if (Find(id) is { } m) m.Inside = true;
    }

    /// <summary>A mover not heard of (<see cref="Seen"/>) for this long (s) is forgotten: gone without a word (despawned, rerouted).</summary>
    public const double Stale = 3.0;

    /// <summary>The mover is still there at <paramref name="now"/> (each tick while it waits or crosses).</summary>
    public void Seen(int id, double now)
    {
        if (Find(id) is { } m) m.Seen = now;
    }

    /// <summary>Pairs inside the junction together on crossing paths (the checks: must stay 0).</summary>
    public int InsideClashes()
    {
        int n = 0;
        for (int i = 0; i < _movers.Count; i++)
            for (int j = i + 1; j < _movers.Count; j++)
                if (_movers[i].Inside && _movers[j].Inside && Crosses(_movers[i], _movers[j])) n++;
        return n;
    }

    /// <summary>Forgets the movers not seen since <see cref="Stale"/> s before <paramref name="now"/>.</summary>
    public void Forget(double now) => _movers.RemoveAll(m => now - m.Seen > Stale);

    /// <summary>The mover is clear of the junction (or gone, or turned away): forgotten.</summary>
    public void Leave(int id)
    {
        for (int i = 0; i < _movers.Count; i++)
            if (_movers[i].Id == id) { _movers.RemoveAt(i); return; }
    }

    /// <summary>
    /// Whether <paramref name="id"/> may enter now: nobody inside on a crossing path, and no waiting mover on a crossing
    /// path before it (<see cref="Before"/>). A mover not registered may go (it has nobody to take turns with).
    /// </summary>
    public bool MayGo(int id) => Blocker(id) is null;

    /// <summary>
    /// Who <paramref name="id"/> waits for (its id), null when it may go: one inside on a crossing path first, else the
    /// first waiting one on a crossing path ahead of it in the turn order (<see cref="Order"/>).
    /// </summary>
    public int? Blocker(int id)
    {
        var me = Find(id);
        if (me is null || me.Inside) return null;
        foreach (var o in _movers)
            if (o != me && o.Inside && Crosses(me, o)) return o.Id;
        Order();
        foreach (var o in _order)
        {
            if (o == me) return null;
            if (Crosses(me, o)) return o.Id;
        }
        return null;
    }

    private readonly List<Mover> _order = new();
    private readonly List<Mover> _left = new();

    /// <summary>
    /// The waiting movers in the order they take their turns: each next the first (by arrival, then id) of those no remaining
    /// crossing mover goes <see cref="Before"/>; when every one left has one before it (a ring of "the one on the right
    /// first": three or four arriving at once), the first of them all. A total order, so two crossing movers never both go
    /// and somebody always may.
    /// </summary>
    private void Order()
    {
        _order.Clear();
        _left.Clear();
        foreach (var m in _movers) if (!m.Inside) _left.Add(m);
        while (_left.Count > 0)
        {
            Mover? pick = null, first = null;
            foreach (var a in _left)
            {
                if (first is null || Earlier(a, first)) first = a;
                if (pick is not null && !Earlier(a, pick)) continue;
                bool free = true;
                foreach (var b in _left)
                    if (b != a && Crosses(a, b) && Before(b, a)) { free = false; break; }
                if (free) pick = a;
            }
            pick ??= first!;
            _order.Add(pick);
            _left.Remove(pick);
        }
    }

    private static bool Earlier(Mover a, Mover b) => a.Arrived < b.Arrived || a.Arrived == b.Arrived && a.Id < b.Id;

    /// <summary>Whether <paramref name="a"/> goes before <paramref name="b"/> (both waiting).</summary>
    private static bool Before(Mover a, Mover b)
    {
        double dt = a.Arrived - b.Arrived;
        if (dt < -Tie) return true;
        if (dt > Tie) return false;
        // at the same time: the one on the right goes first (b yields to a when a is on b's right)
        if (OnRightOf(a, b)) return true;
        if (OnRightOf(b, a)) return false;
        // opposite arms: the one turning left yields
        if (a.Move != Move.Left && b.Move == Move.Left) return true;
        if (a.Move == Move.Left && b.Move != Move.Left) return false;
        return Earlier(a, b);
    }

    /// <summary>Whether <paramref name="a"/> comes from <paramref name="b"/>'s right: heading into the junction turned left of b's heading.</summary>
    private static bool OnRightOf(Mover a, Mover b) => b.DirX * a.DirY - b.DirY * a.DirX > RightSine;

    private bool Crosses(Mover a, Mover b) => _crosses(a.Path, b.Path);

    private Mover? Find(int id)
    {
        foreach (var m in _movers) if (m.Id == id) return m;
        return null;
    }
}

using System;
using Godot;
using UnitSport.Core;

namespace UnitSport.World;

// Street life S42 (#2717): in a town the cars gather round the player, and none appears or vanishes in view.
public partial class Traffic
{
    /// <summary>A place whose roads carry this share of the setting or more is a town (#2717): Carouge 2.5, Hermance 1.0, Ovronnaz 1.5.</summary>
    private const float TownFactor = 2f;

    /// <summary>In a town the cars spawn within this (m) of a focus (#2717); they drive on from there, and leaning to the
    /// players at junctions (<see cref="Homing"/>) they mostly stay round them.</summary>
    private const float TownReach = 380f;

    /// <summary>A town's cars are thinned only once they are this share over the want (#2717: thinned at once, 6 a second left,
    /// and a car from a side street was gone before it reached the player's).</summary>
    private const float TownOver = 1.15f;

    /// <summary>No town car younger than this (s) is thinned (#2717).</summary>
    private const float TownMinAge = 30f;

    /// <summary>No town car this near a focus (m) and heading to it is thinned (#2717): it is on its way into the player's street.</summary>
    private const float TownKeepToward = 200f;

    /// <summary>At a junction past <see cref="TownNear"/> a town car takes a way leading to the nearest focus up to this much
    /// more often than one leading away (#2717).</summary>
    private const float HomingPull = 3f;

    /// <summary>At a junction on the street a focus stands on, a town car takes a way along that street this much more often
    /// (#2717: leaning only to the player, the cars gathered on the side streets round him and crossed his, which stayed empty).</summary>
    private const float StreetPull = 6f;

    /// <summary>How far (m) ahead and behind a focus its street pulls (<see cref="StreetPull"/>).</summary>
    private const float StreetReach = 400f;

    /// <summary>In a town, the cars spawn on the road within this (m) of a focus as they would anywhere, and past it ever fewer
    /// (the square of the ratio), so the street the player stands on fills first (#2717).</summary>
    private const float TownNear = 150f;

    /// <summary>How often (s) a town's far cars are looked at.</summary>
    private const float TownCullEvery = 0.5f;

    /// <summary>Whether the foci stand in a town (#2717, <see cref="TownFactor"/>).</summary>
    private bool InTown => PlaceFactor >= TownFactor;

    private readonly StreetSight _sight = new();
    private double _townCullAt;

    /// <summary>Marks the street space round the foci from the road and walkway graphs (#2717), with the pieces.</summary>
    private void RefreshOpen(float reach)
    {
        _sight.Clear();
        if (!InTown) return;
        foreach (var graph in new[] { _roads, _walks })
        {
            if (graph is null) continue;
            foreach (var e in graph.Edges)
                if (NearAny(e, reach)) _sight.Mark(e.Points);
        }
    }

    /// <summary>
    /// Whether <paramref name="at"/> is out of every focus's sight (#2717): past the drawn range, or in a town with a block of
    /// houses between (<see cref="StreetSight"/>). Outside a town only by distance.
    /// </summary>
    private bool Hidden(Vector3 at)
    {
        foreach (var f in _foci)
        {
            if (MathX.Flat(at - f).Length() >= CarSpawnMax) continue;
            if (!InTown || !_sight.Any || !_sight.Blocked(f, at)) return false;
        }
        return true;
    }

    /// <summary>A town piece's spawn weight against a village's (#2717): 1 within <see cref="TownNear"/>, then falling.</summary>
    private static float TownWeight(bool town, float near) => !town || near <= TownNear ? 1f : MathF.Max(0.08f, TownNear * TownNear / (near * near));

    /// <summary>
    /// In a town, every <see cref="TownCullEvery"/> s, once the cars are <see cref="TownOver"/> over <paramref name="want"/>:
    /// the farthest hidden ones go, down to the want (#2717). Never one younger than <see cref="TownMinAge"/>, nor one within
    /// <see cref="TownKeepToward"/> heading to a focus. Past <see cref="CarDespawn"/> and stuck: <see cref="Cull"/>.
    /// </summary>
    private void CullTown(int want)
    {
        if (!InTown || GeneratorsOnly || _now < _townCullAt) return;
        _townCullAt = _now + TownCullEvery;
        if (_cars.Count <= want * TownOver) return;
        _thin.Clear();
        foreach (var v in _cars)
        {
            if (v.Bus is not null || v.FromEndpoint || v.Guest || _now - v.SpawnedAt < TownMinAge) continue;
            var (head, dir) = v.Route.At(0);
            float d = float.MaxValue;
            Vector3 nearest = default;
            foreach (var f in _foci)
            {
                float df = MathX.Flat(head - f).Length();
                if (df < d) (d, nearest) = (df, f);
            }
            if (d < TownKeepToward && MathX.Flat(nearest - head).Dot(MathX.Flat(dir)) > 0f) continue;
            if (!Hidden(head)) continue;
            _thin.Add((d, v));
        }
        _thin.Sort((a, b) => b.D.CompareTo(a.D));
        foreach (var (_, v) in _thin)
        {
            if (_cars.Count <= want) break;
            foreach (var u in v.Units) _byBody.Remove(u.GetInstanceId());
            v.Free();
            _cars.Remove(v);
            TownCulled++;
            Removed[(int)RemoveWhy.TooMany]++;
        }
    }

    private readonly System.Collections.Generic.List<(float D, Vehicle V)> _thin = new();

    /// <summary>Town cars thinned since start (#2717, the car count's).</summary>
    public int TownCulled { get; private set; }

    /// <summary>Why cars were taken away (#2717: logged per minute with <c>--carcount</c>).</summary>
    private enum RemoveWhy { Range, Stuck, TooMany }

    private readonly int[] Removed = new int[3];

    /// <summary>
    /// How much more often a town car takes the way leading from <paramref name="at"/> to <paramref name="far"/> (#2717):
    /// 1 within <see cref="TownNear"/> of a focus or outside a town, up to 1 + <see cref="HomingPull"/> straight at the nearest.
    /// </summary>
    /// <summary>The roads a car remembers for <see cref="NotePass"/> (#3411): a block's loop is 4-8 roads.</summary>
    private const int PassedRoads = 16;

    /// <summary>A road got on again sooner than this (s) is the same pass, its route planned again, not a second one.</summary>
    private const double PassAgainAfter = 10.0;

    /// <summary>
    /// (#3411) A car got on <paramref name="edge"/>: in a town, a road (not a junction's path) it got on within
    /// <see cref="CircleWindow"/> s before is a second pass, and homing lets it go for good. Homing and the street pull kept two
    /// cars each on a block's loop near the view, past it every 24-29 s at Servette.
    /// </summary>
    private void NotePass(Vehicle car, LaneEdge edge)
    {
        car.PassedEdge = edge;
        if (car.NoHoming || !InTown || edge.Path is not null || edge.Connector) return;
        car.Passed ??= new (LaneEdge, double)[PassedRoads];
        foreach (var (e, at) in car.Passed)
            if (e == edge && _now - at <= CircleWindow && _now - at >= PassAgainAfter) { car.NoHoming = true; return; }
        car.Passed[car.PassedNext] = (edge, _now);
        car.PassedNext = (car.PassedNext + 1) % PassedRoads;
    }

    private float Homing(Vector3 at, Vector3 far)
    {
        if (!InTown || _foci.Count == 0) return 1f;
        var way = MathX.Flat(far - at);
        if (way.LengthSquared() < 1f) return 1f;
        way = way.Normalized();
        // a junction on a player's street: the ways along it first
        RefreshStreets();
        var j = MathX.Flat(at);
        foreach (var (sAt, sAlong) in _streets)
        {
            var off = j - sAt;
            float ahead = off.Dot(sAlong);
            if (Mathf.Abs(ahead) <= StreetReach && (off - sAlong * ahead).Length() <= 20f && Mathf.Abs(way.Dot(sAlong)) >= 0.8f)
                return 1f + StreetPull;
        }
        float d = float.MaxValue;
        Vector3 nearest = default;
        foreach (var f in _foci)
        {
            float df = MathX.Flat(at - f).Length();
            if (df < d) (d, nearest) = (df, f);
        }
        if (d <= TownNear) return 1f;
        float toward = way.Dot(MathX.Flat(nearest - at) / d);
        return 1f + HomingPull * Math.Max(0f, toward);
    }

    private readonly List<(Vector3 At, Vector3 Along)> _streets = new();
    private double _streetsAt = double.MinValue;

    private readonly List<Vector3> _streetsFoci = new();
    private LaneGraph? _streetsGraph;

    /// <summary>A focus moves this far before its street is looked for again (m).</summary>
    private const float StreetsMoved = 5f;

    /// <summary>
    /// The street each focus stands on (<see cref="StreetLine"/>), at most every 2 s, and only once a focus moved
    /// <see cref="StreetsMoved"/> m or the graph changed (#2717: it walks the whole graph, a step of tens of ms each time).
    /// </summary>
    private void RefreshStreets()
    {
        if (_now - _streetsAt < 2.0) return;
        _streetsAt = _now;
        bool moved = _streetsGraph != _roads || _streetsFoci.Count != _foci.Count;
        for (int k = 0; !moved && k < _foci.Count; k++)
            moved = MathX.Flat(_foci[k] - _streetsFoci[k]).Length() > StreetsMoved;
        if (!moved) return;
        _streetsGraph = _roads;
        _streetsFoci.Clear();
        _streetsFoci.AddRange(_foci);
        _streets.Clear();
        foreach (var f in _foci)
            if (StreetLine(f, out var at, out var along)) _streets.Add((at, along));
    }

    /// <summary>
    /// The street <paramref name="focus"/> stands on (#2717): of the car roads within 20 m, the one with the most road along its
    /// line (within 12 m of it and 150 m ahead or behind), so at a junction the long street and not a side street or a turn
    /// lane; its nearest point, flat, and its way there. False off any road.
    /// </summary>
    private bool StreetLine(Vector3 focus, out Vector3 at, out Vector3 along)
    {
        at = along = default;
        if (_roads is null) return false;
        var f = MathX.Flat(focus);
        _lineCands.Clear();
        foreach (var e in _roads.Edges)
        {
            if (CarWeight(e) <= 0f || e.Path is not null) continue;
            float best = 20f; Vector3 bAt = default, bAlong = default;
            for (int k = 1; k < e.Points.Length; k++)
            {
                var a = MathX.Flat(e.Points[k - 1]); var b = MathX.Flat(e.Points[k]);
                var ab = b - a; float len2 = ab.LengthSquared();
                if (len2 < 0.01f || (a - f).Length() > 600f) continue;
                float t = Mathf.Clamp((f - a).Dot(ab) / len2, 0f, 1f);
                float d = (a + ab * t - f).Length();
                if (d < best) (best, bAt, bAlong) = (d, a + ab * t, ab.Normalized());
            }
            if (best < 20f) _lineCands.Add((bAt, bAlong));
        }
        float most = -1f;
        foreach (var (cAt, cAlong) in _lineCands)
        {
            float road = 0f;
            foreach (var e in _roads.Edges)
            {
                if (CarWeight(e) <= 0f || e.Path is not null) continue;
                for (int k = 1; k < e.Points.Length; k++)
                {
                    var a = MathX.Flat(e.Points[k - 1]); var b = MathX.Flat(e.Points[k]);
                    var ab = b - a; float len = ab.Length();
                    if (len < 0.1f || (a - cAt).Length() > 400f || Mathf.Abs(ab.Dot(cAlong)) < 0.9f * len) continue;
                    var m = (a + b) * 0.5f - cAt;
                    float ahead = m.Dot(cAlong);
                    if (Mathf.Abs(ahead) <= 150f && (m - cAlong * ahead).Length() <= 12f) road += len;
                }
            }
            if (road > most) (most, at, along) = (road, cAt, cAlong);
        }
        return most >= 0f;
    }

    private readonly List<(Vector3 At, Vector3 Along)> _lineCands = new();

    /// <summary>The far end of a way out of a junction (#2717, <see cref="Homing"/>): past a junction path, the road after it.</summary>
    private Vector3 FarEnd((LaneEdge Edge, bool Forward) o)
    {
        var e = o.Edge;
        if (e.Path is not null)
            foreach (var (next, fwd) in _roads!.Leaving(e.KeyEnd))
                if (next.Path is null && !next.Connector) return fwd ? next.Points[^1] : next.Points[0];
        return o.Forward ? e.Points[^1] : e.Points[0];
    }
}

using System;
using Godot;
using UnitSport.Core;

namespace UnitSport.World;

// Street life S42 (#2717): in a town the cars gather round the player, and none appears or vanishes in view.
public partial class Traffic
{
    /// <summary>A place whose roads carry this share of the setting or more is a town (#2717): Carouge 2.5, Hermance 1.0, Ovronnaz 1.5.</summary>
    private const float TownFactor = 2f;

    /// <summary>In a town, a car this far (m) from every focus and out of sight of each is taken away: round a corner, behind
    /// the houses. Along a long straight street it drives on to <see cref="CarDespawn"/>, past the drawn range (#2717).</summary>
    private const float TownReach = 380f;

    /// <summary>In a town the cars spawn no further than this (m): <see cref="TownReach"/> less a band they drive through
    /// before they are taken away (#2717: spawned at the rim, they left at once, six a second).</summary>
    private const float TownSpawn = 300f;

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
    /// In a town, every <see cref="TownCullEvery"/> s, takes away the cars past <see cref="TownReach"/> that no focus sees
    /// (#2717): the cars stay round the players, and go where nobody watches.
    /// </summary>
    private void CullTown()
    {
        if (!InTown || GeneratorsOnly || _now < _townCullAt) return;
        _townCullAt = _now + TownCullEvery;
        for (int i = _cars.Count - 1; i >= 0; i--)
        {
            var v = _cars[i];
            if (v.Bus is not null || v.FromEndpoint || v.Guest) continue;
            float d = float.MaxValue;
            foreach (var f in _foci) d = Math.Min(d, MathX.Flat(v.Head - f).Length());
            if (d <= TownReach || !Hidden(v.Head)) continue;
            foreach (var u in v.Units) _byBody.Remove(u.GetInstanceId());
            v.Free();
            _cars.RemoveAt(i);
            TownCulled++;
        }
    }

    /// <summary>Cars taken away round a corner in a town since start (#2717, the car count's).</summary>
    public int TownCulled { get; private set; }
}

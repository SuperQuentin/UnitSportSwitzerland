using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Airports.People;
using UnitSport.Avatar;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// The people of a flight on their few steps between a bus and the building's door or the aircraft's stairs (#3010): a line of still copies of the terminal's
/// people in mid-stride, each a function of the bus's clock. They walk through nothing solid, round the players, and nobody stops for them; only near the camera.
/// </summary>
internal sealed class BusCrowd
{
    private const int Looks = 8, Frames = 4;
    private const float Speed = 1.3f, MostM = 45;
    private readonly CrowdBatch?[] _batches = new CrowdBatch?[Looks * Frames];
    private readonly Node3D _root;
    private readonly Func<Vector2, float> _high;
    private bool _any;

    public BusCrowd(Node3D root, Func<Vector2, float> high) => (_root, _high) = (root, high);

    public void Begin() { foreach (var b in _batches) b?.Begin(); _any = false; }

    /// <summary>Those on their way at one stop.</summary>
    /// <param name="bus">The bus as it stands, in the airport's plane.</param>
    /// <param name="side">The side its doors are open: 1 its right.</param>
    /// <param name="end">The door or the foot of the stairs.</param>
    /// <param name="into">They get in; else out.</param>
    /// <param name="players">Where the players are in that plane.</param>
    /// <param name="passing">When the first and the last of them pass the bus's door, seconds on its clock.</param>
    public void Walk(in RampPose bus, int side, Vector2 end, bool into, int people, (double From, double To) passing, double t, int who, List<Vector2> players)
    {
        if (people <= 0 || side == 0) return;
        double each = (passing.To - passing.From) / people;
        // so long at most is anybody under way: only those are looked at
        double way = MostM / Speed;
        int first = Math.Max(0, (int)((t - passing.From - (into ? 0 : way)) / each) - 1), last = Math.Min(people - 1, (int)((t - passing.From + (into ? way : 0)) / each) + 1);
        for (int k = first; k <= last; k++)
        {
            var step = bus.Move(RampModels.BusDoorsAt[k % 3] + 0.35f * MathF.Sin(k * 2.4f), side * (RampModels.BusHalf + 0.3f)).At;
            var to = end + new Vector2(MathF.Sin(k * 5.1f), MathF.Cos(k * 3.7f)) * 0.5f;
            float far = step.DistanceTo(to);
            if (far is > MostM or < 1) continue;
            double at = passing.From + (k + 0.5) * each;
            float gone = (float)((into ? t - (at - far / Speed) : t - at) * Speed);
            if (gone < 0 || gone > far || into && at - far / Speed < passing.From - 6) continue;
            var (a, b) = into ? (to, step) : (step, to);
            var dir = (b - a) / far;
            var here = BusRoom.Walk(a + dir * gone, dir, players);
            int look = (who + k) % Looks, frame = (int)(gone / CrowdLooks.StrideM * Frames) % Frames;
            if (Batch(look, frame) is not { } batch) continue;
            batch.Add(new Transform3D(new Basis(Vector3.Up, -MathF.Atan2(dir.X, dir.Y)), new Vector3(here.X, _high(here), -here.Y)));
            _any = true;
        }
    }

    public bool Any => _any;
    public void End() { foreach (var b in _batches) b?.End(); }

    private CrowdBatch? Batch(int look, int frame)
    {
        ref var had = ref _batches[look * Frames + frame];
        if (had != null) return had;
        if (!CrowdLooks.Ready) CrowdLooks.Bake(1);
        if (CrowdLooks.Still(look * 3 % CrowdLooks.Travellers, CrowdLooks.Walk + frame) is not { } mesh) return null;
        had = new CrowdBatch(_root, $"BusCrowd{look}_{frame}", mesh, HumanMeshBuilder.FigureMaterial(), new Aabb(new Vector3(-6000, -200, -6000), new Vector3(12000, 400, 12000)), tinted: false, 8);
        had.Begin();
        return had;
    }

    public void Free() { foreach (var b in _batches) b?.Free(); }
}

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, StageBlockingTests).

using System;

namespace UnitSport.Concert;

/// <summary>The lead keeping to a mark: between songs, and for a show with nothing to plan from.</summary>
public sealed class StageRest : IStageBlocking
{
    private readonly float _x, _z, _rate;
    private readonly double _stepBeats;

    public StageRest(float x, float z, float bpm)
    {
        _x = x; _z = z;
        _stepBeats = StageSong.StepBeatsOf(bpm);
        _rate = (float)(bpm / 60.0 / _stepBeats);
    }

    public StageState At(double beat)
    {
        double stride = beat / _stepBeats * 0.5;
        return new StageState(_x, _z, 0f, 0f, 0f, (float)(stride - Math.Floor(stride)), _rate, StageMove.Dance, 0f, 0f);
    }
}

/// <summary>
/// A walk from where the lead is to where the plan has them, when the two part (a seek, a song cut short, a late join): no jump, an
/// easy walk that meets the plan at its place and speed, then the plan.
/// </summary>
public sealed class StageCatchUp : IStageBlocking
{
    private readonly StageState _from, _to;
    private readonly double _t0, _t1;
    private readonly float _bps;

    public IStageBlocking Plan { get; }
    public double Until => _t1;

    public StageCatchUp(StageState from, double beat, IStageBlocking plan, float bpm)
    {
        Plan = plan;
        _from = from;
        _bps = MathF.Max(0.5f, bpm / 60f);
        _t0 = beat;
        // long enough to average under a metre a second to where the plan will be by then
        _t1 = beat + 4;
        for (int i = 0; i < 8; i++)
        {
            var s = plan.At(_t1);
            float far = MathF.Sqrt((s.X - from.X) * (s.X - from.X) + (s.Z - from.Z) * (s.Z - from.Z));
            double need = beat + Math.Max(4.0, Math.Ceiling(far * _bps / 0.9f));
            if (need <= _t1) break;
            _t1 = need;
        }
        _to = plan.At(_t1);
    }

    private static float Tangent(float want, float way) => Math.Clamp(want, MathF.Min(0f, way) - 0.3f, MathF.Max(0f, way) + 0.3f);

    public StageState At(double beat)
    {
        if (beat >= _t1) return Plan.At(beat);
        float span = (float)(_t1 - _t0), seconds = span / _bps;
        float q = Math.Clamp((float)(beat - _t0) / span, 0f, 1f);
        float q2 = q * q, q3 = q2 * q;
        float a = 2 * q3 - 3 * q2 + 1, b = q3 - 2 * q2 + q, c = -2 * q3 + 3 * q2, d = q3 - q2;
        float da = 6 * q2 - 6 * q, db = 3 * q2 - 4 * q + 1, dc = -da, dd = 3 * q2 - 2 * q;
        // the ends' speeds, held to the ground between them: over a long walk they swung the lead metres past both, off the front of the deck
        float ax = Tangent(_from.Vx * seconds, _to.X - _from.X), bx = Tangent(_to.Vx * seconds, _to.X - _from.X);
        float az = Tangent(_from.Vz * seconds, _to.Z - _from.Z), bz = Tangent(_to.Vz * seconds, _to.Z - _from.Z);
        float x = a * _from.X + b * ax + c * _to.X + d * bx;
        float z = a * _from.Z + b * az + c * _to.Z + d * bz;
        float vx = (da * _from.X + db * ax + dc * _to.X + dd * bx) / seconds;
        float vz = (da * _from.Z + db * az + dc * _to.Z + dd * bz) / seconds;
        var s = Plan.At(beat);
        float yaw = _from.Yaw + StageFeet.Wrap(_to.Yaw - _from.Yaw) * (q2 * (3 - 2 * q));
        return s with { X = x, Z = z, Vx = vx, Vz = vz, Yaw = yaw, Move = StageMove.Strut };
    }
}

/// <summary>A show with no CD: the desk's made-up songs, one plan a song, on the desk's own beat.</summary>
public sealed class DeskBlocking : IStageBlocking
{
    private readonly StageFloor _floor;
    private readonly Func<int, StageSong> _song;
    private readonly int _songBars;
    private readonly (int Song, ShowBlocking? Plan)[] _plans = new (int, ShowBlocking?)[3];

    public DeskBlocking(StageFloor floor, int songBars, Func<int, StageSong> song)
    {
        _floor = floor;
        _songBars = songBars;
        _song = song;
    }

    public ShowBlocking PlanAt(double beat, out double local)
    {
        int n = Math.Max(0, (int)Math.Floor(beat / (_songBars * 4.0)));
        local = beat - n * _songBars * 4.0;
        ref var slot = ref _plans[n % _plans.Length];
        if (slot.Plan == null || slot.Song != n) slot = (n, new ShowBlocking(_floor, _song(n)));
        return slot.Plan!;
    }

    public StageState At(double beat)
    {
        var plan = PlanAt(beat, out double local);
        return plan.At(local);
    }
}

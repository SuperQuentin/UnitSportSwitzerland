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
/// easy walk that meets the plan at its place and speed, then the plan. Where that line would leave the floor or cross somebody (the
/// crowd beside a catwalk, the band) it goes the floor's way round (<see cref="StageFloor.Route"/>), and with no way they are put
/// straight on the plan.
/// </summary>
public sealed class StageCatchUp : IStageBlocking
{
    private readonly StageState _from, _to;
    private readonly double _t0, _t1;
    private readonly float _bps;
    /// <summary>The way round's corners and how far along it each is, when the straight walk will not do.</summary>
    private readonly (float X, float Z, float At)[]? _way;

    public IStageBlocking Plan { get; }
    public double Until => _t1;

    public StageCatchUp(StageState from, double beat, IStageBlocking plan, float bpm, StageFloor floor)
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
        if (OnFloor(floor)) return;
        // the plan has moved on by the time a longer way is walked: find where it will be, and the way there, again
        for (int i = 0; i < 8; i++)
        {
            _way = WayTo(floor, _to);
            if (_way == null) break;
            double need = beat + Math.Max(4.0, Math.Ceiling(_way[^1].At * _bps / 0.9f));
            if (need <= _t1) return;
            _t1 = need;
            _to = plan.At(_t1);
        }
        // no way there over the floor: no walk at all
        _way = null;
        _t1 = beat;
    }

    private bool OnFloor(StageFloor floor)
    {
        for (int i = 0; i <= 200; i++)
        {
            var s = At(_t0 + (_t1 - _t0) * (i / 200.0));
            if (!floor.OnDeck(s.X, s.Z) || !floor.Clear(s.X, s.Z)) return false;
        }
        return true;
    }

    private (float X, float Z, float At)[]? WayTo(StageFloor floor, in StageState to)
    {
        var legs = floor.Route(_from.X, _from.Z, to.X, to.Z);
        if (legs.Count == 0 || legs[^1].X != to.X || legs[^1].Z != to.Z) return null;
        var way = new (float X, float Z, float At)[legs.Count + 1];
        way[0] = (_from.X, _from.Z, 0f);
        for (int i = 0; i < legs.Count; i++)
        {
            float dx = legs[i].X - way[i].X, dz = legs[i].Z - way[i].Z;
            way[i + 1] = (legs[i].X, legs[i].Z, way[i].At + MathF.Sqrt(dx * dx + dz * dz));
        }
        return way;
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
        if (_way != null)
        {
            // along the way round, setting off and arriving gently
            float far = _way[^1].At, gone = far * q2 * (3 - 2 * q), pace = far * 6 * q * (1 - q) / seconds;
            int i = 1;
            while (i < _way.Length - 1 && _way[i].At < gone) i++;
            float leg = MathF.Max(1e-4f, _way[i].At - _way[i - 1].At), k = Math.Clamp((gone - _way[i - 1].At) / leg, 0f, 1f);
            float lx = _way[i].X - _way[i - 1].X, lz = _way[i].Z - _way[i - 1].Z;
            x = _way[i - 1].X + lx * k; z = _way[i - 1].Z + lz * k;
            vx = lx / leg * pace; vz = lz / leg * pace;
        }
        var s = Plan.At(beat);
        float yaw = _from.Yaw + StageFeet.Wrap(_to.Yaw - _from.Yaw) * (q2 * (3 - 2 * q));
        return s with { X = x, Z = z, Vx = vx, Vz = vz, Yaw = yaw, Move = StageMove.Strut };
    }
}

/// <summary>
/// An artist's slow roam about their mark as a path for <see cref="StageFeet"/>: its "beat" is a step, <see cref="Rate"/> of
/// them a second on the shared clock.
/// </summary>
public sealed class RoamPath : IStageBlocking
{
    public const float Rate = 1.6f;
    private const float Wx = 0.33f, Wz = 0.21f;
    public required float MarkX, MarkZ, Roam, Phase, MinX, MaxX, MinZ, MaxZ;
    /// <summary>A step aside (#2888, out of a duet's way): the x added to the roam, walked from one to the other.</summary>
    private float _asideFrom, _aside;
    private double _asideAt, _asideSteps = 1.0;

    /// <summary>From <paramref name="step"/> on, walk to <paramref name="x"/> m aside of the roam (0 back), at about a metre a second.</summary>
    public void Aside(float x, double step)
    {
        if (x == _aside) return;
        _asideFrom = AsideAt(step);
        _aside = x;
        _asideAt = step;
        _asideSteps = Math.Max(1.0, MathF.Abs(x - _asideFrom) * Rate);
    }

    private float AsideAt(double step) => _asideFrom + (_aside - _asideFrom) * (float)Math.Clamp((step - _asideAt) / _asideSteps, 0.0, 1.0);

    public StageState At(double step)
    {
        double t = step / Rate;
        float ax = (float)(t * Wx % Math.Tau) + Phase, az = (float)(t * Wz % Math.Tau) + Phase * 1.7f + 1.3f;
        float x = MarkX + Roam * MathF.Sin(ax), z = MarkZ + Roam * 0.55f * MathF.Sin(az);
        float vx = x < MinX || x > MaxX ? 0f : Roam * Wx * MathF.Cos(ax);
        float vz = z < MinZ || z > MaxZ ? 0f : Roam * 0.55f * Wz * MathF.Cos(az);
        // they face the audience with a slow look round
        float yaw = -0.3f * MathF.Sin((float)(t * 0.09 % Math.Tau) + Phase * 2.3f);
        float aside = AsideAt(step);
        if (step > _asideAt && step < _asideAt + _asideSteps) vx += (_aside - _asideFrom) * Rate / (float)_asideSteps;
        return new StageState(Math.Clamp(x + aside, MinX, MaxX), Math.Clamp(z, MinZ, MaxZ), vx, vz, yaw, (float)(step * 0.5 % 1.0), Rate,
            StageMove.Dance, 0f, 0f);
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

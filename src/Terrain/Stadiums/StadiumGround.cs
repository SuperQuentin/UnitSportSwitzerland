using Godot;

namespace UnitSport.Terrain.Stadiums;

// Plain C# with Godot maths only: linked into the unit tests.

/// <summary>
/// How a bowl meets the ground (#3144), planned once from the bare ground, the roads and the buildings round it, in the
/// stadium frame (u, v, and y over the pitch): each side's mode and concourse level, the concourse floor, the forecourt ring
/// round the facade, each gate's access (a flush opening, a landing with a stair and a ramp along the facade, a flight up or
/// down inside), each stair door's, and how the ground is graded under it all. A pure function of its inputs: the same on every peer. Any thread.
/// Sides are 0 north, 1 east, 2 south, 3 west (<c>StadiumSide</c>).
/// </summary>
public sealed class StadiumGround
{
    /// <summary>What a side is, by its median ground just outside.</summary>
    public enum Mode { Level, Raised, Upper, Cut }

    /// <summary>How a gate is got through: <see cref="Steps"/> is a flight down to the concourse, <see cref="Upper"/> to the club level.</summary>
    public enum Access { Level, Raised, Upper, Steps, Closed }

    /// <summary>What the plan needs of a bowl.</summary>
    public sealed record Shape
    {
        public required float HalfU { get; init; }
        public required float HalfV { get; init; }
        public required float Corner { get; init; }
        /// <summary>The facade's depth per side.</summary>
        public required float[] Depths { get; init; }
        /// <summary>The club level's height per side and where it begins; NaN with one tier.</summary>
        public required float[] SlabHeight { get; init; }
        public required float[] SlabFrom { get; init; }
        /// <summary>The sides with a gate, and its width.</summary>
        public required int[] Gates { get; init; }
        public float GateWidth { get; init; }
        /// <summary>How far the pillars stand out from the facade.</summary>
        public float PillarDepth { get; init; }
        /// <summary>The underside of the lowest stand, (d, y) points the concourse floor stays under.</summary>
        public (float D, float Y)[] Soffit { get; init; } = [];
        /// <summary>The stair segments, where the facade may have a side door: their side and their ends along it.</summary>
        public (int Side, float From, float To)[] Doors { get; init; } = [];
        /// <summary>The walkways over the club level (between the upper tiers), for a gate from high ground.</summary>
        public Walkway[] Walkways { get; init; } = [];
    }

    /// <summary>
    /// A walkway at height <paramref name="Y"/> over the club level, its outer edge <paramref name="D"/> out (the next tier's
    /// front): that tier's underside is <paramref name="Ceiling"/> high there and rises by <paramref name="Slope"/> out to
    /// <paramref name="End"/>.
    /// </summary>
    public sealed record Walkway(int Side, float Y, float D, float Ceiling, float Slope, float End);

    /// <summary>A stair or a ramp along the facade: <paramref name="Sign"/> the way along the side, its profile (x from the gate's middle, y).</summary>
    public sealed record Run(int Sign, bool Stair, Vector2[] Profile);

    /// <summary>
    /// A gate: its side, access, the ground at its mouth (<paramref name="Outer"/>), the side's level, the height an inside
    /// flight ends at, and how deep a raised gate's landing is past the pillars (narrowed where a street is close).
    /// </summary>
    public sealed record Gate(int Side, Access Access, float Outer, float Level, float Target, bool Forced, Run[] Runs, float Band = LandingDepth,
        float Deck = float.NaN)
    {
        /// <summary>A stair's and a ramp's width.</summary>
        public float RunWidth => Math.Min(MaxRunWidth, Band);
    }

    /// <summary>
    /// A stair segment's side door: <paramref name="From"/>-<paramref name="To"/> along its side (the whole segment where it
    /// is level, else its second half, the stair up to the club level keeping the first), the ground outside, the concourse's
    /// level and where its flight inside ends. <see cref="Access.Closed"/>: a plain wall.
    /// </summary>
    public sealed record Door(int Side, float From, float To, Access Access, float Outer, float Level, float Target)
    {
        /// <summary>A way through with its own half of the segment: a floor and a flight inside.</summary>
        public bool Split => Access is Access.Upper or Access.Steps;
    }

    /// <summary>A leaf's lattice cell, m.</summary>
    public const float Cell = 1.25f;
    /// <summary>The farthest a lattice triangle reaches from a point it covers: the cell's diagonal.</summary>
    private const float Reach = 1.42f * Cell;
    /// <summary>The narrowest door half a walker gets through.</summary>
    private const float LeastDoor = 1.2f;
    /// <summary>The ground is pinned to the pitch out to here from the seating front.</summary>
    public const float Pin = 1.5f * Cell;
    /// <summary>The landing of a raised gate is this deep past the pillars (at least <see cref="LeastBand"/>); its stair and ramp this wide at most.</summary>
    public const float LandingDepth = 3.5f, LeastBand = 2f, MaxRunWidth = 3f;
    /// <summary>The flat floor inside an upper gate, and the steepest flight from it.</summary>
    public const float InsideFlat = 1.5f, FlightSlope = 0.65f;
    /// <summary>The highest street a flight inside goes down from to the concourse (Geneva's south: 3.3 m).</summary>
    public const float MostSteps = 4.5f;
    /// <summary>The steepest the forecourt and the ground round it climb to meet each other: 1 in 3.</summary>
    public const float Ease = 1f / 3;
    /// <summary>The steepest the ground is cut beside a road or a building, which keep their own.</summary>
    public const float BySolid = 0.7f;
    /// <summary>
    /// How far past the forecourt the ground is eased up to the bare ground: 1 in 3 for <see cref="EaseEasy"/> (8 m of rise),
    /// then a bank a walker still gets up (26 m in all), and past <see cref="EaseSteep"/> up to whatever stands there.
    /// </summary>
    public const float EaseReach = 40f;
    private const float EaseEasy = 25f, EaseSteep = 35f, Bank = 1f, Rounding = 1.5f;
    /// <summary>The steepest the forecourt goes from one opening's height to the next's: steeper, and a door stays shut.</summary>
    private const float MostBetween = 0.3f;
    /// <summary>The steepest the forecourt is cut down along the facade: under 1 in 3, so that no metre of it reads as a step.</summary>
    public const float AlongSlope = 0.28f;
    /// <summary>The forecourt's bends along the facade are rounded over this far each way.</summary>
    private const float Round = 1.5f;
    private const float RingStep = 0.25f;
    /// <summary>Passes that even the ring's width out over some 3 m.</summary>
    private const int SmoothPasses = 200;
    public const float WidthMin = 0.6f, WidthMax = 8f;
    /// <summary>The chords the bowl's corners are swept in (<c>StadiumBuilder</c>'s).</summary>
    public const int CornerSegments = 6;
    private const float StairSlope = 0.5f, StairFlightRise = 4f, StairRest = 1.5f, RampSlope = 0.14f, RampSteep = 0.2f;

    private readonly Shape _s;
    private readonly Func<Vector2, float> _raw;
    private readonly Func<Vector2, float>? _road, _building;
    private readonly float[] _level = new float[4];
    private readonly float[] _w, _hi, _ho;
    private readonly float _ds, _maxDepth;

    public Mode[] Modes { get; } = new Mode[4];
    public float[] Levels => _level;
    public float[] Outer { get; } = new float[4];
    public Gate[] Gates { get; }
    public Door[] Doors { get; }
    public Shape Of => _s;

    /// <summary>The bare ground over the pitch.</summary>
    public float Raw(Vector2 uv) => _raw(uv);

    /// <summary>Metres from a point to the nearest building of the data standing on this ground, 0 inside one, +inf without any.</summary>
    public float Building(Vector2 uv) => _building?.Invoke(uv) ?? float.PositiveInfinity;

    /// <summary>Metres from a point to the nearest carriageway's edge, +inf without any.</summary>
    public float Road(Vector2 uv) => _road?.Invoke(uv) ?? float.PositiveInfinity;

    /// <param name="raw">The bare ground over the pitch at a point of the stadium frame.</param>
    /// <param name="road">Metres from a point to the nearest carriageway's edge, +inf without one.</param>
    /// <param name="building">Metres from a point to the nearest building standing on the ground, 0 inside one.</param>
    public StadiumGround(Shape shape, Func<Vector2, float> raw, Func<Vector2, float>? road = null, Func<Vector2, float>? building = null)
    {
        _s = shape;
        _raw = raw;
        _road = road;
        _building = building;
        _maxDepth = shape.Depths.Max();

        for (int side = 0; side < 4; side++)
        {
            var (centre, tan, n, half) = Straight(side);
            float depth = shape.Depths[side];
            int count = Math.Max(2, (int)MathF.Ceiling(half / 2));
            var samples = new float[count + 1];
            for (int i = 0; i <= count; i++) samples[i] = raw(centre + tan * (-half + 2 * half * i / count) + n * (depth + 3));
            Array.Sort(samples);
            float o = samples[samples.Length / 2], slab = shape.SlabHeight[side];
            Outer[side] = o;
            Modes[side] = Math.Abs(o) <= 0.08f * depth ? Mode.Level : o < 0 ? Mode.Raised
                : Math.Abs(o - slab) <= 2.6f ? Mode.Upper : Mode.Cut;
            float level = Modes[side] == Mode.Level ? o : 0f;
            // the floor stays under the stand
            float end = RampEnd(depth);
            foreach (var (d, y) in shape.Soffit)
                if (d > 0.5f && level > 0) level = Math.Min(level, Math.Max(0f, y - 0.05f) * end / Math.Min(d, end));
            _level[side] = level;
        }

        Gates = PlanGates();

        // the forecourt ring, sampled round the seating front: closely, as a rounded corner fans a step there out to nine at
        // the facade, and a street between two samples would be paved over
        float length = Perimeter;
        int k = Math.Max(16, (int)MathF.Ceiling(length / RingStep));
        _ds = length / k;
        _w = new float[k];
        _hi = new float[k];
        _ho = new float[k];
        var clamp = new float[k];
        // where an opening holds the forecourt's height
        var pinHi = new bool[k];
        var pinHo = new bool[k];
        for (int i = 0; i < k; i++)
        {
            var (p, nn) = At(i * _ds);
            float depth = Blend(shape.Depths, nn);
            float dist = road?.Invoke(p + nn * depth) ?? float.PositiveInfinity;
            // a building may be touched: no margin (but the quarter metre its distance is known to)
            clamp[i] = _w[i] = Math.Clamp(Math.Min(dist - 1, Building(p + nn * depth) - 0.25f), WidthMin, WidthMax);
        }
        for (int pass = 0; pass < SmoothPasses; pass++)
        {
            var was = (float[])_w.Clone();
            for (int i = 0; i < k; i++) _w[i] = Math.Min(clamp[i], (was[(i + k - 1) % k] + was[i] + was[(i + 1) % k]) / 3);
        }
        for (int i = 0; i < k; i++)
        {
            var (p, nn) = At(i * _ds);
            float depth = Blend(shape.Depths, nn), level = Blend(_level, nn);
            float near = raw(p + nn * (depth + 0.5f)), x = near - level;
            float edge = raw(p + nn * (depth + _w[i]));
            _hi[i] = Bridged(level + x * Mathf.SmoothStep(0.5f, 1.5f, Math.Abs(x)), edge, _w[i], level);
            _ho[i] = edge + 0.04f;
            float free = _hi[i];
            // at a gate: flush with a level opening, on the ground where a stair, a ramp or a high door stands
            foreach (var gate in Gates)
            {
                if (gate.Access == Access.Closed) continue;
                var (centre, tan, n, _) = Straight(gate.Side);
                if (nn.Dot(n) < 0.99f) continue;
                float along = (p - centre).Dot(tan);
                var (lo, high) = Extent(gate);
                if (along < lo - 0.5f || along > high + 0.5f) continue;
                _hi[i] = gate.Access == Access.Level ? gate.Level : gate.Access == Access.Raised ? near + 0.04f : gate.Outer;
                // (a raised gate's landing and the feet of its runs; between them the forecourt is free)
                bool held = gate.Access != Access.Raised || Math.Abs(along) < _s.GateWidth / 2 + 0.5f
                    || Math.Abs(along - lo) < 1.5f || Math.Abs(along - high) < 1.5f;
                pinHi[i] |= held;
                // (a run's foot stands on the forecourt's outer half)
                pinHo[i] |= held && gate.Access == Access.Raised;
            }
            // up to high ground no steeper than a walker likes; the ground is eased on from its edge
            // (a gate's own height does not lift the edge: before the opening it stays in line with what is beside it)
            _ho[i] = Math.Min(_ho[i], Math.Min(free, _hi[i]) + _w[i] * Ease);
        }

        // the stair doors, and the forecourt flush with the ones that open
        Doors = [.. shape.Doors.Select(d => PlanDoor(d.Side, d.From, d.To))];
        // one way in at least, as for the gates: with none open at all, a door gets in past a building
        if (Gates.All(g => g.Access == Access.Closed) && Doors.All(d => d.Access == Access.Closed))
            foreach (int i in Enumerable.Range(0, Doors.Length).OrderBy(i => Math.Abs(Doors[i].Outer - Doors[i].Level)))
            {
                var forced = PlanDoor(shape.Doors[i].Side, shape.Doors[i].From, shape.Doors[i].To, evenBlocked: true);
                if (forced.Access == Access.Closed) continue;
                Doors[i] = forced;
                break;
            }
        for (int at = 0; at < Doors.Length; at++)
        {
            var door = Doors[at];
            if (door.Access == Access.Closed) continue;
            var (centre, tan, n, _) = Straight(door.Side);
            float height = door.Access == Access.Level ? door.Level : door.Outer;
            var span = Enumerable.Range(0, k).Where(i =>
            {
                var (p, nn) = At(i * _ds);
                float along = (p - centre).Dot(tan);
                return nn.Dot(n) > 0.99f && along >= door.From - 0.5f && along <= door.To + 0.5f;
            }).ToList();
            // no step along the ring: a door too far off the height an opening beside it holds stays shut (the last way in opens)
            bool steps = span.Any(i => Enumerable.Range(0, k).Any(j => pinHi[j]
                && Math.Abs(_hi[j] - height) > 0.2f + MostBetween * _ds * Math.Min(Math.Abs(i - j), k - Math.Abs(i - j))));
            if (steps && (Gates.Any(g => g.Access != Access.Closed) || Doors.Where((_, o) => o != at).Any(o => o.Access != Access.Closed)))
            {
                Doors[at] = door with { Access = Access.Closed, From = shape.Doors[at].From, To = shape.Doors[at].To };
                continue;
            }
            foreach (int i in span)
            {
                _hi[i] = height;
                _ho[i] = Math.Clamp(_ho[i], height - _w[i] * Ease, height + _w[i] * Ease);
                pinHi[i] = pinHo[i] = true;
            }
        }
        // how far apart the samples lie at the facade: round a corner much farther than on the seating front
        var apart = new float[k];
        for (int i = 0; i < k; i++) apart[i] = Facade(i).DistanceTo(Facade(i - 1));
        Even(_hi, pinHi, apart);
        for (int i = 0; i < k; i++)
            if (!pinHo[i]) _ho[i] = Math.Min(_ho[i], _hi[i] + _w[i] * Ease);
        Even(_ho, pinHo, apart);
        // (cut apart, the outer edge may stand too high over the inner one again)
        for (int i = 0; i < k; i++)
            if (!pinHo[i]) _ho[i] = Math.Min(_ho[i], _hi[i] + _w[i] * Ease);

        Vector2 Facade(int i)
        {
            var (p, nn) = At(i * _ds);
            return p + nn * Blend(shape.Depths, nn);
        }
    }

    /// <summary>
    /// Takes the real steps out of the ring, and nothing else: where the forecourt changes by no more than AlongSlope it keeps
    /// the ground it follows. A steeper step is cut down into the higher side, never filled up against the facade; only an
    /// opening (a pinned sample) raises it.
    /// </summary>
    private static void Even(float[] v, bool[] pinned, float[] apart)
    {
        int k = v.Length;
        // the lowest curve over (or highest under) a set of samples that changes by AlongSlope at most
        float[] Sweep(Func<int, float> from, bool down)
        {
            var r = new float[k];
            for (int i = 0; i < k; i++) r[i] = from(i);
            // twice each way round, so that nothing stops where the ring begins
            for (int pass = 0; pass < 4; pass++)
                for (int j = 0; j < k; j++)
                {
                    int i = pass < 2 ? j : k - 1 - j, was = (i + (pass < 2 ? k - 1 : 1)) % k;
                    float most = AlongSlope * apart[pass < 2 ? i : was];
                    r[i] = down ? Math.Min(r[i], r[was] + most) : Math.Max(r[i], r[was] - most);
                }
            return r;
        }
        var under = Sweep(i => v[i], true);
        var top = Sweep(i => pinned[i] ? v[i] : float.PositiveInfinity, true);
        var bottom = Sweep(i => pinned[i] ? v[i] : float.NegativeInfinity, false);
        for (int i = 0; i < k; i++)
            if (!pinned[i]) v[i] = bottom[i] <= top[i] ? Math.Clamp(under[i], bottom[i], top[i]) : (bottom[i] + top[i]) / 2;
        // two openings too close for their heights: an even slope from one to the other
        for (int pass = 0; pass < 400; pass++)
            for (int i = 0; i < k; i++)
                if (!pinned[i] && bottom[i] > top[i]) v[i] = (v[(i + k - 1) % k] + v[(i + 1) % k]) / 2;
        Rounded(v, pinned, apart);
    }

    /// <summary>
    /// No wedge: each bend of the ring rounded, twice, by a mean over <see cref="Round"/> metres of facade each way (so the
    /// ring gets no steeper, however far apart its samples lie), fading out towards an opening.
    /// </summary>
    private static void Rounded(float[] v, bool[] pinned, float[] apart)
    {
        int k = v.Length;
        var along = new float[k + 1];
        for (int i = 1; i <= k; i++) along[i] = along[i - 1] + apart[i % k];
        var gap = new float[k];
        for (int i = 0; i < k; i++) gap[i] = pinned[i] ? 0 : float.PositiveInfinity;
        for (int j = 0; j < 2 * k; j++) gap[j % k] = Math.Min(gap[j % k], gap[(j + k - 1) % k] + apart[j % k]);
        for (int j = 2 * k - 1; j >= 0; j--) gap[j % k] = Math.Min(gap[j % k], gap[(j + 1) % k] + apart[(j + 1) % k]);
        for (int pass = 0; pass < 2; pass++)
        {
            var was = (float[])v.Clone();
            float At(float q)
            {
                q = Mathf.PosMod(q, along[k]);
                int j = Array.BinarySearch(along, q);
                j = Math.Min(j < 0 ? ~j - 1 : j, k - 1);
                return Mathf.Lerp(was[j], was[(j + 1) % k], (q - along[j]) / Math.Max(1e-4f, along[j + 1] - along[j]));
            }
            for (int i = 0; i < k; i++)
            {
                if (pinned[i]) continue;
                const int Half = 6;
                float sum = 0;
                for (int j = -Half; j <= Half; j++) sum += At(along[i] + j * Round / Half);
                v[i] = Mathf.Lerp(was[i], sum / (2 * Half + 1), Math.Min(1, gap[i] / Round));
            }
        }
    }

    /// <summary>
    /// The forecourt's height at the facade, filled over a hollow against it (Palexpo's south-west, 6 m under the ground 8 m
    /// out): where its edge would stand more than <see cref="Ease"/> over it, it is raised to meet the edge, never past the
    /// side's level, and the ground outside is not cut down to the hollow.
    /// </summary>
    public static float Bridged(float inner, float edge, float width, float level) => Math.Max(inner, Math.Min(edge - width * Ease, level));

    /// <summary>
    /// A side door (#3144): straight in where the forecourt is at the concourse's level; else half the segment gets a flat
    /// floor inside at the outside ground and a flight to the club level or the concourse, nothing where neither has room.
    /// </summary>
    private Door PlanDoor(int side, float from, float to, bool evenBlocked = false)
    {
        float depth = _s.Depths[side], level = _level[side], slab = _s.SlabHeight[side];
        var facade = ByGate(side, (from + to) / 2, depth);
        // a raised gate's stair or ramp stands before this stretch of the facade: no door behind it
        foreach (var gate in Gates)
            if (gate.Side == side && gate.Access == Access.Raised && Extent(gate) is var (lo, high) && to > lo && from < high)
                return new Door(side, from, to, Access.Closed, Mouth(side, from, to), level, level);
        float apron = Apron(facade, Math.Min(1f, 1f / Math.Max(0.1f, Width(facade))));
        bool open = evenBlocked || !Blocked(side, from, to) && !Buried(side, (from + to) / 2, apron);
        if (open && Math.Abs(apron - LevelAt(facade)) <= 0.35f) return new Door(side, from, to, Access.Level, apron, level, level);
        float mid = (from + to) / 2, g = Mouth(side, mid, to);
        var shut = new Door(side, from, to, Access.Closed, g, level, level);
        if (!open) return shut;
        if (Math.Abs(g - level) <= 0.45f) return shut with { Access = Access.Level };
        if (to - mid < LeastDoor || !evenBlocked && Blocked(side, mid, to)) return shut;
        bool club = !float.IsNaN(slab);
        if (club && Math.Abs(g - slab) <= 0.45f) return new Door(side, mid, to, Access.Upper, g, level, slab);
        // down to the concourse only from above, or up to it from a ground close under it
        foreach (float target in ((float[])[level, slab]).Where(t => !float.IsNaN(t)).OrderBy(t => Math.Abs(g - t)))
        {
            bool up = target == slab && club;
            if (Math.Abs(g - target) > MostSteps || up && g < level) continue;
            float least = up ? _s.SlabFrom[side] + 0.5f : g < level && level != 0 ? RampEnd(depth) : Pin;
            float inner = depth - InsideFlat, foot = inner - Math.Abs(g - target) / FlightSlope;
            if (foot < least) continue;
            // a flight down from above runs under the lowest stand: a walker fits all the way
            if (!up && g > level && !Headroom(foot, target, inner, g)) continue;
            return new Door(side, mid, to, up ? Access.Upper : Access.Steps, g, level, target);
        }
        return shut;
    }

    /// <summary>Whether a walker fits under the lowest stand along a flight from (d0, y0) to (d1, y1).</summary>
    private bool Headroom(float d0, float y0, float d1, float y1)
    {
        var soffit = _s.Soffit;
        for (int i = 0; i + 1 < soffit.Length; i++)
        {
            var (a, b) = (soffit[i], soffit[i + 1]);
            for (float d = Math.Max(a.D, d0); d <= Math.Min(b.D, d1); d += 0.25f)
                if (Mathf.Lerp(a.Y, b.Y, (d - a.D) / (b.D - a.D)) - Mathf.Lerp(y0, y1, (d - d0) / (d1 - d0)) < 2.15f) return false;
        }
        return true;
    }

    /// <summary>The ground at a mouth in the facade, from <paramref name="from"/> to <paramref name="to"/> along the side.</summary>
    private float Mouth(int side, float from, float to)
    {
        float g = 0;
        const int Samples = 7;
        for (int i = 0; i < Samples; i++) g += _raw(ByGate(side, Mathf.Lerp(from, to, i / (Samples - 1f)), _s.Depths[side] + 1.5f));
        return g / Samples;
    }

    /// <summary>Whether a building stands within 1.5 m before a mouth in the facade.</summary>
    public bool Blocked(int side, float from, float to)
    {
        if (_building == null) return false;
        return !Clear(side, from, to, _s.Depths[side] + 0.3f, _s.Depths[side] + 1.5f);
    }

    /// <summary>Whether the ground stands higher before an opening than it is eased down from in the room there is (1 in 3).</summary>
    private bool Buried(int side, float x, float height) =>
        _raw(ByGate(side, x, _s.Depths[side] + WidthMax + Reach + EaseEasy)) - height > EaseEasy * Ease + 1;

    /// <summary>Whether no building stands on a stretch by a side, sampled every half metre.</summary>
    private bool Clear(int side, float x0, float x1, float d0, float d1)
    {
        if (_building == null) return true;
        int nx = Math.Max(1, (int)MathF.Ceiling((x1 - x0) * 2)), nd = Math.Max(1, (int)MathF.Ceiling((d1 - d0) * 2));
        for (int i = 0; i <= nx; i++)
            for (int j = 0; j <= nd; j++)
                if (Building(ByGate(side, Mathf.Lerp(x0, x1, (float)i / nx), Mathf.Lerp(d0, d1, (float)j / nd))) <= 0) return false;
        return true;
    }

    /// <summary>The floor in a side door's half, <paramref name="d"/> out: the concourse's, or down to the ground behind a door under it.</summary>
    public float DoorFloor(Door door, float d)
    {
        float floor = Along(d, Straight(door.Side).Out);
        if (door.Access != Access.Steps || door.Outer >= door.Level) return floor;
        float inner = _s.Depths[door.Side] - InsideFlat, start = inner - (door.Level - door.Outer) / FlightSlope;
        return d <= start ? floor : d >= inner ? door.Outer : Mathf.Lerp(floor, door.Outer, (d - start) / (inner - start));
    }

    /// <summary>The side door whose half a point of the concourse is in, or null.</summary>
    private Door? DoorAt(Vector2 uv, float margin)
    {
        foreach (var door in Doors)
        {
            if (!door.Split || door.Outer >= door.Level) continue;
            var (centre, tan, n, _) = Straight(door.Side);
            float along = (uv - centre).Dot(tan);
            if ((uv - centre).Dot(n) > 0 && along > door.From - margin && along < door.To + margin) return door;
        }
        return null;
    }

    /// <summary>How far along its side a gate reaches, its stair and ramp with it.</summary>
    public (float From, float To) Extent(Gate gate)
    {
        float lo = -_s.GateWidth / 2, hi = _s.GateWidth / 2;
        foreach (var run in gate.Runs)
        {
            float end = run.Profile[^1].X;
            if (run.Sign < 0) lo = Math.Min(lo, -end);
            else hi = Math.Max(hi, end);
        }
        return (lo, hi);
    }

    /// <summary>Whether a point <paramref name="margin"/> wide stands in front of an open gate (its opening, its landing) or side door.</summary>
    public bool InGate(Vector2 uv, float margin)
    {
        foreach (var gate in Gates)
        {
            if (gate.Access == Access.Closed) continue;
            var (centre, tan, n, _) = Straight(gate.Side);
            if ((uv - centre).Dot(n) > 0 && Math.Abs((uv - centre).Dot(tan)) < _s.GateWidth / 2 + margin) return true;
        }
        foreach (var door in Doors)
        {
            if (door.Access == Access.Closed) continue;
            var (centre, tan, n, _) = Straight(door.Side);
            float along = (uv - centre).Dot(tan);
            if ((uv - centre).Dot(n) > 0 && along > door.From - margin && along < door.To + margin) return true;
        }
        return false;
    }

    // ---- the seating front -----------------------------------------------------------------------

    private float Perimeter => 4 * (_s.HalfU - _s.Corner) + 4 * (_s.HalfV - _s.Corner) + MathF.Tau * _s.Corner;

    /// <summary>A side's straight: its middle on the seating front, the way along it, out, and half its length.</summary>
    public (Vector2 Centre, Vector2 Along, Vector2 Out, float Half) Straight(int side) => side switch
    {
        0 => (new Vector2(0, -_s.HalfV), new Vector2(1, 0), new Vector2(0, -1), _s.HalfU - _s.Corner),
        1 => (new Vector2(_s.HalfU, 0), new Vector2(0, 1), new Vector2(1, 0), _s.HalfV - _s.Corner),
        2 => (new Vector2(0, _s.HalfV), new Vector2(-1, 0), new Vector2(0, 1), _s.HalfU - _s.Corner),
        _ => (new Vector2(-_s.HalfU, 0), new Vector2(0, -1), new Vector2(-1, 0), _s.HalfV - _s.Corner),
    };

    /// <summary>A value per side, blended round the corners by the normal's squares, as the facade's depth.</summary>
    private static float Blend(float[] sides, Vector2 n)
    {
        static float Sq(float x) => x > 0 ? x * x : 0f;
        return sides[0] * Sq(-n.Y) + sides[1] * Sq(n.X) + sides[2] * Sq(n.Y) + sides[3] * Sq(-n.X);
    }

    /// <summary>A point's distance out from the seating front (negative inside), the front's normal there and the way round to it.</summary>
    public (float D, Vector2 Normal, float S) Locate(Vector2 p)
    {
        float rc = _s.Corner, a = 2 * (_s.HalfU - rc), b = 2 * (_s.HalfV - rc), arc = rc * MathF.PI / 2;
        float qx = Math.Abs(p.X) - a / 2, qy = Math.Abs(p.Y) - b / 2;
        float sx = p.X < 0 ? -1 : 1, sy = p.Y < 0 ? -1 : 1;
        if (qx > 0 && qy > 0)
        {
            float len = MathF.Sqrt(qx * qx + qy * qy);
            var n = new Vector2(sx * qx / len, sy * qy / len);
            float ang = MathF.Atan2(n.Y, n.X);
            float s = sx > 0 && sy < 0 ? a + rc * (ang + MathF.PI / 2) : sx > 0 ? a + arc + b + rc * ang
                : sy > 0 ? 2 * a + 2 * arc + b + rc * (ang - MathF.PI / 2) : 2 * a + 3 * arc + 2 * b + rc * (ang + MathF.PI);
            // the bowl's corners are chords: the distance out is measured across the one the point is by, as the floor lies
            float step = MathF.PI / 2 / CornerSegments, mid = (MathF.Floor(ang / step) + 0.5f) * step;
            float across = (sx * qx * MathF.Cos(mid) + sy * qy * MathF.Sin(mid)) / MathF.Cos(step / 2);
            return (across - rc, n, s);
        }
        float x = Math.Clamp(p.X, -a / 2, a / 2), y = Math.Clamp(p.Y, -b / 2, b / 2);
        if (qx > qy)
            return (Math.Abs(p.X) - _s.HalfU, new Vector2(sx, 0), sx > 0 ? a + arc + (y + b / 2) : 2 * a + 3 * arc + b + (b / 2 - y));
        return (Math.Abs(p.Y) - _s.HalfV, new Vector2(0, sy), sy < 0 ? x + a / 2 : a + 2 * arc + b + (a / 2 - x));
    }

    /// <summary>The point of the seating front <paramref name="s"/> round it from the north side's west end, and its normal.</summary>
    private (Vector2 P, Vector2 N) At(float s)
    {
        float rc = _s.Corner, arc = rc * MathF.PI / 2;
        s = Mathf.PosMod(s, Perimeter);
        for (int side = 0; side < 4; side++)
        {
            var (centre, tan, n, half) = Straight(side);
            if (s <= 2 * half) return (centre + tan * (s - half), n);
            s -= 2 * half;
            if (s < arc)
            {
                var corner = centre + tan * half - n * rc;
                float ang = n.Angle() + s / Math.Max(1e-3f, rc);
                var cn = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
                return (corner + cn * rc, cn);
            }
            s -= arc;
        }
        return (new Vector2(-_s.HalfU + rc, -_s.HalfV), new Vector2(0, -1));
    }

    private float Ring(float[] v, float s)
    {
        float t = s / _ds;
        int i = (int)MathF.Floor(t);
        float f = t - i;
        int k = v.Length;
        i = ((i % k) + k) % k;
        return v[i] + (v[(i + 1) % k] - v[i]) * f;
    }

    // ---- the floor, the forecourt, the ground ----------------------------------------------------

    private static float RampEnd(float depth) => Math.Max(Pin + 1, Math.Min(depth - 6, 0.8f * depth));

    public float DepthAt(Vector2 uv) => Blend(_s.Depths, Locate(uv).Normal);

    public float LevelAt(Vector2 uv) => Blend(_level, Locate(uv).Normal);

    /// <summary>The floor's break points along a station's normal <paramref name="n"/>: the same count everywhere, so strips share edges.</summary>
    public float[] FloorSteps(Vector2 n)
    {
        float depth = Blend(_s.Depths, n), end = RampEnd(depth), from = Math.Min(Pin, end);
        return [0, from, (from + end) / 2, end, Mathf.Lerp(end, depth, 1 / 3f), Mathf.Lerp(end, depth, 2 / 3f), depth];
    }

    /// <summary>The forecourt's width outside the facade here.</summary>
    public float Width(Vector2 uv) => Ring(_w, Locate(uv).S);

    /// <summary>The concourse floor: the pitch at the seating front, running evenly to the side's level (and down behind a low side door).</summary>
    public float Floor(Vector2 uv)
    {
        var (d, n, _) = Locate(uv);
        return d > 0 && DoorAt(uv, -0.01f) is { } door ? DoorFloor(door, d) : Floor(d, n);
    }

    private float Floor(float d, Vector2 n)
    {
        // round a corner, on the very triangles the floor is swept in between the chord's two stations
        const float Step = MathF.PI / 2 / CornerSegments;
        if (d <= 0 || Math.Abs(n.X) < 1e-4f || Math.Abs(n.Y) < 1e-4f) return Along(d, n);
        float chord = MathF.Floor(MathF.Atan2(n.Y, n.X) / Step);
        Vector2 na = Vector2.Right.Rotated(chord * Step), nb = Vector2.Right.Rotated((chord + 1) * Step);
        var centre = new Vector2(MathF.Sign(n.X) * (_s.HalfU - _s.Corner), MathF.Sign(n.Y) * (_s.HalfV - _s.Corner));
        float[] a = FloorSteps(na), b = FloorSteps(nb);
        // the point, from its distance across the chord and the way round
        float rc = _s.Corner, out_ = (rc + d) * MathF.Cos(Step / 2), side = out_ * MathF.Tan(MathF.Atan2(n.Y, n.X) - (chord + 0.5f) * Step);
        var mid = Vector2.Right.Rotated((chord + 0.5f) * Step);
        var p = centre + mid * out_ + mid.Orthogonal() * -side;
        for (int k = 0; k + 1 < a.Length; k++)
        {
            Vector2 a0 = centre + na * (rc + a[k]), a1 = centre + na * (rc + a[k + 1]), b0 = centre + nb * (rc + b[k]), b1 = centre + nb * (rc + b[k + 1]);
            float ya0 = Along(a[k], na), ya1 = Along(a[k + 1], na), yb0 = Along(b[k], nb), yb1 = Along(b[k + 1], nb);
            if (On(p, a0, b0, b1, ya0, yb0, yb1) is { } y) return y;
            if (On(p, a0, b1, a1, ya0, yb1, ya1) is { } z) return z;
        }
        return Along(d, n);

        static float? On(Vector2 p, Vector2 a, Vector2 b, Vector2 c, float ya, float yb, float yc)
        {
            float det = (b - a).Cross(c - a);
            if (Math.Abs(det) < 1e-6f) return null;
            float v = (p - a).Cross(c - a) / det, w = (b - a).Cross(p - a) / det;
            return v < -1e-4f || w < -1e-4f || v + w > 1.0001f ? null : ya + (yb - ya) * v + (yc - ya) * w;
        }
    }

    private float Along(float d, Vector2 n)
    {
        if (d <= 0) return 0;
        float level = Blend(_level, n), end = RampEnd(Blend(_s.Depths, n));
        // going down, only past the ground pinned to the pitch: it would show through the floor
        float from = level < 0 ? Pin : 0;
        return d <= from ? 0 : d >= end ? level : level * (d - from) / (end - from);
    }

    /// <summary>The forecourt's surface <paramref name="t"/> of the way out from the facade to its edge.</summary>
    public float Apron(Vector2 uv, float t)
    {
        float s = Locate(uv).S;
        return Mathf.Lerp(Ring(_hi, s), Ring(_ho, s), t);
    }

    /// <summary>
    /// The ground at a point, <paramref name="y"/> before the stadium (over the pitch): flat on the pitch, under the floor and
    /// the forecourt, and past it eased up from the forecourt's edge (never steeper beside a road or a building than
    /// <see cref="BySolid"/> from it: they keep their ground). NaN stays.
    /// </summary>
    public float Graded(Vector2 uv, float y)
    {
        float far = _maxDepth + WidthMax + Reach + EaseReach;
        if (float.IsNaN(y) || Math.Abs(uv.X) > _s.HalfU + far || Math.Abs(uv.Y) > _s.HalfV + far) return y;
        var (d, n, s) = Locate(uv);
        if (d <= Pin) return d <= 0 ? 0f : -0.04f;
        float depth = Blend(_s.Depths, n), w = Ring(_w, s);
        // out to a lattice triangle past the forecourt's edge: none of its corners may carry it over the paving
        // (the edge as far out as it is anywhere in reach: the width changes beside a street or a building)
        if (d > depth + w + Reach)
        {
            float wide = w;
            for (float along = -Reach; along <= Reach + 0.01f; along += Reach / 4) wide = Math.Max(wide, Ring(_w, s + along));
            if (d > depth + wide + Reach)
            {
                // (up to anything in the end, so that nothing steps at the reach's end)
                float past = d - depth - wide - Reach, late = Math.Max(0f, past - EaseSteep);
                float eased = Strip(s, Ring(_w, s) + Reach) - 0.05f + Ease * past + (Bank - Ease) * Math.Max(0f, past - EaseEasy) + 8 * late * late;
                // rounded where the bank meets the bare ground: a lattice crease there saws
                float round = Math.Max(0f, Rounding - Math.Abs(eased - y)) / Rounding;
                float to = Math.Min(y, eased) - round * round * Rounding / 4;
                if (!(to < y)) return y;
                return Math.Min(y, Math.Max(to, y - BySolid * Math.Max(0f, Math.Min(Road(uv), Building(uv)) - 0.5f)));
            }
        }
        if (d <= depth)
        {
            y = Math.Min(y, Floor(d, n) - 0.15f);
            if (DoorAt(uv, Reach) is { } door) y = Math.Min(y, DoorFloor(door, d + Reach) - 0.15f);
            // a corner of a triangle under the facade: kept under the strip outside it too
            if (d <= depth - Reach) return y;
        }
        // under the strip and past it, on its own slope (carried on past its edge): the ground meets the paving's edge in one
        // line, not in a saw
        if (w >= Cell && d > depth + Math.Min(Cell, w - 0.3f)) return Math.Min(y, Strip(s, d - depth) - (d > depth + w ? 0.22f : 0.24f));
        // the lowest the strip is anywhere a triangle from here can reach, out to its edge past it
        float surface = float.MaxValue;
        for (float along = -Reach; along <= Reach + 0.01f; along += Reach / 4)
        {
            float hi = Ring(_hi, s + along), ho = Ring(_ho, s + along), there = Ring(_w, s + along);
            float t0 = Math.Clamp((d - Reach - depth) / there, 0f, 1f), t1 = Math.Clamp((d + Reach - depth) / there, 0f, 1f);
            // past a strip narrower than a cell, a corner holds the whole triangle down: under its inner edge too (the skirt covers it)
            float past = there < Cell ? Math.Max(ho - 0.5f, Math.Min(hi, ho)) : ho;
            surface = Math.Min(surface, d > depth + w ? past : Math.Min(Mathf.Lerp(hi, ho, t0), Mathf.Lerp(hi, ho, t1)));
        }
        // against a building there is no strip to hold the cut off the floor: a corner in it goes down with the floor
        if (d > depth && d <= depth + Reach && w < Cell && Building(uv) <= Cell) return Math.Min(y, Math.Min(surface, Blend(_level, n)) - 0.15f);
        if (d > depth + w || d <= depth) return Math.Min(y, surface - 0.05f);
        // ground high outside: its cut is a cell outside the facade, under the forecourt, not inside the concourse floor
        if (d <= depth + Math.Min(Cell, w - 0.3f)) surface = Math.Min(surface, Blend(_level, n));
        return Math.Min(y, surface - 0.15f);
    }

    /// <summary>
    /// The forecourt's surface <paramref name="t"/> metres out from the facade at <paramref name="s"/> round the ring, the
    /// lowest a lattice cell round: past its edge uphill on its own slope (a triangle's worth of it at most); a narrow
    /// strip's, held down.
    /// </summary>
    private float Strip(float s, float t)
    {
        float least = float.MaxValue;
        for (float along = -Reach; along <= Reach + 0.01f; along += Reach / 4)
        {
            float there = Ring(_w, s + along), hi = Ring(_hi, s + along), ho = Ring(_ho, s + along);
            least = Math.Min(least, there < Cell ? Math.Max(ho - 0.5f, Math.Min(hi, ho))
                : t <= there ? Mathf.Lerp(hi, ho, t / there) : ho + Math.Max(0f, ho - hi) / there * Math.Min(t - there, Reach));
        }
        return least;
    }

    /// <summary>1 m under the lowest ground, bare or graded, sampled every 2 m from <paramref name="a"/> to <paramref name="b"/>.</summary>
    public float Bottom(Vector2 a, Vector2 b)
    {
        int n = Math.Max(1, (int)MathF.Ceiling(a.DistanceTo(b) / 2));
        float low = float.MaxValue;
        for (int i = 0; i <= n; i++)
        {
            var p = a.Lerp(b, (float)i / n);
            float y = _raw(p);
            low = Math.Min(low, Math.Min(y, Graded(p, y)));
        }
        return low - 1f;
    }

    // ---- the gates -------------------------------------------------------------------------------

    /// <summary>A point by a side's gate: <paramref name="x"/> along the side from its middle, <paramref name="d"/> out from the seating front.</summary>
    public Vector2 ByGate(int side, float x, float d)
    {
        var (centre, tan, n, _) = Straight(side);
        return centre + tan * x + n * d;
    }

    /// <summary>Where a raised gate's stair and ramp begin, out from the seating front: past the pillars.</summary>
    public float BandFrom(int side) => _s.Depths[side] + _s.PillarDepth + 0.2f;

    /// <summary>A landing's depth past the pillars: 3.5 m, narrowed (to 2 at least) where a carriageway is close.</summary>
    private float Band(int side)
    {
        if (_road == null) return LandingDepth;
        float half = Straight(side).Half, near = float.PositiveInfinity;
        for (float x = -half; x <= half; x += 2) near = Math.Min(near, _road(ByGate(side, x, _s.Depths[side])));
        return Math.Clamp(near - (_s.PillarDepth + 0.2f) - 0.2f, LeastBand, LandingDepth);
    }

    private Gate[] PlanGates()
    {
        var gates = _s.Gates.Select(side => PlanGate(side)).ToArray();
        if (gates.Length == 0 || gates.Any(g => g.Access != Access.Closed)) return gates;
        // one way in at least: the gate nearest the pitch's level, a free mouth first, gets in even past a building or with steps
        foreach (int i in Enumerable.Range(0, gates.Length)
                     .OrderBy(i => Blocked(gates[i].Side, -_s.GateWidth / 2, _s.GateWidth / 2)).ThenBy(i => Math.Abs(gates[i].Outer)))
        {
            var g = gates[i];
            float slab = _s.SlabHeight[g.Side];
            float target = Math.Abs(g.Outer - slab) < Math.Abs(g.Outer - g.Level) ? slab : g.Level;
            var forced = PlanGate(g.Side, evenBlocked: true);
            if (forced.Access == Access.Closed) forced = g.Outer < g.Level ? Raised(g.Side, g.Outer, g.Level) : Flight(g.Side, g.Outer, g.Level, target);
            if (forced.Access == Access.Closed) continue;
            gates[i] = forced with { Forced = true };
            break;
        }
        return gates;
    }

    private Gate PlanGate(int side, bool evenBlocked = false)
    {
        float depth = _s.Depths[side], level = _level[side], g = Mouth(side, -_s.GateWidth / 2, _s.GateWidth / 2);
        var closed = new Gate(side, Access.Closed, g, level, level, false, []);
        if (!evenBlocked && (Blocked(side, -_s.GateWidth / 2, _s.GateWidth / 2) || Buried(side, 0, g))) return closed;
        if (Math.Abs(g - level) <= 0.45f) return new Gate(side, Access.Level, g, level, level, false, []);
        if (g < level) return Raised(side, g, level);
        float slab = _s.SlabHeight[side];
        if (Math.Abs(g - slab) <= 2.6f && Flight(side, g, level, slab) is { Access: not Access.Closed } up) return up;
        foreach (var walk in _s.Walkways.Where(w => w.Side == side && Math.Abs(g - w.Y) <= 2.6f).OrderBy(w => Math.Abs(g - w.Y)))
            if (OntoWalkway(walk, g, level) is { } over) return over;
        return g - level <= MostSteps ? Flight(side, g, level, level) : closed;
    }

    /// <summary>
    /// From high ground onto a walkway between the upper tiers (#3144): an opening at the outside ground, a floor inside,
    /// a flight and a deck under the next tier out to the walkway. Null where the flight or the headroom does not fit.
    /// </summary>
    private Gate? OntoWalkway(Walkway walk, float g, float level)
    {
        float depth = _s.Depths[walk.Side], inner = depth - InsideFlat, end = inner - Math.Abs(g - walk.Y) / FlightSlope;
        if (end < walk.D) return null;
        for (float d = walk.D; d <= Math.Min(depth, walk.End); d += 0.25f)
        {
            float floor = d >= inner ? g : d <= end ? walk.Y : Mathf.Lerp(walk.Y, g, (d - end) / (inner - end));
            if (walk.Ceiling + walk.Slope * (d - walk.D) - floor < 2.15f) return null;
        }
        return new Gate(walk.Side, Access.Upper, g, level, walk.Y, false, [], Deck: walk.D);
    }

    /// <summary>An opening at the outside ground, a flat floor inside and a flight to <paramref name="target"/>; closed where it has no room.</summary>
    private Gate Flight(int side, float g, float level, float target)
    {
        float depth = _s.Depths[side], run = Math.Abs(g - target) / FlightSlope;
        bool club = target == _s.SlabHeight[side];
        float least = club ? _s.SlabFrom[side] + 0.5f : Pin;
        return depth - InsideFlat - run < least
            ? new Gate(side, Access.Closed, g, level, level, false, [])
            : new Gate(side, club ? Access.Upper : Access.Steps, g, level, target, false, []);
    }

    /// <summary>A landing over the gate and runs along the facade down to the ground: off any building, on a narrower band if need be.</summary>
    private Gate Raised(int side, float g, float level)
    {
        var gate = new Gate(side, Access.Closed, g, level, level, false, []);
        foreach (float band in ((float[])[Band(side), LeastBand]).Distinct())
        {
            float from = BandFrom(side), width = Math.Min(MaxRunWidth, band), half = _s.GateWidth / 2;
            if (!Clear(side, -half, half, _s.Depths[side] + 0.3f, from + band)) continue;
            Run? ramp = null;
            foreach (float slope in (float[])[RampSlope, RampSteep])
            {
                foreach (int sign in (int[])[-1, 1])
                    if ((ramp = RunAlong(side, sign, level, from, width, slope, stair: false)) != null) break;
                if (ramp != null) break;
            }
            var runs = new List<Run>();
            if (ramp != null) runs.Add(ramp);
            foreach (int sign in (int[])[1, -1])
                if (runs.All(r => r.Sign != sign) && RunAlong(side, sign, level, from, width, StairSlope, stair: true) is { } stair) runs.Add(stair);
            if (runs.Count > 0) return gate with { Access = Access.Raised, Runs = [.. runs], Band = band };
        }
        return gate;
    }

    /// <summary>A run from the landing's edge along the facade down to the ground it meets; null when the straight is too short or a building is in its way.</summary>
    private Run? RunAlong(int side, int sign, float level, float from, float width, float slope, bool stair)
    {
        float d = from + width / 2;
        float half = _s.GateWidth / 2, room = Straight(side).Half;
        float flight = StairFlightRise / StairSlope, period = flight + StairRest;
        float Height(float t) => !stair ? level - t * slope
            : level - StairSlope * ((int)(t / period) * flight + Math.Min(t % period, flight));
        float Ground(float t) => _raw(ByGate(side, sign * (half + t), d));
        var profile = new List<Vector2> { new(half, level) };
        for (float t = 0.25f; half + t <= room; t += 0.25f)
        {
            float x = sign * (half + t);
            if (Building(ByGate(side, x, from)) <= 0 || Building(ByGate(side, x, d)) <= 0 || Building(ByGate(side, x, from + width)) <= 0) return null;
            if (Height(t) > Ground(t)) continue;
            float lo = t - 0.25f, hi = t;
            for (int i = 0; i < 8; i++)
            {
                float mid = (lo + hi) / 2;
                if (Height(mid) > Ground(mid)) lo = mid;
                else hi = mid;
            }
            // the stair's kinks before the foot
            if (stair)
                for (float at = 0; at < hi; at += period)
                {
                    if (at + flight < hi) profile.Add(new(half + at + flight, Height(at + flight)));
                    if (at + period < hi) profile.Add(new(half + at + period, Height(at + period)));
                }
            profile.Add(new(half + hi, Ground(hi)));
            return new Run(sign, stair, [.. profile]);
        }
        return null;
    }
}

namespace UnitSport.Tools.RoadGen.Layout;

using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// What a block's planning keeps from one time it is planned to the next (#2980): a merge made, grown or taken back, a ring laid apart
/// or a node capped plans the whole block again, and few junctions of it change. A core and the room beside an arm are pure
/// functions of the junction (or the street) and of what stands still while the block is planned (the network, the buildings, the
/// ground, the written lines), so each is kept under <b>every value its planner reads</b> and looked up by them. Nothing says which
/// junctions a change reaches: one it reached has other values, and is planned. The tiles are byte for byte those of planning every
/// junction each time (<c>PlanReuseTests</c>, <c>--plan-whole</c>).
/// </summary>
/// <remarks>One block's, never shared: not made for several threads.</remarks>
public sealed class PlanReuse
{
    /// <summary>
    /// The arm's and the junction's values no core planner reads, each with why it may be left out of the key: a new one must be put in
    /// <see cref="Key(JunctionPlan, IReadOnlyDictionary{int, JunctionPlan}?)"/> or here (<c>PlanReuseTests</c>).
    /// </summary>
    public static readonly IReadOnlySet<string> LeftOut = new HashSet<string>
    {
        // what the mouth section was fitted from: the planners read the fitted one (Mouth)
        "ArmPlan.Wants", "ArmPlan.Wanted", "ArmPlan.Base", "ArmPlan.Room", "ArmPlan.Openings", "ArmPlan.Sizes", "ArmPlan.SizeTried", "ArmPlan.Split",
        "ArmPlan.KeepsStreet", "ArmPlan.Exit", "ArmPlan.HasLeft", "ArmPlan.HasRight",
        // how it was fitted, for the reports
        "ArmPlan.Steps", "ArmPlan.FitSteps", "ArmPlan.SidewalkHeld", "ArmPlan.MouthDrift",
        // the street past the mouth and its transition, planned after the cores
        "ArmPlan.Length", "ArmPlan.StreetLength", "ArmPlan.MouthShift", "ArmPlan.MergedWith", "ArmPlan.Transition", "ArmPlan.TransitionRoom", "ArmPlan.FarArm",
        "ArmPlan.StreetOn", "ArmPlan.Internal", "ArmPlan.InsideLights",
        // (#2930) the street beyond a held arm's seam: read by the transition planner, after the cores
        "ArmPlan.Beyond",
        // the other values said another way
        "ArmPlan.RingHeading", "JunctionPlan.Nodes",
        // what is made of the core
        "JunctionPlan.Core", "JunctionPlan.Settled", "JunctionPlan.NotWritten", "JunctionPlan.CoresOverlap", "JunctionPlan.CoreFails", "JunctionPlan.Exterior",
        // today's cap, for the comparisons, and the block's bookkeeping
        "JunctionPlan.OldOutline", "JunctionPlan.OldArea", "JunctionPlan.OldSteepest", "JunctionPlan.OldTight", "JunctionPlan.OldAreaToMouths",
        "JunctionPlan.Beyond",
    };

    private readonly Dictionary<byte[], JunctionCore> _cores = new(Bytes.Same);
    private readonly Dictionary<(int Link, bool AtEnd, double From, double Reach, bool Left, bool Right), ArmRoom> _rooms = new();
    private readonly Dictionary<RoundaboutShaper.Ring, int> _rings = new(ReferenceEqualityComparer.Instance);

    /// <summary>Cores planned, and taken as planned before.</summary>
    public int Planned { get; private set; }
    public int Reused { get; private set; }

    /// <summary>The junction's core: as planned before for the same values, a copy of its own, else by <paramref name="plan"/>.</summary>
    /// <param name="alone">The members' own plans, for a merged junction's (<see cref="MergedCore"/>).</param>
    public JunctionCore Core(JunctionPlan jp, IReadOnlyDictionary<int, JunctionPlan>? alone, Func<JunctionCore> plan)
    {
        var key = Key(jp, alone);
        if (_cores.TryGetValue(key, out var kept))
        {
            Reused++;
            return kept.Copy();
        }
        Planned++;
        var core = plan();
        _cores[key] = core.Copy();   // (the block settles, lifts and paints the one it is given)
        return core;
    }

    /// <summary>The room beside a street from <paramref name="from"/> m past today's trim at one end, as far as <paramref name="reach"/>:
    /// as measured before, else by <paramref name="measure"/> (never changed once made).</summary>
    /// <param name="left">The street's section has a sidewalk on its left (<paramref name="right"/>: right), so none is kept for it.</param>
    public ArmRoom Room(int link, bool atEnd, double from, double reach, bool left, bool right, Func<ArmRoom> measure)
    {
        var key = (link, atEnd, from, reach, left, right);
        return _rooms.TryGetValue(key, out var kept) ? kept : _rooms[key] = measure();
    }

    /// <summary>Every value <see cref="CorePlanner"/>, <see cref="MergedCore"/> and <see cref="RoundaboutCore"/> read of a junction, bit for bit.</summary>
    public byte[] Key(JunctionPlan jp, IReadOnlyDictionary<int, JunctionPlan>? alone)
    {
        var bytes = new MemoryStream(1024);
        using var w = new BinaryWriter(bytes);
        w.Write(jp.Node);
        w.Write(jp.Centre.X);
        w.Write(jp.Centre.Y);
        w.Write(jp.Lights);
        w.Write(jp.Local);
        w.Write(jp.CentreLineThrough);
        w.Write(jp.EdgeGuides);
        w.Write(jp.HighSpeed);
        w.Write(jp.SlabGuards);
        w.Write(jp.Apron);
        w.Write(jp.MainArms.Length);
        foreach (int arm in jp.MainArms) w.Write(arm);
        w.Write(jp.Arms.Count);
        foreach (var a in jp.Arms)
        {
            Street(w, a);
            w.Write(a.Arm);
            Write(w, a.Mouth);
            w.Write(a.Reach);
            w.Write(a.OldTrim);
            w.Write(a.Ring ?? double.NaN);
            // (#2930) the mapped crossing the mouth is held at, and whether a failed core let it go
            w.Write(a.CrossingHold);
            w.Write(a.ReleaseHold);
            w.Write(a.LoopPartner);   // (#3201)
            w.Write(a.EdgeLines is not null);
            if (a.EdgeLines is var (left, right)) { w.Write(left); w.Write(right); }
            w.Write(a.Toward.Count);
            foreach (var (move, to) in a.Toward) { w.Write((int)move); w.Write(to); }
            w.Write(a.TowardAll.Count);
            foreach (var (move, all) in a.TowardAll)
            {
                w.Write((int)move);
                w.Write(all.Count);
                foreach (int to in all) w.Write(to);
            }
        }
        w.Write(jp.Merged is not null);
        if (jp.Merged is { } merged)
        {
            w.Write(merged.Ring is { } ring ? _rings.TryGetValue(ring, out int id) ? id : _rings[ring] = _rings.Count : -1);
            w.Write(merged.Members?.Count ?? -1);
            w.Write(alone is not null);
            foreach (int node in merged.Members ?? new HashSet<int>())
            {
                w.Write(node);
                // the member by itself: where it lies and the streets it lies on (MergedCore gives them the merged plan's sections)
                if (alone is null || !alone.TryGetValue(node, out var p)) { w.Write(-1); continue; }
                w.Write(p.Merged is null ? p.Arms.Count : -2);
                w.Write(p.Centre.X);
                w.Write(p.Centre.Y);
                foreach (var a in p.Arms) Street(w, a);
            }
        }
        w.Flush();
        return bytes.ToArray();
    }

    /// <summary>The arm's street, as it is whatever is planned (its axis is its link's, seen from that end).</summary>
    private static void Street(BinaryWriter w, ArmPlan a)
    {
        w.Write(a.LinkId);
        w.Write(a.AtEnd);
        w.Write(a.Heading);
        w.Write(a.Major);
        w.Write(a.Lane);   // (#3241)
        w.Write(a.Ramp);   // (#3330)
        w.Write(a.Twin);   // (#3241)
        w.Write(a.Axis?.Length ?? double.NaN);
        Write(w, a.Normal);
    }

    private static void Write(BinaryWriter w, Section s)
    {
        w.Write(s.CarriagewayLeft);
        w.Write(s.KerbLeftCm);
        w.Write(s.KerbRightCm);
        w.Write(s.Strips.Count);
        foreach (var x in s.Strips)
        {
            w.Write((int)x.Kind);
            w.Write(x.Width);
            w.Write((int)x.Way);
            w.Write((int)x.Moves);
            w.Write(x.Id);
            w.Write(x.SharedWithBikes);
            w.Write((int)x.Stop);
        }
    }

    private sealed class Bytes : IEqualityComparer<byte[]>
    {
        public static readonly Bytes Same = new();
        public bool Equals(byte[]? a, byte[]? b) => a.AsSpan().SequenceEqual(b);
        public int GetHashCode(byte[] of)
        {
            var hash = new HashCode();
            hash.AddBytes(of);
            return hash.ToHashCode();
        }
    }
}

using System.Text;
using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Tools.TerminalPlans;

/// <summary>
/// What a terminal has, in numbers a person can judge (`PLANS_SURVEY=1`): its rooms and counters against the passengers it is sized for, the
/// floor nothing stands on, where a way leads to nothing, and the longest walks.
/// </summary>
public static class Survey
{
    /// <summary>Floor further than this from anything a passenger goes to is empty; a pocket of it with one way in is a dead end.</summary>
    private const float Near = 6, Far = 14;

    public static string Of(TerminalPlan p, TerminalInput input)
    {
        var o = new StringBuilder();
        var walk = new TerminalWalk(p);
        float peak = p.PeakPassengers;
        o.Append(FormattableString.Invariant($"   = {p.Role} {p.Outline.Area:F0} m2 x {p.Levels.Count(l => !l.Mezzanine)}, peak {peak:F0} pax/h, stands {input.Stands.Count(s => s.Contact)} contact {input.Stands.Count(s => !s.Contact)} remote, gates {p.Gates.Count(g => g.Contact)} + {p.Gates.Count(g => !g.Contact)} bus, bridges {p.Anchors.Count(a => a.Kind == AnchorKind.BridgeDoor)}, seats of the aircraft {input.Stands.Sum(s => s.Seats)}\n"));
        foreach (var land in p.Zones.Select(z => z.Land).Distinct().OrderBy(l => l ?? "", StringComparer.Ordinal))
        {
            if (p.Second != null) o.Append($"   = country {land ?? p.Second.Home}\n");
            o.Append("   = rooms: " + string.Join(", ", p.Zones.Where(z => z.Land == land && !z.Patch).GroupBy(z => (z.Kind, z.Access)).OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Access)
                .Select(g => FormattableString.Invariant($"{g.Key.Kind}/{g.Key.Access} {g.Count()} ({g.Sum(z => z.Area):F0} m2)"))) + "\n");
            o.Append("   = things: " + string.Join(", ", p.Anchors.Where(a => p.Zones[a.Zone].Land == land && a.Kind is not (AnchorKind.Sign or AnchorKind.Speaker or AnchorKind.Queue)).GroupBy(a => (a.Kind, p.Zones[a.Zone].Access)).OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Access)
                .Select(g => g.Key.Kind == AnchorKind.Belt ? FormattableString.Invariant($"Belt/{g.Key.Access} {g.Count()} ({string.Join("+", g.Select(a => a.D.ToString("F0")))} m)")
                    : g.Key.Kind == AnchorKind.Seat ? FormattableString.Invariant($"Seat/{g.Key.Access} {g.Sum(a => Math.Max(1, (int)MathF.Round(a.W / TerminalNorms.SeatPitch)))} in {g.Count()}")
                    : $"{g.Key.Kind}/{g.Key.Access} {g.Count()}")) + "\n");
        }
        Floor(p, walk, o);
        Walks(p, walk, o);
        return o.ToString();
    }

    private static void Floor(TerminalPlan p, TerminalWalk walk, StringBuilder o)
    {
        const float C = 1;
        var min = p.Outline.Min;
        int w = (int)((p.Outline.Max.X - min.X) / C) + 1, h = (int)((p.Outline.Max.Y - min.Y) / C) + 1;
        foreach (var level in p.Levels)
        {
            int l = level.Index;
            Vector2 At(int k) => min + new Vector2((k % w + 0.5f) * C, (k / w + 0.5f) * C);
            // the floor of the passengers' halls, and what draws somebody there: a thing, a room's door, a gate, a lounge's floor
            var zone = new int[w * h];
            for (int k = 0; k < zone.Length; k++) zone[k] = walk.Free(l, At(k)) ? p.ZoneAt(l, At(k)) : -1;
            bool Open(int k) => zone[k] >= 0 && p.Zones[zone[k]].Access != Access.Staff && (p.Zones[zone[k]].IsHall || p.Zones[zone[k]].Patch);
            var near = Enumerable.Repeat(int.MaxValue, w * h).ToArray();
            var queue = new Queue<int>();
            void Seed(Vector2 at, float r)
            {
                for (float y = at.Y - r; y <= at.Y + r; y += C)
                    for (float x = at.X - r; x <= at.X + r; x += C)
                        if ((int)((x - min.X) / C) is >= 0 and var i && i < w && (int)((y - min.Y) / C) is >= 0 and var j && j < h && j * w + i is var k && Open(k) && near[k] != 0) { near[k] = 0; queue.Enqueue(k); }
            }
            foreach (var a in p.Anchors.Where(a => a.Level == l && a.Kind is not (AnchorKind.Sign or AnchorKind.Speaker or AnchorKind.Board))) Seed(a.At, Math.Max(1.5f, Math.Max(a.W, a.D) / 2 + 1));
            foreach (var d in p.Doors.Where(d => d.Level == l && (d.Kind != DoorKind.Opening || d.Ref != null) && d.Kind != DoorKind.Staff)) Seed(d.At, 2);
            foreach (var k in p.Links.Where(k => k.LowerLevel == l)) Seed(k.Lower, 2);
            foreach (var k in p.Links.Where(k => k.UpperLevel == l)) Seed(k.Upper, 2);
            while (queue.TryDequeue(out int k))
                foreach (int n in Next(k, w, h)) if (Open(n) && near[n] == int.MaxValue) { near[n] = near[k] + 1; queue.Enqueue(n); }
            int open = 0, empty = 0;
            var cells = new Dictionary<(ZoneKind, Access, string?), (int Open, int Empty)>();
            for (int k = 0; k < zone.Length; k++)
            {
                if (!Open(k)) continue;
                open++;
                bool idle = near[k] > Near && !p.Zones[zone[k]].Patch;
                if (idle) empty++;
                var z = p.Zones[zone[k]];
                while (z.Patch) z = p.Zones[z.Parent];
                var key = (z.Kind, z.Access, z.Land);
                var c = cells.GetValueOrDefault(key);
                cells[key] = (c.Open + 1, c.Empty + (idle ? 1 : 0));
            }
            float rooms = p.Zones.Where(z => z.Level == l && !z.IsHall && !z.Patch).Sum(z => z.Area), staff = p.Zones.Where(z => z.Level == l && z.IsHall && z.Access == Access.Staff).Sum(z => z.Area);
            o.Append(FormattableString.Invariant($"   = level {l}: walkable {open} m2, empty (over {Near} m from anything) {empty} m2 = {(open > 0 ? 100f * empty / open : 0):F0} %; rooms {rooms:F0} m2, staff halls {staff:F0} m2\n"));
            foreach (var (key, c) in cells.OrderByDescending(c => c.Value.Empty)) if (c.Empty >= 60) o.Append(FormattableString.Invariant($"   =   {key.Item1}/{key.Item2}{(key.Item3 != null ? " " + key.Item3 : "")}: {c.Empty} of {c.Open} m2 empty\n"));
            // a pocket: floor from Far on away from everything, and how far its end is
            var seen = new bool[w * h];
            for (int k0 = 0; k0 < zone.Length; k0++)
            {
                if (seen[k0] || !Open(k0) || near[k0] < Far) continue;
                var pocket = new List<int> { k0 };
                seen[k0] = true;
                for (int i = 0; i < pocket.Count; i++) foreach (int n in Next(pocket[i], w, h)) if (!seen[n] && Open(n) && near[n] >= Far) { seen[n] = true; pocket.Add(n); }
                int end = pocket.MaxBy(k => near[k]);
                if (pocket.Count >= 12) o.Append(FormattableString.Invariant($"   =   nothing for {(near[end] == int.MaxValue ? "ever" : near[end] + " m")} at {At(end)} in {p.Zones[zone[end]].Kind}/{p.Zones[zone[end]].Access}, {pocket.Count} m2\n"));
            }
        }
    }

    private static IEnumerable<int> Next(int k, int w, int h)
    {
        int x = k % w, y = k / w;
        if (x > 0) yield return k - 1;
        if (x < w - 1) yield return k + 1;
        if (y > 0) yield return k - w;
        if (y < h - 1) yield return k + w;
    }

    private static void Walks(TerminalPlan p, TerminalWalk walk, StringBuilder o)
    {
        Vector2 In(TerminalDoor d) => d.At - d.Out * 0.9f;
        bool dock = p.Role == TerminalRole.Satellite;
        var ways = (dock ? p.Doors.Where(d => d.Ref == "link") : p.Doors.Where(d => d.Kind == DoorKind.Entrance)).ToList();
        var ends = p.Gates.Select(g => (Ref: g.Ref, Door: p.Doors[g.Door])).Concat(p.Stations.Select(s => (Ref: "cabin " + s.Way.Name, Door: p.Doors[s.Door]))).ToList();
        if (ways.Count == 0 || ends.Count == 0) return;
        string? Land(TerminalDoor d) => p.Zones[d.From].Land;
        // from the nearest entrance of its own country
        var inward = ways.Select(d => (Door: d, Field: walk.From(d.Level, In(d)))).ToList();
        var to = ends.Select(g => (g.Ref, g.Door, Metres: inward.Where(f => Land(f.Door) == Land(g.Door)).Select(f => f.Field.To(g.Door.Level, In(g.Door))).DefaultIfEmpty(float.PositiveInfinity).Min())).OrderBy(g => g.Metres).ToList();
        o.Append(FormattableString.Invariant($"   = in, {(dock ? "cabin" : "door")} to gate: {to[0].Metres:F0} ({to[0].Ref}) .. {to[to.Count / 2].Metres:F0} .. {to[^1].Metres:F0} m ({to[^1].Ref})\n"));
        var belts = p.Anchors.Where(a => a.Kind == AnchorKind.Belt).ToList();
        var output = new List<(string Ref, float Belt, float Straight, float Street)>();
        foreach (var g in ends)
        {
            var f = walk.From(g.Door.Level, In(g.Door));
            float street = ways.Select(d => f.To(d.Level, In(d))).Min();
            var mine = belts.Where(b => p.Zones[b.Zone].Land == Land(g.Door)).ToList();
            float belt = float.PositiveInfinity, line = 0;
            foreach (var b in mine)
                foreach (var at in new[] { new Vector2(0, b.D / 2 + 1.2f), new(0, -b.D / 2 - 1.2f), new(b.W / 2 + 1.2f, 0), new(-b.W / 2 - 1.2f, 0) })
                    if (f.To(b.Level, b.Frame.Out(at)) is var m && m < belt) (belt, line) = (m, g.Door.At.DistanceTo(b.At));
            output.Add((g.Ref, belt, line, street));
        }
        output.Sort((a, b) => a.Belt.CompareTo(b.Belt));
        if (belts.Count > 0) o.Append(FormattableString.Invariant($"   = out, gate to belt: {output[0].Belt:F0} ({output[0].Ref}) .. {output[output.Count / 2].Belt:F0} .. {output[^1].Belt:F0} m ({output[^1].Ref}, {output[^1].Straight:F0} m as the crow flies)\n"));
        output.Sort((a, b) => a.Street.CompareTo(b.Street));
        o.Append(FormattableString.Invariant($"   = out, gate to {(dock ? "cabin" : "street")}: {output[0].Street:F0} ({output[0].Ref}) .. {output[output.Count / 2].Street:F0} .. {output[^1].Street:F0} m ({output[^1].Ref})\n"));
    }
}

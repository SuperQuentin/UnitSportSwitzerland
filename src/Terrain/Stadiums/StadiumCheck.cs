using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Stadiums;

/// <summary>
/// <c>--stadiumcheck</c> (#885): every catalogued stadium built in its own frame, without a world,
/// and held to what is known of the real one: its outline against the aerial, its seats against
/// the published capacity, a triangle budget, stands a player can walk up, and a gate tunnel with
/// headroom. Also that the tile holding the centre spot is the one that builds it. Prints a RESULT
/// line, exits 0 or 1.
/// </summary>
public static class StadiumCheck
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--stadiumcheck") >= 0;

    /// <summary>What is known of a real stadium, to hold its row to.</summary>
    private sealed record Known(StadiumSpec Spec, float OutsideU, float OutsideV, int Capacity, float Tolerance = 0.12f);

    private static readonly Known[] Rows =
    {
        // the roof's outline on the swissimage aerial; 30,084 seats (Wikipedia, StadiumDB)
        new(StadiumCatalog.Geneva, 153f, 206f, 30084),
        // #948: the roof's outline on the aerial (research), seats as published
        new(StadiumCatalog.Wankdorf, 172f, 207f, 31500),
        // its stands are steeper than a bowl of even rows: the aerial's depths hold 82 % of its seats
        new(StadiumCatalog.StJakobPark, 145f, 187f, 38512, Tolerance: 0.2f),
        new(StadiumCatalog.Letzigrund, 175f, 247f, 26104),
        new(StadiumCatalog.Kybunpark, 130f, 170f, 20660),
        new(StadiumCatalog.Swissporarena, 136f, 176f, 16800),
        new(StadiumCatalog.StockhornArena, 120f, 155f, 10398),
        new(StadiumCatalog.Tourbillon, 128f, 160f, 14283),
        new(StadiumCatalog.Tuiliere, 128f, 162f, 12544),
        new(StadiumCatalog.Maladiere, 125f, 193f, 12500),
        new(StadiumCatalog.Brugglifeld, 104f, 122f, 8450),
        new(StadiumCatalog.Schutzenwiese, 119f, 159f, 8700),
        new(StadiumCatalog.Hallenstadion, 107f, 117f, 11200),
        new(StadiumCatalog.PostFinanceArena, 80f, 128f, 17031),
        new(StadiumCatalog.StJakobshalle, 101f, 101f, 9000),
        new(StadiumCatalog.SwissLifeArena, 100f, 100f, 11157),
        new(StadiumCatalog.VaudoiseArena, 86f, 112f, 10000),
        new(StadiumCatalog.VernetsArena, 82f, 95f, 7100),
        new(StadiumCatalog.GenevaArena, 85f, 95f, 9500),
        new(StadiumCatalog.BcfArena, 78f, 84f, 6900),
        new(StadiumCatalog.TissotArena, 100f, 105f, 6521),
        new(StadiumCatalog.BossardArena, 75f, 92f, 7015),
        new(StadiumCatalog.CornerArena, 75f, 82f, 7200),
        new(StadiumCatalog.TheHall, 60f, 85f, 3000),
        new(StadiumCatalog.SwissArenaKloten, 70f, 100f, 7624),
        // a wooden hall of terraces under its roof's rafters: the depths hold 81 % of its places
        new(StadiumCatalog.DavosArena, 60f, 91f, 7080, Tolerance: 0.2f),
        new(StadiumCatalog.PaleoOpenAir, 192f, 162f, 35000),
        new(StadiumCatalog.GurtenOpenAir, 112f, 162f, 27000),
        new(StadiumCatalog.FrauenfeldOpenAir, 137f, 202f, 35000),
        new(StadiumCatalog.StGallenOpenAir, 112f, 132f, 30000),
        new(StadiumCatalog.GreenfieldOpenAir, 112f, 182f, 25000),
        new(StadiumCatalog.HeitereOpenAir, 72f, 152f, 10000),
        new(StadiumCatalog.MoonAndStarsOpenAir, 72f, 172f, 8000),
        // the Place du Marché by the quay (#1394): 60 x 32 m, the lake side without a fence
        new(StadiumCatalog.MontreuxJazzOpenAir, 32f, 60f, 1200),
    };

    /// <summary>A stadium's mesh may not exceed this; Geneva is about 20 k.</summary>
    private const int TriangleBudget = 48000;
    /// <summary>The steepest a walkable tier's slope may be, a little under <c>FootPlayer</c>'s 52° floor angle.</summary>
    private const float MaxRampDeg = 45f;

    public static int Run()
    {
        int failures = 0;
        void Expect(bool ok, FormattableString what)
        {
            if (!ok) failures++;
            GD.Print($"[stadiumcheck] {(ok ? "ok  " : "FAIL")} {FormattableString.Invariant(what)}");
        }

        Expect(StadiumCatalog.All.All(s => Rows.Any(r => r.Spec == s)), $"every catalogued stadium has a row of known figures here");
        foreach (var row in Rows)
        {
            var s = row.Spec;
            var build = StadiumBuilder.BuildLocal(s);
            var v = build.Mesh!.Vertices;
            float minU = v.Min(p => p.X), maxU = v.Max(p => p.X), minV = v.Min(p => p.Z), maxV = v.Max(p => p.Z);
            float w = maxU - minU, l = maxV - minV;
            Expect(Math.Abs(w - row.OutsideU) < 4f && Math.Abs(l - row.OutsideV) < 4f,
                $"{s.Name}: {w:F1} x {l:F1} m outside, the aerial gives {row.OutsideU} x {row.OutsideV}");
            Expect(Math.Abs(build.Capacity - row.Capacity) < row.Capacity * row.Tolerance,
                $"{s.Name}: {build.Capacity} seats, the real one has {row.Capacity}");
            int tris = build.Mesh.Indices.Length / 3;
            Expect(tris < TriangleBudget, $"{s.Name}: {tris} triangles, {build.Faces.Length / 3} collision faces (budget {TriangleBudget})");
            if (s.Kind == VenueKind.OpenAir)
            {
                // an open air is a fence round its ground: no stand, gate tunnel or seat to hold it to
                Expect(build.Faces.Length > 0 && StadiumBuilder.Seats(s).Any() == false, $"{s.Name}: a fence, collided, and no seat");
                var ownerOa = StadiumCatalog.Owner(s);
                Expect(StadiumBuilder.Build(ownerOa, null, mesh: false, collision: true) is { Faces.Length: > 0 }, $"{s.Name}: built by tile {ownerOa}");
                continue;
            }

            // a roofed venue is walked into: on level ground at least one gate or side door is open
            var level = StadiumBuilder.Plan(s, _ => 0f)!;
            int ways = level.Gates.Count(g => g.Access != StadiumGround.Access.Closed) + level.Doors.Count(d => d.Access != StadiumGround.Access.Closed);
            Expect(ways > 0, $"{s.Name}: {ways} way(s) in");

            // the stands' collision: no slope a player would slide off
            float steepest = 0;
            for (int t = 0; t + 2 < build.Faces.Length; t += 3)
            {
                var n = (build.Faces[t + 1] - build.Faces[t]).Cross(build.Faces[t + 2] - build.Faces[t]);
                if (n.LengthSquared() < 1e-8f) continue;
                float deg = Mathf.RadToDeg(Mathf.Acos(Math.Abs(n.Normalized().Y)));
                if (deg > 2f && deg < 80f) steepest = Math.Max(steepest, deg);
            }
            Expect(steepest > 15f && steepest < MaxRampDeg, $"{s.Name}: steepest walkable slope {steepest:F1}° (under {MaxRampDeg}°)");

            // a gate (the first of the row's on a side long enough to hold one; round ends have none):
            // nothing below the tunnel's ceiling, the ceiling over it; beside it, the stand rising
            // from the pitch wall
            // (and only under stands tall enough to roof a tunnel: a terrace's gate is an open passage)
            float standsTop = s.Tiers.Sum(t => t.Step + (t.Rows - 1) * t.Riser);
            var gateSide = standsTop < s.GateHeight + 1f ? null
                : s.Gates.Cast<StadiumSide?>().FirstOrDefault(g => Straight(s, g!.Value) > s.GateWidth + 2 * s.GateWidth + 2f);
            if (gateSide is { } gs)
            {
                Vector2 Out(float along, float d) => gs switch
                {
                    StadiumSide.North => new Vector2(along, -s.FrontHalfV - d),
                    StadiumSide.South => new Vector2(along, s.FrontHalfV + d),
                    StadiumSide.East => new Vector2(s.FrontHalfU + d, along),
                    _ => new Vector2(-s.FrontHalfU - d, along),
                };
                var gateFloor = Heights(build.Faces, Out(0, 2f));
                Expect(!gateFloor.Any(h => h > 0.2f && h < s.GateHeight - 0.05f) && gateFloor.Any(h => Math.Abs(h - s.GateHeight) < 0.05f),
                    $"{s.Name}: the {gs} gate's tunnel is clear to {s.GateHeight} m and roofed (surfaces at {Fmt(gateFloor)})");
                var stand = Heights(build.Faces, Out(s.GateWidth + 3f, 2f));
                Expect(stand.Count > 0 && stand.Where(h => h > 0.2f).DefaultIfEmpty(99).Min() is > 0.8f and < 3f,
                    $"{s.Name}: the {gs} stand beside the gate rises from the pitch wall (surfaces at {Fmt(stand)})");
            }

            // a seat: on a seat block's row, facing the pitch; none on a tier's first row or in a gate
            float a = Mathf.DegToRad(s.LocalAzimuthDeg);
            (double E, double N) Lv95(float u, float v) => (s.E + u * MathF.Cos(a) - v * MathF.Sin(a), s.N - (u * MathF.Sin(a) + v * MathF.Cos(a)));
            // the first place along the west stand's straight that is a seat block's (not an aisle, a vomitory, a gate)
            int rowK = Math.Min(8, s.Tiers[0].Rows - 2);
            float rowD = s.FrontHalfU + (rowK + 0.5f) * s.Tiers[0].RowDepth;
            float seatV = 0;
            for (float vv = 2f; vv < s.FrontHalfV - s.FrontCorner; vv += 0.5f)
            {
                var (we, wn) = Lv95(-rowD, vv);
                if (StadiumSeats.At(we, wn) is { Tier: 0 }) { seatV = vv; break; }
            }
            var (se, sn) = Lv95(-rowD, seatV);
            var seat = StadiumSeats.At(se, sn);
            Expect(seat is { Tier: 0 } st && st.Row == rowK && Math.Abs(Mathf.AngleDifference(st.Yaw, Mathf.DegToRad(-90f - s.LocalAzimuthDeg))) < 0.05f
                && Math.Abs(st.Drop - (s.Tiers[0].Riser + 0.05f)) < 0.01f,
                $"{s.Name}: a seat on the west stand's row {rowK}, facing east ({seat})");
            var (fe, fn) = Lv95(-(s.FrontHalfU + 0.3f), seatV);
            bool westGate = s.Gates.Contains(StadiumSide.West) && Straight(s, StadiumSide.West) > 3 * s.GateWidth + 2f;
            var (ge, gn) = Lv95(-rowD, 0f);
            Expect(StadiumSeats.At(fe, fn) == null && (!westGate || StadiumSeats.At(ge, gn) == null),
                $"{s.Name}: no seat on the first row{(westGate ? ", nor in the west gate" : "")}");

            // a data building straddling the facade loses what is inside and keeps the rest; a far tile is untouched
            var owner = StadiumCatalog.Owner(s);
            // across the facade where it crosses the centre spot's line, whatever the stadium's turn
            var outline = StadiumBuilder.Outline(s, owner);
            float spotZ = (float)owner.Local(s.E, s.N).Z, edge = float.MaxValue;
            for (int i = 0; i < outline.Length; i++)
            {
                var p0 = outline[i];
                var p1 = outline[(i + 1) % outline.Length];
                if ((p0.Y - spotZ) * (p1.Y - spotZ) > 0 || Math.Abs(p1.Y - p0.Y) < 1e-6f) continue;
                edge = Math.Min(edge, p0.X + (spotZ - p0.Y) / (p1.Y - p0.Y) * (p1.X - p0.X));
            }
            float x0 = edge + 5, x1 = edge + 15, o0 = edge - 60, o1 = edge - 50;
            var slab = new Building
            {
                Kind = BuildingKind.UnderConstruction, MinY = 0, MaxY = 10,
                Triangles = new[]
                {
                    x0, 10, spotZ - 5, x1, 10, spotZ - 5, x1, 10, spotZ + 5, x0, 10, spotZ - 5, x1, 10, spotZ + 5, x0, 10, spotZ + 5,
                    o0, 10, spotZ - 5, o1, 10, spotZ - 5, o1, 10, spotZ + 5, o0, 10, spotZ - 5, o1, 10, spotZ + 5, o0, 10, spotZ + 5,
                },
            };
            var tile = new BuildingTile { Id = owner, Buildings = new() { slab } };
            var clipped = StadiumClip.Clip(tile)!;
            Expect(clipped.Buildings.Count == 1 && clipped.Buildings[0].TriangleCount == 2,
                $"{s.Name}: a building reaching inside the facade keeps only its outside ({clipped.Buildings[0].TriangleCount} of 4 triangles)");
            Expect(!Construction.SitePlans.HasSite(clipped), $"{s.Name}: what it leaves of a building under construction is no building site");
            var far = new BuildingTile { Id = owner.Neighbour(5, 0), Buildings = tile.Buildings };
            Expect(ReferenceEquals(StadiumClip.Clip(far), far), $"{s.Name}: a tile 5 km away is read as it was");

            var placed = StadiumBuilder.Build(owner, null, mesh: false, collision: true);
            Expect(placed is { Faces.Length: > 0 } && StadiumCatalog.OwnedBy(owner.Neighbour(1, 0)).All(o => o != s),
                $"{s.Name}: built by tile {owner} and by no other");
        }

        foreach (var row in Rows.Where(r => r.Spec.Kind != VenueKind.OpenAir)) OnGrounds(row.Spec, Expect);
        OnLeaves(Expect);

        GD.Print(failures == 0 ? "[stadiumcheck] RESULT: ok" : $"[stadiumcheck] RESULT: FAILED ({failures})");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// Under <c>--frame earth</c> (#1723): every stadium built leaf by leaf on level ground (<see cref="StadiumLeaves"/>) is the
    /// whole bowl, no triangle lost or drawn twice where it crosses a leaf edge and each where the bowl built alone has it;
    /// and a leaf's data inside a facade goes, outside it stays. Pure, no world: checked on flat runs too.
    /// </summary>
    private static void OnLeaves(Action<bool, FormattableString> expect)
    {
        var crossing = new List<string>();
        foreach (var row in Rows)
        {
            var s = row.Spec;
            // as the level leaves build it: planned on flat ground (#3144)
            var whole = StadiumBuilder.BuildLocal(s, _ => 0f, null);
            var place = StadiumLeaves.Level.Place(s);
            // the leaves it reaches: from the one under its centre spot, out through neighbours while it may reach them
            var start = CubeKey.FromEcef(place.Origin, Leaves.LeafFrames.LeafLevel);
            var seen = new HashSet<CubeKey> { start };
            var queue = new Queue<CubeKey>([start]);
            int tris = 0, faces = 0, parts = 0, signs = 0, lit = 0;
            double sx = 0, sy = 0, sz = 0;
            while (queue.TryDequeue(out var leaf))
            {
                foreach (var next in leaf.Neighbours())
                    if (StadiumLeaves.Reaches(s, next) && seen.Add(next)) queue.Enqueue(next);
                if (StadiumLeaves.Level.Build(leaf, mesh: true, collision: true, only: s) is not { } part) continue;
                parts++;
                var anchor = leaf.Anchor;
                if (part.Mesh is { } m)
                {
                    tris += m.Indices.Length / 3;
                    foreach (int i in m.Indices)
                    {
                        var v = m.Vertices[i];
                        var q = place.Local(anchor.ToEcef(v.X, v.Y, v.Z));
                        sx += q.X; sy += q.Y; sz += q.Z;
                    }
                }
                faces += part.Faces.Length / 3;
                signs += part.Signs?.Count ?? 0;
                lit += (part.Lit?.Indices.Length ?? 0) / 3;
            }
            double wx = 0, wy = 0, wz = 0;
            foreach (int i in whole.Mesh!.Indices)
            {
                var v = whole.Mesh.Vertices[i];
                wx += v.X; wy += v.Y; wz += v.Z;
            }
            int n = Math.Max(1, whole.Mesh.Indices.Length);
            double off = Math.Sqrt((sx - wx) * (sx - wx) + (sy - wy) * (sy - wy) + (sz - wz) * (sz - wz)) / n;
            expect(tris == whole.Mesh.Indices.Length / 3 && faces == whole.Faces.Length / 3 && off < 0.01,
                $"{s.Name} on leaves: {parts} leaf(s) hold {tris} of {whole.Mesh.Indices.Length / 3} triangles and {faces} of {whole.Faces.Length / 3} faces, {off * 100:F2} cm off where it stands alone");
            // a portal's sign and lit strip once each, on one leaf
            int wholeSigns = whole.Signs?.Count ?? 0, wholeLit = (whole.Lit?.Indices.Length ?? 0) / 3;
            expect(signs == wholeSigns && lit == wholeLit, $"{s.Name} on leaves: {signs} of {wholeSigns} signs, {lit} of {wholeLit} lit triangles");
            if (parts > 1) crossing.Add($"{s.Name} ({parts})");

            // a leaf's building and tree at the centre spot go, at 400 m out stay
            if (s.Kind == VenueKind.OpenAir) continue;
            var key = start;
            var frame = place.In(key.Anchor);
            Vector3 c = frame(Vector2.Zero, 0), far = frame(new Vector2(400, 0), 0);
            float[] Tri(Vector3 p) => [p.X, p.Y + 5, p.Z, p.X + 2, p.Y + 5, p.Z, p.X, p.Y + 5, p.Z + 2];
            var content = new CubeLeafContent
            {
                Key = key,
                Buildings = new BuildingTile { Id = default, Buildings = [new Building { Kind = BuildingKind.Commercial, MinY = 0, MaxY = 10, Triangles = [.. Tri(c), .. Tri(far)] }] },
                Trees = [new TreeInstance { X = c.X, Y = c.Y, Z = c.Z }, new TreeInstance { X = far.X, Y = far.Y, Z = far.Z }],
            };
            StadiumLeaves.Clip(content);
            expect(content.Buildings!.Buildings[0].TriangleCount == 1 && content.Trees!.Count == 1,
                $"{s.Name} on leaves: the data at its centre spot goes, 400 m out stays ({content.Buildings.Buildings[0].TriangleCount} of 2 triangles, {content.Trees.Count} of 2 trees)");
        }
        GD.Print($"[stadiumcheck] across leaf edges: {(crossing.Count == 0 ? "none" : string.Join(", ", crossing))}");
        expect(crossing.Count > 0, $"some stadium crosses a leaf edge, so the split is tried ({crossing.Count})");
    }

    // ---- the ground (#3144) ---------------------------------------------------------------------

    /// <summary>The synthetic grounds every bowl is planned on: the height over the pitch at (u, v).</summary>
    private static IEnumerable<(string Name, Func<Vector2, float> Raw, Func<Vector2, float>? Road)> Grounds(StadiumSpec s)
    {
        float depth = Math.Max(Math.Max(s.DepthNorth, s.DepthSouth), Math.Max(s.DepthEast, s.DepthWest));
        // flat on the pitch, then out to the given height by the facade
        Func<Vector2, float> Around(float h) => uv => h * Mathf.SmoothStep(0f, 1f,
            Math.Max(Math.Abs(uv.X) - s.FrontHalfU, Math.Abs(uv.Y) - s.FrontHalfV) / 8f);
        yield return ("flat", _ => 0f, null);
        yield return ("tilted 8 %", uv => 0.08f * uv.X, null);
        yield return ("street 7 m under", Around(-7), null);
        yield return ("street 3 m over", Around(3), null);
        yield return ("bank 13 m east", uv => 13 * Mathf.SmoothStep(0f, 1f, (uv.X - s.FrontHalfU) / Math.Max(8f, s.DepthEast - 2)), null);
        yield return ("street 7 m over", Around(7), null);
        // a street's edge 4 m from the facade all round, the ground under it low: landing and ramp stay off it
        float Street(Vector2 uv)
        {
            var q = new Vector2(Math.Abs(uv.X), Math.Abs(uv.Y)) - new Vector2(s.FrontHalfU - s.FrontCorner, s.FrontHalfV - s.FrontCorner);
            float d = q.Max(Vector2.Zero).Length() + Math.Min(Math.Max(q.X, q.Y), 0f) - s.FrontCorner;
            // the facade's depth that way, the corners blended as the bowl's
            var o = q.Max(Vector2.Zero);
            var n = o.LengthSquared() > 0 ? o.Normalized() : q.X > q.Y ? Vector2.Right : Vector2.Down;
            float near = n.X * n.X * (uv.X > 0 ? s.DepthEast : s.DepthWest) + n.Y * n.Y * (uv.Y > 0 ? s.DepthSouth : s.DepthNorth);
            return near + 4 - d;
        }
        yield return ("street 4 m off, 3 m under", Around(-3), Street);
    }

    private static void OnGrounds(StadiumSpec s, Action<bool, FormattableString> expect)
    {
        // side by side: the walks through every opening take seconds a ground
        foreach (var (name, (plan, faults)) in Grounds(s).AsParallel().AsOrdered().Select(g => (g.Name, Verify(s, g.Raw, g.Road))).ToList())
        {
            expect(faults.Count == 0, $"{s.Name} on {name}: {Describe(plan)}{(faults.Count == 0 ? "" : "; " + string.Join("; ", faults))}");
        }
    }

    private static string Describe(StadiumGround plan)
    {
        string[] sides = ["N", "E", "S", "W"];
        return string.Join(" ", Enumerable.Range(0, 4).Select(i => FormattableString.Invariant($"{sides[i]}={plan.Modes[i]}({plan.Outer[i]:F1},L{plan.Levels[i]:F1})")))
            + " gates " + string.Join(" ", plan.Gates.Select(g => FormattableString.Invariant($"{sides[g.Side]}:{g.Access}({g.Outer:F1}){(g.Forced ? " forced" : "")}")
            + (g.Access == StadiumGround.Access.Raised ? "[" + string.Join(",", g.Runs.Select(r => (r.Stair ? "stair " : "ramp ")
                + r.Profile[^1].X.ToString("F0", System.Globalization.CultureInfo.InvariantCulture))) + (g.Band < StadiumGround.LandingDepth
                ? FormattableString.Invariant($", band {g.Band:F1}") : "") + "]" : "")
            + (float.IsNaN(g.Deck) ? "" : FormattableString.Invariant($"[walkway {g.Target:F1}]"))))
            + " doors " + string.Join(" ", plan.Doors.Select(d => FormattableString.Invariant($"{sides[d.Side]}:{d.Access}({d.Outer:F1})")));
    }

    /// <summary>A bowl planned and built on a ground, held to #3144: what fails, empty when nothing does.</summary>
    private static (StadiumGround Plan, List<string> Faults) Verify(StadiumSpec s, Func<Vector2, float> raw, Func<Vector2, float>? road,
        Func<Vector2, float>? building = null)
    {
        var plan = StadiumBuilder.Plan(s, raw, road, building)!;
        var build = StadiumBuilder.BuildLocal(s, raw, road, mesh: true, building: building);
        var faults = new List<string>();
        var world = new Walk(plan, build.Faces);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string At(Vector2 p) => $"({p.X.ToString("F1", inv)},{p.Y.ToString("F1", inv)})";
        void Count(string what, List<string> where)
        {
            if (where.Count > 0) faults.Add($"{what} x{where.Count} at {string.Join(" ", where.Take(3))}");
        }
        int tris = build.Mesh!.Indices.Length / 3;
        if (tris >= TriangleBudget) faults.Add($"{tris} triangles");

        // 1. no facade wall's foot over the ground
        var open = new List<string>();
        var outline = StadiumBuilder.OutlineUv(s);
        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 a = outline[i], b = outline[(i + 1) % outline.Length], along = b - a;
            var n = new Vector2(along.Y, -along.X).Normalized();
            int steps = (int)MathF.Ceiling(along.Length());
            for (int k = 0; k < steps; k++)
            {
                var p = a + along * ((k + 0.5f) / steps);
                float y = world.Ground(p) - 0.05f;
                if (!world.Blocked(new Vector3(p.X + n.X, y, p.Y + n.Y), new Vector3(p.X - n.X, y, p.Y - n.Y))) open.Add(At(p));
            }
        }
        Count("facade open under the ground", open);

        // 6. no grass on the forecourt: the leaf's ground, its lattice turned as a leaf's may be, under the paving all round
        var grass = new List<string>();
        foreach (float turn in (float[])[0f, s.LocalAzimuthDeg % 90f, 45f])
        {
            world.Turn(turn);
            for (int i = 0; i < outline.Length; i++)
            {
                Vector2 a = outline[i], b = outline[(i + 1) % outline.Length], along = b - a;
                var n = new Vector2(along.Y, -along.X).Normalized();
                int steps = (int)MathF.Ceiling(along.Length() / 0.4f);
                for (int k = 0; k < steps; k++)
                {
                    var p = a + along * ((k + 0.5f) / steps);
                    float w = plan.Width(p);
                    foreach (float t in (float[])[0.05f, 0.25f, 0.5f * w, w - 0.1f])
                    {
                        var q = p + n * t;
                        float y = plan.Apron(q, Math.Clamp(t / w, 0f, 1f)), ground = world.Ground(q);
                        // the strip as built is straight between its stations: its surface is looked up, not the plan's
                        var hits = world.Hits(q).Where(h => h.Stand && Math.Abs(h.Y - y) < 0.6f).ToList();
                        if (hits.Count > 0 && ground > hits.Max(h => h.Y) - 0.005f) grass.Add(At(q) + FormattableString.Invariant($" t {t:F2}/{w:F1} by {ground - hits.Max(h => h.Y):F3}"));
                    }
                }
            }
        }
        world.Turn(0);
        Count("ground over the paving", grass);

        // 7. the forecourt meets the ground (#3144): no step along it, not steeper up than the ground is eased, no ground
        // standing over its edge without a slope a walker takes
        var jumps = new List<string>();
        var steep = new List<string>();
        var lips = new List<string>();
        (float In, float Out)? last = null;
        for (int i = 0; i <= outline.Length; i++)
        {
            Vector2 a = outline[i % outline.Length], b = outline[(i + 1) % outline.Length], along = b - a;
            var n = new Vector2(along.Y, -along.X).Normalized();
            int steps = (int)MathF.Ceiling(along.Length());
            for (int k = 0; k < (i == outline.Length ? 1 : steps); k++)
            {
                var p = a + along * ((k + 0.5f) / steps);
                float w = plan.Width(p);
                // (both edges of one station: out along a chord's normal is another station's edge)
                float inner = plan.Apron(p + n * 0.05f, 0), outer = plan.Apron(p + n * 0.05f, 1);
                if (last is { } was && Math.Max(Math.Abs(inner - was.In), Math.Abs(outer - was.Out)) > 0.35f)
                    jumps.Add(At(p) + FormattableString.Invariant($" by {Math.Max(Math.Abs(inner - was.In), Math.Abs(outer - was.Out)):F2}"));
                last = (inner, outer);
                if (outer - inner > w * StadiumGround.Ease + 0.35f) steep.Add(At(p) + FormattableString.Invariant($" {outer - inner:F2} over {w:F1}"));
                if (k % 2 != 0) continue;
                for (float t = w + 0.5f; t <= w + 15; t += 0.5f)
                {
                    var q = p + n * t;
                    float clear = Math.Min(plan.Road(q), plan.Building(q));
                    if (clear < 0.5f) break;
                    // (by a road or a building a lattice triangle still has a corner on their ground)
                    float allowed = Math.Max(outer + (t - w) * StadiumGround.Ease + 0.35f,
                        plan.Raw(q) - StadiumGround.BySolid * Math.Max(0f, clear - 0.5f - 1.42f * StadiumGround.Cell) + 0.2f);
                    if (world.Ground(q) <= allowed) continue;
                    lips.Add(At(q) + FormattableString.Invariant($" by {world.Ground(q) - outer:F2} at {t - w:F1} out"));
                    break;
                }
            }
        }
        Count("a step in the forecourt", jumps);
        Count("forecourt too steep", steep);
        Count("ground standing over the forecourt's edge", lips);

        // 8. a straight side's paving is as straight as the ground and its openings ask. What they ask is the ground itself,
        // cut down at 0.28 towards lower ground near by (a real step): the paving rises and falls no more than that (by
        // 1 m over a whole side), and stands over the ground (by 0.35 m) only on the way to an opening (0.28 down from it)
        var wavy = new List<string>();
        var high = new List<string>();
        var near = new List<(Vector2 P, float S, float In, float Out)>();
        float round = 0;
        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 a = outline[i], b = outline[(i + 1) % outline.Length], along = b - a;
            var n = new Vector2(along.Y, -along.X).Normalized();
            int steps = (int)MathF.Ceiling(along.Length());
            for (int k = 0; k < steps; k++)
            {
                var p = a + along * ((k + 0.5f) / steps);
                if (near.Count > 0) round += near[^1].P.DistanceTo(p);
                float w = plan.Width(p), edge = plan.Raw(p + n * w);
                near.Add((p, round, StadiumGround.Bridged(Facade(p, plan.Raw(p + n * 0.5f)), edge, w, plan.LevelAt(p)), edge));
            }
        }
        round += near[^1].P.DistanceTo(near[0].P);
        // how far a station of the facade is from another, the way round
        float Way(float from, float to)
        {
            float d = Math.Abs(from - to);
            return Math.Min(d, round - d);
        }
        // (at the facade the paving stays at the concourse's level where the ground is within 1.5 m of it)
        float Facade(Vector2 p, float ground)
        {
            float level = plan.LevelAt(p), from = ground - level;
            return level + from * Mathf.SmoothStep(0.5f, 1.5f, Math.Abs(from));
        }
        for (int side = 0; side < 4; side++)
        {
            var (centre, tan, n, half) = plan.Straight(side);
            float depth = plan.Of.Depths[side];
            var held = plan.Gates.Where(g => g.Side == side && g.Access is not (StadiumGround.Access.Closed or StadiumGround.Access.Raised))
                .Select(g => (From: -plan.Of.GateWidth / 2, To: plan.Of.GateWidth / 2, Y: g.Access == StadiumGround.Access.Level ? g.Level : g.Outer))
                .Concat(plan.Doors.Where(d => d.Side == side && d.Access != StadiumGround.Access.Closed)
                    .Select(d => (d.From, d.To, Y: d.Access == StadiumGround.Access.Level ? d.Level : d.Outer))).ToList();
            foreach (float t in (float[])[0f, 1f])
            {
                float paved = 0, asked = 0, was = 0, wasAsked = 0, over = 0;
                Vector2 worst = default;
                int steps = (int)(2 * half);
                for (int k = 0; k <= steps; k++)
                {
                    float x = -half + 2 * half * k / steps;
                    var p = centre + tan * x + n * depth;
                    float at = near.MinBy(o => o.P.DistanceSquaredTo(p)).S;
                    float w = plan.Width(p), y = plan.Apron(p + n * 0.05f, t), raw1 = plan.Raw(p + n * (t == 0 ? 0.5f : w));
                    float most = raw1, cut = near.Min(o => (t == 0 ? o.In : o.Out) + Way(at, o.S) * StadiumGround.AlongSlope);
                    // (the outer edge no higher over the facade's foot than 1 in 3 across the strip)
                    if (t > 0) cut = Math.Min(cut, near.Min(o => o.In + Way(at, o.S) * StadiumGround.AlongSlope) + w * StadiumGround.Ease);
                    if (t == 0) most = raw1 = StadiumGround.Bridged(Facade(p, raw1), plan.Raw(p + n * w), w, plan.LevelAt(p));
                    float ask = Math.Min(raw1, cut);
                    foreach (var o in held)
                    {
                        float past = Math.Max(0f, Math.Max(o.From - 0.5f - x, x - o.To - 0.5f));
                        if (past == 0) ask = o.Y;
                        most = Math.Max(most, o.Y - StadiumGround.AlongSlope * past);
                    }
                    // (a stair's or a ramp's foot stands on the ground at the facade, its landing with it)
                    if (plan.Gates.Any(g => g.Side == side && g.Access == StadiumGround.Access.Raised && plan.Extent(g) is var (lo, to) && x > lo - 1.5f && x < to + 1.5f))
                        most = Math.Max(most, plan.Raw(p + n * 0.5f) + 0.04f);
                    if (k > 0) { paved += Math.Abs(y - was); asked += Math.Abs(ask - wasAsked); }
                    (was, wasAsked) = (y, ask);
                    if (y - most > over) (over, worst) = (y - most, p);
                }
                string edge = t == 0 ? "inner" : "outer";
                if (paved > asked + 1f) wavy.Add($"side {side} {edge} " + FormattableString.Invariant($"{paved:F1} m for {asked:F1}"));
                if (over > 0.35f) high.Add($"side {side} {edge} " + FormattableString.Invariant($"{over:F1} m at {At(worst)}"));
            }
        }
        Count("a wavy forecourt", wavy);
        Count("forecourt over the ground", high);

        // 9. no crest in the forecourt's edge before an opening: it stands no higher there than on both sides of it (by 0.3 m),
        // unless the bare ground does, or it has to (1 in 3 down from the opening's own height across the strip)
        var humps = new List<string>();
        foreach (var (side, from, to, height) in plan.Gates.Where(g => g.Access is not (StadiumGround.Access.Closed or StadiumGround.Access.Raised))
                     .Select(g => (g.Side, From: -plan.Of.GateWidth / 2, To: plan.Of.GateWidth / 2, Y: g.Access == StadiumGround.Access.Level ? g.Level : g.Outer))
                     .Concat(plan.Doors.Where(d => d.Access != StadiumGround.Access.Closed)
                         .Select(d => (d.Side, d.From, d.To, Y: d.Access == StadiumGround.Access.Level ? d.Level : d.Outer))))
        {
            var (centre, tan, n, half) = plan.Straight(side);
            float lo = Math.Max(-half, from - 3), hi = Math.Min(half, to + 3);
            (float Paved, float Ground) At1(float x)
            {
                var p = centre + tan * x + n * plan.Of.Depths[side];
                return (plan.Apron(p + n * 0.05f, 1), plan.Raw(p + n * plan.Width(p)));
            }
            var (a, b) = (At1(lo), At1(hi));
            float most = 0, where = 0;
            for (float x = lo; x <= hi; x += 0.25f)
            {
                var (paved, ground) = At1(x);
                var p = centre + tan * x + n * plan.Of.Depths[side];
                float past = Math.Max(0f, Math.Max(from - 0.5f - x, x - to - 0.5f));
                float needed = height - plan.Width(p) * StadiumGround.Ease - StadiumGround.AlongSlope * past;
                float hump = paved - Math.Max(needed, Math.Max(a.Paved, b.Paved)) - Math.Max(0f, ground - Math.Max(a.Ground, b.Ground));
                if (hump > most) (most, where) = (hump, x);
            }
            if (most > 0.3f) humps.Add($"side {side} " + FormattableString.Invariant($"{most:F2} m at {where:F1}"));
        }
        Count("a hump before an opening", humps);

        // 2. the concourse floor collided, the ground under it
        var holes = new List<string>();
        var through = new List<string>();
        float hu = s.FrontHalfU + plan.Of.Depths.Max(), hv = s.FrontHalfV + plan.Of.Depths.Max();
        for (float u = -hu; u <= hu; u += 1.7f)
            for (float v = -hv; v <= hv; v += 1.7f)
            {
                var p = new Vector2(u, v);
                var (d, n, _) = plan.Locate(p);
                if (d < 0.3f || d > plan.DepthAt(p) - 0.5f) continue;
                float floor = plan.Floor(p);
                if (!world.Hits(p).Any(h => Math.Abs(h.Y - floor) < 0.05f)) holes.Add(At(p) + FormattableString.Invariant($" d {d:F2}/{plan.DepthAt(p):F2} floor {floor:F2} hits {string.Join('/', world.Hits(p).Select(h => h.Y.ToString("F2", inv)))}"));
                if (world.Ground(p) > floor - 0.002f) through.Add(At(p));
            }
        Count("no floor collision", holes);
        Count("ground through the floor", through);

        // 4. the pitch flat
        var bumps = new List<string>();
        for (float u = -s.FrontHalfU; u <= s.FrontHalfU; u += 2.3f)
            for (float v = -s.FrontHalfV; v <= s.FrontHalfV; v += 2.3f)
                if (plan.Locate(new Vector2(u, v)).D < -2 * StadiumGround.Cell && Math.Abs(world.Ground(new Vector2(u, v))) > 0.001f) bumps.Add(At(new Vector2(u, v)));
        Count("pitch not flat", bumps);

        // no pillar in front of an open gate
        Count("pillar in a gate", StadiumBuilder.PillarFeet(s, plan).Where(p => plan.InGate(p, s.ColumnSize.X / 2)).Select(At).ToList());

        // nothing outside the facade reaches a carriageway
        // (but where the mapped street touches or crosses the building itself: the narrowest strip lies on it, 4 cm over the ground)
        if (road != null)
        {
            var on = build.Faces.Select(f => new Vector2(f.X, f.Z))
                .Where(p => plan.Locate(p).D > plan.DepthAt(p) + 0.1f && road(p) < 0f).ToList();
            bool Against(Vector2 p)
            {
                var (d, n, _) = plan.Locate(p);
                float past = d - plan.DepthAt(p);
                // (to the quarter metre the facade's depth round a corner and a distance are known to)
                return past <= StadiumGround.WidthMin + 0.25f && road(p - n * past) < StadiumGround.WidthMin + 0.35f;
            }
            Count("on the carriageway", on.Where(p => !Against(p)).Select(At).ToList());
            if (on.Any(Against)) GD.Print($"[stadiumground] {s.Name}: the mapped street is against the building at {on.Where(Against).Distinct().Count()} points");
        }

        // no stair, ramp, landing or paving in a neighbouring building (but the narrowest strip against one that touches)
        if (building != null)
        {
            var pillars = StadiumBuilder.PillarFeet(s, plan).ToList();
            float reach = s.ColumnSize.Length();
            var inside = build.Faces.Select(f => new Vector2(f.X, f.Z))
                .Where(p => plan.Locate(p).D > plan.DepthAt(p) + 0.1f && building(p) <= 0 && !pillars.Any(o => o.DistanceTo(p) < reach))
                .Distinct().ToList();
            bool Against(Vector2 p)
            {
                var (d, n, _) = plan.Locate(p);
                float past = d - plan.DepthAt(p);
                // p is in the building: this near the facade, the building is against it (its distance field is no finer)
                return past <= StadiumGround.WidthMin + 0.25f;
            }
            Count("in a building", inside.Where(p => !Against(p)).Select(At).ToList());
            if (inside.Any(Against)) GD.Print($"[stadiumground] {s.Name}: a building is against the facade at {inside.Count(Against)} points");
        }

        // every opening listed by the plan, and no other in the facade at a walker's height
        var openings = plan.Gates.Where(g => g.Access != StadiumGround.Access.Closed)
            .Select(g => (g.Side, At: 0f, Half: plan.Of.GateWidth / 2, What: $"gate {g.Access}", Door: (StadiumGround.Door?)null))
            .Concat(plan.Doors.Where(d => d.Access != StadiumGround.Access.Closed)
                .Select(d => (d.Side, At: (d.From + d.To) / 2, Half: (d.To - d.From) / 2, What: $"door {d.Access}", Door: (StadiumGround.Door?)d)))
            .ToList();
        var holesInFacade = new List<string>();
        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 a = outline[i], b = outline[(i + 1) % outline.Length], along = b - a;
            var n = new Vector2(along.Y, -along.X).Normalized();
            int steps = (int)MathF.Ceiling(along.Length());
            for (int k = 0; k < steps; k++)
            {
                var p = a + along * ((k + 0.5f) / steps);
                float y = world.Ground(p + n * 0.5f) + 1f;
                if (world.Blocked(new Vector3(p.X + n.X * 0.5f, y, p.Y + n.Y * 0.5f), new Vector3(p.X - n.X * 0.5f, y, p.Y - n.Y * 0.5f))) continue;
                bool listed = openings.Any(o =>
                {
                    var (centre, tan, normal, _) = plan.Straight(o.Side);
                    return n.Dot(normal) > 0.99f && Math.Abs((p - centre).Dot(tan) - o.At) < o.Half + 0.1f;
                });
                if (!listed) holesInFacade.Add(At(p));
            }
        }
        Count("an opening that is no gate or door", holesInFacade);

        // the way up to an opening, where the stadium shapes it: no steeper than a walker likes
        var climbs = new List<string>();
        foreach (var o in openings.Where(o => o.What != "gate Raised"))
        {
            float depth = plan.Of.Depths[o.Side];
            float? was = null;
            for (float t = 0.2f; t <= 30; t += 1)
            {
                var q = plan.ByGate(o.Side, o.At, depth + t);
                if (plan.Building(q) <= 0) break;
                bool paved = t <= plan.Width(q);
                float h = paved ? plan.Apron(q, t / plan.Width(q)) : world.Ground(q);
                bool shaped = paved || Math.Abs(h - plan.Raw(q)) > 0.3f;
                if (was is { } from && shaped && Math.Abs(h - from) > 0.6f) climbs.Add(At(q) + FormattableString.Invariant($" {o.What} by {h - from:F2} a metre"));
                was = h;
            }
        }
        Count("too steep a way up", climbs);

        // 3. a walk from the street outside each opening to the pitch
        // (a side door: to the concourse past its flight, or the level its flight goes to; a gate: on to the pitch)
        foreach (var o in openings)
            if (world.ToPitch(o.Side, o.At, o.Half * 2, o.Door) is { } stuck)
                faults.Add(FormattableString.Invariant($"no way in by side {o.Side} {o.What} at {o.At:F1}, got to {stuck}"));
        // (a synthetic ground 7 m off all round may leave a small hall no room for any flight or stair: THE HALL's 13 m deep sides)
        bool NoRoom(StadiumGround.Gate g) => g.Outer > g.Level
            ? plan.Of.Depths[g.Side] - StadiumGround.InsideFlat - (g.Outer - g.Level) / StadiumGround.FlightSlope < StadiumGround.Pin
            : plan.Straight(g.Side).Half - plan.Of.GateWidth / 2 < (g.Level - g.Outer) / 0.5f;
        if (plan.Gates.Length > 0 && plan.Gates.All(g => g.Access == StadiumGround.Access.Closed) && !(building == null && plan.Gates.All(NoRoom)))
            faults.Add("every gate closed");
        // (an arena on real ground: a synthetic one 7 m up all round has no room for any flight, and is rightly all wall)
        // (a venue planned without any gate or door has no way in on any ground)
        if (openings.Count == 0 && (building != null || plan.Doors.Length + plan.Gates.Length == 0)) faults.Add("no way in at all");
        return (plan, faults);
    }

    /// <summary>The collision faces and the graded ground on a leaf's lattice, asked and walked.</summary>
    private sealed class Walk
    {
        private const float Bucket = 4f, Spacing = 0.35f;
        private readonly StadiumGround _plan;
        private readonly Vector3[] _faces;
        private float _turn;
        private readonly Dictionary<(int, int), List<int>> _buckets = new();
        private readonly Dictionary<(int, int), float> _lattice = new();
        // the floors every walk asks again
        private readonly Dictionary<(int, int), List<float>> _columns = new();

        public Walk(StadiumGround plan, Vector3[] faces)
        {
            (_plan, _faces) = (plan, faces);
            for (int t = 0; t + 2 < faces.Length; t += 3)
            {
                Vector3 a = faces[t], b = faces[t + 1], c = faces[t + 2];
                for (int i = Cell(Math.Min(a.X, Math.Min(b.X, c.X))); i <= Cell(Math.Max(a.X, Math.Max(b.X, c.X))); i++)
                    for (int j = Cell(Math.Min(a.Z, Math.Min(b.Z, c.Z))); j <= Cell(Math.Max(a.Z, Math.Max(b.Z, c.Z))); j++)
                    {
                        if (!_buckets.TryGetValue((i, j), out var list)) _buckets[(i, j)] = list = new();
                        list.Add(t);
                    }
            }
        }

        private static int Cell(float x) => (int)MathF.Floor(x / Bucket);

        /// <summary>Turns the lattice: a leaf's lies any way to the stadium.</summary>
        public void Turn(float deg)
        {
            _turn = Mathf.DegToRad(deg);
            _lattice.Clear();
            _columns.Clear();
        }

        /// <summary>The graded ground as a leaf's triangles have it.</summary>
        public float Ground(Vector2 p)
        {
            const float C = StadiumGround.Cell;
            p = p.Rotated(_turn);
            int i = (int)MathF.Floor(p.X / C), j = (int)MathF.Floor(p.Y / C);
            float fx = p.X / C - i, fz = p.Y / C - j;
            float V(int x, int y)
            {
                if (_lattice.TryGetValue((x, y), out float h)) return h;
                var q = new Vector2(x * C, y * C).Rotated(-_turn);
                return _lattice[(x, y)] = _plan.Graded(q, _plan.Raw(q));
            }
            float a = V(i, j), d = V(i + 1, j + 1);
            return fx > fz ? a + (V(i + 1, j) - a) * fx + (d - V(i + 1, j)) * fz : a + (V(i, j + 1) - a) * fz + (d - V(i, j + 1)) * fx;
        }

        /// <summary>Where a vertical line meets the faces, and whether each is flat enough to stand on.</summary>
        public List<(float Y, bool Stand)> Hits(Vector2 at)
        {
            var hits = new List<(float, bool)>();
            if (!_buckets.TryGetValue((Cell(at.X), Cell(at.Y)), out var list)) return hits;
            foreach (int t in list)
            {
                Vector3 a = _faces[t], b = _faces[t + 1], c = _faces[t + 2];
                float d = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
                if (Math.Abs(d) < 1e-6f) continue;
                float l1 = ((b.Z - c.Z) * (at.X - c.X) + (c.X - b.X) * (at.Y - c.Z)) / d;
                float l2 = ((c.Z - a.Z) * (at.X - c.X) + (a.X - c.X) * (at.Y - c.Z)) / d;
                float l3 = 1 - l1 - l2;
                if (l1 < -1e-4f || l2 < -1e-4f || l3 < -1e-4f) continue;
                var n = (b - a).Cross(c - a).Normalized();
                hits.Add((l1 * a.Y + l2 * b.Y + l3 * c.Y, Math.Abs(n.Y) > 0.705f));
            }
            return hits;
        }

        /// <summary>Whether a face stands in the way from <paramref name="p"/> to <paramref name="q"/>.</summary>
        public bool Blocked(Vector3 p, Vector3 q)
        {
            var dir = q - p;
            for (int i = Cell(Math.Min(p.X, q.X)); i <= Cell(Math.Max(p.X, q.X)); i++)
                for (int j = Cell(Math.Min(p.Z, q.Z)); j <= Cell(Math.Max(p.Z, q.Z)); j++)
                {
                    if (!_buckets.TryGetValue((i, j), out var list)) continue;
                    foreach (int t in list)
                    {
                        Vector3 a = _faces[t], e1 = _faces[t + 1] - a, e2 = _faces[t + 2] - a;
                        var h = dir.Cross(e2);
                        float det = e1.Dot(h);
                        if (Math.Abs(det) < 1e-7f) continue;
                        var from = p - a;
                        float u = from.Dot(h) / det;
                        if (u < -1e-4f || u > 1.0001f) continue;
                        var r = from.Cross(e1);
                        float v = dir.Dot(r) / det;
                        if (v < -1e-4f || u + v > 1.0001f) continue;
                        float k = e2.Dot(r) / det;
                        if (k >= 0 && k <= 1) return true;
                    }
                }
            return false;
        }

        /// <summary>The floors at a column a walker fits on: walkable, 2.1 m of headroom over it.</summary>
        private List<float> Floors(Vector2 p)
        {
            var hits = Hits(p);
            float ground = Ground(p);
            var all = hits.Append((Y: ground, Stand: true)).ToList();
            return all.Where(h => h.Stand && !all.Any(o => o.Y > h.Y + 0.06f && o.Y < h.Y + 2.1f)).Select(h => h.Y).ToList();
        }

        /// <summary>Whether a walker who came by a side door stands in the concourse past it: behind its flight, at its level.</summary>
        private bool Through(StadiumGround.Door door, Vector2 p, float d, float y)
        {
            float run = door.Split ? StadiumGround.InsideFlat + Math.Abs(door.Outer - door.Target) / StadiumGround.FlightSlope : 1f;
            float level = door.Access == StadiumGround.Access.Upper ? door.Target : _plan.Floor(p);
            return d < _plan.Of.Depths[door.Side] - run - 0.7f && d > 0 && Math.Abs(y - level) < 0.3f;
        }

        /// <summary>
        /// Walks from the bare ground, 5 m past where the stadium shapes it (12 m out at least), towards an opening (nearer where a building stands there), outside the facade only
        /// along that side and off every building, through it only at the opening (<paramref name="x"/> along the side,
        /// <paramref name="width"/> wide), towards the pitch: null when it gets there, else the nearest point reached.
        /// </summary>
        public string? ToPitch(int side, float x, float width, StadiumGround.Door? door)
        {
            var (centre, tan, normal, half) = _plan.Straight(side);
            float depth = _plan.Of.Depths[side], out_ = 1.5f, far = 12;
            for (float t = 0; t <= 55; t += 0.5f)
            {
                var q = _plan.ByGate(side, x, depth + t);
                if (Math.Abs(_plan.Graded(q, _plan.Raw(q)) - _plan.Raw(q)) > 0.05f) far = Math.Max(far, t + 5);
            }
            // short of the first building out from the opening (a mouth keeps 1.5 m clear, or it is closed)
            while (out_ < far && _plan.Building(_plan.ByGate(side, x, depth + out_ + 0.5f)) > 0.3f) out_ += 0.5f;
            var start = _plan.ByGate(side, x, depth + out_);
            // a last way in may lead past a building that stands against it
            bool walled = _plan.Blocked(side, x - width / 2, x + width / 2);
            List<float> Column(int i, int j) => _columns.TryGetValue((i, j), out var c) ? c : _columns[(i, j)] = Floors(new Vector2(i, j) * Spacing);
            var queue = new PriorityQueue<(int I, int J, float Y), float>();
            var seen = new HashSet<(int, int, int)>();
            int si = (int)MathF.Round(start.X / Spacing), sj = (int)MathF.Round(start.Y / Spacing);
            if (Column(si, sj).Count == 0) return "no street to start on";
            queue.Enqueue((si, sj, Column(si, sj).Min()), 0);
            (float D, Vector2 P, float Y) best = (float.MaxValue, start, 0);
            while (queue.TryDequeue(out var at, out _))
            {
                var p = new Vector2(at.I, at.J) * Spacing;
                var (d, _, _) = _plan.Locate(p);
                if (d < best.D) best = (d, p, at.Y);
                if (door == null ? d < -2 && Math.Abs(at.Y) < 0.2f : Through(door, p, d, at.Y)) return null;
                foreach (var (di, dj) in ((int, int)[])[(1, 0), (-1, 0), (0, 1), (0, -1)])
                {
                    var next = new Vector2(at.I + di, at.J + dj) * Spacing;
                    var (nd, nn, _) = _plan.Locate(next);
                    bool outside = nd > _plan.DepthAt(next) + 0.05f;
                    // outside, along this side; in and out only by the gate
                    if (outside && (nn.Dot(normal) < 0.99f || nd > depth + out_ + 4)) continue;
                    if (outside && !walled && _plan.Building(next) <= 0) continue;
                    if (outside != d > _plan.DepthAt(p) + 0.05f && Math.Abs((next - centre).Dot(tan) - x) > width / 2) continue;
                    foreach (float y in Column(at.I + di, at.J + dj))
                    {
                        if (Math.Abs(y - at.Y) > 0.45f || !seen.Add((at.I + di, at.J + dj, (int)MathF.Round(y * 4)))) continue;
                        if (Blocked(new Vector3(p.X, at.Y + 0.55f, p.Y), new Vector3(next.X, y + 0.55f, next.Y))
                            || Blocked(new Vector3(p.X, at.Y + 1.5f, p.Y), new Vector3(next.X, y + 1.5f, next.Y))) continue;
                        // towards the pitch first, but every way tried
                        queue.Enqueue((at.I + di, at.J + dj, y), Math.Max(0, nd));
                    }
                }
            }
            return FormattableString.Invariant($"d {best.D:F1} of {depth:F1} at ({best.P.X:F1},{best.P.Y:F1}) y {best.Y:F1}");
        }
    }

    // ---- on the real leaves ---------------------------------------------------------------------

    public static bool GroundRequested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--stadiumground") >= 0;

    /// <summary><c>--stadiumground --leaves dir</c> (#3144): the same on the real leaves, one line a bowl. Not in a tier.</summary>
    public static int RunGround()
    {
        // as the game reads them: without what a stadium takes from the data
        var store = Leaves.EarthLeaves.Region(Leaves.LeafStore.Open(Core.TerrainPaths.FindLeafDir()));
        var stadiums = StadiumLeaves.OnLeaves(store.Get, store.Has);
        int failed = 0, covered = 0, bowls = 0;
        foreach (var s in StadiumCatalog.All.Where(s => s.Kind != VenueKind.OpenAir))
        {
            bowls++;
            var key = CubeKey.FromEcef(s.Centre.ToEcef(), Leaves.LeafFrames.LeafLevel);
            if (!store.Has(key))
            {
                GD.Print($"[stadiumground] {s.Name}: not in these leaves");
                continue;
            }
            covered++;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (stadiums.TryPlace(s) is not { Outside: { } raw, Ground: { } built } p)
            {
                failed++;
                GD.Print($"[stadiumground] {s.Name}: FAIL no ground");
                continue;
            }
            var road = stadiums.RoadOf(s);
            var (plan, faults) = Verify(s, raw, road, stadiums.BuildingOf(s));
            if (faults.Count > 0) failed++;
            GD.Print(FormattableString.Invariant($"[stadiumground] {s.Name}: buildings indexed in {stadiums.BuildingMs.GetValueOrDefault(s):F0} ms, planned and checked in {clock.Elapsed.TotalSeconds:F1} s"));
            GD.Print(FormattableString.Invariant($"[stadiumground] {s.Name}: {(faults.Count == 0 ? "ok" : "FAIL")} roads {stadiums.RoadLines.GetValueOrDefault(s)} ")
                + $"{Describe(plan)}{(faults.Count == 0 ? "" : "; " + string.Join("; ", faults))}");
        }
        bool ok = failed == 0 && covered > 0;
        GD.Print($"[stadiumground] RESULT: {(ok ? "ok" : "FAILED")} ({failed} of {covered} fail, {covered} of {bowls} bowls covered)");
        return ok ? 0 : 1;
    }

    private static string Fmt(List<float> hs) => string.Join(", ", hs.OrderBy(h => h).Select(h => h.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>The heights at which a vertical line through (u, v) meets the collision faces.</summary>
    /// <summary>How long a side's straight is between its rounded corners.</summary>
    private static float Straight(StadiumSpec s, StadiumSide side) =>
        2 * ((side is StadiumSide.North or StadiumSide.South ? s.FrontHalfU : s.FrontHalfV) - s.FrontCorner);

    private static List<float> Heights(Vector3[] faces, Vector2 at)
    {
        var hits = new List<float>();
        for (int t = 0; t + 2 < faces.Length; t += 3)
        {
            Vector3 a = faces[t], b = faces[t + 1], c = faces[t + 2];
            float d = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
            if (Math.Abs(d) < 1e-6f) continue;
            float l1 = ((b.Z - c.Z) * (at.X - c.X) + (c.X - b.X) * (at.Y - c.Z)) / d;
            float l2 = ((c.Z - a.Z) * (at.X - c.X) + (a.X - c.X) * (at.Y - c.Z)) / d;
            float l3 = 1 - l1 - l2;
            if (l1 < 0 || l2 < 0 || l3 < 0) continue;
            hits.Add(l1 * a.Y + l2 * b.Y + l3 * c.Y);
        }
        return hits;
    }
}

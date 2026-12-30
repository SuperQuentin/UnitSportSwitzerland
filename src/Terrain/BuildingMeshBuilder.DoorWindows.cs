using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// The windows a door takes the place of (#3267, DoorWindows): the grids a door is centred in, and the patch of wall over them.
public static partial class BuildingMeshBuilder
{
    /// <summary>No patches: a window stands half behind a door's frame, as before #3267 (the survey's "before").</summary>
    internal static bool DoorPatchOff { get; set; } = Core.CmdArgs.Has("--no-register-doors");

    /// <summary>The window columns' pitch factor of a row's house, by its seed (<see cref="RowSeed"/>).</summary>
    private static float RowPitch(uint seed) => RowPitches[(int)(Unit(seed, 3) * RowPitches.Length) % RowPitches.Length];

    /// <summary>
    /// <see cref="WindowGrids(Building)"/> with a row's walls split at its houses, each stretch with its own columns, as the mesh draws
    /// them (<see cref="AppendRowPieces"/>). <paramref name="houses"/>: the solid's entry of <see cref="BuildingTile.Houses"/>, or null;
    /// <paramref name="placeSeed"/>: its <see cref="BuildingPlace"/>'s.
    /// </summary>
    internal static List<StreetSignPlan.FacadeGrid> WindowGrids(Building b, HouseRowRule.House[]? houses, uint placeSeed)
    {
        var grids = WindowGrids(b);
        if (houses == null || grids.Count == 0) return grids;
        var runs = new List<WallRun>(b.TriangleCount);
        WallRuns(b, float.MaxValue, runs);
        var split = RowRuns(b, houses, runs, float.MaxValue);
        var all = new List<StreetSignPlan.FacadeGrid>();
        foreach (var g in grids)
        {
            if (!split.TryGetValue((g.Tangent.X, g.Tangent.Y, g.Start), out var row)) { all.Add(g); continue; }
            foreach (var s in row.Stretches)
            {
                float len = s.U1 - s.U0;
                all.Add(g with { Start = g.Start + s.U0, Length = len, Scale = StretchScale(len, s.House >= 0 ? RowPitch(RowSeed(placeSeed, houses[s.House].Egid)) : 1f) });
            }
        }
        return all;
    }

    /// <summary>How much u is stretched along <paramref name="len"/> metres of wall so that whole columns fit.</summary>
    private static float StretchScale(float len, float pitch) => Math.Max(1, Mathf.RoundToInt(len / (WindowSpacing * pitch))) * WindowSpacing / len;

    /// <summary>The window columns along a facade (its normal and its line's offset), by metres along (-normal.Y, normal.X).</summary>
    internal static List<DoorWindows.Columns> ColumnsOn(List<StreetSignPlan.FacadeGrid> grids, Vector2 normal, float offset, float from, float to)
    {
        var t = new Vector2(-normal.Y, normal.X);
        var walls = new List<DoorWindows.Columns>();
        foreach (var g in grids)
        {
            var outward = new Vector2(g.Tangent.Y, -g.Tangent.X);
            float dot = outward.Dot(normal);
            if (Mathf.Abs(dot) < 0.99f) continue;
            // the grid's middle: on this facade's line, and somewhere in the stretch asked for
            var middle = outward * g.Offset + g.Tangent * (g.Start + g.Length / 2);
            float s = middle.Dot(t);
            if (Mathf.Abs(middle.Dot(normal) - offset) > 0.3f || s + g.Length / 2 < from || s - g.Length / 2 > to) continue;
            bool shutters = EstateEntrance.MayHaveShutters(g.Count, g.Storey);
            float width = WindowSpacing / g.Scale;
            walls.Add(new DoorWindows.Columns(s - g.Length / 2, width, Mathf.RoundToInt(g.Length / width),
                shutters ? EstateEntrance.ShutterLo : EstateEntrance.GlassLo, shutters ? EstateEntrance.ShutterHi : EstateEntrance.GlassHi));
        }
        return walls;
    }

    /// <summary>
    /// The wall over the windows a door's frame touches: the wall's own triangles cut to those windows' cells round the door, 1.5 cm out,
    /// with the wall's colour and frame and no windows. Read from the mesh, so its grid is the one the shader draws. A shop's front covers
    /// its wall itself, an estate's entrance has its panel.
    /// </summary>
    private static void AppendDoorPatches(BuildingTile tile, DoorSpot[] doors, MeshData mesh, FacadeSink sink)
    {
        foreach (var d in doors)
        {
            if (d.Width <= 0 || d.Span > 0 || d.Entrance != null || d.Level != 0 || !Drawn(tile.Buildings[d.Index])) continue;
            foreach (var (a, c, e, first) in WallAt(tile, mesh, d))
            {
                var grid = GridAt(mesh, first, d, out float scale, out float u);
                bool shutters = EstateEntrance.MayHaveShutters(mesh.Uv2s[first].X, mesh.Frames[first * 4 + 2]) || mesh.Colors[first].A < 0.999f;
                // short of another front's glass on this wall
                float from = float.MinValue, to = float.MaxValue;
                foreach (var o in doors)
                {
                    if (o.Index != d.Index || o.Span <= 0 || o.Outward.Dot(d.Outward) < 0.98f || Mathf.Abs((o.Position - d.Position).Dot(d.Outward)) > 0.5f) continue;
                    float at = u + (o.Position - d.Position).Dot(new Vector3(mesh.Frames[first * 4], 0, mesh.Frames[first * 4 + 1])) * scale, half = (o.Span / 2 + 0.05f) * scale;
                    if (at < u) from = Mathf.Max(from, at + half); else to = Mathf.Min(to, at - half);
                }
                foreach (var r in DoorWindows.Patches(grid, WindowSpacing, shutters ? EstateEntrance.ShutterLo : EstateEntrance.GlassLo,
                    shutters ? EstateEntrance.ShutterHi : EstateEntrance.GlassHi, (from, to)))
                {
                    var poly = DoorWindows.Clip((a, mesh.Uvs[first]), (c, mesh.Uvs[first + 1]), (e, mesh.Uvs[first + 2]), r);
                    // a plain wall's count carries the ground's depth in its fraction (StoreyFoot.Carry); under the patch's flags the shader reads it whole
                    var wall = mesh.Uv2s[first];
                    var flag = new Vector2(wall.Y is > -0.01f and < 0.08f ? Mathf.Floor(wall.X) : wall.X, r.V1 < 1f ? BlindGroundFlag : BlankWallFlag);
                    for (int k = 1; k + 1 < poly.Count; k++)
                    {
                        var (p, q, w) = (poly[0], poly[k], poly[k + 1]);
                        if ((q.P - p.P).Cross(w.P - p.P).Dot(d.Outward) > 0f) (q, w) = (w, q);   // Godot's front face is clockwise
                        foreach (var x in (ReadOnlySpan<(Vector3 P, Vector2 Uv)>)[p, q, w])
                        {
                            sink.V.Add(x.P + d.Outward * DoorWindows.StandOff); sink.C.Add(mesh.Colors[first]); sink.Uv.Add(x.Uv); sink.Uv2.Add(flag);
                            for (int j = 0; j < 4; j++) sink.Frames.Add(mesh.Frames[first * 4 + j]);
                        }
                    }
                }
            }
        }
    }

    /// <summary>The door in the window grid of the mesh triangle whose first vertex is <paramref name="first"/>: how much u is stretched there,
    /// and the door's own u.</summary>
    private static DoorWindows.InGrid GridAt(MeshData mesh, int first, DoorSpot d, out float scale, out float u)
    {
        var tangent = new Vector3(mesh.Frames[first * 4], 0, mesh.Frames[first * 4 + 1]);
        float storey = mesh.Frames[first * 4 + 2];
        // u over metres, by the triangle's widest side
        (float du, float ds) = (0, 0);
        for (int k = 0; k < 3; k++)
        {
            int p = first + k, q = first + (k + 1) % 3;
            float s = (mesh.Vertices[q] - mesh.Vertices[p]).Dot(tangent);
            if (Mathf.Abs(s) > Mathf.Abs(ds)) (du, ds) = (mesh.Uvs[q].X - mesh.Uvs[p].X, s);
        }
        scale = Mathf.Abs(ds) > 1e-4f ? du / ds : 1f;
        u = mesh.Uvs[first].X + (d.Position - mesh.Vertices[first]).Dot(tangent) * scale;
        float V(float y) => mesh.Uvs[first].Y + (y - mesh.Vertices[first].Y) / storey;
        float open = (d.Width / 2 + DoorWindows.Jamb / 2) * scale, frame = (d.Width / 2 + DoorWindows.Jamb) * scale;
        return new DoorWindows.InGrid(u - frame, u + frame, V(d.Position.Y), V(d.Position.Y + d.Height + DoorWindows.Jamb),
            u - open, u + open, V(d.Position.Y + d.Height + DoorWindows.Jamb / 2));
    }

    /// <summary>The mesh's triangles with a window grid on the wall a door stands in, within 5 m of it along the wall.</summary>
    private static IEnumerable<(Vector3 A, Vector3 B, Vector3 C, int First)> WallAt(BuildingTile tile, MeshData mesh, DoorSpot d)
    {
        var b = tile.Buildings[d.Index];
        int from = mesh.TriangleAt(d.Index, 0), next = mesh.TriangleAt(d.Index, b.TriangleCount);
        if (from < 0) yield break;
        // the solids' triangles end where the next one's start; past the last solid come the overhangs, which carry no grid
        int end = next > from ? next : mesh.Vertices.Length;
        for (int v = from; v + 2 < end; v += 3)
        {
            if (mesh.Frames[v * 4 + 2] <= 0.5f || mesh.Uv2s[v].X < 0.5f || mesh.Uv2s[v].Y >= 0.1f) continue;
            if (Mathf.Max(mesh.Uvs[v].Y, Mathf.Max(mesh.Uvs[v + 1].Y, mesh.Uvs[v + 2].Y)) <= 0f) continue;
            var (a, c, e) = (mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]);
            var n = (c - a).Cross(e - a);
            float len = n.Length();
            if (len < 1e-6f || Mathf.Abs(n.Dot(d.Outward)) < 0.98f * len || Mathf.Abs((a - d.Position).Dot(d.Outward)) > 0.3f) continue;
            var along = new Vector3(-d.Outward.Z, 0, d.Outward.X);
            float s0 = (a - d.Position).Dot(along), s1 = (c - d.Position).Dot(along), s2 = (e - d.Position).Dot(along);
            if (Mathf.Min(s0, Mathf.Min(s1, s2)) > 5f || Mathf.Max(s0, Mathf.Max(s1, s2)) < -5f) continue;
            yield return (a, c, e, v);
        }
    }

    /// <summary>
    /// How many windows a door's frame touches (and in how many columns), and how many of those still show beside it in <paramref name="mesh"/> (built with its
    /// doors): sampled at the window's corners and middles outside the frame, each on the wall and under no patch. For the survey.
    /// </summary>
    internal static (int Touched, int Cut, int Columns) WindowsAt(BuildingTile tile, MeshData mesh, DoorSpot d)
    {
        // a window by its middle's place along the wall and its storey: the wall's two triangles tell of the same one
        var touched = new HashSet<(int Wall, int Row)>();
        var cut = new HashSet<(int, int)>();
        var middles = new List<float>();
        var patches = new List<int>();
        for (int v = mesh.Vertices.Length - 3; v >= 0; v -= 3)
            if (mesh.Uv2s[v].Y is BlindGroundFlag or BlankWallFlag && mesh.Uvs[v].Y > -0.5f && mesh.Vertices[v].DistanceSquaredTo(d.Position) < 100f) patches.Add(v);
        foreach (var (a, c, e, first) in WallAt(tile, mesh, d))
        {
            var g = GridAt(mesh, first, d, out float scale, out _);
            var tangent = new Vector3(mesh.Frames[first * 4], 0, mesh.Frames[first * 4 + 1]);
            float storey = mesh.Frames[first * 4 + 2];
            for (int col = Mathf.FloorToInt(g.U0 / WindowSpacing); col <= Mathf.FloorToInt(g.U1 / WindowSpacing); col++)
                for (int row = Math.Max(0, Mathf.FloorToInt(g.V0)); row <= Mathf.FloorToInt(g.V1); row++)
                {
                    float u0 = (col + EstateEntrance.GlassLo) * WindowSpacing, u1 = (col + EstateEntrance.GlassHi) * WindowSpacing, v0 = row + 0.32f, v1 = row + 0.76f;
                    if (u1 <= g.U0 || u0 >= g.U1 || v1 <= g.V0 || v0 >= g.V1) continue;
                    var across = new Vector2(d.Outward.Z, -d.Outward.X);
                    var centre = mesh.Vertices[first] - d.Position + tangent * (((u0 + u1) / 2 - mesh.Uvs[first].X) / scale);
                    float place = new Vector2(centre.X, centre.Z).Dot(across);
                    int column = middles.FindIndex(m => Mathf.Abs(m - place) < 0.5f);
                    if (column < 0) { column = middles.Count; middles.Add(place); }
                    for (int i = 0; i <= 4; i++)
                        for (int j = 0; j <= 4; j++)
                        {
                            float pu = Mathf.Lerp(u0 + 0.02f, u1 - 0.02f, i / 4f), pv = Mathf.Lerp(v0 + 0.01f, v1 - 0.01f, j / 4f);
                            var p = mesh.Vertices[first] + tangent * ((pu - mesh.Uvs[first].X) / scale) + Vector3.Up * ((pv - mesh.Uvs[first].Y) * storey);
                            if (!Inside(p, a, c, e, 0.02f)) continue;
                            touched.Add((column, row));
                            if (pu > g.U0 && pu < g.U1 && pv < g.V1) continue;   // behind the door
                            bool hidden = false;
                            foreach (int q in patches)
                                if (hidden = Inside(p, mesh.Vertices[q], mesh.Vertices[q + 1], mesh.Vertices[q + 2], 0.05f)) break;
                            if (!hidden) cut.Add((column, row));
                        }
                }
        }
        return (touched.Count, cut.Count, touched.Select(w => w.Wall).Distinct().Count());

        // on the triangle, within `off` of its plane and a hair past its edges
        static bool Inside(Vector3 p, Vector3 a, Vector3 b, Vector3 c, float off)
        {
            var (v0, v1, v2) = (b - a, c - a, p - a);
            var n = v0.Cross(v1);
            float len = n.Length();
            if (len < 1e-7f || Mathf.Abs(v2.Dot(n)) > off * len) return false;
            float d00 = v0.Dot(v0), d01 = v0.Dot(v1), d11 = v1.Dot(v1), d20 = v2.Dot(v0), d21 = v2.Dot(v1), den = d00 * d11 - d01 * d01;
            float v = (d11 * d20 - d01 * d21) / den, w = (d00 * d21 - d01 * d20) / den;
            return v >= -0.005f && w >= -0.005f && v + w <= 1.005f;
        }
    }
}

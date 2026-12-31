using Godot;
using UnitSport.Interiors;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// What lights a terminal's section, in the table the interior shaders read (<see cref="RoomLights"/>, whose layout this
/// is): the ceiling's rows of lamps as one even light, so two sections meet without a line; every window of the level
/// within reach, daylight and the sun's patch; and the rooms' rectangles, which keep both windows out.
/// </summary>
public static class TerminalLights
{
    /// <summary>How far a window's daylight goes, metres: it is gone there, so a section can leave out the ones beyond.</summary>
    public const float Reach = 26;
    /// <summary>The shader walks no more than this many.</summary>
    private const int Most = 250;

    /// <summary>The section's table: a light every four texels, as <see cref="RoomLights"/> has them. Any thread.</summary>
    public static float[] Table(TerminalShape shape, TerminalTile tile)
    {
        var plan = shape.Plan;
        float y0 = shape.Y(tile.Level);
        var seen = tile.Square.Grow(12);
        var near = tile.Square.Grow(12 + Reach);
        const float far = 1e5f;
        var o = new List<float>();
        void Add(float x, float y, float z, float kind, float a, float b, float c, float d, float x0, float z0, float x1, float z1, float lo, float hi, float e)
            => o.AddRange([x, y, z, kind, a, b, c, d, x0, z0, x1, z1, lo, hi, e, 0]);

        foreach (var z in plan.Zones)
        {
            if (z.Level != tile.Level || z.IsHall || z.Patch) continue;
            var r = z.Room!.Value;
            var c = z.Frame.Out(r.Center);
            float reach = MathF.Sqrt(r.W * r.W + r.D * r.D) / 2;
            if (!seen.Overlaps(new Rect(c.X - reach, c.Y - reach, c.X + reach, c.Y + reach))) continue;
            Add(c.X, y0, c.Y, 4, MathF.Cos(z.Frame.Yaw), MathF.Sin(z.Frame.Yaw), r.W / 2 - 0.03f, r.D / 2 - 0.03f, c.X - reach, c.Y - reach, c.X + reach, c.Y + reach, y0 - 0.1f, y0 + z.Clear + 0.1f, 0);
        }
        // (its height at the tile's middle: the realistic floors mirror the lamps up there)
        var over = plan.Zones.FirstOrDefault(z => z.Level == tile.Level && z.IsHall && z.Holds(tile.Square.Center)) ?? plan.Zones.FirstOrDefault(z => z.Level == tile.Level && z.IsHall);
        Add(0, 0, 0, 2, 1, over != null ? y0 + over.ClearAt(tile.Square.Center) : 0, 0, 0, -far, -far, far, far, -far, far, 0);
        var windows = new List<(float D, WallPiece W, WallCut C, TerminalZone Z)>();
        foreach (var w in shape.Walls)
        {
            if (w.Wall.Other != TerminalWall.Outside) continue;
            var z = plan.Zones[w.Wall.Zone];
            // this level's, and those of a tall hall under a mezzanine
            bool own = w.Wall.Level == tile.Level;
            if (!own && !(plan.Levels[tile.Level].Mezzanine && w.FromY < y0 && w.FromY + z.Clear > y0 + 1)) continue;
            foreach (var c in w.Cuts)
            {
                if (c.Kind == WallCutKind.Blind) continue;
                var m = w.At((c.U0 + c.U1) / 2, 0);
                if (near.Holds(m)) windows.Add((m.DistanceTo(tile.Square.Center), w, c, z));
            }
        }
        foreach (var (_, w, c, z) in windows.OrderBy(w => w.D).Take(Most - o.Count / 16))
        {
            var m = w.At((c.U0 + c.U1) / 2, 0);
            // a hall's daylight stays between its walls' extent, and a tall one's falls on the mezzanine over its neighbour
            bool own = w.Wall.Level == tile.Level;
            var (x0, z0, x1, z1) = own ? (z.Pieces.Min(p => p.Min.X) - 0.1f, z.Pieces.Min(p => p.Min.Y) - 0.1f, z.Pieces.Max(p => p.Max.X) + 0.1f, z.Pieces.Max(p => p.Max.Y) + 0.1f) : (-far, -far, far, far);
            Add(m.X, w.FromY + (c.Bottom + c.Top) / 2, m.Y, 3, -w.Wall.Out.X, -w.Wall.Out.Y, (c.U1 - c.U0) / 2, (c.Top - c.Bottom) / 2, x0, z0, x1, z1, -far, far, Reach);
        }
        return o.ToArray();
    }

    /// <summary>Only the ceiling's even light: a lift's, wherever it is.</summary>
    public static readonly float[] Even = [0, 0, 0, 2, 1, 0, 0, 0, -1e5f, -1e5f, 1e5f, 1e5f, -1e5f, 1e5f, 0, 0];

    /// <summary>The table as the shader's texture. The main thread's work: it makes a Godot object.</summary>
    public static ImageTexture Texture(float[] table)
    {
        int texels = table.Length / 4, width = Math.Max(1, texels);
        var bytes = new byte[width * 2 * 16];
        Buffer.BlockCopy(new[] { 0f, table.Length / 16f, 0f, 0f }, 0, bytes, 0, 16);
        Buffer.BlockCopy(table, 0, bytes, width * 16, table.Length * 4);
        return ImageTexture.CreateFromImage(Image.CreateFromData(width, 2, false, Image.Format.Rgbaf, bytes));
    }
}

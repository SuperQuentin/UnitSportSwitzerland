using System;
using System.Collections;
using System.Threading.Tasks;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Where a tile's ground is covered by what is built on it (#2732): its roads and rails to their edge (a street to its
/// pavement's), its buildings' plan, and the snow of its ski slopes (#3406), on a grid of half metres in the tile's own frame. What grows on the ground
/// (<see cref="GroundScatter"/>) stays off it. Made once a tile on a worker, from the same tiles the roads and slopes are drawn from.
/// </summary>
public sealed class GroundMask
{
    private const int PerM = 2, Size = 1000 * PerM;
    private const float Verge = 0.25f, Pavement = 2.6f;

    private readonly BitArray _covered = new(Size * Size);

    /// <summary>Whether a tile-local point is on something built, or under a slope's snow. False outside the tile.</summary>
    public bool Covers(Vector3 local)
    {
        int x = Mathf.FloorToInt(local.X * PerM), z = Mathf.FloorToInt(local.Z * PerM);
        return (uint)x < Size && (uint)z < Size && _covered[z * Size + x];
    }

    /// <summary>A tile's mask, null where it has none of these.</summary>
    public static Task<GroundMask?> Load(IChunkSource? source, TileId tile) => source == null ? Task.FromResult<GroundMask?>(null) : Task.Run<GroundMask?>(async () =>
    {
        var roads = await source.LoadRoadsAsync(tile).ConfigureAwait(false);
        var buildings = await source.LoadBuildingsAsync(tile).ConfigureAwait(false);
        var pistes = await source.LoadPistesAsync(tile).ConfigureAwait(false);
        return roads == null && buildings == null && pistes == null ? null : Of(roads, buildings, pistes);
    });

    public static GroundMask Of(RoadTile? roads, BuildingTile? buildings, PisteTile? pistes = null)
    {
        var mask = new GroundMask();
        if (roads != null)
            foreach (var s in roads.Segments)
            {
                if (s.Class == RoadClass.Unknown || s.Class > RoadClass.Railway || (s.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge)) != 0) continue;
                float half = s.Width / 2 + (s.Attributes.Has(RoadAttrFlags.Urban) ? Pavement : s.Class == RoadClass.Railway ? 1f : Verge);
                for (int i = 0; i + 5 < s.Points.Length; i += 3)
                    mask.Strip(s.Points[i], s.Points[i + 2], s.Points[i + 3], s.Points[i + 5], half);
            }
        if (buildings != null)
            foreach (var b in buildings.Buildings)
                for (int i = 0; i + 8 < b.Triangles.Length; i += 9)
                    mask.Triangle(new(b.Triangles[i], b.Triangles[i + 2]), new(b.Triangles[i + 3], b.Triangles[i + 5]), new(b.Triangles[i + 6], b.Triangles[i + 8]));
        if (pistes != null) mask.Snow(pistes);
        return mask;
    }

    /// <summary>The slopes' snow, all year (world/ski-snow), from a metre inside its edge, as trees are left out: blades still stand along it.</summary>
    private void Snow(PisteTile pistes)
    {
        for (int z = 0; z < Size; z++)
        {
            int row = (z + 1) / PerM * PisteFormat.Size;   // the vertex nearest the half metre's middle: vertices stand a metre apart
            for (int x = 0; x < Size; x++)
            {
                int i = row + (x + 1) / PerM;
                if (pistes.Slot[i] != 0 && PisteFormat.MaskOf(pistes.Aux[i]) > 0.3f) _covered[z * Size + x] = true;
            }
        }
    }

    private static int Clamp(float v) => (int)Math.Clamp(Math.Floor(v * PerM), 0, Size - 1);

    private void Strip(float ax, float az, float bx, float bz, float half)
    {
        if (Math.Max(ax, bx) < -half || Math.Max(az, bz) < -half || Math.Min(ax, bx) > 1000 + half || Math.Min(az, bz) > 1000 + half) return;
        float vx = bx - ax, vz = bz - az, len2 = Math.Max(vx * vx + vz * vz, 1e-6f);
        for (int z = Clamp(Math.Min(az, bz) - half); z <= Clamp(Math.Max(az, bz) + half); z++)
            for (int x = Clamp(Math.Min(ax, bx) - half); x <= Clamp(Math.Max(ax, bx) + half); x++)
            {
                float px = (x + 0.5f) / PerM - ax, pz = (z + 0.5f) / PerM - az;
                float t = Math.Clamp((px * vx + pz * vz) / len2, 0, 1);
                float dx = px - vx * t, dz = pz - vz * t;
                if (dx * dx + dz * dz <= half * half) _covered[z * Size + x] = true;
            }
    }

    private void Triangle(Vector2 a, Vector2 b, Vector2 c)
    {
        float area = (b - a).Cross(c - a);
        if (Math.Abs(area) < 1e-3f) return;   // a wall, seen from above
        if (area < 0) (b, c) = (c, b);
        for (int z = Clamp(Math.Min(a.Y, Math.Min(b.Y, c.Y))); z <= Clamp(Math.Max(a.Y, Math.Max(b.Y, c.Y))); z++)
            for (int x = Clamp(Math.Min(a.X, Math.Min(b.X, c.X))); x <= Clamp(Math.Max(a.X, Math.Max(b.X, c.X))); x++)
            {
                var p = new Vector2((x + 0.5f) / PerM, (z + 0.5f) / PerM);
                // a quarter metre out, so no blade stands in a wall
                if (Out(a, b, p) && Out(b, c, p) && Out(c, a, p)) _covered[z * Size + x] = true;
            }

        static bool Out(Vector2 a, Vector2 b, Vector2 p)
        {
            var e = b - a;
            return e.Cross(p - a) >= -0.3f * e.Length();
        }
    }
}

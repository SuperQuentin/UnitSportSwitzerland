using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Bike corrals (#2374): the racks and bikes standing in a kerbside bay RoadGen gave to bicycles (<see cref="ParkingBayKind.Bicycle"/>,
/// painted yellow with the bike symbol). Two of S6's racks (<see cref="ClutterKind.BikeRack"/>: four hoops, up to three bikes) fill
/// the bay, bikes across a parallel bay with the front wheel toward the street, along a 45° or square one. Planned with the sidewalk
/// clutter (<see cref="StreetClutterPlan"/>), so they are drawn, collided (the server too) and cached with it; nothing per frame.
/// </summary>
public static class BikeCorrals
{
    /// <summary>The two racks' middles this far each side of the bay's middle, along its long side (m).</summary>
    public const float ParallelOffset = 1.35f, DeepOffset = 1.25f;

    /// <summary>The racks of every corral of a tile's <c>PARK</c>, added to <paramref name="items"/>.</summary>
    public static void AddTo(List<ClutterItem> items, RoadTile roads)
    {
        foreach (var bay in roads.Parking)
        {
            if (bay.Kind != ParkingBayKind.Bicycle) continue;
            // the way a car parked in it would face (Heading: 0 = -Z, about +Y)
            var dir = new Vector3(-MathF.Sin(bay.Heading), 0, -MathF.Cos(bay.Heading));
            var mid = new Vector3(bay.X, bay.Y, bay.Z);
            bool parallel = (bay.Flags & ParkingBayFlags.Parallel) != 0;
            Vector3 front;
            if (parallel)
            {
                // across the bay, toward the street's middle: the side the nearest centreline lies on
                var across = new Vector3(dir.Z, 0, -dir.X);
                front = Toward(roads, mid, across) ? across : -across;
            }
            else front = -dir;   // a 45° or square bay is entered from the lane: the bikes' front wheels toward it
            float offset = parallel ? ParallelOffset : DeepOffset;
            uint h = Hash(bay.X, bay.Z);
            for (int r = 0; r < 2; r++)
            {
                uint hr = h >> (r * 12) | h << (32 - r * 12);
                int bikes = 1 + (int)(hr % 3), first = (int)(hr >> 2 & 3) % 3;
                int variant = bikes | first << 2;
                for (int b = 0; b < 3; b++) variant |= (int)(hr >> (5 + b * 4) & 7) << (8 + b * 3);
                // a parallel bay's racks stand along it, a deep one's one behind the other
                var at = mid + dir * (r == 0 ? -offset : offset);
                items.Add(new ClutterItem(ClutterKind.BikeRack, at, front, variant));
            }
        }
    }

    /// <summary>Whether the nearest car street's centreline within 12 m lies on <paramref name="side"/> of <paramref name="at"/>.</summary>
    private static bool Toward(RoadTile roads, Vector3 at, Vector3 side)
    {
        float best = 144f;
        Vector2 near = default;
        bool found = false;
        foreach (var s in roads.Segments)
        {
            if (!KerbSlots.IsStreet(s.Class)) continue;
            var p = s.Points;
            for (int i = 0; i + 1 < s.PointCount; i++)
            {
                var a = new Vector2(p[i * 3], p[i * 3 + 2]);
                var b = new Vector2(p[i * 3 + 3], p[i * 3 + 5]);
                var ab = b - a;
                float t = ab.LengthSquared() < 1e-6f ? 0 : Mathf.Clamp((new Vector2(at.X, at.Z) - a).Dot(ab) / ab.LengthSquared(), 0, 1);
                var q = a + ab * t;
                float d = q.DistanceSquaredTo(new Vector2(at.X, at.Z));
                if (d < best) { best = d; near = q; found = true; }
            }
        }
        return !found || (near.X - at.X) * side.X + (near.Y - at.Z) * side.Z >= 0;
    }

    private static uint Hash(float x, float z)
    {
        uint h = 2166136261;
        foreach (int v in (ReadOnlySpan<int>)[(int)MathF.Round(x * 10), (int)MathF.Round(z * 10), 0x2374])
            for (int b = 0; b < 4; b++) { h ^= (byte)(v >> (b * 8)); h *= 16777619; }
        return h;
    }
}

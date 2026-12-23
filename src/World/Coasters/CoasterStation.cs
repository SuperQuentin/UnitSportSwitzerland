using Godot;

namespace UnitSport.World.Coasters;

/// <summary>
/// A coaster's station (#2585), in its own frame: the origin on the ground under the middle of the train that stands in it, -Z the
/// way the train leaves, +X the platform's side. The platform is level with the cars' floor; a ramp goes up along its outer edge.
/// The same boxes are drawn, walked on and asked about.
/// </summary>
public static class CoasterStation
{
    public const float HalfLength = 9.5f, Edge = 1.12f, Outer = 4.6f, RampOuter = 6.6f, RampFoot = -10.4f, RampTop = -1.6f, Service = -3.0f, RoofHigh = 6.6f;

    /// <summary>A car's floor, m from the heartline: the platform is level with it.</summary>
    public const float CarFloor = -0.74f;

    /// <summary>The platform's top over the ground.</summary>
    public static float Top(CoasterTrack track, double station) => track.At(station).At.Y + CarFloor;

    /// <summary>The station's frame in the layout.</summary>
    public static Transform3D Frame(CoasterTrack track, double station)
    {
        var f = track.At(station);
        var forward = new Vector3(f.Forward.X, 0, f.Forward.Z).Normalized();
        return new Transform3D(new Basis(forward.Cross(Vector3.Up), Vector3.Up, -forward), new Vector3(f.At.X, 0, f.At.Z));
    }

    /// <summary>Whether <paramref name="p"/> (the station's frame) stands on the platform.</summary>
    public static bool OnPlatform(Vector3 p, float top) => p.X > Edge - 0.3f && p.X < Outer + 0.2f && Mathf.Abs(p.Z) < HalfLength + 0.2f && Mathf.Abs(p.Y - top) < 0.9f;

    /// <summary>A place on the platform beside a seat, where its rider gets out.</summary>
    public static Vector3 Beside(float z, float top) => new(Edge + 0.75f, top + 0.05f, Mathf.Clamp(z, -HalfLength + 0.6f, HalfLength - 0.6f));

    /// <summary>Where nothing else may stand: the station and the way up to it.</summary>
    public static bool Covers(Vector3 p, float margin = 0.3f) => p.X > Service - margin && p.X < RampOuter + 1.2f && p.Z > RampFoot - 2f && p.Z < HalfLength + margin;

    public readonly record struct Piece(Vector3 Centre, Vector3 Size, Basis Turn, bool Rail);

    /// <summary>What a walker stands on or is stopped by.</summary>
    public static List<Piece> Pieces(float top, float rail)
    {
        var list = new List<Piece>();
        void Slab(float x0, float x1, float z0, float z1, float y) => list.Add(new(new Vector3((x0 + x1) / 2, y / 2, (z0 + z1) / 2), new Vector3(x1 - x0, y, z1 - z0), Basis.Identity, false));
        void Fence(float x0, float x1, float z0, float z1, float y) => list.Add(new(new Vector3((x0 + x1) / 2, y + 0.55f, (z0 + z1) / 2), new Vector3(Mathf.Max(x1 - x0, 0.06f), 1.1f, Mathf.Max(z1 - z0, 0.06f)), Basis.Identity, true));
        Slab(Edge, Outer, -HalfLength, HalfLength, top);
        Slab(Service, -Edge, -HalfLength, HalfLength, top);
        Slab(-Edge, Edge, -HalfLength, HalfLength, rail - 0.95f);
        Slab(Outer, RampOuter, RampTop, RampTop + 3.2f, top);
        // the ramp: a slab turned up from its foot to the landing
        float run = RampTop - RampFoot, slope = Mathf.Atan2(top, run), long_ = Mathf.Sqrt(run * run + top * top);
        var turn = new Basis(Vector3.Right, -slope);
        var middle = new Vector3((Outer + RampOuter) / 2, top / 2, (RampFoot + RampTop) / 2);
        list.Add(new(middle - turn * new Vector3(0, 0.1f, 0), new Vector3(RampOuter - Outer - 0.04f, 0.2f, long_), turn, false));
        foreach (float x in new[] { Outer + 0.03f, RampOuter - 0.03f })
            list.Add(new(middle with { X = x } + new Vector3(0, 0.55f, 0), new Vector3(0.06f, 1.1f, long_), turn, true));
        Fence(RampOuter - 0.06f, RampOuter, RampTop, RampTop + 3.2f, top);
        Fence(Outer, RampOuter, RampTop + 3.2f, RampTop + 3.2f, top);
        Fence(Outer - 0.06f, Outer, -HalfLength, RampTop, top);
        Fence(Outer - 0.06f, Outer, RampTop + 3.2f, HalfLength, top);
        foreach (float z in new[] { -HalfLength + 0.03f, HalfLength - 0.03f }) { Fence(Edge + 0.25f, Outer, z, z, top); Fence(Service, -Edge - 0.25f, z, z, top); }
        Fence(Service, Service + 0.06f, -HalfLength, HalfLength, top);
        return list;
    }

    /// <summary>The roof's posts, their feet on the ground.</summary>
    public static IEnumerable<Vector3> Posts()
    {
        foreach (float x in new[] { Service + 0.2f, Outer - 0.25f })
            foreach (float z in new[] { -8.6f, -2.9f, 2.9f, 8.6f })
                yield return new Vector3(x, 0, z);
    }
}

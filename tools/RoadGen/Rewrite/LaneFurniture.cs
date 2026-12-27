namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;

/// <summary>
/// The network stage's last step for what stands beside the road (#3009): every solid point prop whose foot stands on the final
/// carriageway moves out across the nearest kerb. (Stub: the failing tests first; the rules follow.)
/// </summary>
public static class LaneFurniture
{
    /// <summary>What a prop may do when it stands on the carriageway.</summary>
    public enum Role
    {
        /// <summary>A named rule keeps it where it is.</summary>
        Stays,
        /// <summary>It means something at its place across the road: moved sideways only, never dropped.</summary>
        Keeps,
        /// <summary>It repeats along the street: moved sideways, else slid along the street, else dropped.</summary>
        Repeats,
    }

    /// <summary>A moved prop's foot this far behind the kerb, past its own radius (m).</summary>
    public const double KerbClear = 0.6;

    /// <summary>What the step did.</summary>
    public sealed class Stats
    {
        public int Moved, Slid, Dropped;
        public List<(float X, float Z, string What)> KeptAt { get; } = [];
    }

    /// <summary>Moves the props of <paramref name="lists"/> off <paramref name="road"/>. (Stub.)</summary>
    public static void Clear(IReadOnlyList<List<RoadPointProp>> lists, TileRewriter.CarriagewayIndex road,
        Func<double, double, double, Role, bool> blocked, Stats stats)
    {
    }
}

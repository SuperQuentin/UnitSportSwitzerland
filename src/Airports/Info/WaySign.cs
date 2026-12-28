using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Info;

/// <summary>Where a sign can send people.</summary>
public enum WayKind { Gate, CheckIn, Reclaim, Exit, Rental }

/// <summary>Which way an arrow points for who reads it: eighths of a turn clockwise from straight on, then the floors.</summary>
public enum WayArrow { Ahead, AheadRight, Right, BackRight, Back, BackLeft, Left, AheadLeft, Up, Down }

/// <summary>
/// One place people look for, and what shows it is reached: the number over a gate's door, the boards over the desks, the
/// belts, the street's doors. <see cref="Marks"/> are read from afar like a sign; without a facing, from all sides.
/// </summary>
public sealed record WayTarget(int Id, WayKind Kind, string? Ref, Access Side, List<(int Level, Vector2 At, Vector2? Faces)> Marks)
{
    /// <summary>In a terminal of two countries (#3027): whose part it is in, null for the airport's own.</summary>
    public string? Land { get; init; }
}

/// <summary>One line of a sign: what is that way, and the minutes on foot to the furthest of it.</summary>
public sealed record WayRow(WayKind Kind, WayArrow Arrow, string? Gates, int Minutes, bool All = false, bool Toilets = false)
{
    /// <summary>What is that way is in the other country's part (#3027), which is what the line says then: "Secteur France".</summary>
    public string? Sector { get; init; }
}

/// <summary>One side of a hanging sign, looking at who walks towards it.</summary>
public sealed class WaySign
{
    public int Id { get; init; }
    public int Level { get; init; }
    public Vector2 At { get; internal set; }
    /// <summary>The sign on the other side of the same panel, -1 for none.</summary>
    public int Behind { get; internal set; } = -1;
    /// <summary>Where the side looks, a unit vector.</summary>
    public Vector2 Faces { get; init; }
    /// <summary>The underside over the floor, and the room for it across, metres.</summary>
    public float Y { get; init; }
    public float Room { get; init; }
    public float Clear { get; init; }
    /// <summary>The link this sign hangs at the entry of, -1 for none; and whether that way goes up.</summary>
    public int Link { get; init; } = -1;
    public bool Up { get; init; }
    internal Dictionary<int, WayArrow> Names { get; } = [];
    public List<WayRow> Rows { get; internal set; } = [];
    /// <summary>Not hung: it would only repeat what the door to the other country's part right behind it says (#3027).</summary>
    public bool AtBorder { get; internal set; }
    /// <summary>The way walked by who reads it.</summary>
    public Vector2 Reads => -Faces;
    /// <summary>Whether the sign names a target.</summary>
    public bool Says(int target) => Names.ContainsKey(target);
}

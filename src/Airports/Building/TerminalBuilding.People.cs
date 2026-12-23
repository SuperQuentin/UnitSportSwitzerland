using Godot;

namespace UnitSport.Airports.Terminal;

public partial class TerminalBuilding
{
    /// <summary>Whether the section round a place of the plan is drawn now: nobody is shown in one that is not.</summary>
    public bool Shows(int level, Vector2 at) => _sections.TryGetValue(TerminalTile.Of(level, at), out var s) && s.Drawn;
}

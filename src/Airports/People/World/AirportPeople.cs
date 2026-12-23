using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.People;

/// <summary>The people of the airports in a client's world (#2609): every terminal that stands gets its own (<see cref="TerminalPeople"/>). Nothing is sent.</summary>
public partial class AirportPeople : Node
{
    private readonly Dictionary<string, TerminalPeople> _people = [];
    private readonly List<string> _gone = [];
    private double _next;

    public static AirportPeople? Instance { get; private set; }
    public IReadOnlyDictionary<string, TerminalPeople> Standing => _people;

    public override void _EnterTree() { Name = "AirportPeople"; Instance = this; }
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    public override void _Process(double delta)
    {
        if (GameClock.Now < _next || AirportTerminals.Instance is not { } terminals) return;
        _next = GameClock.Now + 0.5;
        foreach (var (key, p) in _people) if (!IsInstanceValid(p)) _gone.Add(key);
        foreach (string key in _gone) _people.Remove(key);
        _gone.Clear();
        foreach (var (key, building) in terminals.Standing)
        {
            // (a terminal a newer network replaced took its people with it: the new one's are worked out from its own plan)
            if (_people.TryGetValue(key, out var there) && there.GetParent() == building) continue;
            foreach (var p in AirportTerminals.Known)
                if (p.Key == key)
                {
                    var people = TerminalPeople.Create(building, p.Site.Code, GlobalPos.FromEcef(p.Frame.Origin).Geodetic.LonDeg);
                    building.AddChild(people);
                    _people[key] = people;
                }
        }
    }
}

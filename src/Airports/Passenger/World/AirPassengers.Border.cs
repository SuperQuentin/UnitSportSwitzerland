using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Interiors;
using UnitSport.Player;

namespace UnitSport.Airports.Passenger;

/// <summary>
/// Passport control (#3296): a booth or an e-gate looks at the passport of whoever comes to it, players and bots alike. Every copy sees the bodies
/// go through by itself, so nothing is sent. No question is asked and nobody is held.
/// </summary>
public partial class AirPassengers
{
    private const double BorderEvery = 0.1;
    private readonly Dictionary<ulong, (TerminalPlan Plan, int Level, Vector2 At)> _steps = [];
    private readonly List<ulong> _stepped = [];
    private double _borderAt;
    /// <summary>Passport control was still before this player at the last look.</summary>
    private bool _border, _checked;

    /// <summary>For the checks: how many passports were looked at, and where last.</summary>
    public int PassportsSeen { get; private set; }
    public (string Terminal, TerminalAnchor Booth)? LastPassport { get; private set; }

    private void StepBorder(double delta)
    {
        if ((_borderAt -= delta) > 0) return;
        _borderAt = BorderEvery;
        // (only where the player is: nobody else sees or hears it)
        if (AirportTerminals.Instance is not { } terminals || At.Plan is not { } plan || PassengerRules.BoothsOf(plan).Length == 0) { if (_steps.Count > 0) _steps.Clear(); return; }
        _stepped.Clear();
        foreach (var body in InteriorNode.BeamBodies)
        {
            if (body is not FootPlayer p || !IsInstanceValid(p) || !p.IsInsideTree() || p.Aboard || terminals.At(p.GlobalPosition) is not var (place, building) || building.Shape.Plan != plan) continue;
            var q = building.ToLocal(p.GlobalPosition);
            var to = (Plan: plan, Level: AirportTerminals.LevelAt(plan, q.Y), At: new Vector2(q.X, q.Z));
            ulong id = p.GetInstanceId();
            _stepped.Add(id);
            bool had = _steps.TryGetValue(id, out var from);
            _steps[id] = to;
            if (!had || from.Plan != plan || from.Level != to.Level || from.At == to.At || from.At.DistanceSquaredTo(to.At) > 4) continue;
            if (PassengerRules.IntoBooth(plan, to.Level, from.At, to.At) is { } booth) Reads(place, building, booth, q);
        }
        // who left is forgotten
        if (_steps.Count > _stepped.Count)
            foreach (ulong id in _steps.Keys.Where(k => !_stepped.Contains(k)).ToList()) _steps.Remove(id);
    }

    /// <summary>An officer looks up and stamps the passport, where one is in the booth; else, and at an e-gate, the reader says it has read it.</summary>
    private void Reads(TerminalPlace place, TerminalBuilding building, TerminalAnchor booth, Vector3 who)
    {
        var at = AirportTerminals.At3(building.Shape.Plan, booth.Level, booth.At);
        bool stamps = booth.Kind == AnchorKind.PassportBooth && People.AirportPeople.Instance?.Standing.GetValueOrDefault(place.Key) is { } crowd && IsInstanceValid(crowd) && crowd.LooksUp(at, who);
        PassengerSounds.Play(building, at + Vector3.Up * 1.1f, stamps ? PassengerSounds.Stamp : PassengerSounds.Read);
        BorderLamp.Light(building, booth, at);
        PassportsSeen++;
        LastPassport = (place.Key, booth);
    }

    /// <summary>Whether passport control is before this player on the way to their flight; true too when it has just been passed or come up.</summary>
    private bool BorderLook(Flights.Flight? f)
    {
        bool ahead = f != null && Record.Step < PassengerStep.Boarded && At.Airport == Record.Airport && At.Plan is { } plan && PassengerRules.BorderAhead(plan, At.Level, At.At, f.Stand);
        if (ahead == _border) return false;
        // (said once, before the way on, by who is past it: not by who has bought another ticket)
        _checked = _border && f != null && At.Plan is { } p && p.ZoneAt(At.Level, At.At, patches: false) is >= 0 and var z && p.Zones[z].Access == Access.International;
        _border = ahead;
        return true;
    }
}

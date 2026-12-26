using Godot;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Airports.Passenger;

/// <summary>The arrival on a client (#2935): what comes next, and the passengers' own bags on the belts, the same for everybody there.</summary>
public partial class AirPassengers
{
    private sealed class Going
    {
        public required BeltBag Bag;
        public required CrowdBelt Belt;
        public required TerminalBuilding Building;
        public required Node3D Node;
    }

    private ArrivalStop _stop, _stopWas;
    private List<BeltBag> _onBelts = [];
    private readonly List<Going> _going = [];
    private bool _beltsNew;

    /// <summary>For the checks: the bags one sees going round.</summary>
    public int BagsSeen => _going.Count;
    public ArrivalStop Stop => _stop;

    private int BeltNumber => At.Plan is { } plan ? ArrivalRules.BeltOf(BeltsOf(plan), Record.Trip?.Belt ?? 0) : Record.Trip?.Belt ?? 0;

    private ArrivalStop StopOf()
    {
        if (Record.Step != PassengerStep.Arrived) return ArrivalStop.None;
        var zone = At.Plan is { } plan && plan.ZoneAt(At.Level, At.At, patches: false) is >= 0 and var z ? plan.Zones[z] : null;
        return ArrivalRules.Next(Record, At.Plan, zone, _onBelts.Exists(b => Record.Held.Exists(h => h.Token == b.Token)));
    }

    private void TakeBelts(List<BeltBag> bags)
    {
        _onBelts = bags;
        _beltsNew = true;
        _look = 0;
    }

    private void DrawBelts()
    {
        if (_onBelts.Count == 0 && _going.Count == 0) return;
        for (int i = _going.Count - 1; i >= 0; i--)
        {
            var g = _going[i];
            if (_onBelts.Contains(g.Bag) && IsInstanceValid(g.Node)) continue;
            if (IsInstanceValid(g.Node)) g.Node.QueueFree();
            _going.RemoveAt(i);
            _beltsNew = true;
        }
        // (a building may come to stand later than its bags are told: looked at with the slow look)
        if (_beltsNew || _look <= 0)
        {
            _beltsNew = false;
            foreach (var bag in _onBelts)
            {
                bool there = false;
                foreach (var g in _going) there |= g.Bag == bag;
                if (there || AirportTerminals.Instance?.Standing.GetValueOrDefault(bag.Terminal) is not { } building || BeltsOf(building.Shape.Plan).Find(b => b.Number == bag.Belt) is not { } belt) continue;
                var node = new Node3D { Name = "BeltBag" };
                if (Enum.TryParse<ItemId>(bag.Item, out var id) && ItemDefs.HandMesh(id) is { } mesh)
                {
                    // laid on its back in the middle of its own box
                    var box = mesh.GetAabb();
                    var lying = new Basis(Vector3.Right, -MathF.PI / 2);
                    var laid = new Transform3D(lying, Vector3.Zero) * box;
                    node.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = ItemDefs.Material, Transform = new Transform3D(lying, new Vector3(-laid.GetCenter().X, -laid.Position.Y, -laid.GetCenter().Z)) });
                }
                building.AddChild(node);
                _going.Add(new Going { Bag = bag, Belt = belt, Building = building, Node = node });
            }
        }
        double clock = Traffic.AirTraffic.Clock;
        foreach (var g in _going)
        {
            var (at, yaw) = ArrivalRules.Where(g.Bag, g.Belt, clock);
            g.Node.Transform = new Transform3D(new Basis(Vector3.Up, yaw), AirportTerminals.At3(g.Building.Shape.Plan, g.Belt.Anchor.Level, at) + Vector3.Up * CrowdBelt.High);
        }
    }

    /// <summary>One's own bag, while one stands at its belt.</summary>
    private Node3D? BagAtHand(FootPlayer p)
    {
        foreach (var g in _going)
        {
            if (!Record.Held.Exists(h => h.Token == g.Bag.Token) || !IsInstanceValid(g.Building)) continue;
            var q = g.Building.ToLocal(p.GlobalPosition);
            if (ArrivalRules.At(g.Belt, AirportTerminals.LevelAt(g.Building.Shape.Plan, q.Y), new Vector2(q.X, q.Z))) return g.Node;
        }
        return null;
    }
}

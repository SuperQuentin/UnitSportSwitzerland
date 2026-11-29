using Godot;
using UnitSport.Avatar;

namespace UnitSport.Player;

/// <summary>
/// Riding a player's train through its changes of form (#2135): its driver parks it (the driven train, keyed by the driver's
/// body, becomes a parked <see cref="Vehicles.VehicleBody"/>, keyed <c>v:</c> + its name) or gets back in (the other way). The
/// server tells every peer the old key is now the new one (<see cref="World.TransitService.Moved"/>); a rider aboard moves its
/// <c>DeckOn</c> there in the same tick and holds where it is (the train stands still) until the new form is here and posed:
/// a standing rider then stands in its deck (whichever car that is now), a seated one in the same seat, found again under the
/// body (driven from its other end, the cars and seats are numbered from that end). The service carries the seat itself.
/// </summary>
public partial class FootPlayer
{
    /// <summary>The key the train had before it changed form, and until when the walk holds for the new form (0: no move).</summary>
    private string _deckMoveFrom = "";
    private double _deckMoveUntil;

    private static double Now => Time.GetTicksMsec() / 1000.0;

    /// <summary>For checks: the train this rider is aboard changed form and its new form is not here yet.</summary>
    public bool DeckMoving => _deckMoveUntil > 0;

    /// <summary>
    /// Each frame aboard, before the vehicle's vanishing is read: follows a moved key (<c>DeckOn</c> to the new one, this tick),
    /// and while the new form is not here holds the rider where it is. True while holding.
    /// </summary>
    private bool FollowMovedDeck()
    {
        if (Aboard && World.TransitService.Instance?.MovedTo(DeckOn) is { } to)
        {
            _deckMoveFrom = DeckOn;
            DeckOn = to;
            if (Sitting && _sitAboardKey == _deckMoveFrom)
            {
                _sitAboardKey = to;
                _sitAboard = null;
            }
            _deckMoveUntil = Now + World.TransitService.MoveHold;
            _deckCarried = false;
            _deckScan = 0;
        }
        if (_deckMoveUntil <= 0) return false;
        if (!Aboard || Now >= _deckMoveUntil)
        {
            // the new form never came (or the rider left): the vehicle-vanishing path takes it from here
            EndDeckMove();
            if (Sitting && _sitAboard == null) StandUpFromSeat();
            return false;
        }
        if (HostNamed(DeckOn) is not { } host || RideOfHost(host) is not { Walkable: true } ride) return true;
        if (Sitting && _sitAboard == null)
        {
            // the seat under the body, in the new form's numbering
            int best = -1;
            float bestDist = 0.4f;
            for (int i = 1; i < ride.Seats.Length; i++)
                if (SeatBodySpot(host, i) is { } spot && spot.DistanceTo(GlobalPosition) < bestDist) { bestDist = spot.DistanceTo(GlobalPosition); best = i; }
            if (best < 0 || SectionFrame(host, ride.Seats[best].Section) is not { } node || AisleSpot(host, ride, best) is not { } stand) return true;
            _sitAboard = host;
            _sitSection = ride.Seats[best].Section;
            _sitStandLocal = node.GlobalTransform.Orthonormalized().AffineInverse() * stand;
            DeckSection = _sitSection;
        }
        else if (!Sitting)
        {
            // the car it stands in, in the new form's numbering
            int found = -1;
            foreach (var deck in ride.Decks)
                if (SectionFrame(host, deck.Section) is { } node && node.IsInsideTree()
                    && deck.Contains(node.GlobalTransform.Orthonormalized().AffineInverse() * GlobalPosition, 0.15f))
                {
                    found = deck.Section;
                    break;
                }
            if (found < 0) return true;
            DeckSection = found;
        }
        GD.Print($"[deck] {Name}: aboard {DeckOn} (was {_deckMoveFrom}), car {DeckSection}{(Sitting ? ", seated" : "")}");
        EndDeckMove();
        return false;
    }

    private void EndDeckMove()
    {
        _deckMoveUntil = 0;
        _deckMoveFrom = "";
        _deckCarried = false;
        _deckScan = 0;
    }
}

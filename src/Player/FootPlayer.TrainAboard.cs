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

    private static double Now => UnitSport.Core.GameClock.Now;

    /// <summary>For checks: the train this rider is aboard changed form and its new form is not here yet.</summary>
    public bool DeckMoving => _deckMoveUntil > 0;

    /// <summary>The key is the old form's of the train changing form under this rider: not stood in again.</summary>
    internal bool WasOnTrainAs(string key) => _deckMoveUntil > 0 && key == _deckMoveFrom;

    /// <summary>
    /// Each frame aboard, before the vehicle's vanishing is read: follows a moved key (<c>DeckOn</c> to the new one, this tick),
    /// and while the new form is not here holds the rider where it is. True while holding.
    /// </summary>
    internal bool FollowMovedDeck()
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
            Decks.Uncarry();
            Decks.ScanSoon();
        }
        if (_deckMoveUntil <= 0) return false;
        if (!Aboard || Now >= _deckMoveUntil)
        {
            // the new form never came (or the rider left): the vehicle-vanishing path takes it from here
            EndDeckMove();
            if (Sitting && _sitAboard == null)
            {
                // up where the body is, not where it sat down (the train has run on since)
                _sitStand = GlobalPosition + Vector3.Up * 0.05f;
                StandUpFromSeat();
            }
            return false;
        }
        if (HostNamed(DeckOn) is not { } host || RideOfHost(host) is not { Walkable: true } ride) return true;
        if (Sitting && _sitAboard == null)
        {
            // the same seat in the new form's numbering: turned round with the train when it is driven from its other end
            int best = _sitSeat;
            if (ride is Train now && _sitCode != 0 && now.Code != _sitCode)
            {
                var (consist, reversed) = TrainParking.FromCode(_sitCode);
                best = TrainInterior.Turned(_sitSeat, RollingStock.Spec(consist, reversed), now.Spec);
            }
            // and its car posed here (a car still at the origin is not drawn yet)
            if (best <= 0 || best >= ride.Seats.Length || SeatBodySpot(host, best) is not { } at || at.DistanceTo(GlobalPosition) > 3f
                || SectionFrame(host, ride.Seats[best].Section) is not { } node || AisleSpot(host, ride, best) is not { } stand) return true;
            _sitSeat = best;
            _sitCode = (ride as Train)?.Code ?? 0;
            _sitAboard = host;
            _sitSection = ride.Seats[best].Section;
            _sitStandLocal = node.GlobalTransform.Orthonormalized().AffineInverse() * stand;
            DeckSection = _sitSection;
            // on the seat as this form draws it (a parked train stands a hand's breadth from where its copy ran)
            if (SeatBodySpot(host, best) is { } seat) GlobalPosition = seat;
            _sitBodyLocal = node.GlobalTransform.Orthonormalized().AffineInverse() * GlobalPosition;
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
        Decks.Uncarry();
        Decks.ScanSoon();
    }
}

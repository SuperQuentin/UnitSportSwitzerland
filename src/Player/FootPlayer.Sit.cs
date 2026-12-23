using Godot;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>
/// Sitting down on a stadium's stand (#885). E (pad Y; VR: Y, or reach out and grip) on a row of a
/// seat block sits on the seat there (<see cref="global::UnitSport.Terrain.Stadiums.StadiumSeats"/>), facing the
/// pitch; E again, or walking off, stands up. Nothing new on the wire: the seat is the body's
/// position and turn, the pose <see cref="PoseSit"/> with the feet's drop in <c>Anim.X</c>, and every
/// peer draws the seated figure from that (<see cref="ApplyFootPose"/>). The owner decides, as for a
/// dance: a server-run bot calls <see cref="TrySit"/> and <see cref="StandUpFromSeat"/> on its body,
/// and stands up by wishing to walk (its <c>WalkControls</c>), as a player does with the stick.
/// </summary>
public partial class FootPlayer
{
    /// <summary>Seated on a stand: <c>Anim.X</c> is how far under the hip the feet rest, <c>BodyPose</c> lifts the hip.</summary>
    public const int PoseSit = 6;

    /// <summary>A seated eye over the hip, m.</summary>
    private const float SitEyeOverHip = 0.78f;
    /// <summary>The walk's wish that stands a seated body up, once the stick has been let go since sitting.</summary>
    private const float SitStandWish = 0.3f;
    private const float SitRecline = 0.05f;

    public bool Sitting { get; private set; }
    private float _sitDrop, _sitYaw;
    private Vector3 _sitStand;
    // moving stands up only once the move that walked you there has been let go
    private bool _sitArmed;

    /// <summary>
    /// A seat to sit on: the hip's place (world), how far under it the feet rest, the way it faces, and where
    /// standing up puts the body. A stand's (#885) or a cinema's (#1279).
    /// </summary>
    public readonly record struct SitSpot(Vector3 Hip, float Drop, float Yaw, Vector3 Stand);

    /// <summary>
    /// The seat a press of E would sit on, here and now: a stand's (outdoors) or a cinema's, else a chair, a stool, a
    /// sofa, a bench or a pew indoors and a terrace's chairs and benches outdoors (#1385); null when there is none.
    /// </summary>
    public SitSpot? SitInReach()
    {
        if (Sitting || !CanEmote || _ride != null || RidingWith != 0 || Aboard || !IsOnFloor()) return null;
        if (Indoors) return Interiors.CinemaSeats.At(this) ?? Interiors.ChairSeats.At(this);
        if (SeatInReach() is not { } seat || Origin is not { } origin) return Interiors.ChairSeats.At(this);
        var at = origin.ToWorld(seat.E, seat.N, 0);
        float hipY = GlobalPosition.Y + seat.Hip;
        return new SitSpot(new Vector3(at.X, hipY, at.Z), seat.Drop, seat.Yaw, new Vector3(at.X, hipY - seat.Hip + 0.05f, at.Z));
    }

    /// <summary>The stand's seat a press of E would sit on, here and now; null when there is none.</summary>
    public global::UnitSport.Terrain.Stadiums.StadiumSeat? SeatInReach()
    {
        if (Sitting || !CanEmote || _ride != null || RidingWith != 0 || Aboard || Indoors || !IsOnFloor() || Origin is not { } origin) return null;
        var (e, n) = origin.ToLv95(GlobalPosition);
        return global::UnitSport.Terrain.Stadiums.StadiumSeats.At(e, n);
    }

    /// <summary>Sits on the seat in reach, if any: the body still, turned to the pitch or the screen, drawn seated.</summary>
    public bool TrySit()
    {
        if (SitInReach() is not { } seat) return false;
        SitAt(seat);
        return true;
    }

    // a seat of a transit vehicle (#2105): sat on its deck, carried with it; standing up is put back in its frame
    private Node3D? _sitAboard;
    private string _sitAboardKey = "";
    private int _sitSection;
    // the seat's index and, in a train, the code its numbering is of (#2135: found again in the train's next form)
    private int _sitSeat, _sitCode;
    private Vector3 _sitStandLocal;
    /// <summary>Where the seated body is in its seat's section frame (#2235): put back there every frame, never carried by increments.</summary>
    private Vector3 _sitBodyLocal;

    /// <summary>
    /// Sits on seat <paramref name="seat"/> of the transit vehicle this player is aboard (#2105), once the server granted it
    /// (<see cref="World.TransitService.AskSeat"/>): the body at the seat's hip, facing the way the seat does, drawn seated, still
    /// aboard (<c>DeckOn</c> kept), so the deck carries it and every other peer draws it on its copy of the vehicle. Never a claim.
    /// </summary>
    public bool TrySitAboard(Node3D vehicle, int seat)
    {
        if (RideOfHost(vehicle) is not { } ride) return false;
        string key = World.TransitService.KeyOf(vehicle);
        if (Sitting || DeckOn != key || seat <= 0 || seat >= ride.Seats.Length) return false;
        var s = ride.Seats[seat];
        if (SectionFrame(vehicle, s.Section) is not { } node || AisleSpot(vehicle, ride, seat) is not { } stand) return false;
        var frame = node.GlobalTransform.Orthonormalized();
        var hip = frame * s.Hip;
        // the seat faces its node's -Z turned by its yaw, as a SeatedFigure is drawn in it (#2135: it was +Z, and every rider
        // sat on a bus's or a steamer's seat facing its back)
        var forward = frame.Basis * new Vector3(-Mathf.Sin(s.Yaw), 0f, -Mathf.Cos(s.Yaw));
        float yaw = Mathf.Atan2(-forward.X, -forward.Z);
        float drop = Mathf.Max(0.2f, s.Hip.Y - s.Floor);
        SitAt(new SitSpot(hip, drop, yaw, stand));
        _sitAboard = vehicle;
        _sitAboardKey = key;
        _sitSection = s.Section;
        _sitSeat = seat;
        _sitCode = (ride as Train)?.Code ?? 0;
        // carried by the seat's own car (#2135: a train's seat near a gangway can be the next car's)
        if (DeckSection != s.Section)
        {
            DeckSection = s.Section;
            _deckCarried = false;
        }
        _sitStandLocal = frame.AffineInverse() * stand;
        _sitBodyLocal = frame.AffineInverse() * GlobalPosition;
        return true;
    }

    /// <summary>
    /// Where a body sitting on seat <paramref name="seat"/> of <paramref name="vehicle"/> stands (world: the hip less the feet's drop),
    /// as <see cref="TrySitAboard"/> puts it; null when the seat or its section is not there. For checks and bots.
    /// </summary>
    public static Vector3? SeatBodySpot(Node3D vehicle, int seat)
    {
        if (RideOfHost(vehicle) is not { } ride) return null;
        if (seat <= 0 || seat >= ride.Seats.Length || SectionFrame(vehicle, ride.Seats[seat].Section) is not { } node) return null;
        var s = ride.Seats[seat];
        return node.GlobalTransform.Orthonormalized() * s.Hip - new Vector3(0f, Mathf.Max(0.2f, s.Hip.Y - s.Floor), 0f);
    }

    /// <summary>Where one stands to take seat <paramref name="seat"/> of <paramref name="vehicle"/> (world), or null. For checks and bots.</summary>
    public static Vector3? SeatStandSpot(Node3D vehicle, int seat) => RideOfHost(vehicle) is { } ride ? AisleSpot(vehicle, ride, seat) : null;

    /// <summary>
    /// The doors of the ride this body hosts, as bits (#2105: a transit vehicle's, which the service sets on the authority): a
    /// steamer's gangways, a bus's doors. 0 and ignored for anything else.
    /// </summary>
    public byte RideDoors
    {
        // a train's copy (the server's of a player's train, #2135): its doors from its pose, its own ride object idle here
        get => Ride == RideKind.Train && !IsMultiplayerAuthority() ? (byte)(Anim.Y > 0.5f ? 1 : 0) : (byte)(_ride switch
        {
            Steamer s => s.DoorsOpen,
            Truck { IsBus: true } b => b.DoorsOpen,
            // a train (#2135): its doors as its driver works them, a copy's from its pose
            Train t => (byte)(t.Doors > 0.5f ? 1 : 0),
            null when Ride == RideKind.Train => (byte)(Anim.Y > 0.5f ? 1 : 0),
            _ => 0,
        });
        set
        {
            if (_ride is Steamer s) s.DoorsOpen = value;
            else if (_ride is Truck { IsBus: true } b)
                for (int d = 0; d < 4; d++)
                    if (((b.DoorsOpen ^ value) & (1 << d)) != 0) b.ToggleDoor(d);
        }
    }

    /// <summary>Sits on a seat a server-run bot chose from data (the convention's lounges and dining chairs, #2342): the server knows no chair nodes, so a bot's brain gives the spot itself.</summary>
    public void SitOnSpot(SitSpot seat) => SitAt(seat);

    private void SitAt(SitSpot seat)
    {
        _sitStand = seat.Stand;
        _sitDrop = seat.Drop;
        _sitYaw = seat.Yaw;
        GlobalPosition = seat.Hip - new Vector3(0, seat.Drop, 0);
        Velocity = Vector3.Zero;
        _viewYaw = _sitYaw;
        Rotation = new Vector3(0, _sitYaw, 0);
        _body.Disabled = true;
        DanceId = 0;
        _sitArmed = false;
        Sitting = true;
        PublishSitPose();
    }

    /// <summary>Stands up where the seat is, on the row's step (aboard a vehicle: beside the seat as it is now, #2105).</summary>
    public void StandUpFromSeat()
    {
        if (!Sitting) return;
        Sitting = false;
        if (_sitAboard is { } vehicle)
        {
            _sitAboard = null;
            if (IsInstanceValid(vehicle) && SectionFrame(vehicle, _sitSection) is { } node)
                _sitStand = node.GlobalTransform.Orthonormalized() * _sitStandLocal;
            World.TransitService.Instance?.LeftSeat(_sitAboardKey, this);
        }
        GlobalPosition = _sitStand;
        Velocity = Vector3.Zero;
        _body.Disabled = false;
        PoseKind = PoseStride;
        Anim = Vector4.Zero;
        BodyPose = Transform3D.Identity;
    }

    /// <summary>The owner's pose while seated, written together as the pose kind changes (<c>replicated-value-whose-meaning-depends</c>).</summary>
    private void PublishSitPose()
    {
        PoseKind = PoseSit;
        Anim = new Vector4(_sitDrop, SitRecline, 0f, 0f);
        BodyPose = new Transform3D(Basis.Identity, new Vector3(0, _sitDrop, 0));
    }

    /// <summary>
    /// A physics step seated: the body stays put; anything that takes the body (a blow, a knock-out,
    /// a fight, a vehicle) stands it up first, and so does a wish to walk once the stick was let go.
    /// True while still seated.
    /// </summary>
    private bool SitPhysics()
    {
        if (!Sitting) return false;
        if (!CanEmote || _ride != null || RidingWith != 0)
        {
            StandUpFromSeat();
            return false;
        }
        var walk = WalkControls?.Invoke();
        float wish = walk is { } w ? w.Wish.Length() : Npc ? 0f : PlayerInput.Move.Length();
        // a player's jump stands up too (#1385: at a table E is the fondue, not standing up); a bot walks off
        bool jump = walk == null && !Npc && PlayerInput.Held(PlayerInput.Jump);
        if (wish < 0.1f && !jump) _sitArmed = true;
        else if (_sitArmed && (wish > SitStandWish || jump))
        {
            StandUpFromSeat();
            return false;
        }
        Velocity = Vector3.Zero;
        return true;
    }

}

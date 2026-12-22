using Godot;
using UnitSport.Avatar;
using UnitSport.Items;
using UnitSport.World.Coasters;

namespace UnitSport.Player;

/// <summary>
/// Riding a coaster (#2585, docs/notes/world/coasters.md). On the platform, while a train stands there with its bars open,
/// interact takes the nearest free seat; once the bars are shut there is no getting out until the train is back, where interact
/// gets out again (staying in goes round once more). <see cref="CoasterSeat"/> is replicated and every peer draws the rider as a
/// child of its car, placed by the shared clock, never from the position stream. <see cref="TryCoaster"/> is the bots' call too,
/// on the body's simulator.
/// </summary>
public partial class FootPlayer
{
    /// <summary>The train and seat ridden (<see cref="CoasterRide.Code"/>), 0 for none. Replicated.</summary>
    [Export] public int CoasterSeat { get; set; }

    private SkinnedFigure? _coasterFigure;
    private (int Seat, long Outfit, int Looks, string? Suit, bool Head, bool Smooth) _coasterFigureFor;
    private bool _coasterHidWalker;
    private float _coasterBuzz;

    /// <summary>The coaster this body sits in, null when it sits in none (or it is not loaded here).</summary>
    public CoasterRide? Coaster => CoasterSeat != 0 && CoasterRide.Instance is { } ride && ride.Has(CoasterSeat) ? ride : null;

    /// <summary>The coaster whose platform this body stands on, free to board.</summary>
    public CoasterRide? CoasterInReach() =>
        CoasterSeat == 0 && Carrier == null && RidingWith == 0 && _ride == null && !Indoors && IsOnFloor() && CoasterRide.Instance is { } ride && ride.OnPlatform(GlobalPosition) ? ride : null;

    /// <summary>Drawn sitting in its seat now.</summary>
    public bool CoasterSeated => _coasterFigure != null && IsInstanceValid(_coasterFigure);

    /// <summary>The prompt while on the platform or in a train that lets its riders out; null for nothing to do.</summary>
    public Interaction? CoasterInteraction()
    {
        if (Coaster is { } on) return on.Boarding() == CoasterRide.TrainOf(CoasterSeat) ? new($"Get out of {on.Title}", default, InBar: true) : null;
        if (CoasterInReach() is not { } ride) return null;
        return ride.Boarding() >= 0 ? new($"Ride {ride.Title}", default, InBar: true) : new($"{ride.Title}: next train in {ride.UntilBoarding():0} s", default, InBar: true);
    }

    /// <summary>Interact on the platform or in the seat. True when it was the coaster's to answer.</summary>
    public bool TryCoaster()
    {
        if (CoasterSeat != 0)
        {
            if (Coaster is not { } on) { LeaveCoaster(); return true; }
            // the bar is shut: held in until the station
            if (on.Boarding() == CoasterRide.TrainOf(CoasterSeat)) GetOutOfCoaster(on);
            return true;
        }
        if (CoasterInReach() is not { } ride) return false;
        int train = ride.Boarding();
        if (train < 0) return true;
        int seat = ride.NearestSeat(train, GlobalPosition, CoasterSeatTaken);
        if (seat < 0) return true;
        CoasterSeat = CoasterRide.Code(train, seat);
        _motion.Speed = 0f;
        _viewYaw = 0f;   // from here the look is from the seat's own ahead
        _pitch = 0f;
        ShowWhileCarried = false;
        CarriedPose = 0;
        Carrier = CoasterFrame;
        return true;
    }

    private bool CoasterSeatTaken(int code)
    {
        foreach (var node in GetTree().GetNodesInGroup(Group))
            if (node is FootPlayer other && other != this && other.CoasterSeat == code) return true;
        return false;
    }

    /// <summary>The seat's hold on the body this step, on its simulator.</summary>
    private (Vector3 At, float Yaw, Vector3 Velocity)? CoasterFrame()
    {
        if (Coaster is not { } ride || Ragdolled || _deadTimer > 0)
        {
            CoasterSeat = 0;
            return null;
        }
        // two who took the same seat at once: the one with the higher id moves over, while the bars are still open
        if (ride.Boarding() == CoasterRide.TrainOf(CoasterSeat) && CoasterSeatClash())
        {
            int free = ride.NearestSeat(CoasterRide.TrainOf(CoasterSeat), GlobalPosition, CoasterSeatTaken);
            if (free < 0) { Callable.From(() => { if (Coaster is { } full) GetOutOfCoaster(full); }).CallDeferred(); }
            else CoasterSeat = CoasterRide.Code(CoasterRide.TrainOf(CoasterSeat), free);
        }
        var (at, yaw) = CoasterBody(ride);
        return (at, yaw, ride.Velocity(CoasterSeat));
    }

    private bool CoasterSeatClash()
    {
        foreach (var node in GetTree().GetNodesInGroup(Group))
            if (node is FootPlayer other && other != this && other.CoasterSeat == CoasterSeat && string.CompareOrdinal(other.Name, Name) < 0) return true;
        return false;
    }

    /// <summary>The body's place and heading in its seat: at the rider's feet were it upright, so what follows a body still finds it.</summary>
    private (Vector3 At, float Yaw) CoasterBody(CoasterRide ride)
    {
        var seat = ride.SeatFrame(CoasterSeat);
        var ahead = -seat.Basis.Z;
        if (ahead.X * ahead.X + ahead.Z * ahead.Z < 0.02f) return (seat.Origin + Vector3.Down * 0.5f, Rotation.Y);
        return (seat.Origin + Vector3.Down * 0.5f, Mathf.Atan2(-ahead.X, -ahead.Z));
    }

    /// <summary>Where this rider should be by the clock (<c>--coasternet</c>); null off a coaster.</summary>
    public Vector3? CoasterExpected() => Coaster is { } ride ? CoasterBody(ride).At : null;

    private void GetOutOfCoaster(CoasterRide ride)
    {
        var (at, yaw) = ride.GetOut(CoasterSeat);
        LeaveCoaster();
        Release(at, Vector3.Zero);
        Rotation = new Vector3(0, yaw, 0);
        _viewYaw = yaw;
        _pitch = 0f;
    }

    /// <summary>Out of the seat wherever it is: a respawn, a teleport.</summary>
    private void LeaveCoaster()
    {
        if (CoasterSeat == 0) return;
        CoasterSeat = 0;
        Carrier = null;
        if (_carried) Uncarry();
        _viewYaw = Rotation.Y;
    }

    /// <summary>Another peer's rider: in its seat by the clock, not where the position stream would put it a moment late.</summary>
    private void PlaceRemoteOnCoaster()
    {
        if (Coaster is not { } ride) return;
        var (at, yaw) = CoasterBody(ride);
        Position = at;
        Rotation = new Vector3(0, yaw, 0);
    }

    /// <summary>The rider drawn in its seat on every peer that draws the train: a skinned figure holding the lap bar, a child of the car.</summary>
    private void UpdateCoasterSeat()
    {
        var ride = Coaster;
        if (ride == null || !ride.Drawn)
        {
            if (_coasterFigure != null && IsInstanceValid(_coasterFigure)) _coasterFigure.QueueFree();
            _coasterFigure = null;
            if (_coasterHidWalker && _visual != null) _visual.Visible = true;
            _coasterHidWalker = false;
            return;
        }
        // first person: no head of your own in front of the lens
        bool head = !(IsMultiplayerAuthority() && !_thirdPerson && !Npc);
        var want = (CoasterSeat, OutfitBits, AppearanceBits, (string?)FursuitCode, head, HumanMeshBuilder.SmoothFigures);
        if (!CoasterSeated || _coasterFigureFor != want)
        {
            if (CoasterSeated) _coasterFigure!.QueueFree();
            _coasterFigure = new SkinnedFigure { Name = "Rider", MaterialOverride = HumanMeshBuilder.FigureMaterial(), Position = CoasterCar.Hip(CoasterRide.SeatOf(CoasterSeat) % CoasterCar.SeatsPerCar) };
            _coasterFigure.Show(new FigureLook(FigurePalette(RiderIndex()), Hat: head ? Hat : Headwear.None, Head: head, Grip: GripId.LapBar));
            HumanMeshBuilder.PoseLapBar(_coasterFigure);
            ride.CarOf(CoasterSeat).AddChild(_coasterFigure);
            _coasterFigureFor = want;
        }
        if (_visual is { Visible: true })
        {
            _visual.Visible = false;
            _coasterHidWalker = true;
        }
    }

    /// <summary>The figure is the car's child, not this body's: it goes with the body.</summary>
    private void FreeCoasterFigure()
    {
        if (CoasterSeated) _coasterFigure!.QueueFree();
        _coasterFigure = null;
    }

    /// <summary>The seat's view or the one behind the train, for the probe.</summary>
    internal void SetCoasterView(bool third) => _thirdPerson = third;

    /// <summary>
    /// The view from the seat: the rider's own eye, turning and rolling with the car, the look free round it; or from behind the
    /// train on the track's frame. In VR the seat's frame carries the head (the look is the head's own). True while riding.
    /// </summary>
    private bool CoasterView(float dt)
    {
        if (_camera == null || Coaster is not { } ride) return false;
        if (_thirdPerson && !XR.XrSession.Active) _camera.GlobalTransform = ride.ChaseFrame(CoasterSeat, _viewYaw, _pitch);
        else
        {
            var eye = ride.EyeFrame(CoasterSeat);
            var look = XR.XrSession.Active ? Basis.Identity : new Basis(Vector3.Up, _viewYaw) * new Basis(Vector3.Right, _pitch);
            _camera.GlobalTransform = new Transform3D(eye.Basis * look, eye.Origin);
        }
        _camera.Fov = Mathf.Lerp(_camera.Fov, Core.GameSettings.Current.CockpitFov, Core.MathX.Damp(3f, dt));
        // the seat shakes with the force: the launch, the bottoms of the drops
        _coasterBuzz -= dt;
        if (_coasterBuzz <= 0f)
        {
            _coasterBuzz = 0.12f;
            var felt = ride.Felt(CoasterSeat);
            float hard = Mathf.Max(Mathf.Abs(felt.Vertical - 1f) / 3f, Mathf.Abs(felt.Forward) / 1.6f);
            if (hard > 0.2f) Core.PlayerInput.Rumble(0.15f * hard, 0.55f * Mathf.Min(hard, 1f), 0.14f);
        }
        return true;
    }
}

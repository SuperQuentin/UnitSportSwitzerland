using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The ballroom's stage dressing on a client (#2342, phase 4, <c>docs/notes/occasions/festival-furcon.md</c> "Stage"): a child of the interior's node, in
/// the plan's frame. It holds the puppet booth (curtain halves and two hand puppets, each a rigid node moved from the show's timeline off the shared clock,
/// <see cref="PuppetTimeline"/>; the voices play when a line's time passes), the party rig (four light heads with sweeping coloured beams and a mirror ball,
/// turned from <see cref="PartyRules"/> on the shared clock: this is the venue-music-style rig, not the stadium's concert stack), the contest's spotlight
/// on the dancer, the sign-up stand, and the speaker that plays the server's song for the parties and the contest turns (<see cref="FurconService.SongId"/>; it is what makes indoor dancing
/// possible: <see cref="Music"/> is a provider of <see cref="RadioManager.NearestMusic"/>). Meshes are built once; nothing is rebuilt per frame and nothing is
/// sent: it reads <see cref="FurconService"/> (programme, <see cref="FurconService.Contest"/>, <see cref="FurconService.ShowStart"/>) and the shared clock.
/// It is buildable on its own from a plan (<see cref="AddTo"/>), so a check can put it in any node.
/// </summary>
public partial class FurconStage : Node3D
{
    public const string NodeName = "FurconStage";

    /// <summary>How near the sign-up stand E reaches, m.</summary>
    public const float StandReach = 2.2f;

    public static FurconStage? Instance { get; private set; }

    private readonly InteriorLayout _layout;
    private readonly StageGeo _geo;
    private readonly int _floor;
    private readonly RoomPlan _room;
    private readonly float _deckY, _hangY;
    private Node3D _frame = null!;
    private FurconStageModels.Booth _booth = null!;
    private Node3D _stand = null!;
    private Label3D _standLabel = null!;
    private Node3D _ball = null!;
    private MeshInstance3D _veil = null!;
    private Material _roomMaterial = null!;
    private SpotLight3D _spot = null!;
    private readonly List<(Node3D Pivot, MeshInstance3D Beam, StandardMaterial3D Mat, SpotLight3D Light, FloorRect Patch)> _heads = [];
    private readonly AudioStreamPlayer3D[] _voices = new AudioStreamPlayer3D[2];
    private RadioSpeaker? _speaker;
    private float _murmelY = PuppetFrames.HiddenDrop, _zottelY = PuppetFrames.HiddenDrop;
    private double _lastT = -1;
    private string _shownLabel = "";
    private double _sinceLook;
    private (InputDevice, string) _promptKey;
    private string _prompt = "";

    /// <summary>The puppet's pose now (checks): from the timeline at the show's clock; Hidden when no show plays.</summary>
    public PuppetPose PoseOf(Puppet who) => _pose[(int)who];

    private readonly PuppetPose[] _pose = [PuppetPose.Hidden, PuppetPose.Hidden];

    /// <summary>The curtain's openness 0..1 as set (checks).</summary>
    public float CurtainOpen { get; private set; }

    /// <summary>The seconds into the show as last read, or -1 (checks).</summary>
    public double ShowSeconds { get; private set; } = -1;

    /// <summary>The party rig is lit (checks).</summary>
    public bool LightsOn { get; private set; }

    /// <summary>The speaker is told to play (checks).</summary>
    public bool MusicOn => _speaker is { On: true };

    /// <summary>The spotlight is on a dancer (checks).</summary>
    public bool SpotOn => _spot is { Visible: true };

    /// <summary>Where light head <paramref name="head"/>'s beam meets the ballroom's floor, world, or null while dark or aimed at no floor (checks).</summary>
    public Vector3? BeamOnFloor(int head)
    {
        if (!LightsOn || head < 0 || head >= _heads.Count) return null;
        var t = _heads[head].Light.GlobalTransform;
        var dir = -t.Basis.Z;
        float floorY = ToGlobal(new Vector3(0, _layout.FloorY(_floor), 0)).Y;
        if (dir.Y > -0.05f) return null;
        return t.Origin + dir * ((floorY - t.Origin.Y) / dir.Y);
    }

    /// <summary>
    /// What is wrong with the lights as they are drawn now, or null (checks): a beam whose foot or whose light's edge is out of the ballroom or not where the light
    /// points, or a light that goes on more than a metre past its pool. Sixteen points round each beam's foot, read off the node.
    /// </summary>
    public string? Leaks()
    {
        float floor = _layout.FloorY(_floor);
        for (int i = 0; i < _heads.Count; i++)
        {
            var (_, beam, _, light, _) = _heads[i];
            var lamp = ToLocal(light.GlobalPosition);
            var aim = GlobalTransform.Basis.Inverse() * -light.GlobalTransform.Basis.Z;
            float far = 0;
            for (int k = 0; k < 16; k++)
            {
                float a = k * Mathf.Tau / 16;
                var foot = ToLocal(beam.ToGlobal(new Vector3(Mathf.Cos(a), -0.5f, Mathf.Sin(a))));
                if (Math.Abs(foot.Y - floor) > 0.01f || !_room.Holds(foot.X, foot.Z)) return FormattableString.Invariant($"beam {i} ends at {foot.X:F1}, {foot.Y - floor:F2} up, {foot.Z:F1}, out of the room");
                float off = Mathf.RadToDeg((foot - lamp).AngleTo(aim));
                if (Math.Abs(off - light.SpotAngle) > 0.3f) return FormattableString.Invariant($"beam {i} and its light part: {off:F1} degrees off the light's middle, the light {light.SpotAngle:F1} wide");
                far = Math.Max(far, foot.DistanceTo(lamp));
            }
            if (light.SpotRange > far + LightPast + 0.05f || light.SpotRange < far) return FormattableString.Invariant($"light {i} reaches {light.SpotRange:F1} m, its pool {far:F1} m");
        }
        return null;
    }

    /// <summary>The ballroom's speaker (checks): where the music comes from, null before the first frame.</summary>
    public RadioSpeaker? Speaker => _speaker;

    /// <summary>The stage's frame in the plan (checks, the net probe).</summary>
    public StageGeo Geo => _geo;

    /// <summary>The sign-up stand's place in the plan.</summary>
    public Vector3 StandAt => _stand.Position;

    /// <summary>The first line of the stand's label as drawn (checks).</summary>
    public string StandText => _standLabel.Text;

    /// <summary>The puppets' voices that have played (checks).</summary>
    public int VoicesPlayed { get; private set; }

    /// <summary>The subtitle the show says now ("" none): what the HUD draws.</summary>
    public string Subtitle => ShowSeconds >= 0 && PuppetTimeline.Subtitle((float)ShowSeconds) is { } c ? $"{c.Who}: {c.Line}" : "";

    private readonly float _ceilingY;

    private FurconStage(InteriorLayout layout, StageGeo geo, int floor, RoomPlan room)
    {
        Name = NodeName;
        _layout = layout;
        _geo = geo;
        _floor = floor;
        _room = room;
        _deckY = layout.FloorY(floor) + geo.Height;
        // the rig hangs 0.5 m under the ceiling the room really has (a two-storey ballroom's is about 6.7 m up, not a storey's) and not more than 4.5 m over the deck: rods take it up to the ceiling
        _ceilingY = layout.FloorY(floor) + layout.ClearOf(room);
        _hangY = layout.FloorY(floor) + Math.Max(geo.Height + 2.4f, Math.Min(layout.ClearOf(room) - 0.5f, geo.Height + 4.5f));
    }

    /// <summary>Hangs a stage in an interior's node when the plan has a ballroom with a stage; null otherwise.</summary>
    public static FurconStage? AddTo(Node3D interior, InteriorLayout layout, Material? roomMaterial = null)
    {
        if (ConPlaces.StageOf(layout) is not { } s) return null;
        var stage = new FurconStage(layout, s.Geo, s.Floor, s.Room) { _roomMaterial = roomMaterial ?? Styles.StyleKit.Material(Styles.MaterialRole.Interior) };
        interior.AddChild(stage);
        return stage;
    }

    public override void _EnterTree() => Instance = this;

    /// <summary>For checks that build a second stage: this one is the player's again.</summary>
    public static void Restore(FurconStage stage) => Instance = stage;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        _frame = new Node3D { Name = "Stage", Position = new Vector3(_geo.X, _deckY, _geo.Z), Basis = new Basis(Vector3.Up, _geo.Turns * Mathf.Pi / 2) };
        AddChild(_frame);

        // the booth at the back of the deck, its curtain shut and its puppets below the window
        _booth = FurconStageModels.BuildBooth();
        _booth.Root.Position = new Vector3(0, 0, -_geo.Depth / 2 + 1.0f);
        _frame.AddChild(_booth.Root);
        for (int i = 0; i < 2; i++)
        {
            _voices[i] = new AudioStreamPlayer3D { Name = i == 0 ? "MurmelVoice" : "ZottelVoice", UnitSize = 4f, MaxDistance = 24f, VolumeDb = -4f };
            (i == 0 ? _booth.MurmelSlot : _booth.ZottelSlot).AddChild(_voices[i]);
        }
        SetPuppet(_booth.MurmelSlot, -FurconStageModels.SlotX, new PuppetFrame(0, PuppetFrames.HiddenDrop, 0, 1));
        SetPuppet(_booth.ZottelSlot, FurconStageModels.SlotX, new PuppetFrame(0, PuppetFrames.HiddenDrop, 0, 1));

        // the light heads on a bar along the stage's front edge, over the apron
        var xs = StageGeo.HeadXs(_geo.Across);
        float hy = _hangY - _deckY;
        // the bar they stand on, and a rod from each to the ceiling: nothing hangs in the air
        _frame.AddChild(FurconStageModels.Mount("LightBar", FurconStageModels.LightBar(xs, hy, _ceilingY - _deckY), FurconModels.FrameMaterial(), new Vector3(0, 0, _geo.Depth / 2 - 0.3f)));
        for (int i = 0; i < xs.Length; i++)
        {
            var head = FurconStageModels.LightHead();
            head.Position = new Vector3(xs[i], hy, _geo.Depth / 2 - 0.3f);
            var pivot = new Node3D { Name = "Pivot" };
            // a cone from the lens to the pool it lays on the floor, and a real spot along it: a moving pool of colour on the floor and the dancers, which
            // the cone alone never made (playtest of 18 Dec 2026, "the light projector doesn't move really")
            pivot.Position = new Vector3(0, -FurconStageModels.Lens, 0);
            var beam = FurconStageModels.BeamCone();
            var mat = (StandardMaterial3D)beam.MaterialOverride!;
            pivot.AddChild(beam);
            var light = new SpotLight3D { Name = "Light", SpotAngle = Mathf.RadToDeg(PartyRules.BeamHalf), SpotAttenuation = 0.4f, ShadowEnabled = false };
            pivot.AddChild(light);
            head.AddChild(pivot);
            _frame.AddChild(head);
            _heads.Add((pivot, beam, mat, light, PartyRules.Patch(_geo.ToLocal(LitFloor()), xs[i], _geo.Depth / 2 - 0.3f, LampHeight)));
        }

        // the ceiling's bunting and truss, and the dimming film a party draws (the room less 3 cm each side: no face shares the walls')
        float ceiling = _layout.FloorY(_floor) + _layout.ClearOf(_room);
        var mid = new Vector3((_room.X0 + _room.X1) / 2, ceiling, (_room.Z0 + _room.Z1) / 2);
        AddChild(FurconStageModels.Mount("Dressing", FurconStageModels.BallroomDressing(_room.X1 - _room.X0, _room.Z1 - _room.Z0), _roomMaterial, mid));
        _veil = FurconStageModels.PartyVeil(new Vector3(_room.X1 - _room.X0 - 0.06f, ceiling - _layout.FloorY(_floor) - 0.06f, _room.Z1 - _room.Z0 - 0.06f));
        _veil.Position = new Vector3(mid.X, _layout.FloorY(_floor) + (ceiling - _layout.FloorY(_floor)) / 2, mid.Z);
        AddChild(_veil);

        // the mirror ball over the dance floor (the room's middle)
        _ball = FurconStageModels.MirrorBall();
        _ball.Position = new Vector3((_room.X0 + _room.X1) / 2, _hangY - 0.2f, (_room.Z0 + _room.Z1) / 2);
        if (_ceilingY - _ball.Position.Y > 0.8f) _ball.AddChild(FurconStageModels.Mount("Rod", FurconStageModels.Hanger(0.74f, _ceilingY - _ball.Position.Y + 0.01f), FurconModels.FrameMaterial(), Vector3.Zero));
        AddChild(_ball);

        _spot = new SpotLight3D
        {
            Name = "Spot", SpotAngle = 15f, SpotRange = 9f, LightEnergy = 6f, LightColor = new Color(1f, 0.93f, 0.8f), ShadowEnabled = false,
            Visible = false, Position = new Vector3(_geo.X, _hangY, _geo.Z) + new Basis(Vector3.Up, _geo.Turns * Mathf.Pi / 2) * new Vector3(0, 0, _geo.Depth / 2 + 1.5f),
        };
        AddChild(_spot);
        // the spotlight's own lamp on a rod from the ceiling (the light is the SpotLight3D, which turns to its dancer)
        var spotHead = FurconStageModels.LightHead();
        spotHead.Position = _spot.Position;
        spotHead.AddChild(FurconStageModels.Mount("Rod", FurconStageModels.Hanger(0.09f, _ceilingY - _spot.Position.Y + 0.01f), FurconModels.FrameMaterial(), Vector3.Zero));
        AddChild(spotHead);

        // the sign-up stand beside the apron, turned like the stage
        var (sx, sz) = _geo.Stand(_room.X0, _room.Z0, _room.X1, _room.Z1);
        _stand = FurconStageModels.SignUpStand();
        _stand.Position = new Vector3(sx, _layout.FloorY(_floor), sz);
        _stand.Basis = new Basis(Vector3.Up, _geo.Turns * Mathf.Pi / 2);
        _standLabel = new Label3D
        {
            Name = "StandLabel", Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FontSize = 40, PixelSize = 0.005f, OutlineSize = 8,
            Position = new Vector3(0, 2.55f, 0), NoDepthTest = true, Visible = false,
        };
        _stand.AddChild(_standLabel);
        AddChild(_stand);
        SetLights(false);
    }

    private static void SetPuppet(Node3D slot, float slotX, PuppetFrame f)
    {
        slot.Position = new Vector3(slotX + f.X, FurconStageModels.WindowSill + f.Y, 0.12f);
        slot.Basis = new Basis(Vector3.Back, f.Roll).Scaled(new Vector3(f.Scale, f.Scale, f.Scale));
    }

    // ---- the frame ------------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        var svc = FurconService.Instance;
        double now = FurconService.SharedNow();
        UpdateShow(svc, now, (float)delta);
        UpdateParty(svc, now);
        _sinceLook += delta;
        if (_sinceLook >= 0.25) { _sinceLook = 0; Look(svc, now); }
    }

    private void UpdateShow(FurconService? svc, double now, float dt)
    {
        double since = svc != null && svc.State.On && svc.ShowStart != 0 ? now - svc.ShowStart : -1;
        bool playing = PuppetTimeline.Playing(since);
        ShowSeconds = playing ? since : -1;
        float t = playing ? (float)since : 0;
        CurtainOpen = playing ? PuppetTimeline.Curtain(t) : 0;
        float sx = Mathf.Lerp(1f, 0.14f, CurtainOpen);
        _booth.CurtainLeft.Scale = new Vector3(sx, 1, 1);
        _booth.CurtainRight.Scale = new Vector3(sx, 1, 1);
        for (int i = 0; i < 2; i++)
        {
            var who = (Puppet)i;
            var (pose, frame, _) = playing ? PuppetTimeline.Of(who, t) : (PuppetPose.Hidden, PuppetFrames.Frame(PuppetPose.Hidden, 0), 0f);
            _pose[i] = pose;
            // the rise from below is eased on this peer (the pose itself is the timeline's, the same everywhere)
            ref float y = ref (i == 0 ? ref _murmelY : ref _zottelY);
            y = Mathf.Lerp(y, frame.Y, 1f - Mathf.Exp(-12f * dt));
            SetPuppet(i == 0 ? _booth.MurmelSlot : _booth.ZottelSlot, i == 0 ? -FurconStageModels.SlotX : FurconStageModels.SlotX, frame with { Y = y });
        }
        if (playing)
        {
            // a line's voice plays once, when its time passes (a late joiner does not hear the lines it missed)
            if (_lastT >= 0 || since < 1)
                for (int c = 0; c < PuppetTimeline.Cues.Length; c++)
                {
                    var cue = PuppetTimeline.Cues[c];
                    if (cue.Line.Length == 0 || cue.T <= _lastT || cue.T > since) continue;
                    var voice = FurconStageSounds.Voice(c);
                    if (voice == null || _voices[(int)cue.Who] is not { } p) continue;
                    p.Stream = voice;
                    p.Play();
                    VoicesPlayed++;
                }
            _lastT = since;
        }
        else _lastT = -1;
    }

    private void UpdateParty(FurconService? svc, double now)
    {
        bool party = svc != null && svc.State.On && PartyRules.PartyOn(svc.State.Now);
        var contest = svc?.Contest ?? ContestView.Closed;
        bool turn = contest.Phase == ContestPhase.Turn;
        bool lit = party || turn;
        if (lit != LightsOn) SetLights(lit);
        if (lit)
        {
            for (int i = 0; i < _heads.Count; i++)
            {
                var (pivot, beam, mat, light, patch) = _heads[i];
                var lamp = ((Node3D)pivot.GetParent()).Position + pivot.Position;
                var (sx, sz) = PartyRules.FloorSpot(i, now, patch);
                float dx = sx - lamp.X, dz = sz - lamp.Z, h = LampHeight;
                var pool = LightPool.Of(dx, dz, h, PartyRules.BeamHalf);
                // the cone's mesh is one unit high and wide: sheared so that its foot is the pool itself, flat on the floor (nothing is rebuilt)
                beam.Transform = new Transform3D(new Vector3(pool.DirZ, 0, -pool.DirX) * pool.Wide, new Vector3(-pool.X, h, -pool.Z), new Vector3(pool.DirX, 0, pool.DirZ) * pool.Long, new Vector3(pool.X, -h, pool.Z) / 2);
                var to = new Vector3(dx, -h, dz);
                light.Basis = Basis.LookingAt(to, Vector3.Back);
                light.SpotRange = pool.Far + LightPast;
                light.LightEnergy = BeamEnergy / Window(to.Length() / light.SpotRange);
                var c = Color.FromHsv(PartyRules.Hue(i, now), 0.8f, 1f);
                mat.AlbedoColor = new Color(c.R, c.G, c.B, 0.13f);
                light.LightColor = c;
            }
            _ball.Rotation = new Vector3(0, PartyRules.BallTurn(now), 0);
        }
        // the spotlight follows the dancer on a contest turn
        bool spot = turn && contest.Cheering(now) && svc!.BodyOf?.Invoke(contest.DancerPeer) is { } b && IsInstanceValid(b) && b.IsInsideTree();
        if (spot != _spot.Visible) _spot.Visible = spot;
        if (spot)
        {
            var at = svc!.BodyOf!.Invoke(contest.DancerPeer)!.GlobalPosition + Vector3.Up * 1f;
            _spot.SpotRange = _spot.GlobalPosition.DistanceTo(at) + 2f;   // to the floor behind the dancer and no farther: it casts no shadow either
            if (_spot.GlobalPosition.DistanceSquaredTo(at) > 0.01f && Mathf.Abs((at - _spot.GlobalPosition).Normalized().Y) < 0.999f) _spot.LookAt(at, Vector3.Forward);
        }
        // the music: the song the server says, since when it says
        EnsureSpeaker();
        if (_speaker == null) return;
        var cd = svc is { State.On: true, SongId: >= 0 } ? CdLibrary.Instance?.Find(svc.SongId) : null;
        if (cd != null)
        {
            _speaker.CdId = cd.Id;
            _speaker.Length = cd.Duration;
            _speaker.StartedAt = svc!.SongStart;
        }
        if (_speaker.On != (cd != null)) _speaker.On = cd != null;
    }

    private void SetLights(bool on)
    {
        LightsOn = on;
        _veil.Visible = on;
        foreach (var (pivot, _, _, _, _) in _heads) pivot.Visible = on;
    }

    // the lights cast no shadow, so nothing but their range stops them: it ends this far past the pool's far edge (0.5 m under the floor: inside the slab, not in the room below)
    private const float LightPast = 1f, BeamEnergy = 7.5f;

    /// <summary>What is left of a light at a share of its range (the engine's own window): the energy makes up for it, so a pool is as bright near and far.</summary>
    private static float Window(float share) => Mathf.Max(0.15f, Mathf.Pow(1 - Mathf.Pow(share, 4), 2));

    /// <summary>The lenses over the ballroom's floor, m.</summary>
    private float LampHeight => _hangY - FurconStageModels.Lens - _layout.FloorY(_floor);

    /// <summary>The floor the beams may light, in the plan: the dance floor, else the room less 0.6 m along its walls.</summary>
    private FloorRect LitFloor()
    {
        if (ConPlaces.DanceFloorOf(_layout) is not { } d || d.Floor != _floor) return new FloorRect(_room.X0 + 0.6f, _room.Z0 + 0.6f, _room.X1 - 0.6f, _room.Z1 - 0.6f);
        float hx = (d.Turns % 2 == 0 ? d.W : d.D) / 2, hz = (d.Turns % 2 == 0 ? d.D : d.W) / 2;
        return new FloorRect(d.X - hx, d.Z - hz, d.X + hx, d.Z + hz);
    }

    /// <summary>
    /// Where the party's music comes from, in the plan: over the DJ booth (beside the stage), else over the stage's front edge. It used to be the puppet
    /// booth's place at the back of the deck with a boombox's reach (full volume within 3 m, a quarter at 12): from the far end of a 22 m room it sounded
    /// far off, up on the stage (playtest of 18 Dec 2026, note 2).
    /// </summary>
    public Vector3 MusicFrom()
    {
        if (_layout.Furniture.FirstOrDefault(p => p.Floor == _floor && p.Type == FurnitureType.DjBooth && _room.Holds(p.X, p.Z)) is { } booth)
            return new Vector3(booth.X, _layout.FloorY(_floor) + booth.H + 0.6f, booth.Z);
        var (fx, fz) = _geo.ToPlan(0, _geo.Depth / 2);
        return new Vector3(fx, _deckY + 2.0f, fz);
    }

    /// <summary>The room's half diagonal, m: within it the music plays at full volume (a PA's, not a boombox's), so it fills the floor and the room.</summary>
    public float MusicFull => Math.Max(6f, new Vector2(_room.X1 - _room.X0, _room.Z1 - _room.Z0).Length() / 2);

    private void EnsureSpeaker()
    {
        if (_speaker != null && IsInstanceValid(_speaker)) return;
        _speaker = new RadioSpeaker { Name = "StageSpeaker", Position = MusicFrom(), Unit = MusicFull, Reach = MusicFull * 2 + 20f, Volume = 0.8f };
        AddChild(_speaker);
    }

    /// <summary>
    /// The stage's song as music to dance to at a point (a provider of <see cref="RadioManager.NearestMusic"/>), or null while silent: anywhere in the
    /// ballroom, whatever the distance to the speaker, and outside it within <paramref name="radius"/> of the speaker.
    /// </summary>
    public RadioManager.Music? Music(Vector3 point, float radius)
    {
        if (_speaker == null || !IsInstanceValid(_speaker) || !_speaker.On || !_speaker.IsInsideTree()) return null;
        if (!InRoom(point) && _speaker.GlobalPosition.DistanceTo(point) > radius || CdLibrary.Instance?.Find(_speaker.CdId) == null) return null;
        return new RadioManager.Music(_speaker, _speaker.CdId, _speaker.StartedAt);
    }

    // ---- the stand's label -------------------------------------------------------------------------------

    private void Look(FurconService? svc, double now)
    {
        // the puppet booth stands on the deck for the show only: the contest and the parties have the whole stage
        bool booth = svc == null || !svc.State.On || svc.ShowStart != 0 || svc.State.Now.Any(i => i.Activity == FurconActivity.PuppetShow);
        if (booth != _booth.Root.Visible) _booth.Root.Visible = booth;
        string label = "";
        if (svc != null && svc.State.On)
        {
            var c = svc.Contest;
            if (c.Phase == ContestPhase.SignUp) label = $"Dance contest: sign up ({Math.Max(0, (int)(c.SignUpEnds - now))} s)";
            else if (c.Phase == ContestPhase.Turn) label = "Dance contest on";
            else if (svc.State.Now.Any(i => i.Activity == FurconActivity.DanceContest)) label = "Dance contest: sign up here";
        }
        // the sign-up stand is out only while the contest is (its window, sign-ups, a turn): the puppet show's stage and the parties have no lectern in front of them
        if (_stand.Visible != label.Length > 0) _stand.Visible = label.Length > 0;
        if (label == _shownLabel) return;
        _shownLabel = label;
        _standLabel.Text = label;
        _standLabel.Visible = label.Length > 0;
    }

    // ---- E: sign up at the stand, cheer in the room --------------------------------------------------------------

    public bool InRoom(FootPlayer p) => InRoom(p.GlobalPosition);

    /// <summary>A world point is in the ballroom: over its floor, within a storey of it.</summary>
    public bool InRoom(Vector3 world)
    {
        var l = ToLocal(world);
        return _room.Holds(l.X, l.Z) && Mathf.Abs(l.Y - _layout.FloorY(_floor)) < _layout.StoreyHeight;
    }

    private bool AtStand(FootPlayer p) => InRoom(p) && new Vector2(ToLocal(p.GlobalPosition).X - _stand.Position.X, ToLocal(p.GlobalPosition).Z - _stand.Position.Z).Length() <= StandReach;

    private (string? Text, Action? Do) Offer(FootPlayer p)
    {
        if (FurconService.Instance is not { State.On: true } svc || !GodotObject.IsInstanceValid(p) || !InRoom(p)) return (null, null);
        var c = svc.Contest;
        double now = FurconService.SharedNow();
        bool contestItem = svc.State.Now.Any(i => i.Activity == FurconActivity.DanceContest);
        if (AtStand(p) && !c.SignedUp && (c.Phase == ContestPhase.SignUp || c.Phase == ContestPhase.Closed && contestItem))
            return ("Sign up for the dance contest", svc.AskSignUp);
        if (c.Phase == ContestPhase.Turn && c.Cheering(now) && c.DancerPeer != svc.LocalPeerId && !c.Cheered)
            return ($"Cheer for {c.DancerName}", svc.AskCheer);
        return (null, null);
    }

    public static Interaction? InteractionFor(FootPlayer p)
    {
        if (Instance is not { } st) return null;
        var (text, _) = st.Offer(p);
        if (text == null) return null;
        var key = (PlayerInput.HintDevice, text);
        if (key != st._promptKey || st._prompt.Length == 0)
        {
            st._promptKey = key;
            st._prompt = InputHints.Prompt(PlayerInput.InteractMount, text);
        }
        return new Interaction(st._prompt, default);
    }

    /// <summary>E / Y / a VR grip at the stand or while a dancer is on: signs up or cheers. False when there is nothing to do.</summary>
    public static bool TryUse(FootPlayer p)
    {
        if (Instance is not { } st) return false;
        var (text, act) = st.Offer(p);
        if (text == null || act == null) return false;
        act();
        return true;
    }
}

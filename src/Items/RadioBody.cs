using Godot;
using UnitSport.Audio;
using UnitSport.Audio.Cd;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Net;

namespace UnitSport.Items;

/// <summary>
/// A radio lying in the world: thrown by a player, tumbling to rest on their machine (client
/// authority, as vehicles are), then frozen where it landed on every peer; playing a CD from the
/// shared library for whoever is near.
///
/// <para>
/// Two things replicate, by two synchronizers with different owners. <c>Sync</c> (the thrower)
/// carries the fall: position, rotation, and <see cref="Settled"/> once it stops. <c>State</c>
/// (the server) carries what plays: <see cref="CdId"/>, <see cref="StartedAt"/>,
/// <see cref="Playing"/> — set by the server on request, so two players cannot both win the
/// remote. A peer that joins later gets both with the spawn.
/// </para>
///
/// <para>
/// Nobody streams audio to anyone: the <see cref="RadioSpeaker"/> fetches the Ogg once and plays
/// it from <c>ServerNow − StartedAt</c> on the shared clock. The beat the dancers follow (<see cref="BeatAt"/>) is computed
/// from that same clock and never from the playback position, so a client still downloading the
/// CD dances in time with everyone else, in silence, until it arrives.
/// </para>
/// </summary>
public partial class RadioBody : RigidBody3D, IOriginShiftAware, IInterestEntity
{
    public const string Group = "radios";

    [Export] public int CdId { get; set; }
    [Export] public double StartedAt { get; set; }
    [Export] public bool Playing { get; set; }
    [Export] public bool Settled { get; set; }

    /// <summary>Seconds the CD lasts, set by the server with the CD (it may not know a personal CD).</summary>
    [Export] public float Length { get; set; }

    /// <summary>Peer that simulated the fall; 0 for the server.</summary>
    public long Owner { get; private set; }

    /// <summary>Seconds with no player within range — for despawning.</summary>
    public double LonelyFor { get; set; }

    /// <summary>What the speaker is at right now, seconds into the CD, or NaN while silent. For the probes.</summary>
    public double HeardPosition => _speaker?.HeardPosition ?? double.NaN;

    /// <summary>The speaker, on peers that have one (not the dedicated server, not headless).</summary>
    public RadioSpeaker? Speaker => _speaker;

    /// <summary>Where the clock says the CD is, seconds, or NaN when nothing plays.</summary>
    public double WantedPosition => Playing ? ClockSync.ServerNow - StartedAt : double.NaN;

    /// <summary>The CD in the tray, when this peer knows it (a personal CD only its owner does).</summary>
    public CdInfo? Cd => CdLibrary.Instance?.Find(CdId);

    private const float BodyW = 0.46f, BodyH = 0.22f, BodyD = 0.16f;
    private const double SettleAfter = 8, RestFor = 1;

    private RadioState _initial;
    private WorldOrigin _origin = null!;
    /// <summary>The position on the wire (#185): published by whoever throws it, applied everywhere else.</summary>
    private NetPlace _place = null!;
    private MultiplayerSynchronizer? _sync, _relay;

    // ---- entity interest (#689) ----
    public GlobalPos InterestAt => _place.Global;
    public float InterestRange(Interest.View view) => EntityInterestRules.RadioRange;
    public bool InterestBig => false;
    public void RefreshInterest(long peer) => EntityNet.Refresh(this, peer);
    public void RelayRate(bool moving) { if (_relay != null) _relay.ReplicationInterval = Settled ? 2f : 0.05f; }
    private double _age, _restTime;
    private RadioSpeaker? _speaker;
    private Vector3 _lastPos, _lastVel;
    private bool _bonked;

    public static RadioBody Create(RadioState state, WorldOrigin origin)
    {
        var r = new RadioBody
        {
            Name = string.IsNullOrEmpty(state.Name) ? $"radio_local_{Interlocked.Increment(ref _localCounter)}" : state.Name,
            _initial = state,
            _origin = origin,
            Owner = state.Owner,
            CdId = state.CdId,
            StartedAt = state.StartedAt,
            Playing = state.Playing,
            Settled = state.Settled,
            Length = state.Length,
            Volume = RadioLoudness.Clamp(state.Volume),
            Mix = new Vector2(state.Voice, state.Music),
        };
        r.SetMultiplayerAuthority(state.Owner > 0 ? (int)state.Owner : 1);
        return r;
    }

    private static int _localCounter;

    private static bool Headless => DisplayServer.GetName() == "headless";

    public override void _Ready()
    {
        AddToGroup(Group);
        CollisionMask |= World.TreeColliders.Layer;
        var s = _initial;
        Position = _origin.ToWorld(s.Position);
        AddChild(_place = new NetPlace(_origin, s.Position, s.Yaw));
        // the record's heading is in GlobalPos's axes at its place: this world's here (#1503)
        Rotation = new Vector3(0, _origin.Frame.WorldYawOfGrid(s.Position, s.Yaw), 0);
        // a heavy boombox (#725): it lands with a thud and stays, rather than skittering off
        Mass = 7f;
        PhysicsMaterialOverride = new PhysicsMaterial { Bounce = 0.05f, Friction = 1f, Rough = true };
        AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(BodyW, BodyH, BodyD) } });

        // the fall: whoever threw it simulates, the others move the box where they are told
        var fall = new SceneReplicationConfig();
        // the place, then its turn in the ENU there (#1503: never this world's rotation)
        foreach (var prop in NetPlace.Properties.Append(NetPlace.Turn).Append(".:Settled")) fall.AddProperty(prop);
        fall.PropertySetReplicationMode(".:Settled", SceneReplicationConfig.ReplicationMode.OnChange);
        _sync = new MultiplayerSynchronizer
        {
            Name = "Sync", RootPath = new NodePath(".."), ReplicationConfig = fall,
            ReplicationInterval = s.Settled ? 2f : 0.05f,
        };
        _sync.SetMultiplayerAuthority(GetMultiplayerAuthority());

        // what plays: the server's word, reliably on change, and with the spawn for late joiners
        var play = new SceneReplicationConfig();
        foreach (var prop in new[] { ".:CdId", ".:StartedAt", ".:Playing", ".:Length", ".:Mode", ".:Volume", ".:Mix" })
        {
            play.AddProperty(prop);
            play.PropertySetReplicationMode(prop, SceneReplicationConfig.ReplicationMode.OnChange);
        }
        var state = new MultiplayerSynchronizer { Name = "State", RootPath = new NodePath(".."), ReplicationConfig = play };
        state.SetMultiplayerAuthority(1);
        // only to the peers near enough to have it (#689), the fall relayed by the server
        _relay = EntityNet.Add(this, _sync, s.Settled ? 2f : 0.05f, state);

        if (!IsMultiplayerAuthority() || s.Settled || NetworkManager.DedicatedServer)
        {
            // moved by the synchronizer, or standing exactly where it was put: no physics here
            FreezeMode = IsMultiplayerAuthority() ? FreezeModeEnum.Static : FreezeModeEnum.Kinematic;
            Freeze = true;
            if (IsMultiplayerAuthority()) Settled = true;
            SetPhysicsProcess(false);
        }
        else
        {
            // in GlobalPos's axes at its place, as the record keeps it: this world's here (#1503)
            LinearVelocity = _origin.Frame.WorldOfGrid(s.Position, s.Velocity);
            AngularVelocity = new Vector3(GD.Randf() * 3f - 1.5f, GD.Randf() * 1f - 0.5f, GD.Randf() * 3f - 1.5f);
            ContactMonitor = false;
            ContinuousCd = true;
            _lastPos = _origin.ToWorld(s.Position);
            _lastVel = LinearVelocity;
        }

        if (!Headless && !NetworkManager.DedicatedServer)
        {
            AddChild(new MeshInstance3D { Name = "Visual", Mesh = Mesh(), MaterialOverride = ItemDefs.Material });
            _speaker = new RadioSpeaker { Name = "Speaker" };
            AddChild(_speaker);
            AddChild(new ImpactFx { Name = "Impact", Size = BodyW });
            AddChild(_sparkles = new RadioSparkles());
        }
    }

    /// <summary>The origin moved (#185): the last step of the flight, kept for hitting someone on the way, moves with it.</summary>
    public void OnOriginShifted(OriginShift shift)
    {
        _lastPos = shift.Point(_lastPos);
        _lastVel = shift.Direction(_lastVel);
    }

    /// <summary>Authority: the tumble, until it comes to rest.</summary>
    public override void _PhysicsProcess(double delta)
    {
        if (Settled) return;
        _age += delta;
        _place.Publish(Position);
        // a boombox thrown at someone hurts (#261)
        if (!_bonked && _age < 4) _bonked = ThrowHits.Step(this, _lastPos, GlobalPosition, _lastVel, ItemId.Radio);
        _lastPos = GlobalPosition;
        _lastVel = LinearVelocity;
        _restTime = LinearVelocity.LengthSquared() < 0.05f * 0.05f ? _restTime + delta : 0;
        if (Sleeping || _restTime > RestFor || _age > SettleAfter || Position.Y < Interiors.InteriorManager.LostBelowY)
        {
            Settled = true;
            Freeze = true;
            FreezeMode = FreezeModeEnum.Static;
            if (_sync != null) _sync.ReplicationInterval = 2f;
            SetPhysicsProcess(false);
        }
    }

    public override void _Process(double delta)
    {
        if (_speaker == null) return;
        _speaker.CdId = CdId;
        _speaker.StartedAt = StartedAt;
        _speaker.On = Playing;
        _speaker.Volume = Volume;
        _speaker.Voice = Mix.X;
        _speaker.Music = Mix.Y;
        _speaker.Length = Length > 0 ? Length : Cd?.Duration ?? 0;

        // it bounces and sparkles to the music it is actually making (not while the CD is still downloading)
        var groove = _speaker.Playing && Playing ? RadioGroove.Of(CdId, StartedAt, ClockSync.ServerNow) : RadioGroove.Silent;
        bool beating = groove.Beating;
        _sparkles?.Step(_speaker.Playing, groove, (float)delta);
        _visual ??= GetNodeOrNull<MeshInstance3D>("Visual");
        if (_visual == null) return;
        var dance = beating ? Bounce(groove.Phase, groove.Beat, BodyH * 0.5f, groove.BounceScale) : Transform3D.Identity;
        // switched on or off with a tap (#725): one big squash and hop
        if (_poke >= 0f)
        {
            dance = Bounce(_poke / PokeTime, 0, BodyH * 0.5f, 1.6f) * dance;
            if ((_poke += (float)delta) > PokeTime) _poke = -1f;
        }
        _visual.Transform = dance;
    }

    private MeshInstance3D? _visual;
    private float _poke = -1f;
    private const float PokeTime = 0.4f;

    /// <summary>Its key was just pressed (#725): it jumps, here only (the music that follows is everyone's).</summary>
    public void Poke() => _poke = 0f;
    private RadioSparkles? _sparkles;

    /// <summary>The glints round it while it plays, on peers that draw it. For the probes.</summary>
    public RadioSparkles? Sparkles => _sparkles;

    /// <summary>
    /// A boombox's dance (#261), as a transform about its centre: squashed flat on the beat, then
    /// springing up off the floor and rocking toward the next beat's side — left on one beat, right
    /// on the next. <paramref name="half"/> is half its height (the squash is about its bottom face),
    /// <paramref name="amount"/> scales it all (a radio on someone's back bounces less).
    /// </summary>
    public static Transform3D Bounce(float phase, int beat, float half, float amount)
    {
        float kick = Mathf.Exp(-phase * 7f);                       // the hit, decaying through the beat
        float spring = Mathf.Sin(Mathf.Pi * Mathf.Clamp((phase - 0.08f) / 0.7f, 0f, 1f));
        float sy = 1f - 0.16f * kick * amount + 0.05f * spring * amount;
        float sxz = 1f + 0.09f * kick * amount - 0.02f * spring * amount;
        float hop = 0.03f * spring * spring * amount;
        float side = (beat & 1) == 0 ? 1f : -1f;
        var basis = new Basis(Vector3.Back, 0.07f * side * spring * amount) * Basis.FromScale(new Vector3(sxz, sy, sxz));
        // the bottom face stays down while squashed: lower the centre by what the height lost
        return new Transform3D(basis, new Vector3(0, -half * (1f - sy) + hop, 0));
    }

    /// <summary>The state to respawn it from: where it is now, what it plays.</summary>
    public RadioState Capture() => new(Name, Owner, _place.Global, _origin.Frame.GridYawOf(Position, Rotation.Y), Vector3.Zero, CdId, StartedAt, Playing, Settled, Length, Volume, _initial.Oid, Mix.X, Mix.Y);

    /// <summary>Its own volume, 0..1 (#734): the server's word, on the State synchronizer.</summary>
    [Export] public float Volume { get; set; } = RadioLoudness.Default;

    /// <summary>Its voice/music mix (#1153): X the voice, Y the music, 0..1 each; set by its owner, the server's word for everyone.</summary>
    [Export] public Vector2 Mix { get; set; } = Vector2.One;

    /// <summary>Which radio this is to the object containers (#689); 0 = not persisted.</summary>
    public long Oid => _initial.Oid;

    /// <summary>What it plays, as the item carries it when picked up; null when silent or finished.</summary>
    public RadioPlay? NowPlaying => Playing && WantedPosition < Length ? new RadioPlay(CdId, StartedAt, Length) : null;

    /// <summary>
    /// The stack data a pick-up carries into the hand (#732): what plays, else the CD it last played
    /// switched off (<see cref="RadioPlay.Off"/>), so the next tap puts that one back on; null for a
    /// radio that never had one.
    /// </summary>
    public string? CarriedData
    {
        get
        {
            var mode = RadioQueue.Clamp(Mode);
            if (NowPlaying is { } p) return (p with { Mode = mode }).Encode();
            float length = Length > 0 ? Length : Cd?.Duration ?? 0f;
            return CdId != 0 && length > 0 ? RadioPlay.Off(new RadioPlay(CdId, 0, length, mode)) : null;
        }
    }

    /// <summary>
    /// The beat the CD is on, from the shared clock alone. False when nothing plays or the CD is
    /// unknown here. <paramref name="beatPhase"/> 0..1 within the beat, <paramref name="bar"/>
    /// counts four-beat bars from the first beat.
    /// </summary>
    public bool BeatAt(double serverNow, out float beatPhase, out int beatIndex, out int bar, out MusicStyle style)
    {
        beatPhase = 0; beatIndex = 0; bar = 0; style = MusicStyle.Pop;
        return Playing && BeatOf(CdId, StartedAt, serverNow, out beatPhase, out beatIndex, out bar, out style);
    }

    /// <summary>
    /// <see cref="BeatAt"/> for any radio, lying here or carried (<see cref="RadioPlay"/>): which CD,
    /// since when, and the clock. False when the CD is unknown here, beatless or over.
    /// </summary>
    public static bool BeatOf(int cdId, double startedAt, double serverNow, out float beatPhase, out int beatIndex, out int bar, out MusicStyle style)
    {
        beatPhase = 0; beatIndex = 0; bar = 0; style = MusicStyle.Pop;
        if (cdId == 0 || CdLibrary.Instance?.Find(cdId) is not { } cd || cd.Bpm < 1f) return false;
        double t = serverNow - startedAt - cd.BeatOffset;
        if (t > cd.Duration) return false;
        double beat = t * cd.Bpm / 60.0;
        double floor = Math.Floor(beat);
        beatPhase = (float)(beat - floor);
        // counted from the bar's real one (#728): the analysis found which beat of the grid starts a bar
        beatIndex = (int)floor - (cd.Analysis?.Downbeat ?? 0);
        bar = (int)Math.Floor(beatIndex / 4.0);
        // the chess type beat is danced as the rat dance, whatever the analyser made of it (#370)
        style = CdLibrary.IsRatBeat(cdId) ? MusicStyle.RatDance : cd.Style;
        return true;
    }

    /// <summary>
    /// The red key on its front, in the world: a VR fingertip poking it switches the radio on or
    /// off (#725). Authored at (0.045, 0.06, front) facing +Z; the mesh build turns it to (−x, y, −z).
    /// </summary>
    public Vector3 KeyPosition => GlobalTransform * new Vector3(-0.045f, 0.06f, -(BodyD * 0.5f + 0.012f));

    /// <summary>The bar (as <see cref="BeatOf"/> counts them) a section starting at <paramref name="t"/> s begins on: the analyser snaps starts to bars.</summary>
    public static int BarOf(Audio.Cd.CdInfo cd, float t) =>
        (int)Math.Round(((t - cd.BeatOffset) * cd.Bpm / 60.0 - (cd.Analysis?.Downbeat ?? 0)) / 4.0);

    /// <summary>
    /// The CD's section at bar <paramref name="bar"/> (counted as <see cref="BeatOf"/> counts them),
    /// for picking dance moves (#728): its kind and number, whether it runs on through the two move
    /// slots from <paramref name="slotStart"/>, and the bar it began on (<see cref="int.MinValue"/>
    /// for the first). A CD with no sections is one long groove that never fits a break set.
    /// </summary>
    public static Avatar.DanceSlotMusic SectionOfBar(int cdId, int bar, int slotStart, out int sectionStart)
    {
        sectionStart = int.MinValue;
        if (CdLibrary.Instance?.Find(cdId) is not { Bpm: >= 1f } cd) return new Avatar.DanceSlotMusic(1, 0, false);
        double spb = 60.0 / cd.Bpm;
        int down = cd.Analysis?.Downbeat ?? 0;
        double barTime = cd.BeatOffset + (bar * 4 + down + 0.05) * spb;
        // the tempo the dancers move at (#2501): a hard drop's kicks are at twice a grid that took every other one
        float bpm = cd.Hard && HardDance.At(cd, barTime) ? HardDance.Tempo(cd) : cd.Bpm;
        int feel = (int)SongMoodReader.SectionFeel(cd, barTime);
        if (cd.Analysis is not { SectionStarts.Length: > 0 } a) return new Avatar.DanceSlotMusic(1, 0, false, bpm, feel);
        var kind = CdAnalysisRuntime.SectionAt(cd, barTime, out int index);
        // the analyser snaps section starts to bar starts: round to the bar
        if (index > 0) sectionStart = BarOf(cd, a.SectionStarts[index]);
        int end = index + 1 < a.SectionStarts.Length ? BarOf(cd, a.SectionStarts[index + 1]) : int.MaxValue;
        bool fits = sectionStart <= slotStart && end - slotStart >= 2 * Avatar.HumanMeshBuilder.BarsPerMove;
        return new Avatar.DanceSlotMusic((int)kind, index, fits, bpm, feel);
    }

    /// <summary>The music of any move slot of a CD (<see cref="SectionOfBar"/> at its first bar): what the dance pick's no-repeat history reads (#2501).</summary>
    public readonly struct Slots : Avatar.IDanceSlots
    {
        private readonly int _cd;
        public Slots(int cdId) => _cd = cdId;
        public Avatar.DanceSlotMusic Slot(int slot) =>
            SectionOfBar(_cd, slot * Avatar.HumanMeshBuilder.BarsPerMove, slot * Avatar.HumanMeshBuilder.BarsPerMove, out _);
    }

    // ---- the look -------------------------------------------------------------------------------

    private static ArrayMesh? _mesh;

    /// <summary>A boombox, origin at its centre, 0.46 m wide: real size, like every item.</summary>
    public static ArrayMesh Mesh()
    {
        if (_mesh != null) return _mesh;
        var s = new MeshScratch();
        var shell = new Color(0.16f, 0.17f, 0.19f);
        var grille = new Color(0.08f, 0.08f, 0.09f);
        var chrome = new Color(0.72f, 0.74f, 0.76f);
        var red = new Color(0.80f, 0.12f, 0.10f);
        s.Box(Vector3.Zero, new Vector3(BodyW, BodyH, BodyD), shell);
        // two speakers on the front face (+Z when authored; the build turns it to -Z)
        foreach (float x in new[] { -0.14f, 0.14f })
        {
            s.Box(new Vector3(x, -0.01f, BodyD * 0.5f + 0.004f), new Vector3(0.13f, 0.13f, 0.008f), grille);
            s.Ring(new Vector3(x, -0.01f, BodyD * 0.5f + 0.009f), Vector3.Back, 0.03f, 0.06f, 0.004f, chrome, 12);
        }
        // the tape deck between them, and a row of buttons above it
        s.Box(new Vector3(0, -0.03f, BodyD * 0.5f + 0.004f), new Vector3(0.11f, 0.06f, 0.008f), grille);
        for (int i = 0; i < 4; i++)
            s.Box(new Vector3(-0.045f + i * 0.03f, 0.06f, BodyD * 0.5f + 0.006f), new Vector3(0.02f, 0.015f, 0.012f), i == 3 ? red : chrome);
        // handle over the top, and the aerial off one corner
        s.Tube(new Vector3(-0.15f, BodyH * 0.5f, 0), new Vector3(-0.15f, BodyH * 0.5f + 0.05f, 0), 0.008f, chrome);
        s.Tube(new Vector3(0.15f, BodyH * 0.5f, 0), new Vector3(0.15f, BodyH * 0.5f + 0.05f, 0), 0.008f, chrome);
        s.Tube(new Vector3(-0.15f, BodyH * 0.5f + 0.05f, 0), new Vector3(0.15f, BodyH * 0.5f + 0.05f, 0), 0.008f, chrome);
        s.Tube(new Vector3(0.20f, BodyH * 0.5f, -0.04f), new Vector3(0.28f, BodyH * 0.5f + 0.30f, -0.06f), 0.004f, chrome);
        return _mesh = s.Build();
    }
}

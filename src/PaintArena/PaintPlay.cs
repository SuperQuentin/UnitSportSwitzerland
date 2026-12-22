using System;
using System.Globalization;
using Godot;
using UnitSport.Audio;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>What happened to the body, told to <see cref="PaintPlay"/> by <c>FootPlayer.Paint.cs</c> for sounds and timing.</summary>
public enum PaintBodyEvent { Dive, Pop, Jump, Grab, Lip, Hop, Refuse }

/// <summary>
/// One player's paint match in an arena (#2408, phase 1, offline): the intent (keys, pad or a check's function), the marker, the tank and
/// health, the shots, the dummies, the figure / marmot / bump pictures, the HUD and the sounds. The movement is <c>FootPlayer.Paint.cs</c>,
/// which calls <see cref="Begin"/> and <see cref="End"/> around its step. A child of the <see cref="ArenaNode"/>, so everything here is arena-local.
/// Nothing is replicated: phase 2 puts the shots, the paint, the dive state and the splats on the server (docs/notes/combat/paint-arena.md).
/// </summary>
public partial class PaintPlay : Node3D
{
    public ArenaNode Arena { get; private set; } = null!;
    public FootPlayer Player { get; private set; } = null!;
    public PaintTeam Team { get; } = PaintTeam.A;
    public PaintVitals Vitals { get; } = new();
    public PaintShots Shots { get; private set; } = null!;
    public PaintDummies Dummies { get; private set; } = null!;
    public PaintHud? Hud { get; private set; }

    /// <summary>A check's or a bot's intent; null reads the keys and the pad.</summary>
    public Func<PaintIntent>? Controls { get; set; }

    /// <summary>A check with an intent that still wants the shots aimed from the camera's cross-hair, like a person's.</summary>
    public bool ForceCameraAim { get; set; }
    /// <summary>Dives refused for too little paint, since the start.</summary>
    public int DiveRefusals { get; private set; }

    /// <summary>The trigger is held while up, alive and not diving (the arms aim).</summary>
    public bool Firing { get; private set; }
    /// <summary>The charge trigger is held (alive, not diving) and the charge is filling: 0..1 in <see cref="Charge"/>.</summary>
    public bool Charging => _charge > 0f && Vitals.Alive && !Player.PaintDiving;
    public float Charge => _charge;
    public int ChargedShots { get; private set; }
    public bool BumpVisible => _bump.Visible;
    public Node3D MarkerNode => _marker;
    public bool TimerOn { get; private set; }
    public float TimeLeft { get; private set; }
    public string? Result { get; private set; }
    public int ShotsFired { get; private set; }
    public int Respawns { get; private set; }

    /// <summary>The player's feet and velocity, arena-local.</summary>
    public Vector3 PlayerLocal => Arena.ToLocal(Player.GlobalPosition);
    public Vector3 PlayerVelocity => Player.Velocity;
    public bool PlayerDiving => Player.PaintDiving;
    /// <summary>The dive key is being held back to shoot (popped out, or staying up after the last shot).</summary>
    public bool ShootingFromDive => _fd.Active;
    /// <summary>Hidden in own paint: shots and the targets' eyes do not find a swimmer there.</summary>
    public bool PlayerHidden => Player.PaintDiving && Player.PaintInPaint;

    private PaintIntent _intent;
    private PaintShootDiveState _fd;
    private double _nextBodySound;
    private double _nextFire, _readyAt, _nextEmpty, _nextSplashSound;
    private int _spawnIndex;
    private uint _rng = 77u;
    private bool _over;
    private float _swimDb = -80f, _charge;
    private double _chargeReady;
    private AudioStreamPlayer? _chargeSnd;

    // pictures
    private Node3D _marker = null!, _tank = null!, _marmot = null!;
    private MeshInstance3D _glow = null!;
    private MeshInstance3D _liquid = null!, _bump = null!, _marmotLiquid = null!;
    private Node3D[] _legs = new Node3D[4];
    private MeshInstance3D[] _ripples = new MeshInstance3D[10];
    private StandardMaterial3D[] _rippleMats = new StandardMaterial3D[10];
    private float[] _rippleAge = new float[10];
    private float[] _rippleEnd = new float[10], _rippleLife = new float[10];
    private float _rippleNext, _legPhase, _tankShown = -1f;
    // the dive's pictures: seconds since going under and since popping up, the marmot's ease in off paint, the bump's lean into a turn
    private float _enterT = 9f, _popT = 9f, _marmotShow, _lean, _velYaw, _leanSign = 1f;
    private MeshInstance3D[] _eyes = new MeshInstance3D[2];
    // the marmot's scarf and goggles, in the colour of the team it was last dressed for
    private MeshInstance3D _scarf = null!, _goggles = null!;
    private PaintTeam _scarfTeam;
    private bool _figureHidden;
    private AudioStreamPlayer[] _voices = new AudioStreamPlayer[8];
    private AudioStreamPlayer? _swim;
    private int _voice;
    private readonly bool _headless = DisplayServer.GetName() == "headless";

    /// <summary>Builds a match for <paramref name="player"/> in <paramref name="arena"/> and starts it on the player's spawn.</summary>
    public static PaintPlay Attach(FootPlayer player, ArenaNode arena, bool hud = true)
    {
        var play = new PaintPlay { Name = "PaintPlay", Arena = arena, Player = player };
        arena.AddChild(play);
        play.Build(hud);
        player.PaintMode = play;
        play.Respawn(initial: true);
        return play;
    }

    private void Build(bool hud)
    {
        Shots = new PaintShots { Name = "Shots" };
        AddChild(Shots);
        Shots.Setup(this);
        Dummies = new PaintDummies { Name = "Dummies" };
        AddChild(Dummies);
        Dummies.Setup(this);

        var material = Adventure.Rewards.RewardMeshes.Material();
        // in the hands: the marker, aimed with the view (a node turned, never rebuilt)
        _marker = new Node3D { Name = "Marker" };
        _marker.AddChild(new MeshInstance3D { Mesh = PaintMeshes.Marker(), MaterialOverride = material });
        // the paint gathering at its muzzle while a shot charges
        _glow = new MeshInstance3D { Name = "ChargeGlow", Mesh = PaintMeshes.Blob(), MaterialOverride = PaintShots.Material(Team), Position = new Vector3(0f, 0.058f, -0.47f), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _marker.AddChild(_glow);
        Player.AddChild(_marker);
        // on the back: the tank, its paint scaled by the level
        _tank = new Node3D { Name = "PaintTank" };
        _tank.AddChild(new MeshInstance3D { Mesh = PaintMeshes.Tank(), MaterialOverride = material });
        _liquid = new MeshInstance3D { Name = "Paint", Mesh = PaintMeshes.Liquid(), MaterialOverride = PaintShots.Material(Team) };
        _tank.AddChild(_liquid);
        Player.AddChild(_tank);

        // the marmot, with goggles and a tiny tank
        _marmot = Adventure.Rewards.MarmotMeshBuilder.Assemble();
        _marmot.Name = "PaintMarmot";
        _marmot.Scale = Vector3.One * 1.35f;
        for (int i = 0; i < 4; i++) _legs[i] = _marmot.GetNode<Node3D>($"Leg{i}");
        _goggles = new MeshInstance3D { Name = "Goggles", Mesh = PaintMeshes.Goggles(Team), MaterialOverride = material };
        _marmot.GetNode<Node3D>("Head").AddChild(_goggles);
        _scarfTeam = Team;
        _scarf = new MeshInstance3D { Name = "Scarf", Mesh = PaintMeshes.Scarf(Team), MaterialOverride = material };
        _marmot.AddChild(_scarf);
        var small = new Node3D { Name = "Tank", Position = new Vector3(0, 0.2f, 0.07f), Rotation = new Vector3(Mathf.Pi / 2f - 0.15f, 0, 0), Scale = Vector3.One * 0.4f };
        small.AddChild(new MeshInstance3D { Mesh = PaintMeshes.Tank(), MaterialOverride = material });
        _marmotLiquid = new MeshInstance3D { Mesh = PaintMeshes.Liquid(), MaterialOverride = PaintShots.Material(Team) };
        small.AddChild(_marmotLiquid);
        _marmot.AddChild(small);
        _marmot.Visible = false;
        Player.AddChild(_marmot);

        // what a swimmer in paint shows: a bump, and ripples behind it
        _bump = new MeshInstance3D { Name = "Bump", Mesh = PaintMeshes.Bump(), MaterialOverride = PaintShots.Material(Team), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_bump);
        // two eyes peeking out of the bump (it is the marmot, under the paint)
        foreach (int side in new[] { -1, 1 })
        {
            var eye = new MeshInstance3D { Name = side < 0 ? "EyeL" : "EyeR", Mesh = PaintMeshes.Blob(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(side * 0.19f, 0.34f, -0.38f), Scale = Vector3.One * 0.22f,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(1f, 1f, 0.95f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } };
            eye.AddChild(new MeshInstance3D { Mesh = PaintMeshes.Blob(), Position = new Vector3(0f, 0f, -0.34f), Scale = Vector3.One * 0.5f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.05f, 0.08f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } });
            _bump.AddChild(eye);
            _eyes[side < 0 ? 0 : 1] = eye;
        }
        for (int i = 0; i < _ripples.Length; i++)
        {
            _rippleMats[i] = new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, 0.85f, 0.7f, 0.8f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            };
            _ripples[i] = new MeshInstance3D { Name = $"Ripple{i}", Mesh = PaintMeshes.Ripple(), MaterialOverride = _rippleMats[i], Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_ripples[i]);
        }

        for (int i = 0; i < _voices.Length; i++)
        {
            _voices[i] = new AudioStreamPlayer { Name = $"Voice{i}", Bus = SfxBus.Name };
            AddChild(_voices[i]);
        }
        _swim = new AudioStreamPlayer { Name = "Swim", Bus = SfxBus.Name, Stream = PaintSounds.SwimLoop, VolumeDb = -80f };
        AddChild(_swim);
        _chargeSnd = new AudioStreamPlayer { Name = "ChargeWhine", Bus = SfxBus.Name, Stream = PaintSounds.ChargeLoop, VolumeDb = -80f };
        AddChild(_chargeSnd);

        if (hud)
        {
            var layer = new CanvasLayer { Name = "PaintHudLayer", Layer = 5 };
            Hud = new PaintHud();
            layer.AddChild(Hud);
            AddChild(layer);
        }
    }

    // ---- the body's step -----------------------------------------------------------------------------------------

    /// <summary>The intent of this physics step: the keys' or the check's, neutral while splatted or after the timer ran out.</summary>
    public PaintIntent Begin(float dt)
    {
        var intent = Controls?.Invoke() ?? ReadKeys();
        if (!Vitals.Alive || _over) intent = intent with { Move = Vector2.Zero, Jump = false, Dive = false, Fire = false, Charge = false };
        // shooting with the dive key held pops out and shoots (PaintShootDive); the body and the shots then act on what it says
        bool tankOk = intent.Charge ? Vitals.Tank >= PaintCharge.TankCost(PaintTuning.ChargeMin) : Vitals.Tank >= PaintTuning.TankPerShot;
        var sd = PaintShootDive.Step(ref _fd, intent.Dive, intent.Fire, intent.Charge, tankOk, dt);
        intent = intent with { Dive = sd.Dive, Fire = sd.Fire, Charge = sd.Charge };
        if (sd.Empty) Play(PaintSounds.Empty, -6f);
        _intent = intent;
        Firing = intent.Fire && !intent.Charge && !Player.PaintDiving && Vitals.Alive;
        if (Player.PaintDiving || !Vitals.Alive) _charge = 0f;   // a plain dive cancels a charge, for free
        return intent;
    }

    private PaintIntent ReadKeys()
    {
        var (yaw, pitch) = Player.PaintView;
        return new PaintIntent(
            PlayerInput.Move, yaw, pitch,
            PlayerInput.Held(PlayerInput.Jump),
            PlayerInput.Held(PlayerInput.CrouchSlide) || PlayerInput.Strength(PlayerInput.TriggerLeft) > 0.5f,
            PlayerInput.Held(PlayerInput.UseItem) || PlayerInput.Strength(PlayerInput.TriggerRight) > 0.5f,
            PlayerInput.Held(PlayerInput.AimItem));
    }

    /// <summary>After the body moved: health and tank, the trigger, the timer, the edges of the arena.</summary>
    public void End(float dt, PaintIntent intent)
    {
        bool diving = Player.PaintDiving;
        bool respawned = Vitals.Tick(dt, Player.PaintOnEnemy, diving && Player.PaintInPaint, Firing);
        if (respawned) { Respawn(); return; }
        var local = PlayerLocal;
        if (local.Y < -4f || !Arena.Layout.Bounds.Grow(1.5f).HasPoint(local with { Y = Mathf.Clamp(local.Y, 0f, 3f) })) { Respawn(); return; }

        if (TimerOn)
        {
            TimeLeft = MathF.Max(0f, TimeLeft - dt);
            if (TimeLeft <= 0f) Finish();
        }
        if (!Vitals.Alive) return;
        double now = GameClock.Now;
        if (diving) return;   // never a shot from the paint
        if (StepCharge(dt, intent, now)) return;
        if (!Firing) return;
        if (now < _nextFire || now < _readyAt) return;
        _fd.Pending = false;
        if (Vitals.TryFire())
        {
            _nextFire = now + PaintTuning.FireInterval;
            Shoot(intent);
        }
        else if (now >= _nextEmpty)
        {
            _nextEmpty = now + 0.32;
            Play(PaintSounds.Empty, -6f);
        }
    }

    /// <summary>The charged shot on RMB / LB: hold to fill, release to fire. True while a charge is held or was just let go (no plain shot then).</summary>
    private bool StepCharge(float dt, PaintIntent intent, double now)
    {
        float least = PaintCharge.TankCost(PaintTuning.ChargeMin);
        if (intent.Charge)
        {
            bool can = _charge > 0f || (now >= _chargeReady && !_over && Vitals.Tank >= least);
            if (can) PaintCharge.Step(ref _charge, true, dt);
            else if (Vitals.Tank < least && now >= _nextEmpty)
            {
                _nextEmpty = now + 0.5;
                Play(PaintSounds.Empty, -6f);   // no paint for one: the raspberry
            }
            return true;
        }
        if (_charge <= 0f) return false;
        var ev = PaintCharge.Step(ref _charge, false, dt);
        float level = MathF.Min(_charge, PaintCharge.Affordable(Vitals.Tank));
        _charge = 0f;
        if (ev == PaintChargeEvent.Fire && Vitals.TryFireCharged(level))
        {
            ShootCharged(intent, level);
            _chargeReady = _nextFire = now + PaintTuning.ChargeRecover;
        }
        else Play(PaintSounds.Fizzle, -4f);   // let go too early: nothing leaves, nothing is paid
        return true;
    }

    public void OnBody(PaintBodyEvent e)
    {
        switch (e)
        {
            case PaintBodyEvent.Dive: _enterT = 0f; if (BodyLoud()) { Play(PaintSounds.Dive, -4f); Splash(PlayerLocal, 1f); } break;
            case PaintBodyEvent.Grab: Play(PaintSounds.Dive, -8f); Splash(PlayerLocal + Vector3.Up * 0.25f, 0.6f); break;
            case PaintBodyEvent.Pop: _popT = 0f; if (BodyLoud()) { Play(PaintSounds.Pop, -2f); Splash(PlayerLocal, 1.2f); } _readyAt = GameClock.Now + PaintTuning.PopUpReady; break;
            case PaintBodyEvent.Lip: Play(PaintSounds.Pop, -6f); Splash(PlayerLocal + Vector3.Up * 0.3f, 0.7f); break;
            case PaintBodyEvent.Jump: Play(PaintSounds.Jump, -6f); break;
            case PaintBodyEvent.Hop: Play(PaintSounds.Jump, -3f); break;
            case PaintBodyEvent.Refuse: DiveRefusals++; Play(PaintSounds.Refuse, -9f); Hud?.Hint("Not enough paint to dive"); break;
        }
    }

    /// <summary>Pop and dive sounds and splashes while shooting from the dive: at most one pair every 0.35 s, so tapping fire is not a rattle.</summary>
    private bool BodyLoud()
    {
        double now = GameClock.Now;
        if (_fd.Active && now < _nextBodySound) return false;
        _nextBodySound = now + 0.35;
        return true;
    }

    // ---- the marker -------------------------------------------------------------------------------------------

    private void ShootCharged(PaintIntent intent, float charge)
    {
        Shoot(intent, charge);
        ChargedShots++;
    }

    private void Shoot(PaintIntent intent, float charge = 0f)
    {
        var (origin, look) = Player.PaintAimRay(intent);
        var layout = Arena.Layout;
        var from = Arena.ToLocal(origin);
        const float reach = 60f;
        var to = from + look * reach;
        float dist = reach;
        if (layout.Raycast(from, to, out var hit, out _, out _)) dist = (hit - from).Length();
        int d = Dummies.SegmentHit(from, from + look * dist, out float td);
        if (d >= 0) dist *= td;
        var aim = from + look * Math.Min(dist, 40f);

        var feet = PlayerLocal;
        var turn = new Basis(Vector3.Up, intent.Yaw);
        var chest = feet + Vector3.Up * 1.25f;
        var muzzle = feet + turn * new Vector3(0.3f, 1.25f, -0.55f);
        if (layout.Raycast(chest, muzzle + (muzzle - chest).Normalized() * 0.15f, out var wall, out var wn, out _)) muzzle = wall + wn * 0.05f;   // at or against a wall: the paint leaves from its face
        var dir = aim - muzzle;
        // up close, the muzzle is far to the side of the aim point (a wall 0.5 m away): the paint still goes straight at what the cross-hair touches
        bool close = dir.LengthSquared() < 2.25f;
        bool toAim = dir.LengthSquared() > 0.0004f && (close || dir.Normalized().Dot(look) > 0.5f);
        dir = toAim ? dir.Normalized() : look;
        // the arc drops: the launch is lifted so the path passes through the cross-hair's point (within what a small lift can reach), whatever the body does
        float step = 1f / Engine.PhysicsTicksPerSecond;
        Shots.ProbeAim = Shots.LastAim = aim;
        if (charge > 0f)
        {
            float speed = PaintCharge.Speed(charge), floatTime = PaintCharge.FloatTime(charge);
            if (toAim) dir = PaintBallistics.SolveLaunch(muzzle, aim, speed, floatTime, step);
            Shots.Fire(muzzle, dir, Team, speed, PaintTuning.ChargeSpreadMax, floatTime: floatTime, charge: charge);
            Play(PaintSounds.Release, -3f * (1f - PaintCharge.Power(charge)));
        }
        else
        {
            if (toAim) dir = PaintBallistics.SolveLaunch(muzzle, aim, PaintTuning.ShotSpeed, PaintTuning.ShotFloatTime, step);
            Shots.Fire(muzzle, dir, Team, PaintTuning.ShotSpeed, PaintTuning.Spread);
            Play(PaintSounds.Shot, -5f);
        }
        Shots.ProbeAim = null;
        ShotsFired++;
    }

    // ---- what shots do -----------------------------------------------------------------------------------------

    public bool PlayerHit(Vector3 a, Vector3 b, out float t)
    {
        t = 1f;
        if (!Vitals.Alive || PlayerHidden) return false;
        bool dive = Player.PaintDiving;
        return PaintBallistics.SegmentHitsCapsule(a, b, PlayerLocal, dive ? PaintTuning.MarmotHeight : 1.7f, dive ? PaintTuning.MarmotRadius : 0.32f, out t);
    }

    public void ShotHitsDummy(int i, float damage, PaintTeam team, Vector3 at)
    {
        bool kill = Dummies.Hit(i, damage, team);
        Hud?.Hit(kill);
        Play(kill ? PaintSounds.Splat : PaintSounds.Hit, kill ? -3f : -2f);
    }

    public void ShotHitsPlayer(float damage, Vector3 at)
    {
        Hud?.Hurt();
        if (Vitals.Hit(damage)) OnSplat();
        else Play(PaintSounds.Hit, 0f);
    }

    public void OnSplash(Vector3 at, bool big = false)
    {
        double now = GameClock.Now;
        if (big) { Play(PaintSounds.Splash, -3f); return; }
        if (now < _nextSplashSound) return;
        _nextSplashSound = now + 0.07;   // a held trigger's splashes are one wet patter, not a machine gun of sounds
        Play(PaintSounds.Splash, -9f);
    }

    /// <summary>The player burst: a big splat of the attacker's colour where it stood, the marmot's whistle.</summary>
    private void OnSplat()
    {
        var feet = PlayerLocal;
        var p = feet;
        var other = Team == PaintTeam.A ? PaintTeam.B : PaintTeam.A;
        if (Arena.Layout.Raycast(feet + Vector3.Up * 0.6f, feet + Vector3.Down * 1.5f, out var floor, out var n, out _)) p = floor + n * 0.02f;
        Arena.Paint(Splat.At(p, PaintTuning.SplatBurstRadius, other, (ushort)(0x7700 + Vitals.Splats)));
        Shots.Debris(feet + Vector3.Up * 0.9f, other, 14);
        Play(PaintSounds.Splat, -1f);
        Play(PaintSounds.Whistle, -5f);
    }

    /// <summary>Back on spawn A's platform, standing, protected (the vitals say so).</summary>
    public void Respawn(bool initial = false)
    {
        var spawns = Arena.Layout.SpawnsA;
        var s = spawns[_spawnIndex++ % spawns.Count];
        Player.PaintPlace(Arena.ToWorld(s.Position) + Vector3.Up * 0.05f, s.Yaw);
        if (initial) Vitals.Reset(); else { Vitals.Respawn(); Respawns++; Play(PaintSounds.Respawn, -4f); }
        _charge = 0f;
        _fd = default;
        _readyAt = GameClock.Now + PaintTuning.PopUpReady;
    }

    // ---- reset and the timer ---------------------------------------------------------------------------------

    /// <summary>The arena as new: no paint, no shots, the dummies back, the player on spawn, the timer off.</summary>
    public void Reset()
    {
        Arena.Grid.Clear();
        Shots.Clear();
        Dummies.Reset();
        TimerOn = _over = false;
        Result = null;
        TimeLeft = 0f;
        Respawn(initial: true);
    }

    /// <summary>Starts a 3 minute match (on a fresh arena), or stops one.</summary>
    public void ToggleTimer()
    {
        if (TimerOn || _over) { Reset(); return; }
        Reset();
        TimerOn = true;
        TimeLeft = PaintTuning.MatchSeconds;
    }

    private void Finish()
    {
        TimerOn = false;
        _over = true;
        int a = Percent(PaintTeam.A), b = Percent(PaintTeam.B);
        Result = $"Time!   A {a.ToString(CultureInfo.InvariantCulture)} %  -  B {b.ToString(CultureInfo.InvariantCulture)} %   {(a > b ? "You win!" : a < b ? "Team B wins" : "A draw")}";
        Play(PaintSounds.Whistle, -6f);
    }

    private int Percent(PaintTeam team) => (int)MathF.Round(100f * Arena.Grid.Count(team) / Math.Max(1, Arena.Grid.ScoringCells));

    // ---- pictures, sounds, HUD (render rate) -----------------------------------------------------------------

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (!_headless && !UiFocus.TextEntryActive)
        {
            if (Input.IsActionJustPressed(PlayerInput.PaintReset)) Reset();
            else if (Input.IsActionJustPressed(PlayerInput.PaintTimer)) ToggleTimer();
        }
        bool alive = Vitals.Alive;
        bool diving = Player.PaintDiving;
        bool inPaint = diving && Player.PaintInPaint;
        float speed = Player.Velocity.Length();

        // the figure: hidden while a marmot (in or off paint: the marmot is the picture) and while splatted
        bool hide = diving || !alive;
        if (hide != _figureHidden || (hide && Player.Visual is { Visible: true }))
        {
            _figureHidden = hide;
            if (Player.Visual is { } v && v.Visible == hide) v.Visible = !hide;
        }
        _marker.Visible = alive && !diving;
        _tank.Visible = alive && !diving;
        PaintDivePictures(dt, alive, diving, inPaint);
        if (_marker.Visible)
        {
            PlaceMarker();
            bool glow = Charging;
            if (glow != _glow.Visible) _glow.Visible = glow;
            if (glow)
            {
                // grows with the charge and throbs once it is full
                float k = Mathf.Clamp(_charge, 0f, 1f);
                float throb = k >= 0.999f ? 1f + 0.12f * MathF.Sin((float)GameClock.Now * 30f) : 1f;
                _glow.Scale = Vector3.One * (0.02f + 0.13f * k) * throb;
            }
        }
        float frac = Vitals.TankFraction;
        if (MathF.Abs(frac - _tankShown) > 0.004f)
        {
            _tankShown = frac;
            _liquid.Scale = new Vector3(1f, Math.Max(0.001f, frac), 1f);
            _liquid.Visible = frac > 0.004f;
            _marmotLiquid.Scale = _liquid.Scale;
            _marmotLiquid.Visible = _liquid.Visible;
        }
        if (_scarfTeam != Team)
        {
            _scarfTeam = Team;
            _scarf.Mesh = PaintMeshes.Scarf(Team);
            _goggles.Mesh = PaintMeshes.Goggles(Team);
            // the paint in both tanks, the charge's glow and the swimmer's bump follow too
            _liquid.MaterialOverride = _marmotLiquid.MaterialOverride = _glow.MaterialOverride = _bump.MaterialOverride = PaintShots.Material(Team);
        }
        if (_marmot.Visible) AnimateMarmot(dt, speed);
        SwimPictures(dt, inPaint, speed);

        if (_swim != null)
        {
            float want = inPaint && speed > 1f ? Mathf.LinearToDb(Mathf.Clamp(speed / PaintTuning.SwimSpeed, 0.05f, 1f) * 0.55f) : -80f;
            if (MathF.Abs(want - _swimDb) > 0.6f)
            {
                _swimDb = want;
                _swim.VolumeDb = want;
                if (want > -60f && !_swim.Playing) _swim.Play();
                else if (want <= -60f && _swim.Playing) _swim.Stop();
            }
        }

        if (_chargeSnd != null)
        {
            // the whine climbs with the charge; it stops with it (a dive, a release, a splat)
            bool on = Charging;
            if (on)
            {
                _chargeSnd.PitchScale = Mathf.Lerp(0.7f, 2.0f, _charge);
                _chargeSnd.VolumeDb = -17f + 5f * _charge;
                if (!_chargeSnd.Playing) _chargeSnd.Play();
            }
            else if (_chargeSnd.Playing) _chargeSnd.Stop();
        }
        if (_swim is { Playing: true }) _swim.PitchScale = Mathf.Lerp(0.8f, 1.35f, Mathf.Clamp(speed / PaintTuning.SwimSpeed, 0f, 1f));

        Hud?.Show(new PaintHudState(Vitals.Tank, Vitals.Health, Vitals.Protected, Vitals.SplatLeft, Percent(PaintTeam.A), Percent(PaintTeam.B),
            TimerOn, TimeLeft, Result, diving, Charging ? _charge : 0f));
    }

    /// <summary>
    /// The marker and the tank on the figure (#2408): the aim sets the marker's transform in the figure's own frame (<see cref="PaintGrip.Marker"/>, tipped
    /// with the view's pitch), and the figure's fists are solved onto its two sockets (<c>FootPlayer.PaintGripArms</c>), never the marker onto the hands.
    /// Both ride the figure's transform, so its bob and lean carry them. The tank sits on the upper back.
    /// </summary>
    private void PlaceMarker()
    {
        var (_, pitch) = Player.PaintView;
        var body = Player.Visual?.Transform ?? Transform3D.Identity;
        _marker.Transform = body * PaintGrip.Marker(pitch);
        _tank.Transform = body * new Transform3D(new Basis(Vector3.Right, 0f).Scaled(Vector3.One * PaintTuning.TankScale), PaintTuning.TankOnBack);
    }

    private void AnimateMarmot(float dt, float speed)
    {
        _legPhase += dt * (4f + speed * 3f);
        float swing = Mathf.Clamp(speed / 2f, 0f, 1f) * 0.7f;
        for (int i = 0; i < 4; i++)
            _legs[i].Rotation = new Vector3(MathF.Sin(_legPhase + (i is 0 or 3 ? 0f : MathF.PI)) * swing, 0, 0);
    }

    /// <summary>
    /// What the dive looks like (a node turned and scaled, never a mesh rebuilt): going under, the marmot squashes flat into the floor in
    /// 0.16 s under a ring and a spray; off paint it is eased in and out by scale rather than switched; coming up, it flashes tall and thin
    /// as the figure takes its place, with a ring and a spray again. Under the paint, standing still shows nothing at all.
    /// </summary>
    private void PaintDivePictures(float dt, bool alive, bool diving, bool inPaint)
    {
        _enterT += dt;
        _popT += dt;
        float enterK = Mathf.Clamp(_enterT / PaintTuning.DiveSquashSeconds, 0f, 1f);
        float offTarget = alive && diving && !inPaint ? 1f : 0f;
        _marmotShow = Mathf.MoveToward(_marmotShow, offTarget, dt / 0.12f);
        bool squashing = alive && diving && inPaint && enterK < 1f;
        bool popping = alive && !diving && _popT < PaintTuning.DivePopSeconds;
        float sq = squashing ? enterK : 0f;
        float uni = squashing ? 1f : Mathf.SmoothStep(0f, 1f, _marmotShow);
        var scale = new Vector3(1f + 0.45f * sq, 1f - 0.9f * sq, 1f + 0.45f * sq);
        if (popping)
        {
            // tall and thin, going up and out
            float k = _popT / PaintTuning.DivePopSeconds;
            scale = new Vector3(1f - 0.4f * k, 1f + 0.7f * k, 1f - 0.4f * k);
            uni = 1f - k;
        }
        _marmot.Visible = alive && (squashing || popping || _marmotShow > 0.01f) && uni > 0.02f;
        if (_marmot.Visible) _marmot.Scale = scale * (1.35f * uni);
    }

    /// <summary>A ring on the surface and a spray of droplets at <paramref name="feet"/> (arena-local): the dive going under, the pop coming up.</summary>
    private void Splash(Vector3 feet, float size)
    {
        var up = Vector3.Up;
        SpawnRipple(feet + up * 0.04f, Basis.Identity, 0.4f * size, 2.4f * size, 0.42f);
        SpawnRipple(feet + up * 0.05f, Basis.Identity, 0.2f * size, 1.5f * size, 0.3f);
        Shots.Debris(feet + up * 0.25f, Team, (int)(7 * size));
    }

    private void SpawnRipple(Vector3 at, Basis basis, float from, float to, float life)
    {
        for (int i = 0; i < _ripples.Length; i++)
        {
            if (_ripples[i].Visible) continue;
            _rippleAge[i] = 0f;
            _rippleEnd[i] = to;
            _rippleLife[i] = life;
            _ripples[i].Visible = true;
            _ripples[i].Position = at;
            _ripples[i].Basis = basis.Scaled(new Vector3(from, 0.12f, from));
            _rippleBasis[i] = basis;
            _rippleFrom[i] = from;
            return;
        }
    }
    private Basis[] _rippleBasis = new Basis[10];
    private float[] _rippleFrom = new float[10];

    /// <summary>
    /// Above ~3 m/s a swimmer in paint is a smooth bump with two eyes and a wake of ripples; below that, nothing at all (still means hidden). The bump
    /// stretches and slims with speed, leans into a turn, and grows in over the dive's squash.
    /// </summary>
    private void SwimPictures(float dt, bool inPaint, float speed)
    {
        float show = inPaint ? Mathf.SmoothStep(PaintTuning.BumpSpeed, PaintTuning.BumpSpeed + 1.5f, speed) : 0f;
        show *= Mathf.SmoothStep(0.4f, 1f, Mathf.Clamp(_enterT / PaintTuning.DiveSquashSeconds, 0f, 1f));
        _bump.Visible = show > 0.01f;
        var feet = PlayerLocal;
        bool climbing = Player.PaintClimbing;
        var up = climbing ? Player.PaintWall : Vector3.Up;
        var vel = Player.Velocity;
        var flatV = MathX.Flat(vel);
        var fwd = climbing ? Vector3.Up : flatV.LengthSquared() > 0.01f ? flatV.Normalized() : Vector3.Forward;
        var basis = SurfaceBasis(up, fwd);
        var surface = climbing ? feet + Vector3.Up * 0.25f - Player.PaintWall * 0.1f : feet;

        // the lean: the turn rate of the direction of travel, eased, banked about the way it goes
        if (!climbing && flatV.LengthSquared() > 4f)
        {
            float yaw = MathF.Atan2(flatV.X, flatV.Z);
            float rate = Mathf.Clamp(Mathf.AngleDifference(_velYaw, yaw) / Math.Max(dt, 1e-3f), -6f, 6f);
            _velYaw = yaw;
            _lean = Mathf.Lerp(_lean, Mathf.Clamp(rate * 0.09f, -0.55f, 0.55f), MathX.Damp(9f, dt));
        }
        else _lean = Mathf.Lerp(_lean, 0f, MathX.Damp(9f, dt));
        float k = Mathf.Clamp(speed / PaintTuning.SwimSpeed, 0f, 1f);
        if (_bump.Visible)
        {
            var banked = basis * new Basis(Vector3.Back, _lean);
            _bump.Transform = new Transform3D(banked.Scaled(new Vector3(0.62f - 0.1f * k, 0.4f + 0.04f * k, 0.8f + 0.5f * k) * (0.9f * show + 0.1f)), surface);
        }
        // the wake: more rings the faster it goes, each one a ring that grows and fades where it was left
        _rippleNext -= dt;
        if (show > 0.5f && _rippleNext <= 0f)
        {
            _rippleNext = Mathf.Lerp(PaintTuning.RippleIntervalSlow, PaintTuning.RippleIntervalFast, k);
            SpawnRipple(surface + up * 0.03f, basis, 0.3f, 1.6f, 0.55f);
        }
        for (int i = 0; i < _ripples.Length; i++)
        {
            if (!_ripples[i].Visible) continue;
            float age = _rippleAge[i] += dt;
            float life = _rippleLife[i];
            if (age >= life) { _ripples[i].Visible = false; continue; }
            float t = age / life;
            float s = _rippleFrom[i] + (_rippleEnd[i] - _rippleFrom[i]) * (1f - (1f - t) * (1f - t));
            _ripples[i].Basis = _rippleBasis[i].Scaled(new Vector3(s, 0.12f, s));
            _rippleMats[i].AlbedoColor = new Color(1f, 0.82f, 0.62f, 0.75f * (1f - t));
        }
    }

    /// <summary>A basis whose Y is <paramref name="up"/> and whose -Z leans toward <paramref name="forward"/>: no look-at, no degenerate case.</summary>
    private static Basis SurfaceBasis(Vector3 up, Vector3 forward)
    {
        var z = -(forward - up * forward.Dot(up));
        if (z.LengthSquared() < 1e-6f) z = Vector3.Back;
        z = z.Normalized();
        var x = up.Cross(z).Normalized();
        return new Basis(x, z.Cross(x), z);
    }

    public void Play(SfxBank bank, float db = 0f)
    {
        if (_headless) return;
        var (stream, pitch, jitter) = bank.Pick(Random.Shared);
        var p = _voices[_voice++ % _voices.Length];
        p.Stream = stream;
        p.PitchScale = pitch;
        p.VolumeDb = db + jitter;
        p.Play();
    }
}

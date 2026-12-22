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
    /// <summary>Where the team, the vitals and the shots come from: the offline sandbox or a networked match.</summary>
    public IPaintSource Source { get; private set; } = null!;
    public PaintTeam Team => Source.Team;
    public PaintVitals Vitals => Source.Vitals;
    public PaintShots Shots { get; private set; } = null!;
    /// <summary>The practice dummies: null in a networked match.</summary>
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
    public bool BumpVisible => _view.BumpVisible;
    public Node3D MarkerNode => _view.MarkerNode;
    public bool TimerOn { get; private set; }
    public float TimeLeft { get; private set; }
    public string? Result { get; private set; }
    public int ShotsFired { get; private set; }
    public int Respawns { get; private set; }

    /// <summary>The player's feet and velocity, arena-local.</summary>
    public Vector3 PlayerLocal => Arena.ToLocal(Player.GlobalPosition);
    public Vector3 PlayerVelocity => Player.PaintVelocity;
    public bool PlayerDiving => Player.PaintDiving;
    /// <summary>The dive key is being held back to shoot (popped out, or staying up after the last shot).</summary>
    public bool ShootingFromDive => _fd.Active;
    /// <summary>Hidden in own paint: shots and the targets' eyes do not find a swimmer there.</summary>
    public bool PlayerHidden => Player.PaintDiving && Player.PaintInPaint;

    private PaintIntent _intent;
    private PaintShootDiveState _fd;
    private double _nextBodySound;
    /// <summary>The pop and dive sounds played so far (a probe counts them: tapping fire from the dive must not rattle).</summary>
    public int BodySounds { get; private set; }
    private double _nextFire, _readyAt, _nextEmpty, _nextSplashSound;
    private int _spawnIndex;
    private uint _rng = 77u;
    private bool _over;
    private float _swimDb = -80f, _charge;
    private double _chargeReady;
    private AudioStreamPlayer? _chargeSnd;

    // pictures: the body view (PaintBodyView); the sounds stay here, they are the player's own
    private PaintBodyView _view = null!;
    private AudioStreamPlayer[] _voices = new AudioStreamPlayer[8];
    private AudioStreamPlayer? _swim;
    private int _voice;
    private readonly bool _headless = DisplayServer.GetName() == "headless";

    /// <summary>Builds a match for <paramref name="player"/> in <paramref name="arena"/> and starts it on the player's spawn.</summary>
    public static PaintPlay Attach(FootPlayer player, ArenaNode arena, bool hud = true, IPaintSource? source = null, ArenaSpawn? spawn = null)
    {
        var play = new PaintPlay { Name = "PaintPlay", Arena = arena, Player = player, Source = source ?? new OfflinePaintSource() };
        arena.AddChild(play);
        play.Build(hud);
        player.PaintEdge = 0;
        player.PaintMode = play;
        play.Respawn(initial: true, spawn);
        return play;
    }

    private void Build(bool hud)
    {
        Shots = new PaintShots { Name = "Shots" };
        AddChild(Shots);
        Shots.Setup(this);
        if (Source.Unseen) { SetProcess(false); return; }
        if (Source.Offline)
        {
            Dummies = new PaintDummies { Name = "Dummies" };
            AddChild(Dummies);
            Dummies.Setup(this);
        }

        _view = PaintBodyView.Attach(Player, this, Team);
        _view.Debris = (at, team, n) => Shots.Debris(at, team, n);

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
            Hud.SetTeam(Team);
            AddChild(layer);
        }
    }

    // ---- the body's step -----------------------------------------------------------------------------------------

    /// <summary>The intent of this physics step: the keys' or the check's, neutral while splatted or after the timer ran out.</summary>
    public PaintIntent Begin(float dt)
    {
        var intent = Controls?.Invoke() ?? ReadKeys();
        if (!Vitals.Alive || _over || !Source.CanControl) intent = intent with { Move = Vector2.Zero, Jump = false, Dive = false, Fire = false, Charge = false };
        // shooting with the dive key held pops out and shoots (PaintShootDive); the body and the shots then act on what it says
        bool tankOk = intent.Charge ? Vitals.Tank >= PaintCharge.TankCost(PaintTuning.ChargeMin) : Vitals.Tank >= PaintTuning.TankPerShot;
        var sd = PaintShootDive.Step(ref _fd, intent.Dive, intent.Fire, intent.Charge, tankOk, dt);
        intent = intent with { Dive = sd.Dive, Fire = sd.Fire, Charge = sd.Charge };
        if (sd.Empty) Play(PaintSounds.Empty, -6f);
        // the dive swaps a person's size and height in one step: a short fade hides the jump from the headset (VR only)
        if (XR.XrSession.Active && intent.Dive && !_wasDive) XR.XrSession.Blink();
        _wasDive = intent.Dive;
        _intent = intent;
        Firing = intent.Fire && !intent.Charge && !Player.PaintDiving && Vitals.Alive;
        if (Player.PaintDiving || !Vitals.Alive) _charge = 0f;   // a plain dive cancels a charge, for free
        return intent;
    }

    private bool _wasDive;

    private PaintIntent ReadKeys()
    {
        var (yaw, pitch) = Player.PaintView;
        // VR (docs/notes/xr/vr-action-map.md): right trigger fires, left trigger dives, A jumps (the pad's), B held charges the shot and releasing it fires; the aim is the marker hand's
        if (XR.XrSession.Active)
            return PaintVrKeys.Read(PlayerInput.Move, yaw, pitch, PlayerInput.Held(PlayerInput.Jump), XR.XrPad.LeftPull, XR.XrPad.RightPull, XR.XrPad.RightB);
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
        if (local.Y < -4f || !Arena.Layout.Bounds.Grow(1.5f).HasPoint(local with { Y = Mathf.Clamp(local.Y, 0f, 3f) })) { if (Source.Offline) Respawn(); return; }   // a match: the server puts it back

        if (TimerOn)
        {
            TimeLeft = MathF.Max(0f, TimeLeft - dt);
            if (TimeLeft <= 0f) Finish();
        }
        if (!Vitals.Alive) return;
        double now = GameClock.Now;
        if (diving) return;   // never a shot from the paint
        if (StepCharge(dt, intent, now)) return;
        if (!Firing || !Source.CanFire) return;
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
            case var _ when Source.Unseen: break;
            case PaintBodyEvent.Dive: if (BodyLoud()) Play(PaintSounds.Dive, -4f); _view.Dived(PlayerLocal); break;
            case PaintBodyEvent.Grab: Play(PaintSounds.Dive, -8f); _view.Grabbed(PlayerLocal); break;
            case PaintBodyEvent.Pop: if (BodyLoud()) Play(PaintSounds.Pop, -2f); _view.Popped(PlayerLocal); _readyAt = GameClock.Now + PaintTuning.PopUpReady; break;
            case PaintBodyEvent.Lip: Play(PaintSounds.Pop, -6f); _view.Lipped(PlayerLocal); break;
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
        BodySounds++;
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
        var (from, look) = Player.PaintAimRay(intent);   // arena-local
        var layout = Arena.Layout;
        const float reach = 60f;
        var to = from + look * reach;
        float dist = reach;
        if (layout.Raycast(from, to, out var hit, out _, out _)) dist = (hit - from).Length();
        int d = -1;
        float td = 1f;
        if (Dummies != null) d = Dummies.SegmentHit(from, from + look * dist, out td);
        if (d >= 0) dist *= td;
        else if (!Source.Offline && Source.EnemyHit(from, from + look * dist, out _, out float te)) dist *= te;   // the cross-hair rests on an enemy body too: the shot is solved to it, not to the wall behind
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
        if (toAim)
        {
            if (charge > 0f) dir = PaintBallistics.SolveLaunch(muzzle, aim, PaintCharge.Speed(charge), PaintCharge.FloatTime(charge), PaintArc.StepSeconds);
            else dir = PaintBallistics.SolveLaunch(muzzle, aim, PaintTuning.ShotSpeed, PaintTuning.ShotFloatTime, PaintArc.StepSeconds);
        }
        Shots.ProbeAim = Shots.LastAim = aim;
        Source.Fire(this, muzzle, dir, charge);
        Shots.ProbeAim = null;
        if (charge > 0f) Play(PaintSounds.Release, -3f * (1f - PaintCharge.Power(charge)));
        else Play(PaintSounds.Shot, -5f);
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

    // ---- what the server decides in a match -----------------------------------------------------------------

    /// <summary>The server splatted this player: it lies down for the countdown the vitals show, its burst of drops flies (the paint of it comes with the server's splats).</summary>
    public void NetDown()
    {
        if (!Vitals.Alive) return;
        Vitals.Down();
        Hud?.Hurt();
        OnSplat(paint: false);
    }

    /// <summary>The server brings this player back at <paramref name="at"/>, protected.</summary>
    public void NetUp(ArenaSpawn at) => Respawn(false, at);

    /// <summary>The server confirmed one of this player's shots hit: the marker and the sound, a round trip after the shot.</summary>
    public void NetHit(bool kill)
    {
        Hud?.Hit(kill);
        Play(kill ? PaintSounds.Splat : PaintSounds.Hit, kill ? -3f : -2f);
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
    private void OnSplat(bool paint = true)
    {
        var feet = PlayerLocal;
        var p = feet;
        var other = Team == PaintTeam.A ? PaintTeam.B : PaintTeam.A;
        if (Arena.Layout.Raycast(feet + Vector3.Up * 0.6f, feet + Vector3.Down * 1.5f, out var floor, out var n, out _)) p = floor + n * 0.02f;
        if (paint) Arena.Paint(Splat.At(p, PaintTuning.SplatBurstRadius, other, (ushort)(0x7700 + Vitals.Splats)));   // a match's burst is a splat of the server's log
        Shots.Debris(feet + Vector3.Up * 0.9f, other, 14);
        Play(PaintSounds.Splat, -1f);
        Play(PaintSounds.Whistle, -5f);
    }

    /// <summary>Back on spawn A's platform, standing, protected (the vitals say so).</summary>
    public void Respawn(bool initial = false, ArenaSpawn? at = null)
    {
        var s = at ?? Source.SpawnFor(Arena.Layout, _spawnIndex++);
        Player.PaintEnter(Arena.ToWorld(s.Position) + Vector3.Up * 0.05f, s.Yaw);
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
        Dummies?.Reset();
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
        if (!_headless && Source.Offline && !UiFocus.TextEntryActive)
        {
            if (Input.IsActionJustPressed(PlayerInput.PaintReset)) Reset();
            else if (Input.IsActionJustPressed(PlayerInput.PaintTimer)) ToggleTimer();
        }
        bool alive = Vitals.Alive;
        bool diving = Player.PaintDiving;
        bool inPaint = diving && Player.PaintInPaint;
        var vel = Player.PaintVelocity;
        float speed = vel.Length();
        _view.Show(new PaintLook(alive, diving, inPaint, Player.PaintClimbing, PlayerLocal, vel, Player.PaintWall, Player.PaintView.Pitch, Vitals.TankFraction, Charging, _charge, Vitals.Protected > 0f), dt);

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

        Hud?.Show(new PaintHudState(Vitals.Tank, Vitals.Health, Vitals.Protected, Vitals.SplatLeft, Source.Offline ? Percent(PaintTeam.A) : -1, Source.Offline ? Percent(PaintTeam.B) : -1,
            TimerOn, TimeLeft, Result, diving, Charging ? _charge : 0f));
    }

    public void Play(SfxBank bank, float db = 0f)
    {
        if (_headless || Source.Unseen) return;
        var (stream, pitch, jitter) = bank.Pick(Random.Shared);
        var p = _voices[_voice++ % _voices.Length];
        p.Stream = stream;
        p.PitchScale = pitch;
        p.VolumeDb = db + jitter;
        p.Play();
    }
}

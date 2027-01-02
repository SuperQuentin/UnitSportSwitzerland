using Godot;
using UnitSport.Audio;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>
/// Everything that makes movement feel physical without changing it: sound, camera shake,
/// speed lines, particles, rumble and a small HUD. Attached to the local player only.
///
/// <para>
/// Kept apart from <see cref="FootPlayer"/> on purpose. The controller decides where the body
/// goes; this only listens — to its events (landed, jumped, wall-jumped, slid, crashed) and to
/// its live state (speed, lean, what is being ridden) — and turns them into feedback. Nothing
/// here can move the player, so none of it can introduce a physics bug, and every effect can be
/// switched off in the settings without touching movement.
/// </para>
///
/// <para>
/// Intensity is always measured against what is ordinary for the current mount
/// (<see cref="Excitement"/>): 40 km/h is a gentle roll on a bike and a terrifying sprint on
/// foot, and a single absolute speed would leave one of them silent or the other screaming.
/// </para>
/// </summary>
public partial class PlayerFeel : Node3D
{
    private readonly FootPlayer _player;
    private TrueNorth.Near _north;

    /// <summary>True north's bearing in world axes at the player, degrees: the autopilot's heading reads from it (#1504).</summary>
    private float ApNorth() => _player.Origin is { } o ? Mathf.RadToDeg(_north.World(o.Frame, _player.GlobalPosition)) : 0f;

    // --- audio ---
    private AudioStreamPlayer _hiss = null!, _tyre = null!, _scrape = null!;
    private EngineSynth _rotor = null!, _engine = null!, _jet = null!, _turboprop = null!;
    private AudioStreamPlayer _squeal = null!;
    /// <summary>The shuttle's rockets, cruise drive and re-entry plasma (#1492).</summary>
    private AudioStreamPlayer _rockets = null!, _drive = null!, _plasma = null!;
    private double _beep;
    private int _puffs;
    private EngineSynth? _carEngine;
    private float _proximity;
    private readonly AudioStreamPlayer[] _voices = new AudioStreamPlayer[8];
    private int _nextVoice;
    private float _stepAccum;
    private float _tickAccum;
    private readonly Random _rng = new(7);

    // --- shake ---
    private float _trauma;
    private float _time;
    private readonly FastNoiseLite _noise = new() { Frequency = 1f, Seed = 3 };
    private float _rumbleTimer;

    // --- screen ---
    private static readonly StringName IntensityParam = "intensity", AspectParam = "aspect";
    private ShaderMaterial _lines = null!;
    private ColorRect _linesRect = null!;
    private CanvasLayer _screen = null!;
    private Label _speedLabel = null!, _popup = null!;
    private ProgressBar _boostBar = null!, _healthBar = null!, _rpmBar = null!, _airBar = null!;
    private float _rpmShown = -1f;
    private StyleBoxFlat _airFill = null!;
    private Ui.StaminaRing _staminaRing = null!;   // #1225
    private readonly Variometer _vario = new();
    private Label _driftLabel = null!;
    private StyleBoxFlat _rpmFill = null!;
    private Label _engineLabel = null!, _hint = null!;
    private float _hintPulse;
    private ColorRect _hurtFlash = null!;
    private bool _wasBoosting;
    private float _popupLife;

    // --- particles ---
    private GpuParticles3D _spray = null!, _dust = null!;
    private ParticleProcessMaterial _sprayMat = null!;
    private GpuParticles3D _smoke = null!;

    // --- drift score ---
    private const float DriftMinSlip = 0.26f, DriftMaxSlip = 1.4f, DriftMinSpeed = 8f;
    private const float DriftPointsPerRadMetre = 10f, DriftComboSeconds = 1.5f, DriftEndGrace = 0.6f;
    private bool _drifting;
    private float _driftScore, _driftTime, _driftGrace;

    private float _airTime;
    private bool _wasGrounded = true;

    private static readonly Color Snow = new(0.93f, 0.95f, 1.0f);
    private static readonly Color Dirt = new(0.60f, 0.54f, 0.45f);

    public PlayerFeel(FootPlayer player)
    {
        _player = player;
        Name = "Feel";
    }

    /// <summary>
    /// The body parked by the fly camera stops processing (#2036): its screen goes with it. Left as it was, the layer stayed
    /// up with a landing's "AIR 0.9 s" frozen on it over the whole flight, out to Saturn.
    /// </summary>
    /// <summary>Whether this player's feel layer (its HUD lines and popups) is on screen (#2036's check).</summary>
    internal bool ScreenShown => _screen != null && _screen.Visible && (_popup.Visible || _speedLabel.Visible);

    public override void _Notification(int what)
    {
        if (what != NotificationDisabled || _screen == null) return;
        _screen.Visible = false;
        _popupLife = 0;
        _popup.Visible = false;
        _airTime = 0;
    }

    public override void _Ready()
    {
        _hiss = Loop(SfxSynth.Hiss);
        _tyre = Loop(SfxSynth.Tyre);
        _scrape = Loop(SfxSynth.Scrape);
        _squeal = Loop(SfxSynth.Squeal);
        _rockets = Loop(ShuttleSounds.Rockets);
        _drive = Loop(ShuttleSounds.Drive);
        _plasma = Loop(ShuttleSounds.Plasma);
        _rotor = new EngineSynth(EngineProfile.Turboshaft, spatial: false, seed: 1);
        _engine = new EngineSynth(EngineProfile.PistonAero, spatial: false, seed: 2);
        _jet = new EngineSynth(EngineProfile.Turbofan, spatial: false, seed: 4);
        AddChild(_jet);
        _turboprop = new EngineSynth(EngineProfile.Turboprop, spatial: false, seed: 5);
        AddChild(_turboprop);
        AddChild(_rotor);
        AddChild(_engine);
        for (int i = 0; i < _voices.Length; i++)
        {
            _voices[i] = new AudioStreamPlayer { Name = $"Voice{i}", Bus = SfxBus.Player };
            AddChild(_voices[i]);
        }

        BuildScreen();
        _spray = Emitter("Spray", 90, 0.6f, 0.07f);
        _sprayMat = (ParticleProcessMaterial)_spray.ProcessMaterial;
        _dust = Emitter("Dust", 40, 0.8f, 0.10f);
        ((ParticleProcessMaterial)_dust.ProcessMaterial).Color = Dirt;
        // tyre smoke: big, slow white puffs that drift up from behind the rear wheels
        _smoke = Emitter("TyreSmoke", 70, 1.2f, 0.7f);
        _smoke.Position = new Vector3(0, 0.15f, 1.3f);
        var smokeMat = (ParticleProcessMaterial)_smoke.ProcessMaterial;
        smokeMat.Color = new Color(0.95f, 0.95f, 0.95f);
        smokeMat.EmissionSphereRadius = 0.7f;
        smokeMat.Gravity = new Vector3(0, 0.8f, 0);
        smokeMat.InitialVelocityMin = 0.3f;
        smokeMat.InitialVelocityMax = 1.2f;
        smokeMat.ScaleMax = 2.2f;

        _player.Landed += OnLanded;
        _player.Jumped += () => Play(SfxSynth.WhooshBank, 0.30f, 1.25f);
        _player.Walk.WallJumped += () =>
        {
            Play(SfxSynth.WhooshBank, 0.6f, 0.9f);
            Play(SfxSynth.StepsBank, 0.7f, 0.8f);   // the foot hitting the wall
            AddTrauma(0.18f);
        };
        _player.Walk.SlideStarted += () => Play(SfxSynth.WhooshBank, 0.45f, 0.7f);
        // in the water (#301): the plunge, each stroke, a breath after a long time under
        _player.Swim.Splashed += strength =>
        {
            Play(SfxSynth.SplashBank, 0.35f + 0.65f * strength, 1.15f - 0.3f * strength);
            AddTrauma(strength * 0.35f);
        };
        _player.Swim.Stroked += () => Play(SfxSynth.StrokeBank, 0.22f, 0.9f + (float)_rng.NextDouble() * 0.2f);
        _player.Swim.Gasped += () => Play(SfxSynth.GaspBank, 0.55f, 1f);
        _player.WindedStarted += () => Play(SfxSynth.PantBank, 0.55f, 1f);   // out of breath (#1225)
        _player.ClimbSlipped += () => Play(SfxSynth.GaspBank, 0.5f, 0.7f);   // empty on a face: a low grunt, the hands slide
        _player.ClimbStarted += () => Play(SfxSynth.StepsBank, 0.45f, 0.8f);   // hands on the rock
        _player.ClimbJumped += () => Play(SfxSynth.StepsBank, 0.55f, 0.65f);
        _player.Walk.Mantled += () =>
        {
            Play(SfxSynth.StepsBank, 0.6f, 0.75f);   // hands on the lip
            Play(SfxSynth.WhooshBank, 0.25f, 1.3f);
        };
        _player.Hurt += amount =>
        {
            AddTrauma(Mathf.Clamp(amount / 60f, 0.15f, 0.7f));
            _hurtFlash.Color = new Color(0.8f, 0f, 0f, Mathf.Clamp(amount / 80f, 0.15f, 0.45f));
        };
        _player.Shaken += strength => AddTrauma(strength * strength);
        _player.EngineToggled += on =>
        {
            // the starter's clunk; the spool-up or wind-down that follows is the rest of it
            Play(SfxSynth.ImpactBank, 0.35f, on ? 1.6f : 1.1f);
            Popup(on ? "ENGINE ON" : "ENGINE OFF", on);
        };
        _player.Announced += (text, good) =>
        {
            Popup(text, good);
            if (good)
            {
                PlayChime();
                PlayerInput.Rumble(0.5f, 0.2f, 0.12f);
            }
        };
        _player.Impacted += lost =>
        {
            if (_drifting && lost > 2f)
            {
                _drifting = false;
                Popup("CRASHED", false);
            }
            Play(SfxSynth.ImpactBank, Mathf.Clamp(lost * 0.12f, 0.25f, 1f), 1f);
            AddTrauma(Mathf.Clamp(lost * 0.12f, 0.15f, 0.8f));
            // the same knock through a steering wheel's rim (nothing unless one is driving this)
            SteeringWheel.Knock(Mathf.Clamp(lost / 15f, 0.25f, 1f));
        };
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        bool viewing = _player.IsViewing;
        _screen.Visible = viewing;
        // a steering wheel's forces (#68): what this vehicle's steering feels, while it is on screen
        if (viewing && _player.Vehicle is { WheelLock: > 0f } wheeled)
        {
            var feel = wheeled.Feel;
            // the engine's shake, from the rpm: the player, not the vehicle model, knows it is running
            if (wheeled is IEngined engined && _player.EngineOn)
            {
                var (shake, hz) = WheelFeel.EngineFrom(engined.Rpm, engined.Rpm01);
                feel = feel with { Engine = shake, EngineHz = hz };
            }
            SteeringWheel.Drive(feel, wheeled.WheelLock);
        }
        if (!viewing)
        {
            // someone else's camera is on screen (the fly camera): nothing of this belongs there
            SetLoop(_hiss, 0, 1); SetLoop(_tyre, 0, 1); SetLoop(_scrape, 0, 1); SetLoop(_squeal, 0, 1);
            SetLoop(_rockets, 0, 1); SetLoop(_drive, 0, 1); SetLoop(_plasma, 0, 1);
            _rotor.Set(0, 0, 0, 0); _engine.Set(0, 0, 0, 0); _jet.Set(0, 0, 0, 0); _turboprop.Set(0, 0, 0, 0); _carEngine?.Set(0, 0, 0, 0);
            _spray.Emitting = _dust.Emitting = _smoke.Emitting = false;
            return;
        }

        var ride = _player.Ride;
        bool grounded = _player.IsOnFloor();
        float speed = _player.GroundSpeed;
        // creative flight (#1002) is getting about, not a rush: no speed lines, no shake
        float excite = _player.CreativeFlying ? 0f
            : _player.Vehicle is Flyer flyer
            ? Mathf.Clamp((speed - flyer.Thrill.Calm) / (flyer.Thrill.Fast - flyer.Thrill.Calm), 0f, 1.5f)
            // a coaster's seat (#2585): calm over the crests, fast at the bottom of the drops
            : _player.Coaster is { } coaster ? Mathf.Clamp((coaster.Velocity(_player.CoasterSeat).Length() - 12f) / 18f, 0f, 1.5f)
            : Excitement(ride, speed);

        UpdateAir(dt, grounded);
        UpdateAudio(dt, ride, grounded, speed);
        UpdateDrift(dt, grounded, speed);
        UpdateParticles(ride, grounded, speed);
        UpdateShake(dt, ride, grounded, excite);
        UpdateHud(dt, ride, speed);

        // boosting always shows them: the meter was earned, and spending it should look like it
        float lines = Mathf.Clamp((excite - 0.35f) / 0.65f, 0f, 1f);
        if (_player.Boosting) lines = Mathf.Max(lines, 0.75f);
        // an airliner cruising at 250 km/h is calm, not a rush
        if (_player.Vehicle is Airliner) lines = 0f;
        _lines.SetShaderParameter(IntensityParam, GameSettings.Current.SpeedLines ? lines : 0f);

        if (_player.Boosting && !_wasBoosting)
        {
            Play(SfxSynth.WhooshBank, 0.6f, 0.8f);
            AddTrauma(0.2f);
        }
        _wasBoosting = _player.Boosting;
        var size = GetViewport().GetVisibleRect().Size;
        _lines.SetShaderParameter(AspectParam, size.X / Mathf.Max(1f, size.Y));
    }

    /// <summary>0 at a mount's everyday pace, 1 where it starts to feel fast, beyond that above.</summary>
    private static float Excitement(RideKind ride, float speed)
    {
        var (calm, fast) = ride switch
        {
            _ when BicycleCatalog.IsBicycle(ride) => (9f, 18f),    // 32 → 65 km/h
            RideKind.Skis or RideKind.Snowboard => (9f, 22f),        // 32 → 80 km/h
            _ when CarCatalog.IsCar(ride) => (15f, 40f),   // 54 → 144 km/h
            _ when MotorbikeCatalog.IsMotorbike(ride) => (15f, 45f),   // 54 → 162 km/h
            _ when Boat.IsBoat(ride) => (9f, 20f),   // 32 → 72 km/h: fast on the water
            _ => (4.8f, 9f),                   // above a run: only slides and launches get here
        };
        return Mathf.Clamp((speed - calm) / (fast - calm), 0f, 1.5f);
    }

    // ------------------------------------------------------------------------------------
    // audio
    // ------------------------------------------------------------------------------------

    private void UpdateAudio(float dt, RideKind ride, bool grounded, float speed)
    {
        var flight = _player.Flight;
        // helicopter: spool is the rotor speed; climbing loads the blades (blade slap)
        bool heli = ride == RideKind.Helicopter;
        _rotor.Set(flight.Spool, flight.Spool, Mathf.Clamp(0.35f + flight.Velocity.Y / 8f, 0f, 1f),
            heli ? 0.3f + 0.6f * flight.Spool : 0f);
        // plane: Control is the throttle lever, spool the rpm it has wound up to
        bool plane = ride == RideKind.Plane;
        _engine.Set(Mathf.Clamp((flight.Spool - 0.15f) / 0.85f, 0f, 1f), flight.Control, flight.Control,
            plane && flight.Spool > 0.02f ? 0.35f + 0.45f * flight.Spool : 0f);
        // an airliner's fans (#414): heard from the cockpit, far quieter than from outside
        // the freighter's turboprops (#420) the same way, from their own voice
        var airliner = _player.Vehicle as Airliner;
        bool props = airliner?.Sound.IsTurboprop == true;
        float cabin = airliner != null && flight.Spool > 0.02f ? 0.18f + 0.32f * flight.Spool : 0f;
        float thrust = Mathf.Clamp((flight.Spool - 0.3f) / 0.7f, 0f, 1f);
        // the shuttle (#1492): no fans, its rockets, its drive and re-entry's roar instead
        bool rocket = airliner?.Spec.Rocket == true;
        _jet.Set(flight.Spool, flight.Control, thrust, props || rocket ? 0f : cabin);
        _turboprop.Set(flight.Spool, flight.Control, thrust, props ? cabin : 0f);
        ShuttleAudio(rocket ? airliner : null);

        // Proximity: a wingsuit fast and low is the whole point of one. Time spent under 20 m at
        // speed pays out as a named popup once the pilot climbs out of it (or lands).
        if (ride == RideKind.Wingsuit && _player.Clearance < 20f && speed > 30f) _proximity += dt;
        else if (_proximity > 0)
        {
            if (_proximity > 1f) _player.Announce($"PROXIMITY  {_proximity:0.0} s", true);
            _proximity = 0;
        }

        var motion = _player.Motion;
        var input = _player.LastRideInput;

        // tyres: roar with speed, only while they touch something
        bool bike = BicycleCatalog.IsBicycle(ride);
        var car = _player.Vehicle as Car;
        bool motor = _player.Vehicle is IEngined;
        SetLoop(_tyre, bike && grounded ? Mathf.Clamp(speed / 14f, 0f, 1f) * 0.55f
            : motor && grounded ? Mathf.Clamp(speed / 30f, 0f, 1f) * 0.5f : 0f,
            0.55f + speed / (motor ? 40f : 22f));
        UpdateCarAudio(car, grounded, speed);

        // freewheel: the pawls tick when the wheel turns and the legs do not
        if (bike && grounded && speed > 1.5f && input.Throttle < 0.05f)
        {
            _tickAccum += Mathf.Min(speed * 5f, 55f) * dt;
            if (_tickAccum >= 1f)
            {
                _tickAccum -= Mathf.Floor(_tickAccum);
                Play(SfxSynth.TickBank, 0.18f, 0.9f + (float)_rng.NextDouble() * 0.2f);
            }
        }

        // skis: a glide hiss with speed, and the edge biting as the carve deepens
        bool skis = SnowRide.Is(ride);
        float edge = Mathf.Abs(motion.Bank);
        float hiss = skis && grounded
            ? Mathf.Clamp(speed / 20f, 0f, 1f) * 0.3f + edge * Mathf.Clamp(speed / 10f, 0f, 1f) * 0.7f
            : 0f;
        // powder is darker, ice brighter and harsher: the one baked hiss is coloured by pitch and level
        float tone = 1f, hissGain = 1f;
        if (skis && grounded)
        {
            var (lowPass, _, gain) = Surfaces.SkiHiss(SurfaceUnderfoot());
            tone = Mathf.Pow(lowPass / 4000f, 0.35f);
            hissGain = gain;
        }
        SetLoop(_hiss, Mathf.Min(hiss * hissGain, 1f), (0.8f + edge * 0.35f + speed / 60f) * tone);

        // scrape: a slide on foot, or a bike braking hard
        float scrape = 0f, scrapePitch = 1f;
        if (ride == RideKind.OnFoot && _player.IsSliding && grounded)
        {
            scrape = Mathf.Clamp(speed / 8f, 0.2f, 1f) * 0.8f;
            scrapePitch = 0.8f + speed / 20f;
        }
        else if (bike && grounded && input.Brake > 0.4f && speed > 3f)
        {
            scrape = input.Brake * Mathf.Clamp(speed / 12f, 0f, 1f) * 0.5f;
            scrapePitch = 1.4f;
        }
        SetLoop(_scrape, scrape, scrapePitch);

        // footsteps, at the same cadence the drawn gait uses
        if (ride == RideKind.OnFoot && grounded && !_player.IsSliding && speed > 0.4f)
        {
            _stepAccum += Avatar.HumanMeshBuilder.Cadence(speed) * dt;
            if (_stepAccum >= 1f)
            {
                _stepAccum -= 1f;
                float run = Mathf.Clamp(speed / _player.RunSpeed, 0f, 1f);
                // wading (#380): a slosh a stride instead of the ground's step, louder deeper; both
                // under the world, never on top of it: a step is there, not a drum (#375)
                if (_player.Swim.WadeDepth > 0.06f)
                    Play(SfxSynth.WadeBank, (0.13f + 0.2f * run) * Wading.StrideVolume(_player.Swim.WadeDepth) + 0.05f,
                        1.05f - 0.15f * Mathf.Clamp(_player.Swim.WadeDepth, 0f, 1f) + (float)_rng.NextDouble() * 0.1f);
                else
                    Play(Surfaces.Steps(SurfaceUnderfoot()), 0.14f + 0.3f * run,
                        0.9f + (float)_rng.NextDouble() * 0.2f);
            }
        }
        else _stepAccum = 0.6f;   // the first step after stopping lands promptly
    }

    /// <summary>The car's engine from its rpm and pedal, and the squeal from how hard the tyres slide.</summary>
    private void UpdateCarAudio(Car? car, bool grounded, float speed)
    {
        // the engine: any car or motorbike, from its rpm and throttle
        if (_player.Vehicle is IEngined engine)
        {
            if (_carEngine == null || _carEngine.Profile != engine.Sound)
            {
                _carEngine?.QueueFree();
                _carEngine = new EngineSynth(engine.Sound, spatial: false, seed: 3);
                AddChild(_carEngine);
            }
            _carEngine.Set(engine.Rpm01, engine.Throttle, Mathf.Clamp(engine.Throttle * 0.8f + 0.2f * engine.Rpm01, 0f, 1f),
                // half what it was: at 0.75 a car at redline drowned every other sound in the game
                !_player.EngineOn ? 0f
                // a hybrid on its motor alone is silent (#760)
                : engine is Car { EngineAsleep: true } ? 0f
                // a steam engine at STOP is silent (#303)
                : engine is Steamer ? (engine.Rpm01 > 0.02f ? 0.18f + 0.25f * engine.Rpm01 : 0f)
                : 0.15f + 0.22f * engine.Rpm01);
        }
        else _carEngine?.Set(0, 0, 0, 0);

        if (_player.Vehicle is Truck truck)
        {
            float heavySlide = grounded ? Mathf.SmoothStep(0.15f, 0.9f, truck.TyreSlide) : 0f;
            SetLoop(_squeal, heavySlide * Mathf.Clamp(speed / 8f, 0f, 1f) * 0.3f, 0.6f + 0.25f * truck.TyreSlide);
            // the reversing alarm every truck and bus here has, a beep a second
            if (truck.Reversing && _player.EngineOn)
            {
                _beep -= GetProcessDeltaTime();
                if (_beep <= 0) { Play(SfxSynth.Chime, 0.22f, 2.6f); _beep = 0.9; }
            }
            else _beep = 0;
            // the air: a hiss when the parking brake goes on or off
            if (truck.Box.AirPuffs != _puffs) { _puffs = truck.Box.AirPuffs; Play(SfxSynth.Hiss, 0.35f, 1.7f); }
            return;
        }
        if (car == null)
        {
            SetLoop(_squeal, 0, 1);
            return;
        }

        // a squeal is a note, not a hiss: it appears past a threshold and climbs with the slide
        float slide = grounded ? Mathf.SmoothStep(0.15f, 0.9f, car.TyreSlide) : 0f;
        SetLoop(_squeal, slide * Mathf.Clamp(speed / 10f, 0f, 1f) * 0.35f, 0.8f + 0.3f * car.TyreSlide + speed / 90f);
    }

    /// <summary>
    /// Drift score: hold a slip angle above 0.26 rad at speed and points pile up as angle x speed x
    /// time, with the multiplier climbing every 1.5 s. It ends after 0.6 s under the threshold (the
    /// score is banked through the ordinary announce path) or instantly on a crash (see Impacted).
    /// </summary>
    private void UpdateDrift(float dt, bool grounded, float speed)
    {
        if (_player.Vehicle is not Car)
        {
            _drifting = false;
            _driftLabel.Visible = false;
            return;
        }
        float slip = Mathf.Abs(MathX.WrapAngle(_player.Motion.Slip));
        bool valid = grounded && speed > DriftMinSpeed && slip > DriftMinSlip && slip < DriftMaxSlip;
        if (valid)
        {
            if (!_drifting) { _drifting = true; _driftScore = 0; _driftTime = 0; }
            _driftGrace = 0;
            _driftTime += dt;
            _driftScore += slip * speed * dt * DriftPointsPerRadMetre * DriftMultiplier;
        }
        else if (_drifting)
        {
            _driftGrace += dt;
            if (_driftGrace > DriftEndGrace)
            {
                _drifting = false;
                if (_driftScore >= 100f) _player.Announce($"NICE DRIFT  {_driftScore.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}", true);
            }
        }
        _driftLabel.Visible = _drifting;
        if (_drifting)
            _driftLabel.Text = $"DRIFT  {_driftScore.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}" + (DriftMultiplier > 1 ? $"   x{DriftMultiplier}" : "");
    }

    private int DriftMultiplier => 1 + (int)(_driftTime / DriftComboSeconds);

    private AudioStreamPlayer Loop(AudioStream stream)
    {
        var p = new AudioStreamPlayer { Stream = stream, VolumeDb = -80f, Autoplay = true, Bus = SfxBus.Player };
        AddChild(p);
        return p;
    }

    /// <summary>The shuttle's loops from its flight, quieter from the flight deck than outside; all silent in anything else.</summary>
    private void ShuttleAudio(Airliner? shuttle)
    {
        if (shuttle == null) { SetLoop(_rockets, 0, 1); SetLoop(_drive, 0, 1); SetLoop(_plasma, 0, 1); return; }
        var s = shuttle.State;
        float inside = _player.InCockpit ? 0.45f : 1f;
        SetLoop(_rockets, s.Spool * 0.9f * inside, 0.8f + 0.25f * s.Spool);
        SetLoop(_drive, shuttle.DriveOn ? (0.35f + 0.2f * s.Lever) * inside : 0f, 0.8f + 0.6f * s.Lever);
        SetLoop(_plasma, shuttle.Heat * 0.8f * inside, 0.7f + 0.5f * shuttle.Heat);
    }

    /// <summary>Eases a loop toward a linear volume and a pitch, so nothing jumps between frames.</summary>
    private static void SetLoop(AudioStreamPlayer p, float volume, float pitch)
    {
        float target = volume;   // the slider is on the Sfx bus
        float now = Mathf.DbToLinear(p.VolumeDb);
        float eased = Mathf.Lerp(now, target, 0.12f);
        p.VolumeDb = eased < 0.001f ? -80f : Mathf.LinearToDb(eased);
        p.PitchScale = Mathf.Lerp(p.PitchScale, Mathf.Clamp(pitch, 0.3f, 3f), 0.12f);
        if (!p.Playing) p.Play();
    }

    // a major-pentatonic climb: a streak of clean tricks plays a rising phrase, not one ding
    private static readonly float[] ChimeSteps = [1f, 9f / 8f, 5f / 4f, 3f / 2f, 5f / 3f, 2f];
    private int _chimeStep;
    private double _lastChime = -10;

    private void PlayChime()
    {
        double now = Time.GetTicksMsec() / 1000.0;
        _chimeStep = now - _lastChime < 4.0 ? Math.Min(_chimeStep + 1, ChimeSteps.Length - 1) : 0;
        _lastChime = now;
        Play(SfxSynth.ChimeBank, 0.45f, ChimeSteps[_chimeStep]);
    }

    /// <summary>The variometer (#1225): a beep that rises with the climb on a glider, a low tone in strong sink.</summary>
    private void UpdateVario(float dt, RideKind ride)
    {
        if (!GameSettings.Current.Variometer || !Variometer.Carries(ride)) { _vario.Reset(); return; }
        int v = _vario.Tick(dt, _player.Velocity.Y);
        if (v < 0) return;
        Play(SfxSynth.VarioBank.Variants[v], v == SfxSynth.VarioSink ? 0.3f : 0.22f, 1f);
    }

    private Surface SurfaceUnderfoot() => _player.Terrain is { } chunks
        ? Surfaces.At(chunks, _player.GlobalPosition, _player.Indoors)
        : Surface.Grass;

    /// <summary>Plays the next variant of a bank, with its per-play pitch and volume jitter on top.</summary>
    private void Play(SfxBank bank, float volume, float pitch)
    {
        var (stream, jitterPitch, jitterDb) = bank.Pick(_rng);
        Play(stream, volume * Mathf.DbToLinear(jitterDb), pitch * jitterPitch);
    }

    private void Play(AudioStream stream, float volume, float pitch)
    {
        float v = volume;   // the slider is on the Sfx bus
        if (v < 0.005f) return;
        var voice = _voices[_nextVoice];
        _nextVoice = (_nextVoice + 1) % _voices.Length;
        voice.Stream = stream;
        voice.VolumeDb = Mathf.LinearToDb(v);
        voice.PitchScale = pitch;
        voice.Play();
    }

    // ------------------------------------------------------------------------------------
    // landing, air time
    // ------------------------------------------------------------------------------------

    private void OnLanded(float fall)
    {
        float hard = Mathf.Clamp((fall - 2f) / 9f, 0f, 1f);
        Play(Surfaces.Landing(SurfaceUnderfoot()), 0.2f + 0.6f * hard, 1.15f - 0.35f * hard);
        SteeringWheel.Knock(hard * 0.7f);
        AddTrauma(hard * 0.65f);

        // the FOV dips and springs back: FootPlayer eases its FOV every frame, so a nudge here
        // is undone on its own
        if (_player.Camera is { } cam) cam.Fov -= 6f * hard;

        if (fall > 4f) Puff(SnowRide.Is(_player.Ride) ? Snow : Dirt, (int)(10 + 30 * hard));
    }

    private void UpdateAir(float dt, bool grounded)
    {
        // on foot only: time spent flying a plane is not a jump
        // and neither is being thrown through a windscreen (#214)
        // nor is swimming (#301)
        if (_player.Ride != RideKind.OnFoot || _player.Ragdolled || _player.IsSwimming || _player.IsClimbing || _player.CoasterSeat != 0) _airTime = 0;
        else if (!grounded) _airTime += dt;
        else if (!_wasGrounded)
        {
            // a real jump, not a kerb: the number is the reward for going big
            if (_airTime > 0.7f && _player.Ride == RideKind.OnFoot) Popup($"AIR  {_airTime:0.0} s", true);
            _airTime = 0;
        }
        _wasGrounded = grounded;
    }

    // ------------------------------------------------------------------------------------
    // shake and rumble
    // ------------------------------------------------------------------------------------

    private void AddTrauma(float amount) => _trauma = Mathf.Min(1f, _trauma + amount);

    private void UpdateShake(float dt, RideKind ride, bool grounded, float excite)
    {
        _time += dt;
        _trauma = Mathf.Max(0f, _trauma - 1.3f * dt);

        // Speed hums through the frame while the wheels or skis are on the ground: a floor under
        // the trauma rather than trauma itself, so it never accumulates into a jolt.
        float hum = ride != RideKind.OnFoot && (grounded || _player.IsFlying)
            ? Mathf.Min(excite, 1f) * (_player.IsFlying ? 0.16f : 0.22f) : 0f;
        float shake = Mathf.Max(_trauma, hum);
        // squared: small amounts are barely there, big hits are big — the standard trauma curve
        float amp = shake * shake * GameSettings.Current.ScreenShake;

        if (_player.Camera is { } cam)
        {
            float f = 22f;
            cam.HOffset = _noise.GetNoise2D(_time * f, 0f) * 0.22f * amp;
            cam.VOffset = _noise.GetNoise2D(0f, _time * f) * 0.22f * amp;
            // drunk (#1271): a slow sway on top, off with the comfort setting and in VR
            if (_player.Drunk is { } drunk)
            {
                var sway = drunk.Sway(dt);
                cam.HOffset += sway.X;
                cam.VOffset += sway.Y;
            }
        }

        // the pad buzzes with the road, lightly, in short overlapping pulses
        _rumbleTimer -= dt;
        if (hum > 0.05f && _rumbleTimer <= 0f)
        {
            _rumbleTimer = 0.1f;
            PlayerInput.Rumble(hum * 0.8f, 0f, 0.12f);
        }
    }

    // ------------------------------------------------------------------------------------
    // particles
    // ------------------------------------------------------------------------------------

    private void UpdateParticles(RideKind ride, bool grounded, float speed)
    {
        var motion = _player.Motion;
        var input = _player.LastRideInput;

        // snow thrown off the edges: a little from any glide, a sheet from a hard carve,
        // sprayed to the outside of the turn and back
        float edge = Mathf.Abs(motion.Bank);
        bool spray = SnowRide.Is(ride) && grounded && speed > 3f;
        _spray.Emitting = spray;
        if (spray)
        {
            _spray.AmountRatio = Mathf.Clamp(0.15f + edge * speed / 12f, 0f, 1f);
            float outward = -Mathf.Sign(motion.Bank);   // bank>0 turns left: snow goes right
            // Mostly sideways and up: thrown straight back, the specks fly into the chase camera
            // and the one crossing the lens fills a tenth of the screen.
            _sprayMat.Direction = new Vector3(outward * (0.5f + edge), 0.8f, 0.35f).Normalized();
            _sprayMat.InitialVelocityMin = 1f + speed * 0.12f;
            _sprayMat.InitialVelocityMax = 2f + speed * 0.25f;
            _sprayMat.Color = Snow;
        }

        // white smoke off the rear tyres once they are properly sliding
        float tyreSlide = _player.Vehicle is Car car ? car.TyreSlide : 0f;
        _smoke.Emitting = grounded && tyreSlide > 0.35f;
        if (_smoke.Emitting) _smoke.AmountRatio = Mathf.Clamp((tyreSlide - 0.3f) / 0.7f, 0.15f, 1f);

        // dust behind a slide, or a skidding back wheel
        bool slide = ride == RideKind.OnFoot && _player.IsSliding && grounded;
        // the rear tyre locked under the braking (#1124); Game's arcade brakes skid on any hard pull
        bool skid = grounded && (_player.Vehicle is Bicycle { RearLocked: true }
            || BicycleCatalog.IsBicycle(ride) && Rideable.Arcade && input.Brake > 0.5f && speed > 4f);
        _dust.Emitting = slide || skid;
        if (slide || skid) _dust.AmountRatio = Mathf.Clamp(speed / 10f, 0.2f, 1f);
    }

    /// <summary>A continuous emitter at the feet, trailing behind (+Z is behind a node).</summary>
    private GpuParticles3D Emitter(string name, int amount, float life, float size)
    {
        var mat = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.25f,
            Direction = new Vector3(0, 0.6f, 1f),
            Spread = 25f,
            InitialVelocityMin = 1f,
            InitialVelocityMax = 2.5f,
            Gravity = new Vector3(0, -7f, 0),
            DampingMin = 1f,
            DampingMax = 2f,
            ScaleMin = 0.6f,
            ScaleMax = 1.4f,
            Color = Snow,
            ColorRamp = FadeRamp(),
        };
        var p = new GpuParticles3D
        {
            Name = name,
            Amount = amount,
            Lifetime = life,
            Emitting = false,
            ProcessMaterial = mat,
            DrawPass1 = Speck(size),
            Position = new Vector3(0, 0.1f, 0.5f),
            // particles are left where they were thrown, not dragged along with the player
            LocalCoords = false,
            VisibilityAabb = new Aabb(new Vector3(-8, -4, -8), new Vector3(16, 8, 16)),
        };
        AddChild(p);
        return p;
    }

    /// <summary>A one-shot burst left at the landing spot, freed once it has settled.</summary>
    private void Puff(Color color, int amount)
    {
        var mat = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Ring,
            EmissionRingAxis = Vector3.Up,
            EmissionRingRadius = 0.5f,
            EmissionRingInnerRadius = 0.2f,
            EmissionRingHeight = 0.05f,
            Direction = Vector3.Up,
            Spread = 70f,
            InitialVelocityMin = 1.5f,
            InitialVelocityMax = 3.5f,
            Gravity = new Vector3(0, -5f, 0),
            DampingMin = 2f,
            DampingMax = 3f,
            ScaleMin = 0.8f,
            ScaleMax = 1.6f,
            Color = color,
            ColorRamp = FadeRamp(),
        };
        var puff = new GpuParticles3D
        {
            Amount = amount,
            Lifetime = 0.8f,
            OneShot = true,
            Explosiveness = 0.95f,
            ProcessMaterial = mat,
            DrawPass1 = Speck(0.16f),
            TopLevel = true,
        };
        AddChild(puff);
        puff.GlobalPosition = _player.GlobalPosition + Vector3.Up * 0.1f;
        puff.Emitting = true;
        GetTree().CreateTimer(1.5).Timeout += puff.QueueFree;
    }

    /// <summary>A flat, unlit billboard speck: dither-world particles, not soft smoke.</summary>
    private static QuadMesh Speck(float size) => new()
    {
        Size = new Vector2(size, size),
        Material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        },
    };

    private static GradientTexture1D FadeRamp()
    {
        var g = new Gradient();
        g.SetColor(0, new Color(1, 1, 1, 0.9f));
        g.SetColor(1, new Color(1, 1, 1, 0f));
        return new GradientTexture1D { Gradient = g };
    }

    // ------------------------------------------------------------------------------------
    // screen: speed lines and HUD
    // ------------------------------------------------------------------------------------

    private void BuildScreen()
    {
        // one layer for both: under the lens (5) is pointless — the lens is replay-only — and
        // under the HUDs (10) that menus and chat draw on
        _screen = new CanvasLayer { Name = "FeelScreen", Layer = 4 };
        AddChild(_screen);

        _lines = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/speed_lines.gdshader") };
        _linesRect = new ColorRect { Material = _lines, MouseFilter = Control.MouseFilterEnum.Ignore };
        _linesRect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _screen.AddChild(_linesRect);

        _speedLabel = HudLabel(30);
        _speedLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _speedLabel.GrowHorizontal = Control.GrowDirection.Both;
        _speedLabel.GrowVertical = Control.GrowDirection.Begin;
        _speedLabel.OffsetBottom = -22;
        _screen.AddChild(_speedLabel);

        _boostBar = new ProgressBar
        {
            MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false,
            CustomMinimumSize = new Vector2(180, 8),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _boostBar.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _boostBar.OffsetLeft = -90; _boostBar.OffsetRight = 90;
        _boostBar.OffsetTop = -14; _boostBar.OffsetBottom = -6;
        var fill = new StyleBoxFlat { BgColor = new Color(0.25f, 0.8f, 1f) };
        var back = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.5f) };
        _boostBar.AddThemeStyleboxOverride("fill", fill);
        _boostBar.AddThemeStyleboxOverride("background", back);
        _screen.AddChild(_boostBar);

        _rpmBar = new ProgressBar
        {
            MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false,
            CustomMinimumSize = new Vector2(220, 8),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        _rpmBar.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _rpmBar.OffsetLeft = -110; _rpmBar.OffsetRight = 110;
        _rpmBar.OffsetTop = -14; _rpmBar.OffsetBottom = -6;
        _rpmFill = new StyleBoxFlat { BgColor = new Color(1f, 0.85f, 0.25f) };
        _rpmBar.AddThemeStyleboxOverride("fill", _rpmFill);
        _rpmBar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.5f) });
        _screen.AddChild(_rpmBar);

        _driftLabel = HudLabel(30);
        _driftLabel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _driftLabel.GrowHorizontal = Control.GrowDirection.Both;
        _driftLabel.OffsetTop = 150;
        _driftLabel.AddThemeColorOverride("font_color", new Color(0.55f, 0.9f, 1f));
        _driftLabel.Visible = false;
        _screen.AddChild(_driftLabel);

        _healthBar = new ProgressBar
        {
            MinValue = 0, MaxValue = FootPlayer.MaxHealth, ShowPercentage = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _healthBar.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _healthBar.OffsetLeft = 18; _healthBar.OffsetRight = 218;
        _healthBar.OffsetTop = -30; _healthBar.OffsetBottom = -20;
        _healthBar.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = new Color(0.9f, 0.2f, 0.2f) });
        _healthBar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.5f) });
        _screen.AddChild(_healthBar);

        // the air reserve (#301), just above health: only while it is not full
        _airBar = new ProgressBar
        {
            MinValue = 0, MaxValue = PlayerSwim.AirMax, Step = 0.01, ShowPercentage = false,
            MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false,
        };
        _airBar.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _airBar.OffsetLeft = 18; _airBar.OffsetRight = 218;
        _airBar.OffsetTop = -44; _airBar.OffsetBottom = -34;
        _airFill = new StyleBoxFlat { BgColor = new Color(0.35f, 0.75f, 1f) };
        _airBar.AddThemeStyleboxOverride("fill", _airFill);
        _airBar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.5f) });
        _screen.AddChild(_airBar);

        // the stamina ring (#1225): beside the shoulder, only while the meter is not full
        _staminaRing = new Ui.StaminaRing(_player);
        _screen.AddChild(_staminaRing);
        Ui.StaminaRing.RunShotIfAsked(_player, _staminaRing);

        _engineLabel = HudLabel(16);
        _engineLabel.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        _engineLabel.GrowHorizontal = Control.GrowDirection.Begin;
        _engineLabel.GrowVertical = Control.GrowDirection.Begin;
        _engineLabel.OffsetRight = -18; _engineLabel.OffsetBottom = -16;
        if (Core.Platform.IsTouch)
        {
            // the pedals take the bottom right on a phone (#1043), the cards the top left: top centre
            _engineLabel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
            _engineLabel.GrowHorizontal = Control.GrowDirection.Both;
            _engineLabel.GrowVertical = Control.GrowDirection.End;
            _engineLabel.HorizontalAlignment = HorizontalAlignment.Center;
            // a little left of centre: between the ride card (top left) and the top bar's Get out on a 20:9 phone
            _engineLabel.OffsetLeft = -60; _engineLabel.OffsetRight = -60; _engineLabel.OffsetTop = 16;
        }
        _screen.AddChild(_engineLabel);

        // What the next button does, while it matters: the base jump chain has no menu, so a
        // player who does not already know that Jump opens the suit mid-fall would never find it.
        _hint = HudLabel(22);
        _hint.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _hint.GrowHorizontal = Control.GrowDirection.Both;
        _hint.GrowVertical = Control.GrowDirection.Begin;
        _hint.OffsetBottom = -70;
        _hint.Visible = false;
        _screen.AddChild(_hint);

        _hurtFlash = new ColorRect { Color = new Color(0.8f, 0, 0, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        _hurtFlash.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _screen.AddChild(_hurtFlash);

        _popup = HudLabel(34);
        _popup.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _popup.GrowHorizontal = Control.GrowDirection.Both;
        _popup.OffsetTop = 90;
        _popup.AddThemeColorOverride("font_color", new Color(1f, 0.82f, 0.25f));
        _popup.Visible = false;
        _screen.AddChild(_popup);
    }

    private static Label HudLabel(int size)
    {
        var label = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeConstantOverride("outline_size", 6);
        label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        return label;
    }

    private readonly System.Text.StringBuilder _wear = new(), _speedText = new(), _engineText = new();
    private string _speedShown = "", _engineShown = "";

    /// <summary>Pushes <paramref name="sb"/> to the label only when it differs from what it shows.</summary>
    private static void SetText(Label label, System.Text.StringBuilder sb, ref string shown)
    {
        if (sb.Equals(shown.AsSpan())) return;
        shown = sb.ToString();
        label.Text = shown;
    }

    /// <summary>
    /// An airliner's HUD line (#414) until the cockpit's screens show it (#421): speed in knots, altitude
    /// and vertical speed in feet, the levers' N1, the flaps, the gear, the brakes.
    /// </summary>
    /// <summary>
    /// A saucer in Space (#1430 H5): its speed in space, its height, and the orbit's lowest and highest
    /// points over the ground under it (the periapsis under the ground: it is falling back).
    /// </summary>
    private static void AppendOrbit(System.Text.StringBuilder sb, OrbitState orbit, CelestialBody? body = null)
    {
        var earth = body ?? CelestialBody.Earth;
        double h = earth.Shape.ToGeodetic(orbit.R.AsEcef).H;
        double ground = orbit.R.Length - h;
        var (peri, apo, _) = Orbit.Apsides(earth, orbit);
        // another body's name in front of the line (#1851): ORBIT Moon 1.63 km/s ...
        string name = earth.Id == BodyId.Earth ? "" : earth.Name + " ";
        sb.Append(System.FormattableString.Invariant($"ORBIT {name}{orbit.V.Length / 1000:0.00} km/s    {h / 1000:0.0} km    Pe {(peri - ground) / 1000:0} km"));
        sb.Append(double.IsFinite(apo) ? System.FormattableString.Invariant($"    Ap {(apo - ground) / 1000:0} km") : "    ESCAPE");
    }

    private void AppendAirliner(System.Text.StringBuilder sb, Airliner a)
    {
        var s = a.State;
        const float Knot = 0.514444f, Foot = 0.3048f;
        float altitude = _player.Origin is { } o ? (float)o.ToGlobal(_player.GlobalPosition).Alt : _player.GlobalPosition.Y;
        // the shuttle in Space (#1492): its orbit or its drive instead of the airspeed
        if (a.InSpace)
        {
            if (a.DriveOn)
                sb.Append(System.FormattableString.Invariant($"DRIVE {s.Velocity.Length() / 1000f:0.00} km/s    {altitude / 1000f:0.0} km    LEVER {s.Lever * 100f:0}%"));
            else if (a.Space?.Orbit is { } orbit)
                AppendOrbit(sb, orbit, a.Space.Body);
        }
        else if (a.Lander)
        {
            // the belly jets over an airless body (#1851): the radar height, the way down and the slide, the jets' lever
            float across = Mathf.Sqrt(Mathf.Max(0f, s.Velocity.LengthSquared() - a.VerticalSpeed * a.VerticalSpeed));
            sb.Append(System.FormattableString.Invariant($"JETS {s.Lever * 100f:0}%    RADAR {a.Clearance:0} m    V/S {a.VerticalSpeed:+0.0;-0.0;0.0}    SLIDE {across:0.0}"));
        }
        else
            sb.Append($"{s.Ias / Knot:0} kt    {altitude / Foot:0} ft    {s.Velocity.Y / Foot * 60f:+0;-0;0} fpm");
        if (!a.DriveOn && !a.Lander) sb.Append(a.Spec.Rocket ? "    THRUST " : "    N1 ").Append((int)(s.Spool * 100f + 0.5f)).Append('%');
        if (s.Reverse > 0.05f) sb.Append(" REV");
        // the configuration on a line of its own: one line ran under the corner's key hints (#420)
        sb.Append('\n');
        if (a.Spec.FlapSettings > 1)
        {
            sb.Append("FLAPS ").Append(a.Spec.FlapNames[s.FlapLever]);
            if (Mathf.Abs(s.Flaps - s.FlapLever) > 0.02f) sb.Append('~');
            sb.Append("    ");
        }
        // re-entry's glow, and the drive's switch where it may be thrown (#1492)
        if (a.Heat > 0.02f) sb.Append("HEAT ").Append((int)(a.Heat * 100f + 0.5f)).Append("%    ");
        if (a.DriveAvailable) sb.Append(a.DriveOn ? "DRIVE ON [" : "DRIVE OFF [").Append(Core.InputHints.Label(Core.PlayerInput.EngineToggle)).Append("]    ");
        // the target cue in Space (#1851): a tap the next body, a hold turns the nose onto its arrival orbit
        if (a.InSpace)
        {
            sb.Append("TARGET ");
            if (SpectatorTargets.Instance?.Target is { } t) sb.Append(Core.CelestialBody.Of(t).Name).Append(' ');
            sb.Append('[').Append(Core.InputHints.Label(Core.PlayerInput.SpectatorTarget)).Append("]    ");
        }
        sb.Append(s.GearBroken ? "GEAR DAMAGED" : s.Gear >= 1f ? "GEAR DOWN" : s.Gear <= 0f ? "GEAR UP" : "GEAR MOVING");
        if (s.SpeedBrake > 0) sb.Append(s.SpeedBrake == 1 ? "    SPD BRK ½" : "    SPD BRK FULL");
        if (s.ParkingBrake) sb.Append("    PARK BRK");
        else if (s.Braking > 0.05f) sb.Append("    BRAKES");
        if (!s.OnGround && !a.InSpace && s.Alpha > s.AlphaStall - 0.04f) sb.Append("    STALL");
        if (s.Ias > a.Spec.FlapLimit[s.FlapLever] && s.FlapLever > 0) sb.Append("    FLAPS OVERSPEED");
        else if (s.Ias > a.Spec.Vmo) sb.Append("    OVERSPEED");
        if (!s.OnGround && s.Gear < 1f && _player.Clearance < 230f && s.Velocity.Y < 0f) sb.Append("    TOO LOW GEAR");
        if (Airliner.Handling != AirlinerHandling.Sim) return;
        // light sim (#415), on a line of its own: what is running, the autopilot's targets, the fuel and the trim
        sb.Append('\n');
        if (s.Lit < a.Spec.Engines)
            sb.Append(s.Starting ? (s.Apu < 1f ? $"APU {s.Apu * 100f:0}%    " : $"START ENG {Mathf.FloorToInt(s.Lit) + 1}    ") : "ENGINES OFF    ");
        if (s.Autopilot)
            sb.Append($"AP HDG {Mathf.PosMod(-Mathf.RadToDeg(s.ApHeading) - ApNorth(), 360f):000} ALT {s.ApAltitude / Foot:0} SPD {s.ApSpeed / Knot:0}    ");
        // a rocket's propellant is unlimited (#1492)
        if (!a.Spec.Rocket)
        {
            sb.Append($"FUEL {s.Fuel:0} kg");
            if (s.Fuel <= 0f) sb.Append(" EMPTY");
        }
        if (!a.Spec.FlyByWire) sb.Append($"    TRIM {Mathf.RadToDeg(s.TrimAlpha):0.0}");
    }

    /// <summary>A farm machine's implement or header, up or down, and its tank or trailer's sacks (#494).</summary>
    private static void AppendFarm(System.Text.StringBuilder sb, Truck t)
    {
        if (t.Spec.Farm && (t.Spec.Tool != Farming.FarmTool.None || t.Implement != null))
            sb.Append(t.Lowered ? "    DOWN" : "    UP");
        var (tank, cap) = t.Spec.TankItems > 0 ? (t.Tank, t.TankCapacity) : (t.TrailerTank, t.TrailerCapacity);
        if (cap <= 0) return;
        sb.Append("    ").Append(tank.Items).Append('/').Append(cap);
        if (tank.Items > 0) sb.Append(' ').Append(tank.Crop);
        if (t.AugerOut) sb.Append("    AUGER");
        if (t.Tipping) sb.Append("    TIPPED");
    }

    private static void AppendRetarder(System.Text.StringBuilder sb, Truck t)
    {
        int level = t.Box.RetarderLevel;
        if (level == 1) sb.Append("    EXH");
        else if (level > 1) sb.Append("    RET ").Append(level - 1);
    }

    /// <summary>The speed regulator's set speed, while it holds one (#494).</summary>
    private void AppendCruise(System.Text.StringBuilder sb)
    {
        if (_player.Cruise.On) sb.Append("    CRUISE ").Append(Mathf.RoundToInt(_player.Cruise.SetSpeed * 3.6f));
    }

    private void UpdateHud(float dt, RideKind ride, float speed)
    {
        // mounted only: on foot the pace is the walk, and a number would be clutter; in the
        // cockpit the dashboard shows it, unless the setting wants it here too
        bool dash = _player.InCockpit && !Core.GameSettings.Current.CockpitHud;
        // Built into reused builders and turned into a string only when the text changed (#221):
        // the readouts are rounded, so most frames print the same thing as the last one.
        var wear = _wear.Clear();
        if (_player.Vehicle is Car worn)
        {
            if (Core.GameSettings.Current.TyreWear)
                wear.Append($"    tyres F {(1f - worn.TyreWearFront) * 100:0}% R {(1f - worn.TyreWearRear) * 100:0}%");
            if (Core.GameSettings.Current.BrakeWear)
                wear.Append($"    brakes {worn.BrakeTemp:0}°C").Append(worn.BrakeFactor < 0.95f ? " FADE" : "");
        }
        else if (_player.Vehicle is Truck heavy)
        {
            // a truck's dash has its air gauge and lamps, but no stage number, hold or weight
            AppendRetarder(wear, heavy);
            if (!heavy.Box.SpringBrakes && heavy.HillHold) wear.Append("    HOLD");
            if (heavy.Box.ClutchPedal > 0.5f) wear.Append("    CLUTCH");
            wear.Append($"    {heavy.Train.Mass / 1000f:0.0} t");
            AppendFarm(wear, heavy);
        }
        AppendCruise(wear);
        // a passenger (#158): the vehicle's speed, and the wheel when nobody holds it
        var carrier = _player.Host;
        bool aboard = carrier is { InBox: false } || _player.RollingDriverless;   // under a friend's box (#3294) there is no speed to read
        // the dashboard has no tyre or brake gauges: those stay on the HUD
        _speedLabel.Visible = ride != RideKind.OnFoot && (!dash || wear.Length > 0) || aboard;
        if (_speedLabel.Visible)
        {
            var sb = _speedText.Clear();
            if (aboard)
                sb.Append($"{(carrier?.WorldVelocity.Length() ?? speed) * 3.6f:0} km/h    ")
                  .Append(carrier is { SeatIndex: 0 } ? "passenger" : Core.InputHints.Format("nobody at the wheel: {take_wheel} takes it"));
            else if (dash)
            {
                int lead = 0;
                while (lead < wear.Length && char.IsWhiteSpace(wear[lead])) lead++;
                sb.Append(wear, lead, wear.Length - lead);
            }
            else if (_player.Vehicle is Airliner jetliner)
                AppendAirliner(sb, jetliner);
            else if (_player.Vehicle is Ufo { InSpace: true } saucer)
            {
                // the cruise drive or the orbit (#1851), the drive's switch, the target cue
                float alt = _player.Origin is { } o ? (float)o.AltitudeOf(_player.GlobalPosition) : 0f;
                if (saucer.DriveOn) sb.Append(System.FormattableString.Invariant($"DRIVE {saucer.State.Velocity.Length() / 1000f:0.00} km/s    {alt / 1000f:0.0} km    LEVER {saucer.DriveLever * 100f:0}%"));
                else if (saucer.Orbit is { } orbit) AppendOrbit(sb, orbit, saucer.Space.Body);
                sb.Append('\n').Append(saucer.DriveOn ? "DRIVE ON [" : "DRIVE OFF [").Append(Core.InputHints.Label(Core.PlayerInput.EngineToggle)).Append("]    TARGET ");
                if (SpectatorTargets.Instance?.Target is { } t) sb.Append(Core.CelestialBody.Of(t).Name).Append(' ');
                sb.Append('[').Append(Core.InputHints.Label(Core.PlayerInput.SpectatorTarget)).Append(']');
            }
            else if (_player.IsFlying)
            {
                sb.Append($"{speed * 3.6f:0} km/h    {_player.Clearance:0} m");
                if (ride == RideKind.Plane) sb.Append($"    {_player.Flight.Control * 100:0}%");
            }
            else if (_player.Vehicle is Truck t)
            {
                sb.Append($"{speed * 3.6f:0} km/h    {t.GearLabel}    {t.Rpm:0} rpm");
                AppendRetarder(sb, t);
                // a pickup's brakes are hydraulic: no air to read (#463)
                if (t.Spec.AirBrakes) sb.Append($"    AIR {t.Box.AirTank:0.0} bar").Append(t.Box.AirTank < HeavyDriveline.AirLow ? " LOW" : "");
                sb.Append(t.Box.SpringBrakes ? "    PARK" : t.HillHold ? "    HOLD" : "");
                if (t.Box.ClutchPedal > 0.5f) sb.Append("    CLUTCH");
                sb.Append($"    {t.Train.Mass / 1000f:0.0} t");
                AppendFarm(sb, t);
                AppendCruise(sb);
            }
            else if (_player.Vehicle is Bicycle bike)
            {
                // the Di2 junction box's view: the gear and the cadence (#1124)
                var gears = bike.Gears;
                sb.Append((int)(speed * 3.6f + 0.5f)).Append(" km/h    ").Append(gears.RingTeeth).Append('×').Append(gears.CogTeeth)
                  .Append("    ").Append((int)(bike.Cadence + 0.5f)).Append(" rpm");
                // the e-bike's display (#1159): what the motor is adding
                // and its mode and battery, as the Purion shows them (#1167)
                if (bike.Spec.Assist != null)
                    sb.Append("    ").Append(ElectricAssist.Name(bike.Level)).Append(" +").Append((int)(bike.MotorWatts + 0.5f))
                      .Append(" W    ").Append((int)(bike.Charge * 100f + 0.5f)).Append("% [").Append(Core.InputHints.Label(Core.PlayerInput.EngineToggle)).Append(']');
                // and the rider's body in Sim: the heart rate (the reserve is the bar under it)
                if (!Rideable.Arcade) sb.Append("    ").Append((int)(bike.Body.HeartRate + 0.5f)).Append(" bpm");
            }
            else if (_player.Vehicle is Car c)
            {
                sb.Append($"{speed * 3.6f:0} km/h    ");
                sb.Append(c.GearText);
                sb.Append($"    {c.Rpm:0} rpm").Append(wear);
            }
            else if (_player.Vehicle is Steamer steamer)
            {
                // the bridge: the log in knots, the telegraph's order, the shaft
                var s = steamer.State;
                sb.Append($"{speed / 0.5144f:0.0} kn  {speed * 3.6f:0} km/h    ").Append(Telegraph.Name(steamer.Order));
                sb.Append($"    {steamer.Rpm:0} rpm");
                if (s.Shaft < -0.01f) sb.Append(" ASTERN");
                if (s.Grounded) sb.Append("    AGROUND");
                if (steamer.DoorsOpen != 0) sb.Append("    GANGWAY OPEN");
            }
            else if (_player.Vehicle is Boat boat)
            {
                // a boat's log reads knots; km/h beside it, the engine, and what the hull is doing
                var s = boat.State;
                sb.Append($"{speed / 0.5144f:0} kn  {speed * 3.6f:0} km/h    {boat.Rpm:0} rpm");
                if (s.Gear < 0 && boat.Throttle > 0.02f) sb.Append("    ASTERN");
                if (s.Airborne > 0.15f) sb.Append("    AIR");
                else if (s.Grounded) sb.Append("    AGROUND");
                else if (boat.Spec.LiftShare > 0f && boat.Spec.Planing(s.WaterSpeed) > 0.8f) sb.Append("    PLANING");
            }
            else if (_player.Vehicle is IEngined e)
            {
                sb.Append($"{speed * 3.6f:0} km/h    {e.Gear}    {e.Rpm:0} rpm");
                AppendCruise(sb);
            }
            else
                sb.Append($"{speed * 3.6f:0} km/h");
            SetText(_speedLabel, sb, ref _speedShown);
        }

        // the rev counter, amber turning red toward the limit
        _rpmBar.Visible = _player.Vehicle is IEngined && !dash;
        // written only when it moves by a visible step: each write is an engine call and a redraw (#1112, a Quest's CPU)
        if (_player.Vehicle is IEngined rev && Mathf.Abs(rev.Rpm01 - _rpmShown) > 0.005f)
        {
            _rpmShown = rev.Rpm01;
            _rpmBar.Value = rev.Rpm01;
            var colour = new Color(1f, 0.85f, 0.25f).Lerp(new Color(1f, 0.2f, 0.15f), Mathf.Clamp((rev.Rpm01 - 0.8f) / 0.15f, 0f, 1f));
            if (_rpmFill.BgColor != colour) _rpmFill.BgColor = colour;
        }

        // health only when it is not full: a bar that is always full is clutter
        _healthBar.Visible = _player.Health < FootPlayer.MaxHealth - 0.5f;
        if (_healthBar.Visible && _healthBar.Value != _player.Health) _healthBar.Value = _player.Health;
        // air: shown while it is not full, blinking once it runs low
        float air = _player.Swim.Air;
        _airBar.Visible = air < PlayerSwim.AirMax - 0.05f;
        if (_airBar.Visible)
        {
            if (_airBar.Value != air) _airBar.Value = air;
            bool low = air < PlayerSwim.AirMax * 0.25f;
            var colour = low && Mathf.PosMod(_time * 3f, 1f) < 0.5f ? new Color(1f, 0.35f, 0.25f) : new Color(0.35f, 0.75f, 1f);
            if (_airFill.BgColor != colour) _airFill.BgColor = colour;
        }
        _staminaRing.Tick(dt);
        UpdateVario(dt, ride);
        _hurtFlash.Color = _hurtFlash.Color with { A = Mathf.MoveToward(_hurtFlash.Color.A, 0f, 1.2f * dt) };

        var vehicle = _player.Vehicle;
        _engineLabel.Visible = vehicle is { IsVehicle: true };
        if (_engineLabel.Visible)
        {
            var sb = _engineText.Clear();
            // on a phone the keys are the touch controls' own buttons and pills, so no key names
            bool touch = Core.TouchControls.Shown;
            if (vehicle!.HasEngine)
            {
                sb.Append(_player.EngineOn ? "ENGINE ON" : "ENGINE OFF");
                if (!touch) sb.Append("  [").Append(Core.InputHints.Label(Core.PlayerInput.EngineToggle)).Append(']');
                sb.Append('\n');
            }
            sb.Append($"DAMAGE {100f - _player.VehicleHealth / vehicle.MaxHealth * 100f:0}%");
            if (!touch) sb.Append("    [").Append(Core.InputHints.Label(Core.PlayerInput.InteractMount)).Append("] get out");
            SetText(_engineLabel, sb, ref _engineShown);
        }

        UpdateHint(dt, ride);

        // the boost meter, only where boost exists: mounted, Game profile
        _boostBar.Visible = (BicycleCatalog.IsBicycle(ride) || ride is RideKind.Skis or RideKind.Snowboard) && Rideable.Arcade
            || _player.Vehicle is Bicycle && !Rideable.Arcade;
        // in Sim the road bike's bar is the rider's reserve above threshold, W′ (#1124)
        _boostBar.Value = _player.Vehicle is Bicycle cycling && !Rideable.Arcade ? cycling.Body.WFraction : _player.BoostMeter;
        _boostBar.Modulate = _player.Boosting ? new Color(1.6f, 1.6f, 1.6f) : Colors.White;

        if (_popupLife > 0)
        {
            _popupLife -= dt;
            float t = 1f - _popupLife / 1.4f;
            // pops in big, settles, then fades
            float scale = 1f + 0.5f * Mathf.Exp(-12f * t);
            _popup.Scale = new Vector2(scale, scale);
            _popup.PivotOffset = _popup.Size * 0.5f;
            _popup.Modulate = new Color(1, 1, 1, Mathf.Clamp(_popupLife / 0.4f, 0f, 1f));
            _popup.Visible = _popupLife > 0;
        }
    }

    /// <summary>
    /// Button prompts for the base-jump chain, in the words of the device last used:
    /// falling with room → open the wingsuit; in the suit → open the canopy (urgent when low);
    /// under the canopy → how to steer and flare.
    /// </summary>
    private void UpdateHint(float dt, RideKind ride)
    {
        bool pad = InputHints.Pad;
        string jump = InputHints.Label(PlayerInput.Jump);
        // the stick, the keys, and what leans: the right stick, the mouse, or the head in VR
        string stick = InputHints.Label(PlayerInput.MoveForward);
        string look = InputHints.Vr ? "head" : pad ? "look" : "mouse";
        string text = "";
        bool urgent = false;

        switch (ride)
        {
            case RideKind.OnFoot when _player.IsSwimming:
                // the first moments in the water (#301): how to go down and up
                if (_player.Swim.Time < 5f) text = InputHints.Format("{crouch_slide}  dive     {jump}  up · climb out");
                break;
            case RideKind.OnFoot when _player.IsClimbing:
                // the first climb of the session (#1225): the face's controls
                if (_player.ClimbHintDue) text = InputHints.Format("{jump} climb-jump · {crouch_slide} let go · {move_back}+{jump} kick off");
                break;
            case RideKind.OnFoot when _player.Farm.SackSource != null:
                // a loaded tipping trailer or combine tank at hand (#494)
                text = InputHints.Format("{interact_mount}  take a sack (hold: 10)");
                break;
            case RideKind.OnFoot:
                // mirrors FootPlayer's deploy test: falling, and more than 12 m of air below; never while the
                // spectator's camera is the one drawn (the body left behind falls, but Space flies the camera)
                if (GetViewport().GetCamera3D() is not SpectatorCamera && !_player.IsOnFloor() && _player.Velocity.Y < -3f && _player.Terrain != null
                    && _player.Terrain.TryGetHeight(_player.GlobalPosition, out float g)
                    && _player.GlobalPosition.Y - g > 12f)
                    text = $"{jump}  open WINGSUIT";
                break;
            case RideKind.Wingsuit:
                urgent = _player.Clearance < 80f;
                text = $"{jump}  open PARACHUTE" + (urgent ? "  — NOW!" : "")
                    + $"\n{(pad ? stick : InputHints.Format("{move_forward} / {move_back}"))} dive · flare     "
                    + $"{(pad ? stick : InputHints.Format("{move_left} / {move_right}"))} turn · {look} leans";
                break;
            case RideKind.Parachute:
                text = $"{(pad ? stick : InputHints.Format("{move_left} / {move_right}"))} steer · {look} leans     "
                    + $"{(pad ? "pull back" : InputHints.Label(PlayerInput.MoveBack))} brake — hold it to flare the landing";
                break;
            case var _ when _player.Heavy is { } truck && truck.Trailer == null && _player.GroundSpeed < 1.5f
                && _player.CoupleCandidate(truck) != null:
                // the hitch is under a trailer's pivot: say so, in the device's own key
                text = InputHints.Format("{couple}  COUPLE the trailer");
                break;
            case var _ when _player.Heavy is { Spec.Farm: true } farm && _player.Farm.CanDeliver(farm):
                // a farm co-op's yard with a load aboard (#494)
                // a tipping trailer tips its bin to deliver; the combine's auger pours its tank
                // what it fetches there and whether the co-op wants it this week (Farming.FarmSales, built on change)
                text = Farming.FarmSales.Instance is { } sales && _player.Farm.Load(farm) is { Items: > 0 } load
                    ? sales.DeliveryHint(Farming.FarmTables.YieldOf(load.Crop), load.Items, _player.GlobalPosition, tip: farm.Spec.TankItems <= 0)
                    : InputHints.Format(InputHints.Pad ? "{car_door}  DELIVER the load" : "{destination}  DELIVER the load");
                break;
            case var _ when _player.Heavy is { WorksMoving: true } works && _player.SeatIndex == 0 && _player.GroundSpeed < 1.5f && !works.Tipped:
                // the airport's (#3163): what the key does, while it stands and does nothing
                text = InputHints.Format((InputHints.Pad ? "{car_door}" : "{destination}") + (works.Spec.Body == TruckBody.Monitor ? "  hold: SPRAY where you look" : "  the BLADE down"));
                break;
            case var _ when _player.Heavy is { Trailer.Boat: not 0 } truck && _player.GroundSpeed < 1.5f
                && (_player.CanLaunchBoat(truck) || _player.BoatToWinch(truck) != null):
                // the boat trailer's stern is in the water with its boat on, or a boat floats behind it (#463)
                text = InputHints.Format(_player.CarriedBoat(truck) != null ? "{car_door}  LAUNCH the boat" : "{car_door}  WINCH the boat aboard");
                break;
        }

        _hint.Visible = text.Length > 0;
        if (!_hint.Visible) return;
        _hint.Text = text;
        _hintPulse += dt * (urgent ? 9f : 3f);
        float a = 0.75f + 0.25f * Mathf.Sin(_hintPulse);
        _hint.Modulate = urgent ? new Color(1f, 0.35f, 0.3f, a) : new Color(1f, 1f, 1f, a);
    }

    public void Popup(string text, bool good)
    {
        _popup.Text = text;
        _popup.AddThemeColorOverride("font_color", good ? new Color(1f, 0.82f, 0.25f) : new Color(1f, 0.35f, 0.3f));
        _popupLife = 1.4f;
        _popup.Visible = true;
    }
}

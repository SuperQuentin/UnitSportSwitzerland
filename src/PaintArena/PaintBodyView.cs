using System;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>What a body looks like this frame, all arena-local (#2408 phase 2): the state a <see cref="PaintBodyView"/> draws, whoever the body is.</summary>
public readonly record struct PaintLook(
    bool Alive, bool Diving, bool InPaint, bool Climbing, Vector3 Feet, Vector3 Velocity, Vector3 Wall, float Pitch, float TankFraction, bool Charging, float Charge, bool Protected = false);

/// <summary>
/// What is drawn for one body of a paint match (#2408): the marker in the hands and its charge glow, the tank on the back, the marmot, the swimmer's bump
/// with its eyes and wake of ripples, and the figure hidden while a marmot or splatted. Split out of <c>PaintPlay</c> so it serves any body, the player's
/// own now and the others' later: it holds no rules, takes a <see cref="PaintLook"/> each frame, and gets its colours from the team. Everything is a node
/// moved, scaled or shown; no mesh is rebuilt. The body-attached parts are children of the body, the bump and ripples of <c>space</c> (the arena).
/// </summary>
public sealed partial class PaintBodyView : Node3D
{
    private FootPlayer _body = null!;
    private PaintTeam _team = PaintTeam.A;

    private Node3D _marker = null!, _tank = null!, _marmot = null!;
    private MeshInstance3D _shield = null!, _badgeFront = null!, _badgeBack = null!;
    private MeshInstance3D _glow = null!, _liquid = null!, _bump = null!, _marmotLiquid = null!;
    private MeshInstance3D _scarf = null!, _goggles = null!;   // on the marmot, in the team's colour
    private readonly Node3D[] _legs = new Node3D[4];
    private readonly MeshInstance3D[] _ripples = new MeshInstance3D[10];
    private readonly StandardMaterial3D[] _rippleMats = new StandardMaterial3D[10];
    private readonly float[] _rippleAge = new float[10], _rippleEnd = new float[10], _rippleLife = new float[10], _rippleFrom = new float[10];
    private readonly Basis[] _rippleBasis = new Basis[10];
    private readonly MeshInstance3D[] _eyes = new MeshInstance3D[2];
    private float _rippleNext, _legPhase, _tankShown = -1f;
    // the dive's pictures: seconds since going under and since popping up, the marmot's ease in off paint, the bump's lean into a turn
    private float _enterT = 9f, _popT = 9f, _marmotShow, _lean, _velYaw;
    private bool _figureHidden, _shieldDiving;

    /// <summary>Where the spray of a splash goes (the player's shots pool draws it); null draws none.</summary>
    public Action<Vector3, PaintTeam, int>? Debris { get; set; }

    /// <summary>Another player's body: going under in paint shows no squashed marmot (a hidden swimmer gives nothing away).</summary>
    private bool _remote;
    public bool Remote
    {
        get => _remote;
        set { _remote = value; if (_badgeFront != null) _badgeFront.Visible = _badgeBack.Visible = value; }   // the player's own back needs no team shape, and would fill its own view
    }

    public bool BumpVisible => _bump.Visible;
    /// <summary>Where the swimmer's bump is in the world (a check's camera looks at it).</summary>
    public Vector3 BumpWorld => _bump.GlobalPosition;
    public bool MarmotVisible => _marmot.Visible;
    public bool ShieldVisible => _shield.Visible;
    public Node3D MarkerNode => _marker;
    public PaintTeam Team => _team;

    /// <summary>A view of <paramref name="body"/> in the team's colours, its arena-space parts under <paramref name="space"/>.</summary>
    public static PaintBodyView Attach(FootPlayer body, Node3D space, PaintTeam team)
    {
        var view = new PaintBodyView { Name = "PaintBodyView", _body = body, _team = team };
        space.AddChild(view);
        view.Build();
        return view;
    }

    /// <summary>Every mesh and material a body of <paramref name="team"/> can show, side by side, for the lobby's prewarm to draw once (and so build and compile).</summary>
    public static Node3D Sample(PaintTeam team, Vector3 at)
    {
        var set = new Node3D { Position = at };
        var material = Adventure.Rewards.RewardMeshes.Material();
        var paint = PaintShots.Material(team);
        var marmot = Adventure.Rewards.MarmotMeshBuilder.Assemble();
        PaintMeshes.Dress(marmot, team);
        set.AddChild(marmot);
        foreach (var (mesh, mat) in new (Mesh, Material)[]
        {
            (PaintMeshes.Marker(), material), (PaintMeshes.Tank(), material), (PaintMeshes.Liquid(), paint), (PaintMeshes.Blob(), paint),
            (PaintMeshes.Bump(), paint), (PaintMeshes.Badge(team), paint), (PaintMeshes.Badge(team), RimMaterial()), (PaintMeshes.Shield(), PaintMeshes.ShieldMaterial(team)),
            (PaintMeshes.Ripple(), RippleMaterial(team)), (PaintMeshes.Blob(), EyeMaterial(new Color(1f, 1f, 0.95f))),
        })
            set.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat });
        return set;
    }

    private static StandardMaterial3D RimMaterial() => new() { AlbedoColor = new Color(0.97f, 0.97f, 0.95f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
    private static StandardMaterial3D EyeMaterial(Color colour) => new() { AlbedoColor = colour, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
    private static StandardMaterial3D RippleMaterial(PaintTeam team) => new()
    {
        AlbedoColor = PaintMeshes.RippleColour(team) with { A = 0.8f }, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    /// <summary>Every colour changes to the team's (a body joining a team after it was drawn).</summary>
    public void SetTeam(PaintTeam team)
    {
        if (team == _team) return;
        _team = team;
        var mat = PaintShots.Material(team);
        _glow.MaterialOverride = mat;
        _liquid.MaterialOverride = mat;
        _marmotLiquid.MaterialOverride = mat;
        _bump.MaterialOverride = mat;
        _scarf.Mesh = PaintMeshes.Scarf(team);
        _goggles.Mesh = PaintMeshes.Goggles(team);
        _shield.MaterialOverride = PaintMeshes.ShieldMaterial(team);
        foreach (var b in new[] { _badgeFront, _badgeBack }) { b.Mesh = PaintMeshes.Badge(team); b.MaterialOverride = mat; }
    }

    /// <summary>
    /// What is wrong with the body as <paramref name="team"/>'s, empty when nothing (for the checks): the kit its figure was built in, the paint in the tank, and on the
    /// marmot one scarf, one pair of goggles and the paint in the pack, all in that team's colour, with no other team's left behind.
    /// </summary>
    public string WrongDress(PaintTeam team)
    {
        var paint = PaintShots.Material(team);
        var other = team == PaintTeam.B ? PaintTeam.A : PaintTeam.B;
        int scarves = 0, goggles = 0, stale = 0;
        foreach (var node in _body.FindChildren("*", "MeshInstance3D", true, false))
        {
            var mesh = ((MeshInstance3D)node).Mesh;
            if (mesh == PaintMeshes.Scarf(team)) scarves++;
            else if (mesh == PaintMeshes.Goggles(team)) goggles++;
            else if (mesh == PaintMeshes.Scarf(other) || mesh == PaintMeshes.Goggles(other)) stale++;
        }
        var wrong = "";
        if (_team != team) wrong += $" view team {_team};";
        if (_body.PaintKitBuilt != team) wrong += $" figure kit {_body.PaintKitBuilt};";
        if (scarves != 1 || goggles != 1 || stale != 0) wrong += $" {scarves} scarf, {goggles} goggles, {stale} of the other team;";
        if (_marmotLiquid.MaterialOverride != paint || !_marmotLiquid.Visible) wrong += " the pack's paint;";
        if (_liquid.MaterialOverride != paint || !_liquid.Visible || _liquid.Scale.Y < 0.99f) wrong += $" the tank's paint (level {_liquid.Scale.Y:F2});";
        return wrong;
    }

    /// <summary>The tank is on the back of a standing body (for the checks).</summary>
    public bool TankVisible => _tank.Visible;

    public override void _ExitTree()
    {
        // the parts on the body go with the view
        foreach (var n in new Node?[] { _marker, _tank, _marmot, _shield, _badgeFront })
            if (n != null && IsInstanceValid(n) && n.GetParent() == _body) n.QueueFree();
        if (_body != null && IsInstanceValid(_body) && _figureHidden && _body.Visual is { } v) v.Visible = true;
    }

    private void Build()
    {
        var material = Adventure.Rewards.RewardMeshes.Material();
        var team = PaintShots.Material(_team);
        // in the hands: the marker, aimed with the view (a node turned, never rebuilt)
        _marker = new Node3D { Name = "Marker" };
        _marker.AddChild(new MeshInstance3D { Mesh = PaintMeshes.Marker(), MaterialOverride = material });
        // the paint gathering at its muzzle while a shot charges
        _glow = new MeshInstance3D { Name = "ChargeGlow", Mesh = PaintMeshes.Blob(), MaterialOverride = team, Position = new Vector3(0f, 0.058f, -0.47f), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _marker.AddChild(_glow);
        _body.AddChild(_marker);
        // on the back: the tank, its paint scaled by the level (a remote body's level is not replicated: it shows full)
        _tank = new Node3D { Name = "PaintTank" };
        _tank.AddChild(new MeshInstance3D { Mesh = PaintMeshes.Tank(), MaterialOverride = material });
        _liquid = new MeshInstance3D { Name = "Paint", Mesh = PaintMeshes.Liquid(), MaterialOverride = team };
        _tank.AddChild(_liquid);
        _body.AddChild(_tank);
        // the team's shape on the chest and over the tank (colour alone is not a team): a triangle for A, a disc for B, on a white plate so it reads on any jersey
        _badgeFront = Badge("BadgeFront", _team, _body);
        _badgeBack = Badge("BadgeBack", _team, _tank);
        _badgeFront.Visible = _badgeBack.Visible = _remote;
        // a small plate hanging under the tank's foot, so it covers none of the paint level the cage shows
        _badgeBack.Transform = new Transform3D(Basis.Identity.Scaled(new Vector3(BackBadgeSize, BackBadgeSize, 1f)), new Vector3(0f, -0.13f, 0.16f));
        // the protected spawn: a bubble round the body (its shader pulses by itself), hidden unless protected
        _shield = new MeshInstance3D { Name = "Shield", Mesh = PaintMeshes.Shield(), MaterialOverride = PaintMeshes.ShieldMaterial(_team), Visible = false, Position = new Vector3(0f, 0.95f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _body.AddChild(_shield);

        // the marmot, in its team's goggles, scarf and backpack
        _marmot = Adventure.Rewards.MarmotMeshBuilder.Assemble();
        _marmot.Name = "PaintMarmot";
        _marmot.Scale = Vector3.One * 1.35f;
        for (int i = 0; i < 4; i++) _legs[i] = _marmot.GetNode<Node3D>($"Leg{i}");
        (_scarf, _goggles, _marmotLiquid) = PaintMeshes.Dress(_marmot, _team);
        _marmot.Visible = false;
        _body.AddChild(_marmot);

        // what a swimmer in paint shows: a bump, and ripples behind it
        _bump = new MeshInstance3D { Name = "Bump", Mesh = PaintMeshes.Bump(), MaterialOverride = team, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_bump);
        // two eyes peeking out of the bump (it is the marmot, under the paint)
        foreach (int side in new[] { -1, 1 })
        {
            var eye = new MeshInstance3D { Name = side < 0 ? "EyeL" : "EyeR", Mesh = PaintMeshes.Blob(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(side * 0.19f, 0.34f, -0.38f), Scale = Vector3.One * 0.22f,
                MaterialOverride = EyeMaterial(new Color(1f, 1f, 0.95f)) };
            eye.AddChild(new MeshInstance3D { Mesh = PaintMeshes.Blob(), Position = new Vector3(0f, 0f, -0.34f), Scale = Vector3.One * 0.5f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = EyeMaterial(new Color(0.05f, 0.05f, 0.08f)) });
            _bump.AddChild(eye);
            _eyes[side < 0 ? 0 : 1] = eye;
        }
        for (int i = 0; i < _ripples.Length; i++)
        {
            _rippleMats[i] = RippleMaterial(_team);
            _ripples[i] = new MeshInstance3D { Name = $"Ripple{i}", Mesh = PaintMeshes.Ripple(), MaterialOverride = _rippleMats[i], Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_ripples[i]);
        }
    }

    /// <summary>The chest badge's width in metres (the mesh is 0.5 m wide), and the back badge's, in the tank's frame (the tank is drawn at <see cref="PaintTuning.TankScale"/>).</summary>
    private const float ChestBadgeSize = 0.2f / 0.5f, BackBadgeSize = 0.17f / 0.5f / PaintTuning.TankScale;

    private MeshInstance3D Badge(string name, PaintTeam team, Node parent)
    {
        var plate = new MeshInstance3D { Name = name, Mesh = PaintMeshes.Badge(team), MaterialOverride = PaintShots.Material(team), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        // a thin white edge behind it, so the shape reads on any jersey
        plate.AddChild(new MeshInstance3D
        {
            Name = "Rim", Mesh = PaintMeshes.Badge(team), Scale = new Vector3(1.14f, 1.14f, 1f), Position = new Vector3(0f, 0f, -0.012f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = RimMaterial(),
        });
        parent.AddChild(plate);
        return plate;
    }

    // ---- events ----------------------------------------------------------------------------------------------------

    /// <summary>Going under: the squash runs from now, a ring and a spray.</summary>
    public void Dived(Vector3 feet) { _enterT = 0f; Splash(feet, 1f); }
    /// <summary>Another body goes under: the squash picture only, with no ring or spray (a swimmer in paint gives nothing away).</summary>
    public void BeginDive() => _enterT = 0f;
    /// <summary>A body was splatted at <paramref name="feet"/>: the burst of its attacker's colour, a ring on the floor.</summary>
    public void Burst(Vector3 feet, PaintTeam attacker)
    {
        SpawnRipple(feet + Vector3.Up * 0.04f, Basis.Identity, 0.5f, 3.2f, 0.5f);
        Debris?.Invoke(feet + Vector3.Up * 0.9f, attacker, 14);
    }
    /// <summary>Grabbing a wall: a smaller spray at the body's middle.</summary>
    public void Grabbed(Vector3 feet) => Splash(feet + Vector3.Up * 0.25f, 0.6f);
    /// <summary>Coming up: the stretch pop.</summary>
    public void Popped(Vector3 feet) { _popT = 0f; Splash(feet, 1.2f); }
    /// <summary>Over the lip of a wall.</summary>
    public void Lipped(Vector3 feet) => Splash(feet + Vector3.Up * 0.3f, 0.7f);

    /// <summary>A ring on the surface and a spray of droplets at <paramref name="feet"/> (arena-local): the dive going under, the pop coming up.</summary>
    public void Splash(Vector3 feet, float size)
    {
        var up = Vector3.Up;
        SpawnRipple(feet + up * 0.04f, Basis.Identity, 0.4f * size, 2.4f * size, 0.42f);
        SpawnRipple(feet + up * 0.05f, Basis.Identity, 0.2f * size, 1.5f * size, 0.3f);
        Debris?.Invoke(feet + up * 0.25f, _team, (int)(7 * size));
    }

    // ---- every frame -----------------------------------------------------------------------------------------------

    /// <summary>Draws the body as <paramref name="look"/> says. Render rate.</summary>
    public void Show(in PaintLook look, float dt)
    {
        bool alive = look.Alive, diving = look.Diving;
        float speed = look.Velocity.Length();
        // the figure: hidden while a marmot (in or off paint: the marmot is the picture) and while splatted
        bool hide = diving || !alive;
        if (hide != _figureHidden || (hide && _body.Visual is { Visible: true }))
        {
            _figureHidden = hide;
            if (_body.Visual is { } v && v.Visible == hide) v.Visible = !hide;
        }
        _marker.Visible = alive && !diving;
        _tank.Visible = alive && !diving;
        _badgeFront.Visible = _remote && alive && !diving;   // the own back needs none and would fill its own view; the back badge rides the tank, which is hidden with the body
        bool shield = alive && look.Protected;
        if (shield != _shield.Visible) _shield.Visible = shield;
        if (shield && diving != _shieldDiving)
        {
            _shieldDiving = diving;
            _shield.Scale = diving ? new Vector3(0.9f, 0.4f, 0.9f) : Vector3.One;
            _shield.Position = new Vector3(0f, diving ? 0.3f : 0.95f, 0f);
        }
        PaintDivePictures(dt, alive, diving, look.InPaint);
        if (_marker.Visible)
        {
            PlaceMarker(look.Pitch);
            bool glow = look.Charging;
            if (glow != _glow.Visible) _glow.Visible = glow;
            if (glow)
            {
                // grows with the charge and throbs once it is full
                float k = Mathf.Clamp(look.Charge, 0f, 1f);
                float throb = k >= 0.999f ? 1f + 0.12f * MathF.Sin((float)GameClock.Now * 30f) : 1f;
                _glow.Scale = Vector3.One * (0.02f + 0.13f * k) * throb;
            }
        }
        float frac = look.TankFraction;
        if (MathF.Abs(frac - _tankShown) > 0.004f)
        {
            _tankShown = frac;
            _liquid.Scale = new Vector3(1f, Math.Max(0.001f, frac), 1f);
            _liquid.Visible = frac > 0.004f;
            _marmotLiquid.Scale = _liquid.Scale;
            _marmotLiquid.Visible = _liquid.Visible;
        }
        if (_marmot.Visible) AnimateMarmot(dt, speed);
        SwimPictures(dt, look, speed);
    }

    /// <summary>
    /// The marker and the tank on the figure (#2408): the aim sets the marker's transform in the figure's own frame (<see cref="PaintGrip.Marker"/>, tipped
    /// with the view's pitch), and the figure's fists are solved onto its two sockets (<c>FootPlayer.PaintGripArms</c>), never the marker onto the hands.
    /// Both ride the figure's transform, so its bob and lean carry them. The tank sits on the upper back.
    /// </summary>
    private void PlaceMarker(float pitch)
    {
        var body = _body.Visual?.Transform ?? Transform3D.Identity;
        _marker.Transform = body * PaintGrip.Marker(pitch);
        _tank.Transform = body * new Transform3D(new Basis(Vector3.Right, 0f).Scaled(Vector3.One * PaintTuning.TankScale), PaintTuning.TankOnBack);
        _badgeFront.Transform = body * new Transform3D(new Basis(Vector3.Up, Mathf.Pi).Scaled(new Vector3(ChestBadgeSize, ChestBadgeSize, 1f)), new Vector3(0f, 1.2f, -0.17f));   // on the chest, facing forward (-Z)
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
        bool squashing = !Remote && alive && diving && inPaint && enterK < 1f;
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
    /// <summary>
    /// Above ~3 m/s a swimmer in paint is a smooth bump with two eyes and a wake of ripples; below that, nothing at all (still means hidden). The bump
    /// stretches and slims with speed, leans into a turn, and grows in over the dive's squash.
    /// </summary>
    private void SwimPictures(float dt, in PaintLook look, float speed)
    {
        bool inPaint = look.InPaint;
        float show = inPaint ? Mathf.SmoothStep(PaintTuning.BumpSpeed, PaintTuning.BumpSpeed + 1.5f, speed) : 0f;
        show *= Mathf.SmoothStep(0.4f, 1f, Mathf.Clamp(_enterT / PaintTuning.DiveSquashSeconds, 0f, 1f));
        _bump.Visible = show > 0.01f;
        var feet = look.Feet;
        bool climbing = look.Climbing;
        var up = climbing ? look.Wall : Vector3.Up;
        var flatV = MathX.Flat(look.Velocity);
        var fwd = climbing ? Vector3.Up : flatV.LengthSquared() > 0.01f ? flatV.Normalized() : Vector3.Forward;
        var basis = SurfaceBasis(up, fwd);
        var surface = climbing ? feet + Vector3.Up * 0.25f - look.Wall * 0.1f : feet;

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
            _rippleMats[i].AlbedoColor = PaintMeshes.RippleColour(_team) with { A = 0.75f * (1f - t) };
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
}

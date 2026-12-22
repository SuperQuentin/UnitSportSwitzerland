using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The client's side of an arena (#2408 phase 2, step 10): sent in at the countdown (the full return place kept, the pack lent, the origin shifted to the
/// arena's place in the sky, the arena built from the anchor, the body put on its spawn behind a fade), and out again by the server's release, a leave, or
/// the link going, in one fixed order that is safe to run twice.
/// </summary>
public partial class PaintManager
{
    public WorldOrigin? Origin { get; set; }
    public Func<FootPlayer?> LocalPlayer { get; set; } = () => null;
    public Func<Inventory?> Inventory { get; set; } = () => null;
    /// <summary>Puts the local player on the ground at a place (<c>Teleporter</c>): false when it cannot.</summary>
    public Func<GlobalPos, bool> Teleport { get; set; } = _ => false;

    /// <summary>The local player is inside an arena in the sky: what belongs to the valley under it (ambient sound) is off.</summary>
    public static bool InArena => Instance?.InMatch == true;

    /// <summary>The clock and the score line as the HUD shows them (a match keeps the score hidden until the reveal): the VR wrist's panel.</summary>
    public string WristLine() => Play?.Hud is { } hud ? (hud.ClockText + (hud.ScoreText.Length > 0 ? "   " + hud.ScoreText : "   score hidden until the reveal")).Trim() : "";

    /// <summary>This client is lent to an arena and not yet given back.</summary>
    public bool InMatch { get; private set; }
    /// <summary>The place the player goes back to; null outside a match. What the map shows meanwhile.</summary>
    public GlobalPos? ReturnPlace => InMatch ? _returnAt : null;
    /// <summary>The arena node and the match on it, while inside.</summary>
    public ArenaNode? Arena { get; private set; }
    public PaintPlay? Play { get; private set; }
    /// <summary>How many times the server put this body back (a check counts them).</summary>
    public int PutBacks { get; private set; }

    private GlobalPos _returnAt;
    private bool _entering;
    private PaintTeam _myTeam;
    private int _matchId;
    private ColorRect? _fade;
    private Tween? _fadeTween;
    private double _ghostTick;
    private int _warm;

    private PaintMatchSource? _source;

    // ==== the server's messages ===================================================================================

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Enter(int id, int slot, int team, string layout, double ax, double ay, double az, double rx, double ry, double rz, float returnYaw,
        float spx, float spy, float spz, float spyaw, double playingAt, double endsAt)
    {
        if (_server || InMatch || _entering) return;
        long r0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var lay = ArenaLayout.ById(layout);
        long r1 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (lay == null || team is not (1 or 2) || slot is < 0 or >= PaintSite.Slots || Origin == null || LocalPlayer() is not { } me
            || !Finite(ax, ay, az, rx, ry, rz, spx, spy, spz, spyaw, returnYaw) || !PlausibleOnEarth(ax, ay, az) || !PlausibleOnEarth(rx, ry, rz))
        {
            GD.Print($"[paint] Enter refused: layout {layout}, team {team}, slot {slot}");
            return;
        }
        _entering = true;
        ActivityFlow.Takeover(ActivityFlow.Paint);   // phone, menus, map: all gone before the curtain falls (#2562)
        _myTeam = (PaintTeam)team;
        _matchId = id;
        FightBegin(lay, id, slot);
        long r2 = System.Diagnostics.Stopwatch.GetTimestamp();
        GD.Print($"[paint] Enter received: layout {(r1 - r0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms, the client's grids {(r2 - r1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms");
        var anchor = GlobalPos.FromWire(ax, ay, az);
        var back = GlobalPos.FromWire(rx, ry, rz);
        var spawn = new ArenaSpawn(new Vector3(spx, spy, spz), spyaw);
        FadeTo(1f, 0.25f, () => EnterNow(me, lay, anchor, back, spawn));
    }

    private static bool Finite(params double[] v) => v.All(double.IsFinite);
    private static bool PlausibleOnEarth(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z) is > 6.30e6 and < 6.45e6;

    /// <summary>The full return place saved, the pack lent, the origin shifted, the arena built from the anchor, the body on its spawn.</summary>
    private void EnterNow(FootPlayer me, ArenaLayout layout, GlobalPos anchor, GlobalPos back, ArenaSpawn spawn)
    {
        if (!IsInstanceValid(me) || Origin is not { } origin) { _entering = false; ActivityFlow.End(ActivityFlow.Paint); FadeTo(0f, 0.2f); return; }
        // the way back is what the server kept: the ground under a building, never its inside
        _returnAt = back;
        ActivityFlow.Takeover(ActivityFlow.Paint);   // again: a menu opened during the fade
        if (me.Ride != RideKind.OnFoot) me.ExitVehicle();
        if (me.Indoors) Interiors.InteriorManager.Instance?.Leave(me);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        _warm = 0;
        InMatch = true;
        if (Sleepers.Instance is { } asleep) asleep.Hidden = true;   // nobody lies in the arena (a flat world has no height between it and the ground)
        Inventory()?.BeginMatch();
        Permissions.SetInMatch(true);
        // the origin to the arena first, so every number below is small and "up" is exact there; then the arena in the world as the anchor frame sees it
        var (anchorE, anchorN, _) = anchor.Lv95;
        OriginShifter.Instance?.ShiftTo(anchorE, anchorN);
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        var arena = Arena = ArenaNode.Create(layout, inWorld: true);   // lit as the sandbox is, not by the valley's sun and sky
        if (Sync != null) arena.UseGrid(Sync.Grid.Shown);   // the server's paint and the player's own predictions
        long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        (GetParent() ?? this).AddChild(arena);
        arena.GlobalTransform = origin.SinceAnchor(anchor.Ecef).Apply(Transform3D.Identity);
        long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
        _source = new PaintMatchSource(this, _myTeam, spawn, MySlot);
        _source.Vitals.Mirrored = true;
        Play = PaintPlay.Attach(me, arena, true, _source, spawn);
        if (me.CameraOrNull is { } cam) cam.Environment = ArenaNode.Sky();   // not the valley's sky, black at 6000 m
        if (Play.Hud is { } hud)
        {
            var play = Play;
            hud.UseMatch(_myTeam, () => Mine, i => (uint)i < (uint)_alive.Length && _alive[i]);
            hud.Cue = k => play.Play(k == 1 ? PaintSounds.Beep : k == 2 ? PaintSounds.Go : PaintSounds.Tick, k == 3 ? -8f : -5f);
        }
        _entering = false;
        long t4 = System.Diagnostics.Stopwatch.GetTimestamp();
        double Ms(long a, long b) => (b - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        GD.Print($"[paint] entered match {_matchId}: team {_myTeam}, arena at {anchorE:F0}/{anchorN:F0} alt {anchor.Alt:F0}, back to {back.Lv95.ToString()} "
            + $"(built in {Ms(t0, t4):F0} ms: shift {Ms(t0, t1):F0}, arena {Ms(t1, t2):F0}, into the tree {Ms(t2, t3):F0}, play {Ms(t3, t4):F0})");
        FadeTo(0f, 0.4f);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void PutBack(float x, float y, float z)
    {
        if (_server || !InMatch || Arena == null || LocalPlayer() is not { } me || !Finite(x, y, z)) return;
        me.PaintEnter(Arena.ToWorld(new Vector3(x, y, z)) + Vector3.Up * 0.05f, me.PaintView.Yaw);
        PutBacks++;
        GD.Print("[paint] put back");
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Release()
    {
        if (_server) return;
        Leave(teleport: true);
    }

    // ==== leaving ===================================================================================================

    /// <summary>
    /// The one way out, safe to run twice: marked left, the player's match mode cleared, the pack given back, the match flag off, the player sent back
    /// to the place it left (not on a lost link: the server lays it there asleep), the arena freed after the arrival.
    /// </summary>
    private void Leave(bool teleport)
    {
        _entering = false;
        if (!InMatch) { ActivityFlow.End(ActivityFlow.Paint); return; }
        // the way back moves the body too: nothing open holds the input, then the doors open again
        ActivityFlow.Takeover(ActivityFlow.Paint);
        ActivityFlow.End(ActivityFlow.Paint);
        InMatch = false;
        if (Sleepers.Instance is { } asleep) asleep.Hidden = false;
        CloseScreen();
        var me = LocalPlayer();
        if (me != null && IsInstanceValid(me)) { me.PaintLeave(); if (me.CameraOrNull is { } cam) cam.Environment = null; }
        if (Play != null && IsInstanceValid(Play)) Play.QueueFree();
        Play = null;
        _source = null;
        FightEnd();
        Inventory()?.EndMatch();
        Permissions.SetInMatch(false);
        var arena = Arena;
        Arena = null;
        if (me != null) ClearGhosts();
        GD.Print($"[paint] left match {_matchId}{(teleport ? ", back to " + _returnAt.Lv95 : " (link lost)")}");
        if (!teleport || me == null || !IsInsideTree())
        {
            arena?.QueueFree();
            FadeTo(0f, 0.1f);
            return;
        }
        FadeTo(1f, 0.25f, () =>
        {
            if (!Teleport(_returnAt)) { arena?.QueueFree(); FadeTo(0f, 0.3f); return; }
            void Done()
            {
                Teleporter.Arrived -= Done;
                if (arena != null && IsInstanceValid(arena)) arena.QueueFree();
                FadeTo(0f, 0.5f);
            }
            Teleporter.Arrived += Done;
            // a landing that never comes (no ground) frees the arena all the same
            GetTree().CreateTimer(40).Timeout += () => { Teleporter.Arrived -= Done; if (arena != null && IsInstanceValid(arena)) arena.QueueFree(); FadeTo(0f, 0.3f); };
        });
    }

    private void ClientExit()
    {
        if (_server) return;
        Leave(teleport: false);
    }

    private void ClientReady()
    {
        if (_server) return;
        Multiplayer.ServerDisconnected += OnLinkLost;
    }

    private void OnLinkLost() => Leave(teleport: false);

    // ==== the curtain ===============================================================================================

    /// <summary>A black fade over everything, to alpha <paramref name="to"/>; <paramref name="done"/> runs when it ends (or at once without a window).</summary>
    private void FadeTo(float to, float seconds, Action? done = null)
    {
        if (_fade == null)
        {
            var layer = new CanvasLayer { Name = "PaintFade", Layer = 100 };
            _fade = new ColorRect { Color = new Color(0, 0, 0, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
            _fade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            layer.AddChild(_fade);
            AddChild(layer);
        }
        _fadeTween?.Kill();
        _fadeTween = CreateTween();
        _fadeTween.TweenProperty(_fade, "color:a", to, seconds);
        if (done != null) _fadeTween.TweenCallback(Callable.From(done));
    }

    // ==== the first draw ============================================================================================

    private bool _prewarmed;
    private int _lobbySound;

    /// <summary>
    /// The arena's shaders compile and its sounds are made while the lobby waits, not in the frame the player lands (#2562): one sound bank a
    /// frame, then the arena drawn for a second into a tiny viewport of its own. Once per world; nothing without a window.
    /// </summary>
    private void Prewarm()
    {
        if (_prewarmed || InMatch || Mine == null || DisplayServer.GetName() == "headless") return;
        if (PaintSounds.Warm(ref _lobbySound)) return;
        _prewarmed = true;
        if (ArenaLayout.ById("dorfplatz") is not { } layout) return;
        var view = new SubViewport { Name = "PaintPrewarm", Size = new Vector2I(64, 36), OwnWorld3D = true,
            Msaa3D = GetViewport().Msaa3D, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        view.AddChild(ArenaNode.Create(layout, inWorld: true));
        view.AddChild(new DirectionalLight3D { ShadowEnabled = true, RotationDegrees = new Vector3(-52f, -35f, 0f) });
        view.AddChild(new Camera3D { Environment = ArenaNode.Sky(), Position = new Vector3(0, 40f, 50f), RotationDegrees = new Vector3(-35f, 0, 0), Current = true });
        foreach (var team in new[] { PaintTeam.A, PaintTeam.B })
        {
            float x = team == PaintTeam.A ? -5f : 5f;
            view.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 2f, Height = 4f }, MaterialOverride = PaintShots.Material(team), Position = new Vector3(x, 5f, 0) });
            view.AddChild(PaintBodyView.Sample(team, new Vector3(x, 8f, 0)));
        }
        AddChild(view);
        GetTree().CreateTimer(1.0).Timeout += view.QueueFree;
    }

    // ==== other bodies ==============================================================================================

    private void ClientTick(double delta)
    {
        FightTick(delta);
        Prewarm();
        if (InMatch && _warm < 64 && !PaintSounds.Warm(ref _warm)) _warm = 64;   // one sound bank a frame while the countdown runs, never one in the middle of Playing
        if (InMatch) ScreenTick(Now);
        if (!InMatch || Mine == null || (_ghostTick -= delta) > 0) return;
        _ghostTick = 0.25;
        foreach (var m in Mine.Present)
            if (m.Peer != Me && GetNodeOrNull<FootPlayer>("../Players/" + PlayerReplication.NodeName(m.Peer)) is { } body && !body.PaintGhost) body.PaintGhost = true;
    }

    private void ClearGhosts()
    {
        if (GetNodeOrNull("../Players") is not { } players) return;
        foreach (var child in players.GetChildren())
            if (child is FootPlayer { PaintGhost: true } body) body.PaintGhost = false;
    }
}

/// <summary>The networked source of a <see cref="PaintPlay"/> (#2408 phase 2): the roster's team, the server's vitals, shots locked until the match's <c>PlayingAt</c>, every shot sent.</summary>
public sealed class PaintMatchSource : IPaintSource
{
    private readonly PaintManager _pm;
    private readonly ArenaSpawn _first;

    public PaintMatchSource(PaintManager pm, PaintTeam team, ArenaSpawn first, int slot)
    {
        _pm = pm;
        Team = team;
        _first = first;
        Slot = slot;
    }

    public PaintTeam Team { get; }
    public int Slot { get; }
    public PaintVitals Vitals { get; } = new();
    public bool Offline => false;
    public bool CanControl => _pm.Mine is { Phase: PaintPhase.Countdown or PaintPhase.Playing };
    /// <summary>Locked until the countdown ends, on the game's own clock (<c>ClockSync.SimNow</c>).</summary>
    public bool CanFire => _pm.Mine is { Phase: PaintPhase.Playing } m && ClockSync.SimNow >= m.PlayingAt;
    public PaintTeam TeamOf(long peer) => _pm.Mine?.Find(peer)?.Team ?? PaintTeam.None;

    public ArenaSpawn SpawnFor(ArenaLayout layout, int turn)
    {
        if (turn == 0) return _first;
        var list = Team == PaintTeam.B ? layout.SpawnsB : layout.SpawnsA;
        return list[turn % list.Count];
    }

    /// <summary>The shot is launched from the quantised message and sent; the server flies the same one.</summary>
    public void Fire(PaintPlay play, Vector3 muzzle, Vector3 dir, float charge) => _pm.FireShot(play, Team, muzzle, dir, charge);

    public void Paint(PaintPlay play, in PackedSplat splat) => _pm.Predict(splat);
    public bool EnemyHit(Vector3 a, Vector3 b, out int slot, out float t) => _pm.EnemyAt(a, b, out slot, out t);
    public void Claim(ushort seq, int victim, Vector3 point, int ageSteps) => _pm.ClaimHit(seq, victim, point, ageSteps);
}

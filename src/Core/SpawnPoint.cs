using System.Collections.Generic;
using Godot;
using UnitSport.Terrain;

namespace UnitSport.Core;

/// <summary>
/// Places the camera somewhere worth looking at on startup, and drops it onto the ground
/// once the terrain under it has streamed in.
///
/// The height cannot be resolved at boot: chunks load asynchronously, so the spawn begins
/// at a safe altitude and settles as soon as the ground is known. Without this the camera
/// starts at the world origin, which after a large import is usually empty space.
/// </summary>
public partial class SpawnPoint : Node
{
    /// <summary>
    /// Riddes, in the Rhône valley — the densest part of the originally imported area,
    /// so it has buildings, roads, rail and the river all in view.
    /// </summary>
    public const double DefaultLv95E = 2583250;
    public const double DefaultLv95N = 1113250;

    /// <summary>Default height above ground the spectator settles at, in metres.</summary>
    public const float ViewHeight = 220f;

    /// <summary>Altitude used before the ground is known; above any Swiss summit.</summary>
    private const float PreloadAltitude = 4800f;

    private readonly Node3D _target;
    private readonly IWorldGround _ground;
    private readonly float _arrivalHeight;
    private bool _settled;
    private double _waited;
    private GroundStart? _clear;

    /// <param name="target">Node to move — a camera, or a body.</param>
    /// <param name="chunks">Streamer, asked for the ground height.</param>
    /// <param name="origin">World origin for the LV95 conversion.</param>
    /// <param name="lv95E">Destination easting.</param>
    /// <param name="lv95N">Destination northing.</param>
    /// <param name="arrivalHeight">
    /// Height above ground to settle at. A free camera wants a viewpoint; a walking body
    /// wants to land, so <see cref="Teleporter"/> passes a couple of metres instead.
    /// </param>
    /// <summary>
    /// Whether the ground is still being made round the spawn (an earth world's leaves loading, #1682): the wait goes on
    /// past 15 s while it is, up to <see cref="LoadingWaitS"/>. A generated fill leaf under a village takes 10-45 s on a
    /// busy machine, the first ones the longest.
    /// </summary>
    public Func<bool>? StillLoading { get; init; }

    /// <summary>
    /// Whether ground is still to come under a point (the leaf there not loaded yet, #2365): the wait goes on past 15 s
    /// while it is, up to <see cref="LoadingWaitS"/>, whatever <see cref="StillLoading"/> says. Right after a jump the earth
    /// world reads idle before it has asked for the new place's leaves.
    /// </summary>
    public Func<Vector3, bool>? AwaitsGround { get; init; }

    /// <summary>The longest wait for ground that is still being made.</summary>
    public const double LoadingWaitS = 180;

    public SpawnPoint(Node3D target, IWorldGround ground, WorldOrigin origin,
        double lv95E, double lv95N, float arrivalHeight = ViewHeight)
    {
        _target = target;
        _ground = ground;
        _arrivalHeight = arrivalHeight;
        Name = "SpawnPoint";
        target.GlobalPosition = origin.ToWorld(lv95E, lv95N, PreloadAltitude);

        // A body left with its old velocity would carry the fall it was already in, and its
        // own placement pass must run again at the new location.
        if (target is CharacterBody3D body)
        {
            body.Velocity = Vector3.Zero;
            if (body is UnitSport.Player.FootPlayer player) player.RequestReplacement();
        }
    }

    /// <summary>
    /// The same at a world point (#2039, a place on another body, whose frame the teleporter has just centred on it):
    /// the target starts <see cref="PreloadAltitude"/> over it and settles on the ground there.
    /// </summary>
    public SpawnPoint(Node3D target, IWorldGround ground, Vector3 world, float arrivalHeight = ViewHeight)
    {
        _target = target;
        _ground = ground;
        _arrivalHeight = arrivalHeight;
        Name = "SpawnPoint";
        target.GlobalPosition = new Vector3(world.X, PreloadAltitude, world.Z);
        if (target is CharacterBody3D body)
        {
            body.Velocity = Vector3.Zero;
            if (body is UnitSport.Player.FootPlayer player) player.RequestReplacement();
        }
    }

    /// <summary>
    /// Where this session starts, in LV95 metres: <c>--at E,N</c> wins (every probe and screenshot
    /// run depends on that), then the landing the player picked on the map screen (#515), then
    /// Riddes. <c>--enter</c>'s building stands for a missing <c>--at</c> (#1244).
    /// </summary>
    public static (double E, double N) ParseTarget(WorldLaunch? launch = null) =>
        ParseLv95("--at") ?? Interiors.InteriorManager.EnterLv95() ?? launch?.Landing ?? (DefaultLv95E, DefaultLv95N);

    /// <summary>
    /// Reads an optional "--origin E,N" (LV95 metres) that pins the starting world origin, so
    /// screenshots and timings at fixed world coordinates stay put when the manifest's suggested
    /// origin moves. The floating origin (#185) still moves it from there; <c>ShotRunner</c> maps
    /// its coordinates from this first frame. <c>--enter</c>'s building stands for a missing one (#1244).
    /// </summary>
    public static (double E, double N)? ParseOrigin() => ParseLv95("--origin") ?? Interiors.InteriorManager.EnterLv95();

    /// <summary>
    /// A place flag's value in LV95 notation: <c>E,N</c>, or a latitude and longitude (<c>lat,lon</c> or
    /// <c>geo:lat,lon</c>, #2195), put into LV95 notation for the callers that still carry places so until G2's step D
    /// (<see cref="Net.AdminArgs.TryPlace"/>).
    /// </summary>
    public static (double E, double N)? ParseLv95(string flag)
    {
        var args = CmdArgs.All;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == flag)
            {
                if (Net.AdminArgs.TryLatLon(args[i + 1], out _, out _) && Net.AdminArgs.TryPlace(args[i + 1], out double ge, out double gn))
                    return (ge, gn);
                var parts = args[i + 1].Split(',');
                if (parts.Length == 2
                    && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, inv, out double e)
                    && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, inv, out double n))
                    return (e, n);
                GD.PushWarning($"[spawn] could not read {flag} {args[i + 1]}, expected E,N in LV95 or lat,lon");
            }
        return null;
    }

    /// <summary>
    /// The spawn points in the tree, queued for deletion or not (#2137): the client world asks every frame whether
    /// one of its own is still pending, and finding them by walking its children cost a tenth of its main thread.
    /// </summary>
    public static IReadOnlyList<SpawnPoint> Live => _live;
    private static readonly List<SpawnPoint> _live = new();

    public override void _EnterTree() => _live.Add(this);
    public override void _ExitTree() => _live.Remove(this);

    public override void _Process(double delta)
    {
        // a body on foot is then moved clear of any house or lake it fell into (#1342)
        if (_clear != null)
        {
            if (_clear.Step(delta)) Finish();
            return;
        }
        if (_settled) return;
        _waited += delta;

        if (_ground.TryGetSurface(_target.GlobalPosition, out float ground))
        {
            var p = _target.GlobalPosition;
            _target.GlobalPosition = new Vector3(p.X, ground + _arrivalHeight, p.Z);
            if (_target is CharacterBody3D body) body.Velocity = Vector3.Zero;
            _settled = true;
            GD.Print(System.FormattableString.Invariant($"[spawn] settled at ground {ground:F0} m + {_arrivalHeight:F0} m after {_waited:F1} s"));
            if (_target is UnitSport.Player.FootPlayer { Indoors: false } walker) _clear = new GroundStart(_ground, walker);
            else Finish();
        }
        else if (_waited > 15.0 && (_waited > LoadingWaitS
                     || (StillLoading?.Invoke() != true && AwaitsGround?.Invoke(_target.GlobalPosition) != true)))
        {
            // no terrain here at all — leave the camera high rather than dropping it
            // through empty space, and say so
            GD.PushWarning(System.FormattableString.Invariant($"[spawn] no terrain streamed under the spawn point after {_waited:F0} s; ") +
                           "is it outside the imported tiles?");
            _settled = true;
            QueueFree();
            Teleporter.RaiseArrived();
        }
    }

    private void Finish()
    {
        QueueFree();
        Teleporter.RaiseArrived();
    }
}

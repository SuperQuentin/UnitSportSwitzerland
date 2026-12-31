using Godot;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Gpx;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.Core.Probes;

/// <summary>
/// The verification tools that start in place of a spawn, on a loaded world, in the order they are tried. A new one is one
/// row in <see cref="Table"/> (<c>docs/notes/core/chat-probe.md</c>), which says both whether one runs
/// (<see cref="Requested"/>) and how it starts (<see cref="Run"/>).
/// </summary>
internal static class WorldTools
{
    /// <summary>Where a verification tool wants the streaming anchor: on the <c>--at</c> spot, gone, or left to the tool.</summary>
    private enum ToolAnchor { AtTarget, Dropped, Own }

    /// <summary>A verification tool: whether the command line asks for it, and how it starts (null: started elsewhere).</summary>
    private readonly record struct ToolRun(Func<bool> Requested, ToolAnchor Anchor, Func<ProbeContext, Node>? Start);

    /// <summary>One of the tools places the camera itself: no spawn, a scratch inventory, the pointer left alone.</summary>
    public static bool Requested => Table.Any(t => t.Requested());

    /// <summary>Starts the first tool the command line asks for, once the whole world is built.</summary>
    public static void Run(ProbeContext w, WorldLaunch launch)
    {
        foreach (var tool in Table)
        {
            if (tool.Start == null || !tool.Requested()) continue;
            if (tool.Anchor == ToolAnchor.AtTarget)
            {
                var (e, n) = SpawnPoint.ParseTarget(launch);
                w.Spectator.Position = w.Origin.ToWorld(e, n, 1200);
            }
            else if (tool.Anchor == ToolAnchor.Dropped) w.Ground?.RemoveAnchor(w.Spectator);
            w.Add(tool.Start(w));
            return;
        }
    }

    private static readonly ToolRun[] Table =
    [
        new(() => World.TrafficProbe.ParseArgs().Requested, ToolAnchor.Own, null),   // started by ClientWorld beside the traffic, with its own camera
        new(() => World.BusProbe.ParseArgs().Requested, ToolAnchor.Own, null),   // started by ClientWorld beside the traffic, with its own camera
        // pure analysis: it loads the tiles it needs itself, so it neither waits for streaming
        // nor cares where the spectator is
        new(() => Gpx.Cinema.CinemaProbe.ParseArgs() != null, ToolAnchor.Own, w => new Gpx.Cinema.CinemaProbe(
            Gpx.Cinema.CinemaProbe.ParseArgs()!, w.Origin, w.Streamed, w.Manifest.Tiles.Select(t => t.Id).ToHashSet())),
        new(() => Vehicles.VehicleProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new Vehicles.VehicleProbe(w.Chunks, w.Origin, Vehicles.VehicleProbe.ParseArgs().Shot)),
        new(() => Loot.GatherProbe.ParseArgs().Requested, ToolAnchor.Dropped,
            w => new Loot.GatherProbe(w.Chunks, w.Ground!, w.Origin, w.Gathering, w.Items, Loot.GatherProbe.ParseArgs().Shot)),
        new(() => Birds.BirdProbe.ParseArgs().Requested, ToolAnchor.Dropped,
            w => new Birds.BirdProbe(w.Ground!, w.Origin, w.Birds, w.Items, Birds.BirdProbe.ParseArgs().Shot)),
        new(() => Birds.CootProbe.ParseArgs().Requested, ToolAnchor.Dropped,
            w => new Birds.CootProbe(w.Ground!, w.Origin, w.Birds, Birds.CootProbe.ParseArgs().Shot)),
        // tables only: no terrain wanted, and quitting mid-stream races the tile workers
        new(() => Loot.LootProbe.ParseArgs() != null, ToolAnchor.Dropped, w => new Loot.LootProbe(w.Cache, w.Chunks, Loot.LootProbe.ParseArgs()!.Value)),
        new(() => Interiors.InteriorProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new Interiors.InteriorProbe(w.Ground!, w.Origin, w.Cache, Interiors.InteriorProbe.ParseArgs().Shot)),
        new(() => Interiors.DoorWatchProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new Interiors.DoorWatchProbe(w.Chunks, w.Origin, Interiors.DoorWatchProbe.ParseArgs().Shot)),
        new(() => Interiors.GarageLinkProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new Interiors.GarageLinkProbe(w.Chunks, w.Origin, Interiors.GarageLinkProbe.ParseArgs().Shot)),
        new(() => Birds.BirdStrikeProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new Birds.BirdStrikeProbe(w.Chunks, w.Origin, w.Birds, Birds.BirdStrikeProbe.ParseArgs().Shot)),
        new(() => Combat.CombatProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new Combat.CombatProbe(w.Chunks, w.Origin, Combat.CombatProbe.ParseArgs().Shot)),
        // the shuttle's mission at Geneva, filmed (#1497)
        new(() => ShuttleFilm.Requested, ToolAnchor.AtTarget, w => new ShuttleFilm(w.Chunks, w.Origin)),
        new(() => FlightCheckProbe.ParseArgs() != null, ToolAnchor.AtTarget, w =>
        {
            var f = FlightCheckProbe.ParseArgs()!.Value;
            return new FlightCheckProbe(w.Chunks, w.Origin, f.Kind, f.Shot, w.Ground);
        }),
        new(HitboxProbe.Requested, ToolAnchor.Own, w => new HitboxProbe(w.Chunks, w.Origin)),
        // the earth world on real leaves (#1510): collision, streaming and the re-anchor
        new(Terrain.Earth.EarthCheck.Requested, ToolAnchor.AtTarget, EarthCheckFor),
        // the doors round the start against their buildings, far from Switzerland too (#1799)
        new(() => Interiors.DoorFrameCheck.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new Interiors.DoorFrameCheck(w.Ground!, w.Origin, Interiors.DoorFrameCheck.ParseArgs().Shot)),
        // every drawn door opens: the warden left out those with no doorway inside (#1766)
        new(Interiors.DoorWardenCheck.Requested, ToolAnchor.AtTarget, w => new Interiors.DoorWardenCheck(w.Ground!, w.Origin)),
        // the fill far away (another face, Asia) against the globe round it (#1800)
        new(Terrain.Earth.FarFillCheck.Requested, ToolAnchor.AtTarget, w => new Terrain.Earth.FarFillCheck(w.Ground!, w.Origin,
            () => w.Globe != null && GodotObject.IsInstanceValid(w.Globe) ? w.Globe : null, () => w.Earth != null && w.EarthIdle(), () => w.EarthStatus(),
            () => w.Earth?.Leaves.Pyramid)),
        // G2 D's bar (#1710): no pop at a re-anchor; a long drive and a long flight across many
        new(ReanchorCheck.Requested, ToolAnchor.AtTarget, ReanchorCheckFor),
        new(LongDriveCheck.Requested, ToolAnchor.AtTarget, w => new LongDriveCheck(w.Ground!, w.Origin, w.Earth == null ? null : w.Earth.Leaves.RoadsOf)),
        new(LongFlightCheck.Requested, ToolAnchor.AtTarget, w => new LongFlightCheck(w.Ground, w.Origin)),
        // the spectator's view across many turning re-anchors: level, no snap at the next look (#1800)
        new(SpectatorTurnCheck.Requested, ToolAnchor.AtTarget, w => new SpectatorTurnCheck(w.Spectator, w.Origin)),
        // the player's own camera across the earth ground's re-anchor, on foot and in a car (#1763)
        new(ReanchorCamCheck.Requested, ToolAnchor.AtTarget, w => new ReanchorCamCheck(w.Ground!, w.Origin)),
        new(SyncProbe.Requested, ToolAnchor.AtTarget, w => new SyncProbe(w.Chunks, w.Origin)),
        new(MantleProbe.Requested, ToolAnchor.AtTarget, w => new MantleProbe(w.Ground!, w.Origin)),
        new(SlopeWalkProbe.Requested, ToolAnchor.AtTarget, w => new SlopeWalkProbe(w.Ground!, w.Earth == null ? w.Chunks : null, w.Origin)),
        // a player on foot along given places, whether one gets there (#3383)
        new(WayWalkProbe.Requested, ToolAnchor.AtTarget, w => new WayWalkProbe(w.Ground!, w.Origin)),
        // the far horizon at its corners, across origin shifts (#1429)
        new(Terrain.HorizonCheck.Requested, ToolAnchor.AtTarget, w => new Terrain.HorizonCheck(w.Chunks, w.Origin)),
        new(Terrain.SpaceBandCheck.Requested, ToolAnchor.AtTarget, w => new Terrain.SpaceBandCheck(w.Chunks, w.Origin)),
        // the ground gameplay asks, against the streamer's own answers, and its cost (#1532)
        // the real shooting ranges' layout, models and placement on the fixture's tiles (#2407)
        new(ShootingRange.RangeCheck.Requested, ToolAnchor.AtTarget, w =>
        {
            if (!ShootingRange.RangeRayCheck.Requested()) return new ShootingRange.RangeCheck(w.Ground!, w.Origin);
            w.FreeSpectator();
            return new ShootingRange.RangeRayCheck(w.Ground!, w.Origin, w.Spectator,
                () => w.Earth != null ? w.EarthIdle() : w.Chunks.SettledNear(w.Spectator.GlobalPosition, 2) && w.Chunks.CompleteNear(w.Spectator.GlobalPosition, 2),
                p => w.Earth == null || w.Earth.IsReal(Terrain.Format.CubeKey.FromEcef(p, Terrain.Leaves.LeafFrames.LeafLevel)));
        }),
        new(Terrain.WorldGroundCheck.Requested, ToolAnchor.AtTarget, w => new Terrain.WorldGroundCheck(w.Ground!, w.Chunks, w.Earth, w.Origin)),
        // a GPX course drawn and run where it belongs, across origin shifts (#1429)
        new(Gpx.GpxCheck.Requested, ToolAnchor.AtTarget, w => new Gpx.GpxCheck(w.Ground!, w.Origin)),
        // the replay mode itself, its route survey, road snap and export, on the world's ground (#1752)
        new(Gpx.ReplayCheck.Requested, ToolAnchor.AtTarget, w => new Gpx.ReplayCheck(w.Ground!, w.Origin, () => w.Gpx(),
            path => { w.Gpx()!.Load(path); w.EnterMode(GameMode.GpxReplay); })),
        new(VoidProbe.Requested, ToolAnchor.AtTarget, w => new VoidProbe(w.Ground!, w.Origin)),
        new(() => RoadPerfProbe.ParseArgs() != null, ToolAnchor.Own, w =>
        {
            var roadPerf = RoadPerfProbe.ParseArgs()!.Value;
            return new RoadPerfProbe(roadPerf.Dir, roadPerf.Label);
        }),
        new(RoadStandProbe.Requested, ToolAnchor.AtTarget, w => new RoadStandProbe(w.Chunks, w.Origin)),
        new(() => DriveProbe.ParseArgs().Requested, ToolAnchor.AtTarget, w =>
        {
            var d = DriveProbe.ParseArgs();
            return new DriveProbe(w.Chunks, w.Origin, d.Shot, d.Car, d.Seconds, w.Ground) { LeafRoads = w.Earth == null ? null : w.Earth.Leaves.RoadsOf };
        }),
        new(() => World.ArrivalProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new World.ArrivalProbe(w.Chunks, w.Origin, World.ArrivalProbe.ParseArgs().Prefix)),
        new(() => World.TreeCheck.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new World.TreeCheck(w.Ground!, w.Origin, World.TreeCheck.ParseArgs().Shot)),
        // the trees on the ground, drawn and as their tiles hold them, before and after a flight across re-anchors (#1776)
        new(() => World.TreeSeatCheck.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new World.TreeSeatCheck(w.Ground!, w.Origin, World.TreeSeatCheck.ParseArgs().Shot)),
        new(() => TruckProbe.Requested, ToolAnchor.AtTarget, w => new TruckProbe(w.Chunks, w.Origin)),
        // the pit of a building site driven, walked and dropped into (#619)
        new(() => Terrain.Construction.PitCheck.Requested, ToolAnchor.AtTarget, w => new Terrain.Construction.PitCheck(w.Chunks, w.Origin, w.Ground, w.Earth)),
        // the fun course's ski slope and marina boats, on either frame (#1735)
        new(World.Snow.PisteCheck.Requested, ToolAnchor.AtTarget, w => new World.Snow.PisteCheck(w.Ground!, w.Origin, World.Snow.PisteCheck.ParseArgs().Shot)),
        new(() => Terrain.ParkingProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new Terrain.ParkingProbe(w.Chunks, w.Origin, Terrain.ParkingProbe.ParseArgs().Shot, w.Ground)),
        new(() => Vehicles.WakeProbe.ParseArgs().Requested, ToolAnchor.AtTarget,
            w => new Vehicles.WakeProbe(w.Chunks, w.Origin, Vehicles.WakeProbe.ParseArgs().Shot, w.Ground)),
        // the anchor on the spawn, so the tile under the rider arrives with collision: without
        // it the probe drops through an empty world and measures gravity
        // creative flight with the boost held, frame times and what the earth world spent in the worst (#1773)
        new(() => CreativeFlyProbe.Requested, ToolAnchor.AtTarget, w => new CreativeFlyProbe(w.Ground, w.Origin, w.Earth)),
        new(() => RideProbe.ParseArgs() != null, ToolAnchor.AtTarget, w =>
        {
            var r = RideProbe.ParseArgs()!.Value;
            return new RideProbe(w.Chunks, w.Origin, r.Kind, r.Seconds, r.Shot, w.Ground);
        }),
        new(() => TunnelProbe.ParseArgs() != null, ToolAnchor.Own, w =>
        {
            var probe = TunnelProbe.ParseArgs()!;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            double e = double.Parse(probe[0], inv), n = double.Parse(probe[1], inv);
            // park the anchor on the portal so its chunk streams in with collision
            w.Spectator.Position = w.Origin.ToWorld(e, n, 1200);
            return new TunnelProbe(w.Chunks, w.Origin, e, n, double.Parse(probe[2], inv));
        }),
        new(() => Terrain.WaterProbe.ParseArgs() != null, ToolAnchor.Own, w =>
        {
            var p = Terrain.WaterProbe.ParseArgs()!;
            // the anchor on the point, so its tile streams in with collision
            w.Spectator.Position = w.Origin.ToWorld(p[0], p[1], 1200);
            return new Terrain.WaterProbe(w.Ground!, w.Origin, p[0], p[1], p[2], p.Length > 3 ? p[3] : 0);
        }),
        new(() => World.SkyShot.ParseArgs() != null, ToolAnchor.Own, w =>
        {
            // the sun, the moon or the light's direction from a height (#1798)
            var s = World.SkyShot.ParseArgs()!;
            w.FreeSpectator();
            return new World.SkyShot(w.Spectator, w.Origin, s[0],
                float.Parse(s[1], System.Globalization.CultureInfo.InvariantCulture), s[2]);
        }),
        new(() => World.TerminatorCheck.Requested, ToolAnchor.Own, w =>
        {
            // the terminator, the sky and north from 400 and 20,000 km against NOAA (#1845)
            w.FreeSpectator();
            return new World.TerminatorCheck(w.Spectator, w.Origin, () => w.Earth == null || w.EarthIdle());
        }),
        new(() => FlightProbe.ParseArgs() != null, ToolAnchor.Own, w =>
        {
            var fly = FlightProbe.ParseArgs()!;
            // --flyinput flies it by its own controls (#1796)
            if (!CmdArgs.Has("--flyinput")) w.FreeSpectator();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return new FlightProbe(w.Spectator, w.Chunks,
                new Vector3(float.Parse(fly[0], inv), float.Parse(fly[1], inv), float.Parse(fly[2], inv)),
                float.Parse(fly[3], inv), float.Parse(fly[4], inv), double.Parse(fly[5], inv))
            { Status = () => w.EarthStatus() };
        }),
        // the globe's pops on a climb from the ground to orbit (#1656)
        new(() => World.GlobeClimb.ParseArgs() != null, ToolAnchor.Own, w =>
        {
            var c = World.GlobeClimb.ParseArgs()!;
            w.FreeSpectator();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return new World.GlobeClimb(w.Spectator, w.Origin, double.Parse(c[0], inv), double.Parse(c[1], inv), double.Parse(c[2], inv))
            {
                HoldS = c.Length > 3 ? double.Parse(c[3], inv) : World.GlobeClimb.DefaultHoldS,
            };
        }),
        new(() => StreetFlight.ParseArgs() != null, ToolAnchor.Own, w =>
        {
            var (speed, seconds) = StreetFlight.ParseArgs()!.Value;
            w.FreeSpectator();
            return new StreetFlight(w.Spectator, w.Chunks, w.Origin, speed, seconds);
        }),
#if TRAILER
        // the trailer (#706): stages and films its shots, moving the spectator camera from place to place
        new(() => Trailer.TrailerDirector.Requested, ToolAnchor.Own, w =>
        {
            w.FreeSpectator();
            return new Trailer.TrailerDirector(w.Spectator, w.Chunks, w.Origin)
            {
                RunCommand = line => w.Chat()?.Send(line),
                // under --frame earth the real ground is the leaf store's (#2294: a film abroad has no LV95 tiles)
                Leaves = w.Earth?.Store,
                WorldGround = w.Earth?.Ground,
                GroundIdle = w.Earth != null ? w.EarthIdle : null,
                GroundStatus = w.Earth != null ? w.EarthStatus : null,
            };
        }),
#endif
        new(() => ShotRunner.ParseArgs() != null, ToolAnchor.Own, w =>
        {
            var shot = ShotRunner.ParseArgs()!;
            w.FreeSpectator();
            // InvariantCulture: this project is developed on a fr-CH machine where the
            // default decimal separator would reject "1500.5"
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return new ShotRunner(w.Spectator,
                new Vector3(float.Parse(shot[0], inv), float.Parse(shot[1], inv), float.Parse(shot[2], inv)),
                float.Parse(shot[3], inv), float.Parse(shot[4], inv), double.Parse(shot[5], inv), shot[6])
            {
                Origin = w.Origin,
                // settled on the tiles, not a fixed time (#924), as the trailer director stages
                TilesComplete = at => w.Earth != null ? w.EarthIdle() : (w.Chunks.SettledNear(at, 3) && w.Chunks.CompleteNear(at, 3)),
                TilesStatus = () => w.EarthStatus(),
                RoomsMissing = Airports.Terminal.AirportTerminals.RoomsMissing,
                RoomsStatus = Airports.Terminal.AirportTerminals.RoomsStatus,
            };
        }),
        // --oldphoto (#2639): a queue of one, from an old photo's stand
        new(() => ShotRunner.ParseQueueArg() != null || OldPhotoShot.Requested != null, ToolAnchor.Own, w =>
        {
            w.FreeSpectator();
            var runner = ShotRunner.ForQueue(w.Spectator, ShotRunner.ParseQueueArg() ?? OldPhotoShot.Queue(OldPhotoShot.Requested!, w.Origin), w.Origin);
            runner.GroundHeight = at => w.Ground is { } gr && gr.TryGetSurface(at, out float h) ? h : null;
            runner.TilesComplete = at => w.Earth != null ? w.EarthIdle() : (w.Chunks.SettledNear(at, 3) && w.Chunks.CompleteNear(at, 3));
            runner.TilesStatus = () => w.EarthStatus();
            runner.RoomsMissing = Airports.Terminal.AirportTerminals.RoomsMissing;
            runner.RoomsStatus = Airports.Terminal.AirportTerminals.RoomsStatus;
            runner.RunCommand = line => w.Chat()?.Send(line);
            runner.SpawnPuppet = spec => Movie.FilmPuppet.Spawn(w.World, w.Origin, spec);
            return runner;
        }),
    ];

    /// <summary>
    /// <c>--earthcheck</c>: on a fixture course along its longest reach from the start, 300 m into the leaves' margin
    /// (on <c>straight</c> past the 3 km re-anchor), at 60 m/s; on a region north-east for 4.5 km.
    /// </summary>
    private static Terrain.Earth.EarthCheck EarthCheckFor(ProbeContext w)
    {
        if (w.Earth?.Leaves.IsFixture != true || Systems.FixtureCourse is not { } name || Terrain.Fixture.FixtureCourse.Create(name) is not { } course)
            return new Terrain.Earth.EarthCheck(w.Ground!, w.Origin) { Earth = w.Earth, Source = w.WorldSource() };
        var (minX, minY, maxX, maxY) = course.Bounds(0);
        // course metres east and north; the world's x east, -z north
        var (reach, dir) = new[] { (maxX, Vector3.Right), (-minX, Vector3.Left), (maxY, Vector3.Forward), (-minY, Vector3.Back) }.MaxBy(r => r.Item1);
        return new Terrain.Earth.EarthCheck(w.Ground!, w.Origin) { Earth = w.Earth, Source = w.WorldSource(), ExpectTown = false, Direction = dir, TravelM = (float)reach + 300f, LegM = (float)reach + 300f, Speed = 60f };
    }

    /// <summary>
    /// <c>--reanchorcheck</c> (#1710): on a fixture course along its longest reach from the start (legs that long, 200 m
    /// short of its end); on a region north-east, in 3 km legs.
    /// </summary>
    private static ReanchorCheck ReanchorCheckFor(ProbeContext w)
    {
        if (w.Earth?.Leaves.IsFixture != true || Systems.FixtureCourse is not { } name || Terrain.Fixture.FixtureCourse.Create(name) is not { } course)
            return new ReanchorCheck(w.Ground!, w.Origin);
        var (minX, minY, maxX, maxY) = course.Bounds(0);
        var (reach, dir) = new[] { (maxX, Vector3.Right), (-minX, Vector3.Left), (maxY, Vector3.Forward), (-minY, Vector3.Back) }.MaxBy(r => r.Item1);
        return new ReanchorCheck(w.Ground!, w.Origin) { Direction = dir, LegM = Mathf.Max(500f, (float)reach - 200f) };
    }
}

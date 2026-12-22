using System.IO;

namespace UnitSport.World.Coasters;

/// <summary>
/// Blue Fire (#2585): the launched coaster by Mack Rides at Europa-Park, 2009. The plan is the real one from
/// OpenStreetMap, the heights are solved from the published figures and the physics (<c>tools/coasters/solve_blue_fire.py</c>):
/// 1,056 m, 38 m high, a 32 m loop, 0 to 100 km/h in 2.5 s, four inversions, 3.8 g at most (here 1,060, 38.2 and 33.1 m).
/// </summary>
public static class BlueFire
{
    /// <summary>From the rails up to the heartline, m (as the solver's).</summary>
    public const float Heart = 1.15f;

    /// <summary>Where the train's middle stands: in the station, and before the launch, m of heartline.</summary>
    public const double StationAt = 936, LaunchAt = 9;

    /// <summary>The platform's stretch, m of heartline.</summary>
    public const double PlatformFrom = 926.5, PlatformTo = 945.5;

    /// <summary>The four inversions and the two crests, m of heartline, for the tests and the shots.</summary>
    public const double TopAt = 139, LoopAt = 281, CorkscrewAt = 526, SecondCorkscrewAt = 617, RollAt = 788;

    public const float LaunchSpeed = 100 / 3.6f;

    public static readonly CoasterTrainSpec Train = new(Cars: 5, CarPitch: 2.55f, RowPitch: 1.1f, Mass: 10000f, DragArea: 3.9f, RollingFriction: 0.006f);

    public static readonly CoasterZone[] Zones =
    [
        new(CoasterDrive.Launch, LaunchAt - 1, 62, LaunchSpeed, 11.3),
        new(CoasterDrive.Brake, 449, 472, 9, 7),             // the block brake half way
        new(CoasterDrive.Brake, 862, 913, 3, 9),             // the final brakes
        new(CoasterDrive.Tyres, 904, LaunchAt, 3, 1.2),      // through the station and round to the launch
    ];

    private static CoasterTrack? _track;
    private static CoasterTimetable? _timetable;

    public static CoasterTrack Track => _track ??= Load();

    public static CoasterTimetable Timetable => _timetable ??= new CoasterTimetable(new CoasterRun(Track, Train, Zones, StationAt, (LaunchAt, 4)), trains: 2, dwell: 25);

    private static List<CoasterSupport>? _supports;

    /// <summary>Its supports, none on the station or in the way up to it.</summary>
    public static IReadOnlyList<CoasterSupport> Supports => _supports ??= CoasterSupports.Place(Track, foot =>
        CoasterStation.Covers(CoasterStation.Frame(Track, StationAt).AffineInverse() * foot));

    private static CoasterTrack Load()
    {
        using var stream = typeof(BlueFire).Assembly.GetManifestResourceStream("blue_fire.tsv") ?? throw new FileNotFoundException("blue_fire.tsv is not in the assembly");
        using var reader = new StreamReader(stream);
        return CoasterTrack.Read(reader, Heart);
    }
}

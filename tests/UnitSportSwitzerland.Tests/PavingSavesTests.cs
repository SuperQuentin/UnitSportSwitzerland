using System.Text.Json.Nodes;
using UnitSport.Core;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The players' saves under the town paving's grade (#2673): a file from before it moves once, its untouched copy is kept as
/// <c>.pregrade</c> and never overwritten, and a launch with the grade off neither moves nor marks it. The load below follows
/// the same steps as <c>Structures.Load</c> and <c>PlacedObjects.Load</c>.
/// </summary>
public class PavingSavesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pavingsaves-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    // a save from before the grade: no "pavingGraded", two objects
    private const string Old = "{\n  \"version\": 3,\n  \"objects\": [ { \"alt\": 400.0 }, { \"alt\": 402.5 } ]\n}";

    public PavingSavesTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "server.json");
        File.WriteAllText(_path, Old);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // the stores' load: follow when the grade is on and the file not marked, the copy first; written back when moved
    private (int Moved, string Log) Load(bool gradeOn, float lift = 0.3f)
    {
        var root = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        bool saved = root["pavingGraded"]?.GetValue<bool>() ?? false;
        bool follow = PavingSaves.MustFollow(saved, gradeOn) && PavingSaves.KeepOriginal(_path);
        bool graded = follow || saved;
        int moved = 0;
        float most = 0;
        var objects = root["objects"]!.AsArray();
        if (follow)
            foreach (var o in objects)
            {
                o!["alt"] = o["alt"]!.GetValue<double>() + lift;
                moved++;
                most = Math.Max(most, lift);
            }
        string log = follow ? PavingSaves.Report("object(s)", moved, objects.Count, most, true, _path) : "";
        if (follow)
        {
            root["pavingGraded"] = graded;
            File.WriteAllText(_path, root.ToJsonString());
        }
        return (moved, log);
    }

    [Fact]
    public void A_save_from_before_the_grade_moves_once_and_its_original_is_kept()
    {
        var first = Load(gradeOn: true);
        var second = Load(gradeOn: true);
        Assert.Equal(2, first.Moved);
        Assert.Equal(0, second.Moved);
        Assert.Equal("2 of 2 object(s) moved with the graded town paving (#2673), at most 30 cm; the file as it was kept as server.json.pregrade", first.Log);
        var alts = JsonNode.Parse(File.ReadAllText(_path))!["objects"]!.AsArray().Select(o => o!["alt"]!.GetValue<double>()).ToArray();
        Assert.Equal(400.3, alts[0], 3);
        Assert.Equal(402.8, alts[1], 3);
        Assert.Equal(Old, File.ReadAllText(_path + PavingSaves.BackupSuffix));
    }

    [Fact]
    public void The_kept_copy_is_never_overwritten()
    {
        File.WriteAllText(_path + PavingSaves.BackupSuffix, "an older copy");
        Load(gradeOn: true);
        Assert.Equal("an older copy", File.ReadAllText(_path + PavingSaves.BackupSuffix));
    }

    [Fact]
    public void With_the_grade_off_a_save_is_neither_moved_nor_marked()
    {
        var off = Load(gradeOn: false);
        Assert.Equal(0, off.Moved);
        Assert.Equal(Old, File.ReadAllText(_path));
        Assert.False(File.Exists(_path + PavingSaves.BackupSuffix));
        // a store started with the grade off writes its saves unmarked, so a later graded launch still moves them
        Assert.False(PavingSaves.GradedAfter(savedGraded: false, gradeOn: false));
        Assert.True(PavingSaves.GradedAfter(savedGraded: true, gradeOn: false));
        Assert.Equal(2, Load(gradeOn: true).Moved);
    }

    [Fact]
    public void No_copy_no_move()
    {
        Assert.False(PavingSaves.KeepOriginal(Path.Combine(_dir, "missing.json")));
        Assert.False(PavingSaves.MustFollow(savedGraded: true, gradeOn: true));
    }
}

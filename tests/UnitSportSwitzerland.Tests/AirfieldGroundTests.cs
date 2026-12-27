using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What is laid on an airport's ground follows it when a terminal lays its own there later (#3062).</summary>
[Collection(UnitSport.Tests.FixtureWorld.Collection)] // shares TerminalGround with TerminalPlaceTests
public class AirfieldGroundTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void PaintLaidBeforeATerminalIsOutdatedByItsGround()
    {
        var (p, plan) = PlannedTerminals.Airport("CYXU").Terminals.Single();
        const int bits = 9;
        int n = (1 << bits) + 1;
        // the data's own ground, 0.3 m over the terminal's floor, as it was before Geneva's gate B43
        CubeTile Raw(CubeKey key) => new() { Key = key, Bits = bits, Heights = Enumerable.Repeat((float)p.Floor + 0.3f, n * n).ToArray() };
        var held = new Dictionary<CubeKey, CubeTile>();
        CubeTile Heights(CubeKey key)
        {
            if (held.TryGetValue(key, out var tile)) return tile;
            var leaf = new CubeLeafContent { Key = key, Heights = Raw(key) };
            TerminalGround.Dress(leaf);
            return held[key] = leaf.Heights!;
        }
        // round the walls, 4 m off
        var round = new List<SitePoint>();
        var frame = p.Site.Frame();
        for (float x = p.Outline.Min.X - 4; x <= p.Outline.Max.X + 4; x += 2)
            for (float z = p.Outline.Min.Y - 4; z <= p.Outline.Max.Y + 4; z += 2)
            {
                var at = new Vector2(x, z);
                if (p.Outline.Contains(at) || p.Outline.EdgeDistance(at) is < 1 or > 4) continue;
                var (sx, _, sz) = frame.ToLocal(p.Frame.ToEcef(x, 0, z));
                round.Add(new SitePoint(sx, -sz));
            }
        Assert.True(round.Count > 100);
        var changes = new LeafChanges();
        (List<Vector3> On, LeafRead Read) Lay()
        {
            var survey = new AirfieldSurvey(p.Site, Heights, changes);
            var on = round.Select(q => survey.At(q)).ToList();
            Assert.Equal(0, survey.Missing);
            return (on, survey.Read);
        }
        try
        {
            var before = Lay();
            Assert.False(before.Read.Outdated);

            // the terminal stands: its leaves are let go of and read anew
            TerminalGround.Add(p, plan!);
            var leaves = TerminalGround.Leaves(p, LeafFrames.LeafLevel);
            foreach (var key in leaves) held.Remove(key);
            changes.Mark(leaves);
            Assert.True(before.Read.Outdated);

            var after = Lay();
            Assert.False(after.Read.Outdated);
            float most = before.On.Zip(after.On).Max(o => o.First.Y - o.Second.Y);
            output.WriteLine($"{round.Count} points, the old paint up to {most:F2} m over the terminal's ground");
            Assert.True(most > 0.2f);
        }
        finally { TerminalGround.Clear(); }
    }

    [Fact]
    public void OnlyALeafThatWasReadOutdatesIt()
    {
        CubeKey Leaf(double lat) => CubeKey.FromEcef(Ellipsoid.Wgs84.ToEcef(new Geodetic(lat, 6, 0)), LeafFrames.LeafLevel);
        var changes = new LeafChanges();
        changes.Mark([Leaf(46)]);
        var read = new LeafRead(changes, changes.Count, [Leaf(46), Leaf(47)]);
        Assert.False(read.Outdated);
        changes.Mark([Leaf(48)]);
        changes.Mark([]);
        Assert.False(read.Outdated);
        changes.Mark([Leaf(47)]);
        Assert.True(read.Outdated);
        read = new LeafRead(changes, changes.Count, [Leaf(46)]);
        Assert.False(read.Outdated);
        changes.MarkAll();
        Assert.True(read.Outdated);
        Assert.False(new LeafRead(changes, changes.Count, [Leaf(47)]).Outdated);
    }
}

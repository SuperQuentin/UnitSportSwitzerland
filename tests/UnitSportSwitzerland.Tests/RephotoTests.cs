using System;
using System.Linq;
using UnitSport.Adventure;
using UnitSport.Adventure.Rewards;
using UnitSport.Adventure.Story;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The rephotography judge and its guides (#2639, <c>docs/notes/adventure/rephotography.md</c>).</summary>
public class RephotoTests
{
    /// <summary>A peak 5 km north and 700 m up, seen from the middle of the plain.</summary>
    private static readonly OldPhoto Photo = Make(1f);

    private static OldPhoto Make(float zoom) => new("test", "Test", 1957, 2600000, 1200000, 0, 8, zoom, 2600000, 1205000, 1200, "A peak");

    private static PhotoVerdict Shot(OldPhoto p, double e = 2600000, double n = 1200000, float yaw = 0, float pitch = 8, float? fov = null, Func<double, double, float?>? ground = null) =>
        Rephoto.Judge(p, e, n, 502, yaw, pitch, fov ?? p.Fov, ground ?? ((_, _) => 500));

    [Fact]
    public void The_right_place_and_framing_is_the_photo() => Assert.Equal(PhotoVerdict.Taken, Shot(Photo));

    [Fact]
    public void A_few_steps_off_counts_and_twenty_metres_do_not()
    {
        Assert.Equal(PhotoVerdict.Taken, Shot(Photo, e: 2600005, n: 1200005));
        Assert.Equal(PhotoVerdict.NotThere, Shot(Photo, e: 2600020));
        Assert.Equal(PhotoVerdict.NotThere, Shot(Photo, n: 1200120));   // well inside an ordinary photo spot's 150 m
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    [InlineData(5f)]
    public void The_framing_has_a_thumbsticks_slack_and_no_more(float zoom)
    {
        var p = Make(zoom);
        float slack = Rephoto.SlackDeg(p);
        Assert.InRange(slack, 1.8f, 6f);
        foreach (int side in new[] { -1, 1 })
        {
            Assert.Equal(PhotoVerdict.Taken, Shot(p, yaw: side * slack * 0.95f));
            Assert.Equal(PhotoVerdict.Taken, Shot(p, pitch: 8 + side * slack * 0.95f));
            Assert.Equal(PhotoVerdict.OffTarget, Shot(p, yaw: side * slack * 1.1f));
            Assert.Equal(PhotoVerdict.OffTarget, Shot(p, pitch: 8 + side * slack * 1.1f));
        }
        Assert.Equal(PhotoVerdict.OffTarget, Shot(p, yaw: 180));
    }

    [Fact]
    public void Another_lens_is_refused_and_an_easing_one_is_not()
    {
        foreach (float mine in OldPhoto.Lenses)
            foreach (float asked in OldPhoto.Lenses)
                Assert.Equal(mine == asked ? PhotoVerdict.Taken : PhotoVerdict.OffZoom, Shot(Make(asked), fov: OldPhoto.FovOf(mine)));
        Assert.Equal(PhotoVerdict.Taken, Shot(Photo, fov: Photo.Fov * 0.95f));
    }

    [Fact]
    public void A_ridge_in_the_way_is_refused() =>
        Assert.Equal(PhotoVerdict.Blocked, Shot(Photo, ground: (_, n) => n is > 1202000 and < 1202200 ? 1500 : 500));

    [Fact]
    public void The_guides_point_to_the_stand_and_the_view()
    {
        // 50 m south of the stand looking east: it lies to the left, and so does the picture
        var a = Rephoto.Aim(Photo, 2600000, 1199950, 90, 0, Photo.Fov);
        Assert.Equal(50, a.Metres, 1);
        Assert.InRange(a.ToStand, -92, -88);
        Assert.Equal(-90, a.Turn, 3);
        Assert.Equal(8, a.Tilt, 3);
        Assert.False(a.Match);
        // zoomed out against a 2x picture: zoom in by two
        Assert.Equal(2, Rephoto.Aim(Make(2f), 2600000, 1200000, 0, 8, OldPhoto.LensFov).ZoomOff, 3);
    }

    [Fact]
    public void It_warms_all_the_way_in()
    {
        float last = -1;
        foreach (double d in new double[] { 400, 300, 250, 120, 60, 30, 15, 9 })
        {
            float w = Rephoto.Aim(Photo, 2600000 + d, 1200000, 0, 8, Photo.Fov).Warmth;
            Assert.True(d >= Rephoto.GhostRange ? w == 0 : w > last, $"{d} m: {w}");
            last = w;
        }
        Assert.True(last < 1);
        Assert.Equal(1, Rephoto.Aim(Photo, 2600007, 1200000, 0, 8, Photo.Fov).Warmth);
    }

    [Fact]
    public void Every_old_photo_that_ships_can_be_taken()
    {
        Assert.Equal(OldPhotos.All.Length, OldPhotos.All.Select(p => p.Id).Distinct().Count());
        Assert.All(OldPhotos.All, p =>
        {
            Assert.Matches("^[a-z0-9-]+$", p.Id);
            Assert.InRange(p.Year, 1850, 2025);
            Assert.InRange(p.Radius, 4, 25);
            Assert.InRange(p.Slack, 0.5f, 2f);
            Assert.Contains(p.Zoom, OldPhoto.Lenses);
            Assert.True(p.Caption.Length > 0, $"{p.Id} has no caption");
            Assert.Same(p, OldPhotos.Resolve(p.SpotId));
            Assert.True(Math.Sqrt(p.Hunt.East * p.Hunt.East + p.Hunt.North * p.Hunt.North) < Rephoto.GhostRange, $"{p.Id}: the search leaves the stand outside the ghost's reach");
            // its own framing holds its target: an eye as high as the target's line asks
            double dist = Math.Sqrt(Math.Pow(p.TargetE - p.StandE, 2) + Math.Pow(p.TargetN - p.StandN, 2));
            float eye = (float)(p.TargetAlt - dist * Math.Tan(p.Pitch * Math.PI / 180));
            Assert.Equal(PhotoVerdict.Taken, Rephoto.Judge(p, p.StandE, p.StandN, eye, p.Heading, p.Pitch, p.Fov, (_, _) => null));
        });
        Assert.Null(OldPhotos.Resolve("old:nowhere"));
    }

    [Fact]
    public void The_step_is_done_by_its_own_photo_alone()
    {
        var step = new RephotoStep(Photo with { Hunt = (100, -50) });
        Assert.True(step.Matches(new Rephotographed(1, "k", "test")));
        Assert.False(step.Matches(new Rephotographed(1, "k", "other")));
        Assert.False(step.Matches(new PhotoTaken(1, "k", "old:test", null)));
        var area = Assert.IsType<AreaTarget>(step.Target);
        Assert.Equal((2600100, 1199950, Rephoto.GhostRange), (area.E, area.N, area.RadiusM));
    }

    [Fact]
    public void The_reveal_goes_from_then_to_now_and_rests_between()
    {
        Assert.Equal(1, PairReveal.SplitAt(0));
        Assert.Equal(1, PairReveal.SplitAt(PairReveal.Hold));
        Assert.Equal(0.5f, PairReveal.SplitAt(PairReveal.Hold + PairReveal.Wipe / 2), 3);
        Assert.Equal(0, PairReveal.SplitAt(PairReveal.Hold + PairReveal.Wipe + PairReveal.Rest / 2));
        Assert.Equal(0.5f, PairReveal.SplitAt(PairReveal.Seconds + 5));
        for (float t = PairReveal.Hold; t < PairReveal.Hold + PairReveal.Wipe; t += 0.05f)
            Assert.True(PairReveal.SplitAt(t + 0.05f) <= PairReveal.SplitAt(t));
    }

    [Fact]
    public void Every_refusal_says_something()
    {
        foreach (var v in Enum.GetValues<PhotoVerdict>())
            Assert.Equal(v == PhotoVerdict.Taken, Rephoto.Why(v).Length == 0);
    }

    /// <summary>A missing picture would show the checks' drawn hill to players.</summary>
    [Trait("Reads", "Repo")]
    [Fact]
    public void Every_old_photo_has_its_picture()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        foreach (var p in OldPhotos.All)
        {
            string file = System.IO.Path.Combine(dir!.FullName, "assets", "adventure", "oldphotos", p.Id + ".jpg");
            Assert.True(System.IO.File.Exists(file), $"no picture for {p.Id}: tools/oldphoto.sh {p.Id}");
            Assert.True(System.IO.File.Exists(file + ".import"), $"{p.Id}.jpg was never imported");
        }
    }

    /// <summary>
    /// A host who quits during then and now has the photo settled on the way out. As the last step it would complete the mission
    /// for a peer already gone, whose items are then lost: a step that always plays must follow.
    /// </summary>
    [Fact]
    public void An_old_photo_is_never_a_missions_last_step()
    {
        int seen = 0;
        foreach (var mission in StoryCatalog.Main.Missions.Concat(StoryTestChain.Make(2600000, 1200000).Missions))
            for (int i = 0; i < mission.Steps.Length; i++)
            {
                if (mission.Steps[i] is not RephotoStep) continue;
                seen++;
                Assert.True(mission.Steps.Skip(i + 1).Any(s => (s.When is null || s.When == mission.Steps[i].When) && s is not RephotoStep), $"{mission.Id}: nothing always plays after its old photo");
            }
        Assert.True(seen > 0, "the test chain has an old photo");
    }
}

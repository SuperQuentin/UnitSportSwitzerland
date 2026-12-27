using UnitSport.Audio.Cd;
using UnitSport.Concert;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#3058: the cameras that look out at the crowd are taken only when something happens there.</summary>
public class ShotPickerTests
{
    private static readonly ShowSection[] Sections = { ShowSection.Calm, ShowSection.Groove, ShowSection.Chorus, ShowSection.Peak };
    private static readonly uint[] Seeds = { 1u, 5u, 77u, 90210u, 0xDEADBEEF };
    private const int Cuts = 4000;

    /// <summary>The show's twelve rigs, as <c>CameraRig.For</c> orders them: 6 the crowd camera and 10 the artist's eyes look out.</summary>
    private static ShotRigs Rigs(params int[] operated)
    {
        float inf = float.PositiveInfinity;
        var r = new ShotRigs
        {
            Count = 12,
            MinView = new[] { 2.4f, 0.4f, 1.0f, 1.2f, 0.5f, 0.3f, inf, inf, inf, inf, inf, 0.3f },
            Operated = new bool[12], Wide = new bool[12], Crowd = new bool[12],
        };
        r.Wide[7] = r.Wide[8] = r.Wide[9] = true;
        r.Crowd[6] = r.Crowd[10] = true;
        foreach (int o in operated) r.Operated[o] = true;
        return r;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_nothing_happening_no_cut_looks_at_the_crowd(bool led)
    {
        var rigs = Rigs();
        // every rig that can film the lead is behind them or too far: the last resorts too
        var lost = Rigs();
        lost.Off = new float[lost.Count * 3];
        System.Array.Fill(lost.Off, float.PositiveInfinity);
        System.Array.Fill(lost.Wide, false);
        foreach (uint seed in Seeds)
            foreach (var s in Sections)
                foreach (var r in new[] { rigs, lost })
                    for (int c = -4; c < Cuts; c++)
                    {
                        var shot = ShotPicker.Pick(c, seed, s, led, SongFeel.Joyful, c % 3 == 0 ? 1f : 0f, r);
                        Assert.False(r.AtCrowd(shot.Cam), $"seed {seed} {s} cut {c}: camera {shot.Cam}");
                    }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_crowd_event_is_taken_about_one_time_in_three_and_never_twice_running(bool led)
    {
        var rigs = Rigs();
        foreach (uint seed in Seeds)
        {
            int taken = 0, pov = 0;
            bool last = false;
            for (int c = 0; c < Cuts; c++)
            {
                bool now = rigs.AtCrowd(ShotPicker.Pick(c, seed, ShowSection.Peak, led, SongFeel.Joyful, 0f, rigs, crowdEvent: true).Cam);
                Assert.False(now && last, $"seed {seed}: cuts {c - 1} and {c}");
                if (now) taken++;
                if (now && ShotPicker.Pick(c, seed, ShowSection.Peak, led, SongFeel.Joyful, 0f, rigs, true).Cam == 10) pov++;
                last = now;
            }
            // a sung cut the crew takes comes first
            Assert.InRange(taken / (float)Cuts, led ? 0.22f : 0.29f, 0.37f);
            Assert.InRange(pov, taken / 3, taken * 2 / 3);
        }
    }

    [Theory]
    [InlineData(ShowSection.Calm)]
    [InlineData(ShowSection.Groove)]
    [InlineData(ShowSection.Chorus)]
    [InlineData(ShowSection.Peak)]
    public void The_cuts_the_singer_does_not_lead_go_round_the_show_without_repeating(ShowSection section)
    {
        var rigs = Rigs();
        foreach (uint seed in Seeds)
        {
            var count = new int[rigs.Count];
            int last = -1;
            for (int c = 0; c < Cuts; c++)
            {
                int cam = ShotPicker.Pick(c, seed, section, false, SongFeel.Joyful, 0f, rigs).Cam;
                Assert.NotEqual(last, cam);
                count[last = cam]++;
            }
            bool loud = section is ShowSection.Chorus or ShowSection.Peak;
            for (int i = 0; i < rigs.Count; i++)
                if (rigs.AtCrowd(i) || loud && rigs.Wide[i]) Assert.Equal(0, count[i]);
                else Assert.True(count[i] > Cuts / 25, $"seed {seed}: camera {i} {count[i]} times");
            // wides in moderation
            Assert.True(count[7] + count[8] + count[9] < Cuts * 2 / 5);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_person_on_the_crowd_camera_keeps_its_cuts_event_or_not(bool led)
    {
        var rigs = Rigs(6);
        foreach (bool happening in new[] { false, true })
        {
            int crew = 0;
            for (int c = 0; c < 400; c++)
            {
                var shot = ShotPicker.Pick(c, 9u, ShowSection.Chorus, led, SongFeel.Joyful, 0f, rigs, happening);
                if (ShotPicker.CrewCut(c, led)) { Assert.Equal(6, shot.Cam); Assert.Equal(ShotKind.Default, shot.Kind); crew++; }
                else Assert.NotEqual(6, shot.Cam);
            }
            Assert.Equal(led ? 100 : 200, crew);
        }
    }

    [Fact]
    public void A_drop_lands_in_exactly_one_cut()
    {
        for (double drop = 0; drop < 64; drop++)
            foreach (int beats in new[] { 4, 8 })
            {
                int n = 0;
                for (int c = 0; c < 80 / beats; c++)
                    if (ShotPicker.DropLands(drop, c * beats, (c + 1) * beats)) n++;
                Assert.Equal(1, n);
            }
        Assert.True(ShotPicker.DropLands(32, 32, 36));
        Assert.False(ShotPicker.DropLands(35, 32, 36));
    }

    [Fact]
    public void Playing_to_the_crowd_is_the_three_moves_and_not_to_a_lens()
    {
        static StageState At(StageMove move, float lens) => new(0, 0, 0, 0, 0, 0, 2, move, 0, lens);
        foreach (var move in System.Enum.GetValues<StageMove>())
            Assert.Equal(move is StageMove.MicToCrowd or StageMove.LeanToCrowd or StageMove.CrouchToCrowd, ShotPicker.PlaysToCrowd(At(move, 0f)));
        Assert.False(ShotPicker.PlaysToCrowd(At(StageMove.LeanToCrowd, 1f)));
    }
}

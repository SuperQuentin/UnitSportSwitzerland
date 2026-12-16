using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace UnitSport.World;

/// <summary>A grade of one measure at a stop (#76 T3).</summary>
public enum ServiceGrade : byte { Good, Fair, Poor, Missed }

/// <summary>
/// One stop of a driven timetabled trip as rated (#76 T3, pure): arrival and departure against the timetable (s, + late), the
/// head's distance past its stop board (m, + beyond), whether it overran the platform, and the peak service deceleration
/// coming in (m/s², the emergency brake not counted). NaN where not measured (no departure at the terminus).
/// </summary>
public sealed record RatedStop(string Name, double ArriveLate, double DepartLate, float BoardOff, bool Overrun, float PeakDecel)
{
    public ServiceGrade Punctuality => TrainServiceRating.Punctual(ArriveLate, DepartLate);
    public ServiceGrade Accuracy => Overrun ? ServiceGrade.Missed : TrainServiceRating.Accurate(BoardOff);
    public ServiceGrade Smoothness => TrainServiceRating.Smooth(PeakDecel);
}

/// <summary>
/// The rules a driven trip is rated by (#76 T3, plan <c>docs/plans/timetabled-trains.md</c> §3), pure and tier 0:
/// <list type="bullet">
/// <item>punctuality: on time from <see cref="Early"/> s early to <see cref="Late"/> s late, fair to twice that, poor beyond;
/// the worse of arrival and departure;</item>
/// <item>stopping accuracy: the head within <see cref="AccurateGood"/> m of the board good, <see cref="AccurateFair"/> m fair,
/// poor beyond; past the platform's end a stop missed;</item>
/// <item>smooth braking: the peak service deceleration under <see cref="SmoothDecel"/> m/s² good, under 1.5 times fair.</item>
/// </list>
/// </summary>
public static class TrainServiceRating
{
    public const double Early = 30, Late = 60;
    public const float AccurateGood = 2f, AccurateFair = 5f, SmoothDecel = 1.2f;

    public static ServiceGrade Punctual(double arriveLate, double departLate) =>
        Worse(PunctualOne(arriveLate), PunctualOne(departLate));

    private static ServiceGrade PunctualOne(double late) =>
        double.IsNaN(late) ? ServiceGrade.Good
        : late >= -Early && late <= Late ? ServiceGrade.Good
        : late >= -2 * Early && late <= 2 * Late ? ServiceGrade.Fair
        : ServiceGrade.Poor;

    public static ServiceGrade Accurate(float off) =>
        float.IsNaN(off) ? ServiceGrade.Missed
        : MathF.Abs(off) <= AccurateGood ? ServiceGrade.Good
        : MathF.Abs(off) <= AccurateFair ? ServiceGrade.Fair
        : ServiceGrade.Poor;

    public static ServiceGrade Smooth(float peak) =>
        float.IsNaN(peak) || peak <= SmoothDecel ? ServiceGrade.Good : peak <= SmoothDecel * 1.5f ? ServiceGrade.Fair : ServiceGrade.Poor;

    private static ServiceGrade Worse(ServiceGrade a, ServiceGrade b) => (ServiceGrade)Math.Max((byte)a, (byte)b);

    /// <summary>A grade's points: good 100, fair 60, poor 20, missed 0.</summary>
    public static int Points(ServiceGrade g) => g switch { ServiceGrade.Good => 100, ServiceGrade.Fair => 60, ServiceGrade.Poor => 20, _ => 0 };

    /// <summary>A stop's score: punctuality half, accuracy a third, smoothness a sixth (0-100).</summary>
    public static int Score(RatedStop s) =>
        (int)Math.Round(Points(s.Punctuality) * 0.5 + Points(s.Accuracy) / 3.0 + Points(s.Smoothness) / 6.0);

    public static string Word(ServiceGrade g) => g switch
    {
        ServiceGrade.Good => "good", ServiceGrade.Fair => "fair", ServiceGrade.Poor => "poor", _ => "missed",
    };

    /// <summary>Seconds late as the cab and the sheet write them: "+0:45", "-0:20", "on time" within 5 s.</summary>
    public static string Lateness(double late)
    {
        if (double.IsNaN(late)) return "-";
        if (Math.Abs(late) < 5) return "on time";
        int s = (int)Math.Round(Math.Abs(late));
        return string.Create(CultureInfo.InvariantCulture, $"{(late < 0 ? "-" : "+")}{s / 60}:{s % 60:00}");
    }
}

/// <summary>
/// A driven trip's sheet (#76 T3): the line, the trip, who drove, each stop's rating in order, the score; written to the
/// driver's records by the server (<see cref="TrainService"/>), shown at the terminus. Plain fields for JSON.
/// </summary>
public sealed class ServiceSheet
{
    public string Line { get; set; } = "";
    public string Destination { get; set; } = "";
    public long Trip { get; set; }
    /// <summary>The line's index into the train lines (the same file on every peer; #2394: the server matches a relief card by it); -1 unknown.</summary>
    public int LineIndex { get; set; } = -1;
    /// <summary>The stop index the service ended at, its plan's last stop when completed (#2394: a relief card pays only at its own stop); -1 ended early.</summary>
    public int EndStop { get; set; } = -1;
    public string Driver { get; set; } = "";
    /// <summary>When it ended, on the simulation clock (s).</summary>
    public double EndedAt { get; set; }
    /// <summary>Whether it reached its last stop (else ended early).</summary>
    public bool Completed { get; set; }
    public List<RatedStop> Stops { get; set; } = new();

    /// <summary>The trip's score: the mean of its stops' (0 with none).</summary>
    public int Score => Stops.Count == 0 ? 0 : (int)Math.Round(Stops.Average(TrainServiceRating.Score));

    /// <summary>The sheet as the terminus shows it: a head line, then a line per stop.</summary>
    public string Text()
    {
        var t = new StringBuilder();
        t.Append(CultureInfo.InvariantCulture, $"{Line} {Destination}: {Score} / 100{(Completed ? "" : " (ended early)")}");
        foreach (var s in Stops)
            t.Append('\n').Append(CultureInfo.InvariantCulture,
                $"{s.Name}: arr. {TrainServiceRating.Lateness(s.ArriveLate)}, dep. {TrainServiceRating.Lateness(s.DepartLate)} ({TrainServiceRating.Word(s.Punctuality)}), "
                + $"stop {(s.Overrun ? "overran" : float.IsNaN(s.BoardOff) ? "-" : $"{s.BoardOff:+0.0;-0.0} m")} ({TrainServiceRating.Word(s.Accuracy)}), "
                + $"braking {(float.IsNaN(s.PeakDecel) ? "-" : $"{s.PeakDecel:0.0} m/s²")} ({TrainServiceRating.Word(s.Smoothness)})");
        return t.ToString();
    }
}

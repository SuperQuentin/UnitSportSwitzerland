using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The board drawings of episode 1 (#3123), in <see cref="WorkshopSet.BoardPixels"/> (1300 x 850). In the table shots the
/// phone's top edge cuts the board above about row 330 and the host covers its right third: lettering keeps rows 370 to 760
/// about <see cref="Left"/>. In the board shots (AtBoard) the whole board shows, clear above the host.
/// </summary>
internal static class SolarBoards
{
    private const float Left = 440f, Middle = 650f;
    private static readonly Color Alarm = new("ff5a47");

    private static void Text(Control c, string text, float baseline, int size, Color colour, float x = Left) =>
        Explainer.Text(c, text, x, baseline, size, colour);

    private static void Source(Control c, string text, float baseline, float x = Left) =>
        Explainer.Text(c, text, x, baseline, 66, Explainer.GridBlue);

    public static void Hook(Control c, int step)
    {
        Text(c, "STILL", 500, 170, Explainer.Ink);
        Text(c, "PAYING?", 690, 170, Explainer.Amber);
    }

    public static void PayLess(Control c, int step)
    {
        Text(c, "WHY?", 320, 240, Explainer.Ink, Middle);
        if (step >= 1) Text(c, "PAY LESS", 600, 240, Explainer.Amber, Middle);
    }

    /// <summary><paramref name="step"/> 0: the roof's noon; 1: and the evening's use.</summary>
    public static void Peak(Control c, int step)
    {
        Text(c, "NOON", 560, 190, Explainer.Amber);
        if (step < 1) return;
        c.DrawRect(new Rect2(Left - 330, 370, 660, 400), Explainer.Paper);
        Text(c, "You need it", 490, 85, Explainer.Ink);
        Text(c, "in the evening", 590, 85, Explainer.GridBlue);
        Explainer.Moon(c, new Vector2(Left, 700), 55);
    }

    public static void Thirty(Control c, int step)
    {
        Text(c, "you use only", 440, 90, Explainer.Ink);
        if (step >= 1) Text(c, "30 %", 690, 270, Explainer.Amber);
        Source(c, "EnergieSchweiz", 770);
    }

    public static void Sold(Control c, int step)
    {
        Text(c, "The rest", 470, 140, Explainer.Ink);
        Text(c, "is sold", 620, 140, Explainer.Amber);
        if (step >= 1) Text(c, "cheap", 750, 110, Explainer.GridBlue);
    }

    /// <summary><paramref name="step"/>: 21 x the sell bar's twentieths + the buy bar's.</summary>
    public static void Prices(Control c, int step)
    {
        float sell = step / 21 / 20f, buy = step % 21 / 20f;
        const float floor = 690f, perRp = 14f;
        // the words over the bars: the host stands before the board's lower right
        Text(c, "per kWh", 95, 80, Explainer.Ink, Middle);
        // selling: 4 Rp. for sure, up to 10
        float low = 4 * perRp * sell, high = 10 * perRp * sell;
        c.DrawRect(new Rect2(210, floor - high, 320, high), new Color(Explainer.Amber, 0.4f));
        c.DrawRect(new Rect2(210, floor - low, 320, low), Explainer.Amber);
        c.DrawRect(new Rect2(770, floor - 26.5f * perRp * buy, 320, 26.5f * perRp * buy), Explainer.GridBlue);
        c.DrawLine(new Vector2(150, floor), new Vector2(1150, floor), Explainer.Ink, 10);
        Text(c, "you sell", 390, 90, Explainer.Amber, 370);
        Text(c, "you buy", 180, 90, Explainer.GridBlue, 930);
        if (sell > 0) Text(c, "4-10 Rp.", 500, 100, Explainer.Amber, 370);
        if (buy >= 1) Text(c, "26.5 Rp.", 290, 110, Explainer.Ink, 930);
        Source(c, "ElCom 2027,", 760, 370);
        Source(c, "market 2026", 830, 370);
    }

    public static void Store(Control c, int step)
    {
        Text(c, "A BATTERY", 450, 110, Explainer.Stored);
        if (step < 1) return;
        Explainer.Sun(c, new Vector2(Left - 220, 600), 55);
        Explainer.Arrow(c, new Vector2(Left - 90, 600), new Vector2(Left + 90, 600));
        Explainer.Moon(c, new Vector2(Left + 220, 600), 75);
    }

    public static void Seventy(Control c, int step)
    {
        if (step < 1)
        {
            Text(c, "30 %", 620, 240, Explainer.Amber, Left - 40);
        }
        else
        {
            Text(c, "up to", 430, 90, Explainer.Ink, Left - 90);
            Text(c, "70 %", 665, 230, Explainer.Stored, Left - 90);
        }
        Source(c, "EnergieSchweiz", 770, Left - 60);
    }

    /// <summary><paramref name="step"/> 0: the trick; 1: its clock; 2: at noon.</summary>
    public static void Trick(Control c, int step)
    {
        Text(c, "FREE TRICK", 460, 110, Explainer.Amber, Left - 30);
        if (step < 1) return;
        var at = new Vector2(Left - 190, 630);
        c.DrawCircle(at, 125, Explainer.Ink);
        for (int i = 0; i < 12; i++)
        {
            var dir = Vector2.Up.Rotated(i * Mathf.Tau / 12);
            c.DrawLine(at + dir * 95, at + dir * 112, Explainer.Paper, 9, true);
        }
        c.DrawLine(at, at + new Vector2(0, -95), Explainer.Paper, 20, true);
        c.DrawLine(at, at + new Vector2(0, -60), Explainer.Amber, 14, true);
        if (step >= 2) Text(c, "12:00", 675, 110, Explainer.Ink, Left + 140);
    }

    public static void UpTo(Control c, int step)
    {
        Text(c, "washer + dishes", 440, 80, Explainer.Ink, Left - 60);
        if (step < 1) return;
        Text(c, "up to 30 %", 590, 112, Explainer.Amber, Left - 70);
        Text(c, "of your power", 690, 76, Explainer.Ink, Left - 70);
        Source(c, "EnergieSchweiz", 775, Left - 60);
    }

    /// <summary><paramref name="step"/> 0: a sunny day; 1: the power cut; 2: dark.</summary>
    public static void Cut(Control c, int step)
    {
        if (step == 0)
        {
            Text(c, "Full sun", 520, 140, Explainer.Amber);
            return;
        }
        Text(c, "POWER CUT", 470, 120, step >= 2 ? Alarm : Explainer.Ink);
        if (step >= 2) Text(c, "solar is off too", 580, 80, Explainer.Ink);
    }

    /// <summary><paramref name="step"/> 1: the box ticked.</summary>
    public static void Backup(Control c, int step)
    {
        Text(c, "Before you buy:", 160, 100, Explainer.Ink, Middle);
        var box = new Rect2(110, 270, 190, 190);
        c.DrawRect(box, Explainer.Ink, false, 18);
        Text(c, "Backup", 370, 150, Explainer.Amber, 750);
        Text(c, "power?", 530, 150, Explainer.Amber, 750);
        if (step >= 1) c.DrawPolyline([new(130, 355), new(195, 430), new(340, 230)], Explainer.Stored, 44, true);
    }

    /// <summary><paramref name="step"/> 1: the share.</summary>
    public static void Winter(Control c, int step)
    {
        Text(c, "WINTER", 450, 140, Explainer.GridBlue);
        if (step >= 1)
        {
            Text(c, "only about", 545, 70, Explainer.Ink);
            Text(c, "1/4", 695, 170, Explainer.Ink);
        }
        Source(c, "EnergieSchweiz", 770, Left - 50);
    }

    public static void Keep(Control c, int step)
    {
        Text(c, "Keep", 500, 130, Explainer.Ink, Left - 50);
        Text(c, "the grid", 650, 130, Explainer.GridBlue, Left - 50);
    }

    /// <summary><paramref name="step"/> 0: the question; 1: the rule.</summary>
    public static void Rule(Control c, int step)
    {
        Text(c, "Battery size?", 130, 110, Explainer.Ink, Middle);
        if (step < 1) return;
        Text(c, "yearly use ÷ 730", 390, 125, Explainer.Amber, Middle);
        Source(c, "Swissolar", 590, Middle);
    }

    /// <summary><paramref name="step"/> 1: the sum's answer.</summary>
    public static void Answer(Control c, int step)
    {
        Text(c, "4500 ÷ 730", 480, 110, Explainer.Amber, Left - 70);
        if (step >= 1) Text(c, "≈ 6 kWh", 660, 155, Explainer.Stored, Left - 70);
        Source(c, "Swissolar", 775, Left - 70);
    }

    /// <summary><paramref name="step"/> 1: the price.</summary>
    public static void Cost(Control c, int step)
    {
        Text(c, "10-15 kWh", 430, 115, Explainer.Stored);
        if (step >= 1)
        {
            Text(c, "6,000-10,000", 535, 100, Explainer.Amber);
            Text(c, "CHF installed", 620, 72, Explainer.Ink);
        }
        Source(c, "Swissolar,", 705);
        Source(c, "without backup", 778);
    }

    /// <summary><paramref name="step"/> 1 to 3: the sun, the battery, the shield, one more at each.</summary>
    public static void Recap(Control c, int step)
    {
        if (step >= 1)
        {
            Explainer.Sun(c, new Vector2(250, 210), 75);
            Text(c, "Noon", 470, 100, Explainer.Amber, 250);
        }
        if (step >= 2)
        {
            c.DrawRect(new Rect2(580, 110, 140, 240), Explainer.Stored, false, 20);
            c.DrawRect(new Rect2(620, 75, 60, 35), Explainer.Stored);
            for (int k = 0; k < 3; k++) c.DrawRect(new Rect2(610, 140 + k * 70, 80, 50), Explainer.Stored);
            Text(c, "Night", 470, 100, Explainer.Stored, Middle);
        }
        if (step >= 3)
        {
            c.DrawPolyline([new(960, 125), new(1050, 90), new(1140, 125), new(1125, 270), new(1050, 350), new(975, 270), new(960, 125)],
                Explainer.GridBlue, 20, true);
            c.DrawPolyline([new(1005, 210), new(1040, 250), new(1100, 165)], Explainer.Ink, 22, true);
            Text(c, "Backup", 470, 100, Explainer.GridBlue, 1050);
        }
    }
}

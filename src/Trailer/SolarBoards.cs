using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The board drawings of episode 1, "How does a solar home work at night?" (#3123), in
/// <see cref="WorkshopSet.BoardPixels"/>. In the table shots the host's head is in front of the board's right third, so the
/// lettering keeps left of <see cref="Left"/> twice; in the house's close shots (<see cref="WorkshopSet.TableClose"/>) the
/// board shows from about row 330, above that the phone's own edge.
/// </summary>
internal static class SolarBoards
{
    /// <summary>The middle of the part of the board the host leaves free in the table shots.</summary>
    private const float Left = 440f;

    public static void Title(Control c, int step)
    {
        Explainer.Text(c, "How does a", Left - 20, 430, 82, Explainer.Ink);
        Explainer.Text(c, "solar home work", Left - 20, 540, 82, Explainer.Amber);
        Explainer.Text(c, "at night?", Left - 20, 650, 82, Explainer.Ink);
    }

    private static readonly string[] Names = ["Panel", "Inverter", "Battery", "Meter"];

    /// <summary><paramref name="step"/> 1 to 4: that part stands out.</summary>
    public static void Parts(Control c, int step)
    {
        for (int i = 0; i < 4; i++)
        {
            bool on = step == i + 1;
            // two by two, each drawn about the origin and then scaled into its place
            var place = new Vector2(i % 2 == 0 ? 230 : 660, i < 2 ? 295 : 600);
            c.DrawSetTransform(place, 0, Vector2.One * (on ? 0.9f : 0.75f));
            var at = Vector2.Zero;
            c.DrawCircle(at, 130, on ? Explainer.Amber : new Color("22404a"), true, -1f, true);
            var ink = on ? Explainer.Paper : Explainer.Ink;
            var accent = on ? Explainer.Paper : Explainer.Amber;
            switch (i)
            {
                case 0:
                    var panel = new Rect2(at - new Vector2(55, 72), new Vector2(110, 144));
                    c.DrawRect(panel, on ? Explainer.Paper : new Color("3a5cb0"));
                    for (int k = 1; k < 3; k++) c.DrawLine(panel.Position + new Vector2(k * 37, 0), panel.Position + new Vector2(k * 37, 144), on ? Explainer.Amber : Explainer.Ink, 6);
                    for (int k = 1; k < 4; k++) c.DrawLine(panel.Position + new Vector2(0, k * 36), panel.Position + new Vector2(110, k * 36), on ? Explainer.Amber : Explainer.Ink, 6);
                    break;
                case 1:
                    c.DrawRect(new Rect2(at - new Vector2(70, 70), new Vector2(140, 140)), ink, false, 11);
                    c.DrawLine(at + new Vector2(-38, -28), at + new Vector2(38, -28), accent, 11);
                    var wave = new Vector2[21];
                    for (int k = 0; k <= 20; k++) wave[k] = at + new Vector2(-45 + k * 4.5f, 22 - 22 * Mathf.Sin(k * Mathf.Tau / 20));
                    c.DrawPolyline(wave, accent, 11, true);
                    break;
                case 2:
                    c.DrawRect(new Rect2(at - new Vector2(48, 62), new Vector2(96, 140)), ink, false, 10);
                    c.DrawRect(new Rect2(at - new Vector2(18, 84), new Vector2(36, 20)), ink);
                    for (int k = 0; k < 3; k++) c.DrawRect(new Rect2(at + new Vector2(-30, -40 + k * 38), new Vector2(60, 28)), on ? Explainer.Paper : Explainer.Stored);
                    break;
                default:
                    c.DrawArc(at + new Vector2(0, 12), 70, Mathf.Pi, Mathf.Tau, 32, ink, 12, true);
                    c.DrawLine(at + new Vector2(-76, 12), at + new Vector2(76, 12), ink, 12);
                    c.DrawLine(at + new Vector2(0, 8), at + new Vector2(36, -38), accent, 12, true);
                    Explainer.Text(c, "kWh", at.X, at.Y + 75, 54, ink);
                    break;
            }
            c.DrawSetTransform(Vector2.Zero);
            Explainer.Text(c, Names[i], place.X, place.Y + 160, on ? 80 : 68, on ? Explainer.Amber : Explainer.Ink);
        }
    }

    /// <summary>A day's sun over the roof, its top at <paramref name="top"/>.</summary>
    private static Vector2[] Day(float top, float floor)
    {
        var curve = new Vector2[49];
        for (int i = 0; i <= 48; i++)
        {
            float k = i / 48f, bell = 0.5f - 0.5f * Mathf.Cos(k * Mathf.Tau);
            curve[i] = new Vector2(Left - 330 + 660 * k, floor - (floor - top) * bell);
        }
        return curve;
    }

    public static void Noon(Control c, int step)
    {
        Explainer.Text(c, "Noon: the roof", Left, 405, 80, Explainer.Ink);
        Explainer.Text(c, "makes power", Left, 495, 80, Explainer.Ink);
        var curve = Day(530, 690);
        c.DrawColoredPolygon(curve[1..^1], new Color(Explainer.Amber, 0.28f));
        c.DrawPolyline(curve, Explainer.Amber, 14, true);
        c.DrawLine(new Vector2(Left - 350, 690), new Vector2(Left + 350, 690), Explainer.Ink, 8);
        Explainer.Sun(c, new Vector2(Left, 620), 28);
        Explainer.Text(c, "morning", Left - 235, 755, 56, Explainer.GridBlue);
        Explainer.Text(c, "noon", Left, 755, 56, Explainer.Ink);
        Explainer.Text(c, "evening", Left + 235, 755, 56, Explainer.GridBlue);
    }

    /// <summary><paramref name="step"/> 0: after sunset; 1: the roof gives nothing; 2: the battery has taken over.</summary>
    public static void Night(Control c, int step)
    {
        if (step < 2) Explainer.Text(c, "After sunset", Left, 450, 84, Explainer.Ink);
        else
        {
            Explainer.Text(c, "Night: the battery", Left, 405, 74, Explainer.Ink);
            Explainer.Text(c, "takes over", Left, 490, 74, Explainer.Ink);
        }
        c.DrawPolyline(Day(530, 670), new Color(Explainer.GridBlue, 0.45f), 8, true);
        c.DrawLine(new Vector2(Left - 350, 670), new Vector2(Left + 350, 670), Explainer.Ink, 8);
        Explainer.Moon(c, new Vector2(Left, 590), 45);
        if (step < 1) return;
        c.DrawLine(new Vector2(Left - 330, 658), new Vector2(Left + 330, 658), Explainer.Amber, 16);
        Explainer.Text(c, "Solar: zero", Left, 750, 62, Explainer.Amber);
    }

    /// <summary><paramref name="step"/> 0: the question and the bar; 1: the rule; 2: the number.</summary>
    public static void Size(Control c, int step)
    {
        // the host stands to the right of these lines
        const float x = 560f;
        Explainer.Text(c, "How big a battery?", c.Size.X * 0.5f, 110, 100, Explainer.Ink);
        c.DrawRect(new Rect2(150, 145, 492, 120), Explainer.Amber);
        c.DrawRect(new Rect2(658, 145, 492, 120), Explainer.Stored);
        Explainer.Text(c, "Day", 396, 232, 84, Explainer.Paper);
        Explainer.Text(c, "Night", 904, 232, 84, Explainer.Paper);
        if (step >= 1) Explainer.Text(c, "Half a day of use", x, 385, 100, Explainer.Ink);
        if (step < 2) return;
        Explainer.Text(c, "6000 kWh a year", x, 505, 86, Explainer.GridBlue);
        Explainer.Text(c, "= about 8 kWh", x, 615, 86, Explainer.GridBlue);
    }

    /// <summary><paramref name="step"/> 0: the sun alone; 1: on to the moon.</summary>
    public static void Recap(Control c, int step)
    {
        float x = c.Size.X * 0.5f;
        Explainer.Sun(c, new Vector2(400, 125), 50);
        if (step >= 1)
        {
            Explainer.Arrow(c, new Vector2(540, 125), new Vector2(770, 125));
            Explainer.Moon(c, new Vector2(900, 125), 72);
        }
        Explainer.Text(c, "Noon power,", x, 310, 120, Explainer.Amber);
        if (step >= 1) Explainer.Text(c, "night light", x, 440, 120, Explainer.Ink);
    }
}

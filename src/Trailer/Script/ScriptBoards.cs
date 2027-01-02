using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

namespace UnitSport.Trailer;

/// <summary>The board drawings a film script can ask for (#3571), each fitted into the part of the board the camera shows.</summary>
public static class ScriptBoards
{
    /// <summary>
    /// A board showing the last step of <paramref name="steps"/> reached, drawn in <paramref name="area"/> (board pixels);
    /// <paramref name="show"/> takes the beat's time.
    /// </summary>
    public static Control Make(IReadOnlyList<ScriptBoard> steps, IReadOnlyList<TimedLine> lines, Rect2 area, out Action<double> show)
    {
        var times = steps.Select(s => s.On.At(lines)).ToArray();
        var board = Explainer.Board((c, step) =>
        {
            if (step > 0) Draw(c, steps[step - 1], area);
        }, out var redraw);
        show = t => redraw(times.Count(on => t >= on));
        return board;
    }

    private static Color Colour(string name) => name switch
    {
        "amber" => Explainer.Amber,
        "green" => Explainer.Stored,
        "grid" => Explainer.GridBlue,
        _ => Explainer.Ink,
    };

    /// <summary>A line centred on <paramref name="x"/>, as big as <paramref name="size"/> or as fits <paramref name="width"/>.</summary>
    private static void Line(Control c, string text, float x, float baseline, float width, int size, Color colour)
    {
        float wide = Explainer.Font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        Explainer.Text(c, text, x, baseline, wide > width ? (int)(size * width / wide) : size, colour);
    }

    private static void Draw(Control c, ScriptBoard b, Rect2 area)
    {
        float x = area.GetCenter().X, top = area.Position.Y, h = area.Size.Y, w = area.Size.X, middle = top + h * 0.5f;
        var colour = Colour(b.Colour);
        switch (b.Draw)
        {
            case "number":
                Line(c, b.Value, x, top + h * 0.62f, w, (int)(h * 0.62f), colour);
                if (b.Label.Length > 0) Line(c, b.Label, x, top + h * 0.92f, w, (int)(h * 0.2f), Explainer.Ink);
                break;
            case "bars":
                double most = Math.Max(b.Bars.Max(bar => bar.Value), 1e-9);
                float column = w / b.Bars.Count, foot = top + h * 0.82f;
                for (int i = 0; i < b.Bars.Count; i++)
                {
                    var bar = b.Bars[i];
                    float mid = area.Position.X + column * (i + 0.5f), tall = Math.Max(8f, (float)(bar.Value / most) * h * 0.62f);
                    c.DrawRect(new Rect2(mid - column * 0.28f, foot - tall, column * 0.56f, tall), Colour(bar.Colour));
                    Line(c, bar.Value.ToString("#,0.##", CultureInfo.InvariantCulture), mid, foot - tall - 18, column * 0.95f, (int)(h * 0.14f), Explainer.Ink);
                    Line(c, bar.Label, mid, foot + h * 0.15f, column * 0.95f, (int)(h * 0.12f), Explainer.Ink);
                }
                break;
            case "arrow":
                Line(c, b.From, x - w * 0.31f, middle + h * 0.06f, w * 0.34f, (int)(h * 0.22f), colour);
                Line(c, b.To, x + w * 0.31f, middle + h * 0.06f, w * 0.34f, (int)(h * 0.22f), colour);
                Explainer.Arrow(c, new Vector2(x - w * 0.11f, middle), new Vector2(x + w * 0.11f, middle));
                break;
            case "list":
                float row = h / Math.Max(b.Items.Count, 2);
                for (int i = 0; i < b.Items.Count; i++)
                    Line(c, b.Items[i], x, middle + (i - (b.Items.Count - 1) * 0.5f) * row + row * 0.18f, w, (int)(row * 0.55f), colour);
                break;
            default:   // text, on as many lines as keep it big
                var rows = new List<string>();
                foreach (string word in b.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    if (rows.Count > 0 && rows[^1].Length + word.Length < 14) rows[^1] += " " + word;
                    else rows.Add(word);
                float line = Math.Min(h / Math.Max(rows.Count, 1), h * 0.38f);
                for (int i = 0; i < rows.Count; i++)
                    Line(c, rows[i], x, middle + (i - (rows.Count - 1) * 0.5f) * line + line * 0.34f, w, (int)(line * 0.82f), colour);
                break;
        }
    }
}

using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>
/// Sheets and signs set in letters (#2608), as large as there is room for. What cannot be read any more at its size is
/// counted in <see cref="TooLong"/>, which the check wants at none.
/// </summary>
public static class InfoLayout
{
    /// <summary>The least a text is shrunk to, against its line.</summary>
    public const float Least = 0.5f;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, float> Long = new();
    /// <summary>Texts that did not fit, and the scale they would have needed.</summary>
    public static IReadOnlyDictionary<string, float> TooLong => Long;

    private static float Fit(string s, float h, float room)
    {
        if (s.Length == 0) return 1;
        float k = Math.Min(1, room / InfoMesh.Width(s, h));
        if (k < Least) Long[s] = k;
        return Math.Max(k, Least * 0.8f);
    }

    private static readonly Color[] Tones =
    [
        InfoMesh.Srgb(0.93f, 0.94f, 0.95f), InfoMesh.Srgb(1.0f, 0.80f, 0.16f), InfoMesh.Srgb(0.58f, 0.64f, 0.72f),
        InfoMesh.Srgb(0.42f, 0.90f, 0.50f), InfoMesh.Srgb(1.0f, 0.66f, 0.20f), InfoMesh.Srgb(1.0f, 0.38f, 0.34f),
    ];
    private static readonly Color Stripe = InfoMesh.Srgb(0.105f, 0.14f, 0.20f);

    /// <summary>The least the letters of a whole sheet are shrunk to for its longest text; a longer one is shrunk alone.</summary>
    private const float Smallest = 0.72f;

    /// <summary>
    /// The columns' shares of a sheet <paramref name="inner"/> metres wide in letters of <paramref name="size"/>: one that knows its longest
    /// texts has room for them at the sheet's smallest letters (#3403), and the columns of free text give way. Of those, one gives
    /// what its own texts leave empty to one whose texts do not fit.
    /// </summary>
    public static float[] Shares(InfoSheet sheet, float inner, float gap, float size)
    {
        var columns = sheet.Columns;
        float Need(IEnumerable<string> texts) => (texts.Select(s => InfoMesh.Width(s, size)).DefaultIfEmpty(0).Max() * Smallest + gap) / inner;
        float[] shares = [.. columns.Select(c => c.Holds is { Count: > 0 } all ? Math.Max(c.Share, Need(all)) : c.Share)];
        int[] free = [.. Enumerable.Range(0, columns.Length).Where(c => columns[c].Holds == null)];
        if (free.Length == 0) return shares;
        float room = Math.Max(0.1f, 1 - shares.Where((_, c) => columns[c].Holds != null).Sum()), planned = free.Sum(c => shares[c]);
        foreach (int c in free) shares[c] *= room / planned;
        // (the last text of a shorter row runs on over the columns after it)
        float[] need = [.. free.Select(c => Need(sheet.Rows.Where(r => c < r.Length - 1 || c == r.Length - 1 && c == columns.Length - 1).Select(r => r[c].Text)))];
        float all = need.Sum(), missing = free.Select((c, i) => Math.Max(0, need[i] - shares[c])).Sum(), spare = free.Select((c, i) => Math.Max(0, shares[c] - need[i])).Sum();
        if (missing <= 0) return shares;
        for (int i = 0; i < free.Length; i++)
            shares[free[i]] = all >= room ? need[i] * room / all : Math.Max(need[i], shares[free[i]] - Math.Max(0, shares[free[i]] - need[i]) * missing / spare);
        return shares;
    }

    /// <summary>A board's sheet on its glass, <paramref name="w"/> by <paramref name="h"/> metres.</summary>
    public static void Sheet(InfoMesh m, InfoMesh.Face f, float w, float h, InfoSheet sheet)
    {
        float edge = Math.Min(0.06f, h * 0.05f), row = (h - 2 * edge) / sheet.Lines, inner = w - 2 * edge, gap = Math.Min(0.05f, row * 0.35f);
        float[] shares = Shares(sheet, inner, gap, row * 0.94f);
        float Wide(int c, bool last) => (last ? 1 - shares.Take(c).Sum() : shares[c]) * inner - (last ? 0 : gap);
        // one size of letters for the whole sheet, down to where a long name would make all the others small
        float same = 1;
        foreach (var cells in sheet.Rows)
            for (int c = 0; c < cells.Length; c++)
                if (cells[c].Text.Length > 0) same = Math.Min(same, Wide(c, c == cells.Length - 1) / InfoMesh.Width(cells[c].Text, row * 0.94f));
        same = Math.Max(same, Smallest);
        for (int r = 0; r < sheet.Rows.Count; r++)
        {
            var cells = sheet.Rows[r];
            float y = h - edge - (r + 1) * row, x = edge;
            if (sheet.Lines > 5 && r > 1 && r % 2 == 0) m.Rect(f, edge * 0.5f, y, w - edge * 0.5f, y + row, 0.002f, Stripe);
            for (int c = 0; c < cells.Length; c++)
            {
                // the last text of a row has the rest of it
                bool last = c == cells.Length - 1;
                float wide = last ? w - edge - x : shares[c] * inner;
                string s = cells[c].Text;
                if (s.Length > 0)
                {
                    float size = row * 0.94f, room = wide - (last ? 0 : gap), k = Math.Min(same, Fit(s, size, room));
                    float across = InfoMesh.Width(s, size * k);
                    bool right = c < sheet.Columns.Length && sheet.Columns[c].Right;
                    m.Text(f, right ? x + room - across : x, y + (row - size * k) / 2, s, size * k, Tones[(int)cells[c].Tone]);
                }
                x += wide;
            }
        }
    }

    // ── signs ──

    public readonly record struct Look(Color Panel, Color Words, Color Second, Color Arrow, Color Mark, Color MarkWords)
    {
        public static Look Of(AirportSignLook look) => look == AirportSignLook.YellowPanel
            ? new(InfoMesh.Srgb(0.97f, 0.76f, 0.10f), InfoMesh.Srgb(0.07f, 0.07f, 0.08f), InfoMesh.Srgb(0.26f, 0.21f, 0.06f), InfoMesh.Srgb(0.07f, 0.07f, 0.08f), InfoMesh.Srgb(0.07f, 0.07f, 0.08f), InfoMesh.Srgb(0.97f, 0.76f, 0.10f))
            : new(InfoMesh.Srgb(0.10f, 0.115f, 0.135f), InfoMesh.Srgb(0.96f, 0.96f, 0.95f), InfoMesh.Srgb(0.66f, 0.69f, 0.73f), InfoMesh.Srgb(1.0f, 0.80f, 0.12f), InfoMesh.Srgb(1.0f, 0.80f, 0.12f), InfoMesh.Srgb(0.07f, 0.07f, 0.08f));
    }

    private static readonly Color Case = InfoMesh.Srgb(0.34f, 0.35f, 0.37f);
    private static readonly Color Rod = InfoMesh.Srgb(0.45f, 0.46f, 0.48f);
    private const float Letters = 0.29f, Pad = 0.09f, Thick = 0.05f;
    /// <summary>The frame round a back without words, m.</summary>
    private const float Frame = 0.025f;

    /// <summary>A line's words: the place's own, those in English, the minutes.</summary>
    private static (string First, string Second, string Minutes) Words(WayRow r, StreetLanguage[] lang)
    {
        var word = r.Kind switch { WayKind.CheckIn => InfoWord.CheckIn, WayKind.Reclaim => InfoWord.Reclaim, WayKind.Exit => InfoWord.Exit, WayKind.Rental => InfoWord.CarRental, _ => r.All ? InfoWord.AllGates : r.Gates!.Contains(',') || r.Gates.Contains('–') || TerminalNames.Split(r.Gates).Number < 0 ? InfoWord.Gates : InfoWord.Gate };
        string first = InfoWords.Of(word, lang[0]), second = lang.Length > 1 ? InfoWords.Of(word, lang[1]) : "";
        if (r.Sector is { } land) (first, second) = (InfoWords.Sector(land, lang[0]), lang.Length > 1 ? InfoWords.Sector(land, lang[1]) : "");
        if (second == first) second = "";
        if (r.Kind == WayKind.Gate && !r.All) (first, second) = ($"{first} {r.Gates}", second);
        return (first, second, FormattableString.Invariant($"{r.Minutes} min"));
    }

    /// <summary>How a sign's lines fit: what is left out (the minutes first, then English), the letters' scale, the size.</summary>
    private static (int Less, float K, float W, float Tall) Size(WaySign s, StreetLanguage[] lang)
    {
        int rows = s.Rows.Count;
        var words = s.Rows.Select(r => Words(r, lang)).ToArray();
        float Need(int drop, int i) => WayPlan.RowHeight + 0.04f + 2 * Pad + InfoMesh.Width(words[i].First, Letters)
            + (drop < 2 && words[i].Second.Length > 0 ? 0.12f + InfoMesh.Width(words[i].Second, Letters * 0.8f) : 0)
            + (drop < 1 ? 0.25f + InfoMesh.Width(words[i].Minutes, Letters * 0.8f) : 0) + (s.Rows[i].Toilets ? 0.5f : 0);
        int less = 0;
        float need = 0;
        for (; less < 3; less++)
        {
            need = 0;
            for (int i = 0; i < rows; i++) need = Math.Max(need, Need(less, i));
            if (need <= s.Room * 1.25f) break;
        }
        less = Math.Min(less, 2);
        float k = Math.Min(1, s.Room / need);
        if (k < Least) for (int i = 0; i < rows; i++) if (s.Room / Need(less, i) < Least) Long[$"sign {s.Id}: {words[i].First}"] = s.Room / Need(less, i);
        return (less, k, need * k, rows * WayPlan.RowHeight + 0.04f);
    }

    /// <summary>The panel of a sign, with what is on its other side.</summary>
    public static InfoPanel PanelOf(WaySign s, WaySign? behind, float floor, StreetLanguage[] lang)
    {
        var (_, _, w, tall) = Size(s, lang);
        float y0 = Under(s, tall);
        if (behind != null)
        {
            var other = Size(behind, lang);
            w = Math.Max(w, other.W);
            y0 = Math.Min(y0, Under(behind, other.Tall));
            tall = Math.Max(tall, other.Tall);
        }
        return new InfoPanel(s.Level, s.At, s.Faces, w, y0, y0 + tall, Thick);
        float Under(WaySign one, float high) => floor + Math.Min(one.Y, Math.Max(2.2f, one.Clear - high));
    }

    /// <summary>
    /// A hanging sign with its arrows, words and minutes, its rods up to the ceiling. The two sides of one panel
    /// (<paramref name="behind"/>) are as large as the larger.
    /// </summary>
    public static void Sign(InfoMesh m, WaySign s, WaySign? behind, Vector3 moved, float floor, StreetLanguage[] lang, Look look)
    {
        int rows = s.Rows.Count;
        var words = s.Rows.Select(r => Words(r, lang)).ToArray();
        const float h = WayPlan.RowHeight, arrow = h + 0.04f;
        var (less, k, _, _) = Size(s, lang);
        var (_, at0, _, w, y0, y1, _) = PanelOf(s, behind, floor, lang);
        float tall = y1 - y0;
        at0 += new Vector2(moved.X, moved.Z);
        y0 += moved.Y;
        var right = new Vector3(s.Faces.Y, 0, -s.Faces.X);
        var outward = new Vector3(s.Faces.X, 0, s.Faces.Y);
        var f = new InfoMesh.Face(new Vector3(at0.X, y0, at0.Y) - right * (w / 2) + outward * Thick, right, Vector3.Up);
        m.Box(f, w, tall, behind == null ? Thick * 2 : Thick, look.Panel, Case, behind == null ? look.Panel : null, Frame);
        if (behind == null || s.Id < behind.Id) Rods(m, f, w, tall, floor + s.Clear);
        for (int i = 0; i < rows; i++)
        {
            float y = (tall + rows * h) / 2 - (i + 1) * h, size = Letters * k, at = Pad * k + arrow * k + Pad * k;
            Arrow(m, f, (Pad + arrow / 2) * k, y + h / 2, h * 0.40f * k, s.Rows[i].Arrow, look.Arrow);
            m.Text(f, at, y + (h - size) / 2, words[i].First, size, look.Words);
            at += InfoMesh.Width(words[i].First, size);
            if (less < 2 && words[i].Second.Length > 0)
            {
                at += 0.12f * k;
                m.Text(f, at, y + (h - size) / 2 + size * 0.05f, words[i].Second, size * 0.8f, look.Second);
                at += InfoMesh.Width(words[i].Second, size * 0.8f);
            }
            if (s.Rows[i].Toilets)
            {
                at += 0.1f * k;
                float wc = InfoMesh.Width("WC", size * 0.7f);
                m.Rect(f, at, y + h * 0.18f, at + wc + 0.08f * k, y + h * 0.82f, 0.006f, look.Mark);
                m.Text(f, at + 0.04f * k, y + (h - size * 0.7f) / 2, "WC", size * 0.7f, look.MarkWords, 0.012f);
            }
            if (less < 1)
            {
                float mw = InfoMesh.Width(words[i].Minutes, size * 0.8f);
                m.Text(f, w - Pad * k - mw, y + (h - size) / 2 + size * 0.05f, words[i].Minutes, size * 0.8f, look.Second);
            }
        }
    }

    private const float NameHeight = NameSigns.High;

    /// <summary>How a name fits: the English when there is room, the letters' scale, the words' width, the panel's.</summary>
    /// <param name="lead">What the words leave free before them.</param>
    private static (string Second, float K, float Words, float W) Size(string first, string second, float room, bool mark, float lead = 0)
    {
        if (second == first) second = "";
        float One(float k) => InfoMesh.Width(first, Letters * k) + (second.Length > 0 ? 0.12f * k + InfoMesh.Width(second, Letters * 0.8f * k) : 0) + (2 * Pad + lead) * k;
        float k = Math.Min(1, room / One(1));
        if (k < 0.6f && second.Length > 0) { second = ""; k = Math.Min(1, room / One(1)); }
        if (k < Least) Long[$"name: {first}"] = k;
        return (second, k, One(k), Math.Max(One(k), mark ? 0.6f : 0));
    }

    public static InfoPanel PanelOf(int level, Vector2 at, Vector2 faces, float y, float room, string first, string second, bool mark) =>
        new(level, at, faces, Size(first, second, room, mark).W, y, y + NameHeight, Thick);

    /// <summary>A panel with one name: over a door, a room, a gate (<paramref name="mark"/>: in the colours a gate's number has).
    /// With <paramref name="noEntry"/> the red round sign stands before the words.</summary>
    public static void Name(InfoMesh m, Vector2 at, Vector2 faces, float y, float ceiling, float room, string first, string second, bool mark, Look look, bool noEntry = false)
    {
        const float h = NameHeight, round = h * 0.42f;
        float lead = noEntry ? 2 * round + 0.08f : 0;
        (second, float k, float words, float w) = Size(first, second, room, mark, lead);
        var right = new Vector3(faces.Y, 0, -faces.X);
        var f = new InfoMesh.Face(new Vector3(at.X, y, at.Y) - right * (w / 2) + new Vector3(faces.X, 0, faces.Y) * Thick, right, Vector3.Up);
        m.Box(f, w, h, Thick * 2, mark ? look.Mark : look.Panel, Case, mark ? look.Mark : look.Panel, mark ? 0 : Frame);
        Rods(m, f, w, h, ceiling);
        float size = Letters * k, x = (w - words) / 2 + Pad * k;
        if (noEntry)
        {
            NoEntrySign.Round(m, f, x + round * k, h / 2, round * k);
            x += lead * k;
        }
        m.Text(f, x, (h - size) / 2, first, size, mark ? look.MarkWords : look.Words);
        // a gate's number is as true from behind; any other word, and every arrow, would send one the wrong way there (#3375)
        if (mark) m.Text(InfoMesh.Back(f, w, Thick * 2), x, (h - size) / 2, first, size, look.MarkWords);
        if (second.Length > 0) m.Text(f, x + InfoMesh.Width(first, size) + 0.12f * k, (h - size) / 2 + size * 0.05f, second, size * 0.8f, look.Second);
    }

    private static void Rods(InfoMesh m, InfoMesh.Face f, float w, float top, float ceiling)
    {
        float up = Math.Min(ceiling - f.Origin.Y - 0.02f, top + 6);
        if (up < top + 0.05f) return;
        foreach (float x in new[] { w * (0.5f - InfoPanel.Rods), w * (0.5f + InfoPanel.Rods) })
            m.Box(new InfoMesh.Face(f.At(x - 0.015f, top, -Thick * 0.3f), f.Right, f.Up), 0.03f, up - top, 0.03f, Rod);
    }

    /// <summary>An arrow in a circle of radius <paramref name="r"/>; for another floor, a flight of steps under a slanting one.</summary>
    private static void Arrow(InfoMesh m, InfoMesh.Face f, float cx, float cy, float r, WayArrow way, Color col)
    {
        bool up = way == WayArrow.Up, floors = up || way == WayArrow.Down;
        float a = floors ? (up ? 1 : 3) * MathF.PI / 4 : (int)way * MathF.PI / 4, size = floors ? r * 0.72f : r;
        var (sin, cos) = MathF.SinCos(a);
        if (floors) (cx, cy) = (cx - r * 0.25f, cy + r * 0.35f);
        Vector2 P(float x, float y) => new(cx + (x * cos + y * sin) * size, cy + (y * cos - x * sin) * size);
        m.Poly(f, 0.006f, col, P(-0.14f, -1), P(0.14f, -1), P(0.14f, 0.5f), P(-0.14f, 0.5f));
        // the head: two bars, as on every airport's signs
        m.Poly(f, 0.006f, col, P(0, 1), P(-0.72f, 0.28f), P(-0.52f, 0.08f), P(0, 0.6f));
        m.Poly(f, 0.006f, col, P(0, 1), P(0, 0.6f), P(0.52f, 0.08f), P(0.72f, 0.28f));
        if (!floors) return;
        if (up) (cx, cy) = (cx + r * 0.25f, cy - r * 0.35f);
        else (cx, cy) = (cx + r * 0.25f, cy - r * 0.35f);
        for (int i = 0; i < 4; i++)
        {
            float x0 = cx - r + i * r * 0.5f, high = r * 0.28f * (up ? i + 1 : 4 - i);
            m.Rect(f, x0, cy - r, x0 + r * 0.5f, cy - r + high * 0.9f, 0.006f, col * 0.8f);
        }
    }
}

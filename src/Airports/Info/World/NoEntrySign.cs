using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>
/// The plate at a door nobody may come through from this side (#3327): the red round sign with its white bar, and under it the words in the
/// place's language and in English. It hangs at the eyes' height on the leaf or beside it; the door's other side has none.
/// </summary>
public static class NoEntrySign
{
    public const float W = 0.46f, H = 0.66f;
    /// <summary>The plate's middle over the floor.</summary>
    public const float Eye = 1.55f;
    private const float Thick = 0.012f, Radius = 0.185f, Letters = 0.085f;
    /// <summary>What lies on a plate is this far over it: nearer it would flicker (<c>ZFight</c>).</summary>
    private const float Lift = 0.009f;

    private static readonly Color Plate = InfoMesh.Srgb(0.95f, 0.95f, 0.94f), Edge = InfoMesh.Srgb(0.55f, 0.56f, 0.58f), Red = InfoMesh.Srgb(0.80f, 0.04f, 0.06f), Ink = InfoMesh.Srgb(0.10f, 0.11f, 0.13f);

    /// <param name="at">The plate's middle, on the leaf or the wall it is fixed to.</param>
    /// <param name="faces">Where it is read from, level.</param>
    public static void Draw(InfoMesh m, Vector3 at, Vector3 faces, StreetLanguage[] lang)
    {
        var right = Vector3.Up.Cross(faces).Normalized();
        var f = new InfoMesh.Face(at + faces * Thick - right * (W / 2) - Vector3.Up * (H / 2), right, Vector3.Up);
        m.Box(f, W, H, Thick, Plate, Edge);
        Round(m, f, W / 2, H - 0.045f - Radius, Radius);
        string first = InfoWords.Of(InfoWord.NoEntry, lang[0]), second = lang.Length > 1 ? InfoWords.Of(InfoWord.NoEntry, lang[1]) : "";
        if (second == first) second = "";
        Line(first, second.Length > 0 ? 0.115f : 0.075f, Letters);
        if (second.Length > 0) Line(second, 0.03f, Letters * 0.85f);

        void Line(string s, float y, float h)
        {
            h *= Math.Min(1, (W - 0.05f) / InfoMesh.Width(s, h));
            m.Text(f, (W - InfoMesh.Width(s, h)) / 2, y, s, h, Ink, Lift);
        }
    }

    /// <summary>
    /// The round sign alone, on a panel's face. The bar lies in a gap of the red, in one plane with it: laid one on the other, each a few
    /// millimetres up, they would flicker from afar.
    /// </summary>
    public static void Round(InfoMesh m, InfoMesh.Face f, float cx, float cy, float r)
    {
        const int cap = 13, side = 3;
        const float wide = 0.72f, high = 0.17f;
        float t = MathF.Asin(high);
        Vector2 On(float a) => new(cx + MathF.Cos(a) * r, cy + MathF.Sin(a) * r);
        Vector2 Corner(float x, float y) => new(cx + x * wide * r, cy + y * high * r);
        Span<Vector2> p = stackalloc Vector2[2 * cap + 1];
        foreach (int up in new[] { 1, -1 })
        {
            // over the bar and under it, from the middle of the arc round by the bar's corners, so that no edge meets another's middle
            float top = up * MathF.PI / 2, half = MathF.PI / 2 - t;
            for (int i = 0; i < cap; i++) p[i] = On(top + half * i / (cap - 1));
            (p[cap], p[cap + 1]) = (Corner(-up, up), Corner(up, up));
            for (int i = 0; i < cap - 1; i++) p[cap + 2 + i] = On(top - half + half * i / (cap - 1));
            m.Poly(f, Lift, Red, p);
            // beside it
            for (int i = 0; i < side; i++) p[i] = On((up > 0 ? 0 : MathF.PI) + t * (2f * i / (side - 1) - 1));
            (p[side], p[side + 1]) = (Corner(up, up), Corner(up, -up));
            m.Poly(f, Lift, Red, p[..(side + 2)]);
        }
        m.Rect(f, cx - r * wide, cy - r * high, cx + r * wide, cy + r * high, Lift, Plate);
    }

    [Showcase("Airport", "No entry sign")]
    private static IEnumerable<(string, Func<Node3D>)> Showcase()
    {
        foreach (var l in new[] { StreetLanguage.German, StreetLanguage.French, StreetLanguage.Italian, StreetLanguage.English })
            yield return ($"No entry sign, {l}", () =>
            {
                var node = new Node3D();
                InfoMesh.Warm();
                var m = new InfoMesh();
                Draw(m, new Vector3(0, Eye, 0), Vector3.Back, InfoWords.Languages(l));
                node.AddChild(new MeshInstance3D { Mesh = m.Commit(node) });
                return node;
            });
    }
}

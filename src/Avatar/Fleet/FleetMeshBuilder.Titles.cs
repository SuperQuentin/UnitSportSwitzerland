using Godot;
using UnitSport.Airports.Fleet;

namespace UnitSport.Avatar.Fleet;

/// <summary>
/// An airline's name along the fuselage (#2637), in the game's own font: its glyphs' triangles laid on the skin, so that it is
/// one more mesh with the figures' material. Cut at the skin's rows, each piece lies flat on the facet under it.
/// </summary>
public sealed partial class FleetMeshBuilder
{
    /// <summary>In front of the skin, m: past what the z-fight check calls a fight (8 mm).</summary>
    private const float TitleOut = 0.014f;
    private static Font? _font;

    // (the static font: the variable Saira's R and Q are drawn with crossing outlines, which TextMesh leaves out)
    private static Font? TitleFont() => _font ??= ResourceLoader.Load<FontFile>("res://assets/fonts/SairaCondensed-SemiBold.ttf");
    /// <summary>The condensed letters drawn wider.</summary>
    private const float Wide = 1.18f;

    /// <summary>A word as flat triangles: x along it from 0, y up from its foot, capitals 1 high.</summary>
    private static (Vector2[] Points, float Width)? Word(string text)
    {
        if (TitleFont() is not { } font) return null;
        using var mesh = new TextMesh { Text = text, Font = font, FontSize = 64, PixelSize = 1f / 64f, Depth = 0f, CurveStep = 3f, HorizontalAlignment = HorizontalAlignment.Left };
        if (mesh.GetSurfaceCount() == 0) return null;
        using var arrays = mesh.SurfaceGetArrays(0);
        var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        if (at.Length < 3) return null;
        using var capital = new TextMesh { Text = "H", Font = font, FontSize = 64, PixelSize = 1f / 64f, Depth = 0f };
        var h = capital.GetAabb();
        var (foot, size) = (h.Position.Y, h.Size.Y);
        if (size < 0.01f) return null;
        // (one line whatever its letters: the foot of the capitals is where the line's own is)
        float left = float.MaxValue, right = float.MinValue;
        foreach (var v in at) (left, right) = (Mathf.Min(left, v.X), Mathf.Max(right, v.X));
        int n = index.Length > 0 ? index.Length : at.Length;
        var points = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            var v = at[index.Length > 0 ? index[i] : i];
            points[i] = new Vector2((v.X - left) / size * Wide, (v.Y - foot) / size);
        }
        return (points, (right - left) / size * Wide);
    }

    /// <param name="onto">The realistic styles': a surface of this mesh.</param>
    private ArrayMesh? Titles(ArrayMesh? onto = null)
    {
        if (_s.Title.Length == 0 || Word(_s.Title) is not { } word) return null;
        // over the windows, from behind the first door, no longer than half the constant part of the fuselage
        float foot = _k.Levels[_k.WindowRow + 1] + 0.05f * _t.Depth;
        float room = (_k.UpperRow > 0 ? _k.Levels[_k.UpperRow] - 0.15f : _k.CentreY + 0.84f * _k.HalfH) - foot;
        float front = Mathf.Min(_k.BarrelFront, _k.Door(0).Z - _t.DoorWidth / 2 - 0.45f);
        float size = Mathf.Min(Mathf.Min(0.25f * _t.Depth, room), 0.55f * (front - _k.BarrelRear) / word.Width);
        // over a second door, not across its joint
        foreach (float d in _t.Doors.Select(d => d.FromNose).Concat(_t.Exits))
            if (_k.Z(d) is var at && at < front && at > front - word.Width * size - 0.5f)
            {
                foot = Mathf.Max(foot, _k.Levels[_k.DoorTo + 1] + 0.12f);
                size = Mathf.Min(size, (_k.UpperRow > 0 ? _k.Levels[_k.UpperRow] - 0.15f : _k.CentreY + 0.84f * _k.HalfH) - foot);
            }
        if (size < 0.15f) return null;
        if (_tier > 0) return RealTitles(word.Points, word.Width, size, foot, front).AddTo(onto ?? new());
        var m = new MeshScratch();
        var colour = Rgb(_s.Letters);
        foreach (int sg in new[] { 1, -1 })
        {
            float start = sg > 0 ? front : front - word.Width * size;
            var piece = new List<Vector2>(8);
            for (int i = 0; i + 2 < word.Points.Length; i += 3)
                for (int row = _k.WindowRow + 1; row < _k.Levels.Length - 1; row++)
                {
                    piece.Clear();
                    for (int j = 0; j < 3; j++) piece.Add(new Vector2(word.Points[i + j].X * size, foot + word.Points[i + j].Y * size));
                    Cut(piece, _k.Levels[row], 1f);
                    Cut(piece, _k.Levels[row + 1], -1f);
                    if (piece.Count < 3) continue;
                    Vector3 low = _k.Out(0f, _k.H[row], sg), high = _k.Out(0f, _k.H[row + 1], sg);
                    var along = high - low;
                    var normal = new Vector3(sg * along.Y, -sg * along.X, 0f).Normalized();
                    var corners = new Vector3[piece.Count];
                    for (int j = 0; j < corners.Length; j++)
                        {
                        float z = start - sg * piece[j].X;
                        corners[j] = low + along * ((piece[j].Y - _k.Levels[row]) / along.Y) + normal * TitleOut + new Vector3(0, _k.Lift(z) - _k.Lift(0f), z);
                    }
                    m.Face(corners, normal, colour);
                }
        }
        return m.Build();
    }

    /// <summary>What of a polygon lies above (keep 1) or below (keep −1) a height.</summary>
    private static void Cut(List<Vector2> p, float y, float keep)
    {
        if (p.Count == 0) return;
        var r = new List<Vector2>(p.Count + 1);
        for (int i = 0; i < p.Count; i++)
        {
            Vector2 a = p[i], b = p[(i + 1) % p.Count];
            float da = (a.Y - y) * keep, db = (b.Y - y) * keep;
            if (da >= 0f) r.Add(a);
            if (da > 0f && db < 0f || da < 0f && db > 0f) r.Add(a.Lerp(b, da / (da - db)));
        }
        p.Clear();
        p.AddRange(r);
    }
}

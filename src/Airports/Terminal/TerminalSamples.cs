using System.Globalization;
using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>Terminals to try the planner on: read from a small text file, or made up from a seed. For tests and the plan pictures.</summary>
public static class TerminalSamples
{
    /// <summary>
    /// <c>outline x,y x,y …</c>, <c>hole …</c>, <c>stand ref x,y seats contact|remote [gate]</c>, <c>height</c>, <c>levels</c>, <c>country</c>, <c>role</c>,
    /// <c>landside x y</c>, <c>kerb x,y</c>, <c>uphill Apron|Street storey</c>, <c>rim x,y,height …</c>: metres east and south.
    /// </summary>
    public static TerminalInput Read(string path) => Parse(Path.GetFileNameWithoutExtension(path), File.ReadAllLines(path));

    public static TerminalInput Parse(string key, IEnumerable<string> lines)
    {
        var ci = CultureInfo.InvariantCulture;
        Vector2 P(string s) { var c = s.Split(','); return new Vector2(float.Parse(c[0], ci), float.Parse(c[1], ci)); }
        List<Vector2> outline = [];
        var holes = new List<IReadOnlyList<Vector2>>();
        var stands = new List<TerminalStand>();
        float height = 9;
        int? levels = null;
        var country = TerminalCountry.Schengen;
        var role = TerminalRole.Main;
        Vector2? landside = null, kerb = null;
        var (uphill, storey, rim) = (UphillSide.None, 0f, new List<TerminalRim>());
        foreach (string line in lines)
        {
            var w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length < 2 || w[0] == "#") continue;
            switch (w[0])
            {
                case "outline": outline = w.Skip(1).Select(P).ToList(); break;
                case "hole": holes.Add(w.Skip(1).Select(P).ToList()); break;
                case "height": height = float.Parse(w[1], ci); break;
                case "levels": levels = int.Parse(w[1], ci); break;
                case "uphill": (uphill, storey) = (Enum.Parse<UphillSide>(w[1]), float.Parse(w[2], ci)); break;
                case "rim": rim = w.Skip(1).Select(s => new TerminalRim(P(s), float.Parse(s.Split(',')[2], ci))).ToList(); break;
                case "country": country = w[1] == "NorthAmerica" ? TerminalCountry.NorthAmerica : TerminalCountry.Schengen; break;
                case "role": role = Enum.Parse<TerminalRole>(w[1]); break;
                case "landside": landside = new Vector2(float.Parse(w[1], ci), float.Parse(w[2], ci)); break;
                case "kerb": kerb = P(w[1]); break;
                case "stand": stands.Add(new TerminalStand(w[1], P(w[2]), int.Parse(w[3], ci), w[4] == "contact", w.Length > 5 ? w[5] : null)); break;
            }
        }
        return new TerminalInput { Key = key, Role = role, Outline = outline, Holes = holes, RoofY = height, Levels = levels, Stands = stands, Country = country, Landside = landside, Kerb = kerb, Uphill = uphill, Storey = storey, Rim = rim };
    }

    /// <summary>
    /// A made-up terminal: a bar, bent or with piers, a courtyard now and then, turned any way, its stands along the
    /// walls away from the street.
    /// </summary>
    public static TerminalInput Random(int seed)
    {
        var rng = new Random(seed * 7919 + 17);
        float F(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        float w = F(40, seed % 3 == 0 ? 380 : 160), d = F(28, Math.Min(110, 30 + w * 0.5f));
        // from the street's left corner round by the apron: the outline grows piers on the way
        var p = new List<Vector2> { new(0, 0), new(w, 0) };
        float notch = F(0, 1) < 0.3f ? F(2, 9) : 0;
        if (notch > 0) { p[^1] = new(w, notch); p.Insert(1, new(w * 0.7f, 0)); p.Insert(2, new(w * 0.7f, notch)); }
        p.Add(new(w, d));
        int piers = w > 90 ? rng.Next(0, Math.Min(4, (int)(w / 60)) + 1) : 0;
        for (int i = piers - 1; i >= 0; i--)
        {
            float slot = w / piers, pw = F(16, Math.Min(38, slot * 0.6f)), x = slot * i + F(1, Math.Max(1.1f, slot - pw - 1)), len = F(30, 180), lean = F(-0.35f, 0.35f) * len * (F(0, 1) < 0.4f ? 1 : 0);
            p.Add(new(x + pw, d));
            if (F(0, 1) < 0.3f)
            {
                // a head on the pier's end
                p.Add(new(x + pw + lean, d + len)); p.Add(new(x + pw + lean + 14, d + len)); p.Add(new(x + pw + lean + 14, d + len + 30));
                p.Add(new(x + lean - 14, d + len + 30)); p.Add(new(x + lean - 14, d + len)); p.Add(new(x + lean, d + len));
            }
            else { p.Add(new(x + pw + lean, d + len)); p.Add(new(x + lean, d + len)); }
            p.Add(new(x, d));
        }
        p.Add(new(0, d));
        if (F(0, 1) < 0.35f)
        {
            // a leg off the side, at the street's end or the apron's
            float ll = F(20, 90), lw = F(14, Math.Min(30, d - 2));
            if (F(0, 1) < 0.5f) { p.Add(new(-ll, d)); p.Add(new(-ll, d - lw)); p.Add(new(0, d - lw)); }
            else { p.Add(new(0, lw)); p.Add(new(-ll, lw)); p.Add(new(-ll, 0)); }
        }
        var holes = new List<IReadOnlyList<Vector2>>();
        if (d > 70 && F(0, 1) < 0.6f) { float hx = F(0.3f, 0.6f) * w, hz = F(0.3f, 0.5f) * d; holes.Add([new(hx, hz), new(hx + 18, hz), new(hx + 18, hz + 14), new(hx, hz + 14)]); }

        var shape = new Region(p, holes);
        var stands = new List<TerminalStand>();
        foreach (var (a, b) in new Region(p).Edges())
        {
            var o = (b - a).Normalized();
            o = new Vector2(o.Y, -o.X);
            float len = a.DistanceTo(b);
            if (o.Y < -0.5f || len < 24) continue;
            int seats = rng.Next(4) switch { 0 => 100, 1 => 300, _ => 164 };
            float pitch = seats == 300 ? 66 : 42;
            for (float u = pitch / 2; u < len - 10; u += pitch)
            {
                var q = a + (b - a) * (u / len) + o * 12;
                if (!shape.Contains(q)) stands.Add(new TerminalStand($"S{stands.Count + 1}", q, seats, true));
            }
        }
        int remote = rng.Next(0, 9);
        for (int i = 0; i < remote; i++) stands.Add(new TerminalStand($"R{i + 1}", new Vector2(w * i / 8, d + 260), 164, false));
        float yaw = F(-3, 3);
        var (sin, cos) = (PlanMath.Sin(yaw), PlanMath.Cos(yaw));
        Vector2 Turned(Vector2 v) => new(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
        Vector2 T(Vector2 v) => Turned(v - new Vector2(w / 2, d / 2));
        return new TerminalInput
        {
            Key = $"random-{seed:D3}", Outline = p.Select(T).ToList(), Holes = holes.Select(h => (IReadOnlyList<Vector2>)h.Select(T).ToList()).ToList(),
            RoofY = F(6, 20), Stands = stands.Select(s => s with { Door = T(s.Door) }).ToList(), Landside = Turned(new Vector2(0, -1)),
            Country = rng.Next(2) == 0 ? TerminalCountry.Schengen : TerminalCountry.NorthAmerica,
        };
    }
}

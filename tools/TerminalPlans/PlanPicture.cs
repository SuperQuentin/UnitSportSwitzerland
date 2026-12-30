using System.Buffers.Binary;
using System.IO.Compression;
using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Tools.TerminalPlans;

/// <summary>A terminal's levels side by side as a PNG: halls by use, rooms, doors (one-way ones red with their way), machines, furniture.</summary>
public static class PlanPicture
{
    private const float Scale = 4;   // pixels a metre
    private const int Margin = 24;

    public static void Write(TerminalPlan p, string path)
    {
        var size = p.Outline.Max - p.Outline.Min;
        // the long way down the page: levels side by side
        int lw = (int)(size.X * Scale) + 2 * Margin, lh = (int)(size.Y * Scale) + 2 * Margin + 16;
        bool stack = lw > lh * 1.4f;
        int n = p.Levels.Count;
        var c = new Canvas(stack ? lw : lw * n, stack ? lh * n : lh);
        for (int l = 0; l < n; l++) Level(c, p, l, stack ? 0 : l * lw, stack ? l * lh : 0);
        c.Save(path);
    }

    private static void Level(Canvas c, TerminalPlan p, int level, int ox, int oy)
    {
        Vector2 S(Vector2 q) => new(ox + Margin + (q.X - p.Outline.Min.X) * Scale, oy + Margin + 16 + (q.Y - p.Outline.Min.Y) * Scale);
        void Poly(Turn f, Rect r, uint col) => c.Quad(S(f.Out(new(r.X0, r.Z0))), S(f.Out(new(r.X1, r.Z0))), S(f.Out(new(r.X1, r.Z1))), S(f.Out(new(r.X0, r.Z1))), col);
        void Frame(Turn f, Rect r, uint col)
        {
            Vector2[] q = [S(f.Out(new(r.X0, r.Z0))), S(f.Out(new(r.X1, r.Z0))), S(f.Out(new(r.X1, r.Z1))), S(f.Out(new(r.X0, r.Z1)))];
            for (int i = 0; i < 4; i++) c.Line(q[i], q[(i + 1) % 4], col, 1.5f);
        }
        c.Text(ox + Margin, oy + 6, $"{p.Key} LEVEL {level} {p.Levels[level].Y:F1} M", 0x202020, 2);
        var here = p.Zones.Where(z => z.Level == level).ToList();
        foreach (var z in here.Where(z => z.IsHall))
            foreach (var piece in z.Pieces)
            {
                var t = piece.Triangles();
                for (int i = 0; i + 2 < t.Count; i += 3) c.Triangle(S(t[i]), S(t[i + 1]), S(t[i + 2]), Colour(z.Kind, z.Access));
            }
        foreach (var z in here.Where(z => z.Patch)) Poly(z.Frame, z.Room!.Value, Colour(z.Kind, z.Access));
        // where the roof goes down: an arm's mouth
        foreach (var z in here) foreach (var arm in z.Arms) c.Line(S(arm.A), S(arm.B), 0xE000E0, 3);
        foreach (var w in TerminalWall.Of(p, level)) c.Line(S(w.A), S(w.B), w.Other == TerminalWall.Drop ? 0xA0A0A0u : 0x303030u, 2);
        foreach (var d in p.Doors.Where(d => d.Level == level && d.Kind == DoorKind.Opening && d.Ref == null))
        {
            var t = new Vector2(-d.Out.Y, d.Out.X) * d.Width / 2;
            c.Line(S(d.At - t), S(d.At + t), 0xE8E8E8, 3);
        }
        foreach (var z in here.Where(z => !z.IsHall && !z.Patch)) { Poly(z.Frame, z.Room!.Value, Colour(z.Kind, z.Access)); Frame(z.Frame, z.Room!.Value, 0x303030); }
        foreach (var a in p.Anchors.Where(a => a.Level == level))
        {
            if (a.Kind == AnchorKind.Queue) { Frame(a.Frame, new Rect(-a.W / 2, -a.D / 2, a.W / 2, a.D / 2), 0x9060C0); continue; }
            if (a.Kind == AnchorKind.Board) { Poly(a.Frame, new Rect(-a.W / 2, -0.15f, a.W / 2, 0.15f), 0x000000); continue; }
            foreach (var r in TerminalFootprint.Solids(a)) Poly(a.Frame, r, a.Kind switch { AnchorKind.Seat => 0x3A6EA5u, AnchorKind.Belt => 0x505050u, _ => 0x7A4A20u });
        }
        foreach (var l in p.Links.Where(l => l.LowerLevel == level || l.UpperLevel == level && l.Hole))
        {
            Poly(l.Frame, new Rect(-l.Width / 2, 0, l.Width / 2, l.Run), l.Kind switch { LinkKind.EscalatorUp => 0x30A030u, LinkKind.EscalatorDown => 0xC04040u, LinkKind.Lift => 0x4040A0u, _ => 0x909090u });
            c.Line(S(l.Lower), S(l.Frame.Out(new Vector2(0, 0.8f))), 0x000000, 1.5f);
        }
        foreach (var d in p.Doors.Where(d => d.Level == level && (d.Kind != DoorKind.Opening || d.Ref != null)))
        {
            var t = new Vector2(-d.Out.Y, d.Out.X) * d.Width / 2;
            uint col = d.OneWay ? 0xE00000u : d.Kind switch { DoorKind.Gate => 0x0060FF, DoorKind.Apron => 0x00A0C0, DoorKind.Entrance => 0x00A000, DoorKind.Staff => 0x808000, _ => 0xFFFFFF };
            c.Line(S(d.At - t), S(d.At + t), col, 4);
            if (d.OneWay || d.To < 0) c.Line(S(d.At), S(d.At + d.Out * 2.5f), col, 2);
        }
        foreach (var z in here)
        {
            string name = z.Patch ? z.Name ?? "" : Label(z);
            var at = S(z.IsHall ? Inner(z) : z.Middle);
            c.Text((int)at.X - name.Length * 2, (int)at.Y - 3, name, 0x000000, 1);
        }
    }

    private static Vector2 Inner(TerminalZone z)
    {
        // the point farthest from the walls, on a coarse grid: a label inside an odd shape
        var p = z.Pieces.MaxBy(q => q.Area)!;
        float best = -1;
        var at = z.Middle;
        for (float x = p.Min.X; x < p.Max.X; x += Math.Max(1, (p.Max.X - p.Min.X) / 24))
            for (float y = p.Min.Y; y < p.Max.Y; y += Math.Max(1, (p.Max.Y - p.Min.Y) / 24))
                if (p.Contains(new Vector2(x, y)) && p.EdgeDistance(new Vector2(x, y)) is var d && d > best) { best = d; at = new Vector2(x, y); }
        return at;
    }

    private static string Label(TerminalZone z) => z.Kind switch
    {
        ZoneKind.Toilets => "WC", ZoneKind.TicketOffice => "TICKETS", ZoneKind.CarRental => "CARS", ZoneKind.DutyFree => "DUTY FREE", ZoneKind.KidsArea => "KIDS",
        ZoneKind.WayOut => "ARRIVALS WAY",
        ZoneKind.Circulation => z.Access switch { Access.Airside => "LOUNGE A", Access.International => "LOUNGE INTL", Access.Arrived => "WAY OUT", _ => "HALL" },
        ZoneKind.PassportOut => "PASSPORT OUT", ZoneKind.PassportIn => "PASSPORT IN", ZoneKind.CheckIn => "CHECK-IN", ZoneKind.ArrivalsHall => "ARRIVALS", ZoneKind.BaggageHall => "BAGS",
        _ => z.Kind.ToString().ToUpperInvariant(),
    };

    private static uint Colour(ZoneKind k, Access a) => k switch
    {
        ZoneKind.CheckIn => 0xF6E3B0, ZoneKind.ArrivalsHall => 0xF3D3A8, ZoneKind.Security => 0xF0A0A0, ZoneKind.PassportOut or ZoneKind.PassportIn => 0xE4A0D8, ZoneKind.Reclaim => 0xC9C0E8,
        ZoneKind.WayOut => 0xE6DCF4, ZoneKind.Customs => 0xDDA8C8, ZoneKind.Staff => 0xCFCFCF, ZoneKind.BaggageHall => 0xB8B8B0, ZoneKind.GateLounge => 0x9CC8F0, ZoneKind.BusGate => 0x9CE0E0, ZoneKind.DutyFree => 0xF8C060,
        ZoneKind.Shop => 0xF8E070, ZoneKind.Food => 0xF09A5A, ZoneKind.Toilets => 0x80B8B8, ZoneKind.Lounge => 0xB89AD0, ZoneKind.KidsArea => 0xA0E090, ZoneKind.Prayer => 0xD8E0A0,
        ZoneKind.TicketOffice => 0xE0C080, ZoneKind.CarRental => 0xE8B090, ZoneKind.Observation => 0xC0E8D0,
        _ => a switch { Access.Airside => 0xDDF0DD, Access.International => 0xD6E4F8, Access.Arrived => 0xE6DCF4, Access.Landside => 0xF8EED0, _ => 0xD0D0D0 },
    };

    /// <summary>Pixels, triangles, thick lines and a small face for capitals.</summary>
    private sealed class Canvas(int w, int h)
    {
        private readonly uint[] _p = Enumerable.Repeat(0xFFFFFFu, w * h).ToArray();

        private void Dot(int x, int y, uint c) { if (x >= 0 && y >= 0 && x < w && y < h) _p[y * w + x] = c; }

        public void Triangle(Vector2 a, Vector2 b, Vector2 d, uint col)
        {
            int x0 = (int)Math.Min(a.X, Math.Min(b.X, d.X)), x1 = (int)Math.Max(a.X, Math.Max(b.X, d.X)) + 1, y0 = (int)Math.Min(a.Y, Math.Min(b.Y, d.Y)), y1 = (int)Math.Max(a.Y, Math.Max(b.Y, d.Y)) + 1;
            float s = (b - a).Cross(d - a) < 0 ? -1 : 1;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var q = new Vector2(x + 0.5f, y + 0.5f);
                    if (s * (b - a).Cross(q - a) >= 0 && s * (d - b).Cross(q - b) >= 0 && s * (a - d).Cross(q - d) >= 0) Dot(x, y, col);
                }
        }

        public void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, uint col) { Triangle(a, b, c, col); Triangle(a, c, d, col); }

        public void Line(Vector2 a, Vector2 b, uint col, float thick)
        {
            var d = b - a;
            float len = d.Length();
            if (len < 0.01f) return;
            var n = new Vector2(-d.Y, d.X) / len * thick / 2;
            Quad(a - n, b - n, b + n, a + n, col);
        }

        private const string Faces = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-./";
        // 3 x 5 bits a sign, rows from the top
        private static readonly int[] Bits =
        [
            0b010101111101101, 0b110101110101110, 0b011100100100011, 0b110101101101110, 0b111100110100111, 0b111100110100100, 0b011100101101011, 0b101101111101101, 0b111010010010111, 0b001001001101010,
            0b101101110101101, 0b100100100100111, 0b101111111101101, 0b110101101101101, 0b010101101101010, 0b110101110100100, 0b010101101110011, 0b110101110101101, 0b011100010001110, 0b111010010010010,
            0b101101101101111, 0b101101101101010, 0b101101111111101, 0b101101010101101, 0b101101010010010, 0b111001010100111, 0b111101101101111, 0b010110010010111, 0b110001010100111, 0b110001010001110,
            0b101101111001001, 0b111100110001110, 0b011100111101111, 0b111001010010010, 0b111101111101111, 0b111101111001110, 0b000000111000000, 0b000000000000010, 0b001001010100100,
        ];

        public void Text(int x, int y, string s, uint col, int size)
        {
            foreach (char ch in s.ToUpperInvariant())
            {
                int k = Faces.IndexOf(ch);
                if (k >= 0)
                    for (int b = 0; b < 15; b++)
                        if ((Bits[k] >> (14 - b) & 1) != 0)
                            for (int i = 0; i < size * size; i++) Dot(x + b % 3 * size + i % size, y + b / 3 * size + i / size, col);
                x += 4 * size;
            }
        }

        public void Save(string path)
        {
            using var fs = File.Create(path);
            fs.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            var head = new byte[13];
            BinaryPrimitives.WriteInt32BigEndian(head, w);
            BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), h);
            (head[8], head[9]) = (8, 2);
            Chunk(fs, "IHDR", head);
            using var raw = new MemoryStream();
            using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
            {
                var row = new byte[1 + w * 3];
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        uint c = _p[y * w + x];
                        (row[1 + x * 3], row[2 + x * 3], row[3 + x * 3]) = ((byte)(c >> 16), (byte)(c >> 8), (byte)c);
                    }
                    z.Write(row);
                }
            }
            Chunk(fs, "IDAT", raw.ToArray());
            Chunk(fs, "IEND", []);
        }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            Span<byte> n = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(n, data.Length);
            s.Write(n);
            var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            s.Write(body);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in body) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ crc >> 1 : crc >> 1; }
            BinaryPrimitives.WriteUInt32BigEndian(n, ~crc);
            s.Write(n);
        }
    }
}

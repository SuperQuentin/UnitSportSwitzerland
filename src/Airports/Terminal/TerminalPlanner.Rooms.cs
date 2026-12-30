using Godot;
using N = UnitSport.Airports.Terminal.TerminalNorms;

namespace UnitSport.Airports.Terminal;

public static partial class TerminalPlanner
{
    private sealed partial class Work
    {
        private void Anchor(AnchorKind kind, int zone, Vector2 at, float yaw, float w = 0, float d = 0, float y = 0, string? name = null, bool solid = false)
        {
            var a = new TerminalAnchor(kind, zone, _zones[zone].Level, at, yaw, w, d, y, name, solid);
            _anchors.Add(a);
            if (_grids.TryGetValue(HallOf(zone), out var g))
                foreach (var r in TerminalFootprint.Solids(a)) g.Mark(r, a.Frame, solid: true);
        }

        /// <summary>
        /// A table of flights in a hall, about <paramref name="off"/> past a door: nearer or further where a shop stands there or
        /// hides it from who stands before it, lower and smaller where the ceiling is low.
        /// </summary>
        private void Table(int zone, Vector2 door, Vector2 into, float off, float yaw, float w, string name)
        {
            const float high = 3.2f, low = 2.3f, gap = 0.05f;
            Vector2 across = new(-into.Y, into.X), front = new Turn(Vector2.Zero, yaw).AxisZ;
            // (what hangs there is as low as the lowest room under it)
            float Over(float d)
            {
                float over = HeadroomAt(zone, door + into * d);
                for (int i = -2; i <= 2; i++)
                {
                    var p = door + into * d + across * (i * w / 4);
                    if (!_zones[zone].Holds(p)) return 0;
                    over = Math.Min(over, HeadroomAt(zone, p));
                    // (and what is as low between it and its readers)
                    for (int k = 0; k <= 4; k++)
                    {
                        var q = p + front * k;
                        foreach (var z in _zones) if (!z.Patch && z.Level == _zones[zone].Level && z.Id != zone && z.Holds(q)) over = Math.Min(over, z.ClearAt(q));
                    }
                }
                return over;
            }
            float best = off, most = Over(off);
            foreach (float more in new[] { 1.5f, 3, -1.5f, -3, 4.5f, 6, 8, 10, 12, 15, 18 })
                if (Over(off + more) is var c && c > most + 0.1f) (best, most) = (off + more, c);
            var at = door + into * best;
            float clear = (most > 0 ? most : HeadroomAt(zone, at)) - gap;
            w = Math.Min(w, Math.Max(1.6f, (clear - low) / 0.36f));
            Anchor(AnchorKind.Board, zone, at, yaw, w, 0.2f, Math.Clamp(clear - TerminalFootprint.BoardHeight(w), low, high), name);
        }

        private int HallOf(int zone) => _zones[zone].Parent >= 0 ? _zones[zone].Parent : zone;

        // ---- controls -------------------------------------------------------------------------------------------------

        /// <summary>The check-in desks' strip along the wall the bags go through, or null when there is no length for one.</summary>
        private Rect? DeskRow()
        {
            float x0 = _core.X0 + _sleeveL + 1, x1 = _bag - 1;
            return x1 - x0 < N.DeskPitch * 2 ? null : new Rect(x0, _z1 - N.DeskDepth, x1, _z1);
        }

        private void Controls()
        {
            CheckInDesks();
            Lanes();
            if (_passOut >= 0) Booths(_passOut, new Vector2(1, 0));
            if (_passIn >= 0) Booths(_passIn, ClaimFirst || _landed >= 0 ? new Vector2(0, -1) : new Vector2(-1, 0));
            Belts();
            if (_customs >= 0)
            {
                // the red channel's benches at one end, the green way free
                var c = _zones[_customs].Pieces.MaxBy(p => p.Area)!;
                var g = Grid(_customs);
                for (float x = c.Max.X - 2.2f; x > c.Min.X + 2 && _anchors.Count(a => a.Kind == AnchorKind.CustomsBench) < 3; x -= 3.4f)
                {
                    var r = new Rect(x - 1.2f, (c.Min.Y + c.Max.Y) / 2 - 0.4f, x + 1.2f, (c.Min.Y + c.Max.Y) / 2 + 0.4f);
                    if (g.Free(r)) Anchor(AnchorKind.CustomsBench, _customs, r.Center, MathF.PI, r.W, r.D, solid: true);
                }
            }
        }

        /// <summary>Desks counted so far, through every row of the hall.</summary>
        private int _desks;

        /// <summary>What people queue in before a desk, and what stays free before that, metres from its front.</summary>
        private const float DeskLine = 9;

        /// <summary>
        /// As many desks as the peak hour needs (#3171): the row before the bags' hall first, then the rest of that wall (the
        /// belts go under the floor), then islands of two rows back to back where the hall is deep enough for them and the lines on both sides,
        /// then short rows wherever one fits. The hall keeps more than half of its floor for all else.
        /// </summary>
        private void CheckInDesks()
        {
            var g = Grid(_checkIn);
            float served = _pax * N.Originating, deep = Math.Clamp(_z1 - _core.Z0 - N.DeskDepth - 8, 0, 6);
            if (DeskRow() is { } row)
            {
                Desks(new Vector2(row.X0, _z1), new Vector2(1, 0), new Vector2(0, -1), (int)(row.W / N.DeskPitch), deep);
                g.Take(row);
            }
            int need = (int)MathF.Ceiling(served * N.DeskShare / N.PerDesk);
            const int block = 5;
            const float wide = block * N.DeskPitch;
            float left = _zones[_checkIn].Area * 0.45f - _desks * N.DeskPitch * (N.DeskDepth + DeskLine);
            bool More(float area) => _desks < need && left >= area;
            for (float x = _bag; x + wide <= (Two ? _core.X1 - _sleeveR : _public) - 1 && More(wide * (N.DeskDepth + DeskLine)); x += 0.5f)
            {
                var all = new Rect(x, _z1 - N.DeskDepth - 1.4f - deep, x + wide, _z1);
                if (!g.Free(all) || !g.Joins(all)) continue;
                Desks(new Vector2(x, _z1), new Vector2(1, 0), new Vector2(0, -1), block, deep);
                g.Take(new Rect(x, _z1 - N.DeskDepth, x + wide, _z1));
                g.Reserve(new Rect(x, _z1 - N.DeskDepth - DeskLine, x + wide, _z1));
                left -= wide * (N.DeskDepth + DeskLine);
                x += wide;
            }
            const float line = 4, half = N.DeskDepth + 1.4f + line;
            foreach (int n in new[] { 2 * block, block })
            {
                float len = n * N.DeskPitch;
                // all of them on one line, clear of the row at the wall and its queues
                for (float z1 = _z1 - N.DeskDepth - DeskLine; z1 - len >= _core.Z0 + 6 && More(0); z1 -= 1)
                    for (float x = _core.X0 + _sleeveL + half + 1; x + half <= (Two ? _core.X1 - _sleeveR : _public) - 1 && More(2 * half * len); x += 1)
                    {
                        var all = new Rect(x - half, z1 - len, x + half, z1);
                        if (!g.Free(all) || !g.Joins(all)) continue;
                        foreach (int s in new[] { 1, -1 }) Desks(new Vector2(x, s > 0 ? z1 - len : z1), new Vector2(0, s), new Vector2(s, 0), n, line);
                        g.Take(new Rect(x - N.DeskDepth, z1 - len, x + N.DeskDepth, z1));
                        g.Reserve(all.Grow(1.5f));
                        left -= 2 * half * len;
                        x += 2 * half;
                    }
            }
            // (the airlines' own counter before short rows take what is left)
            foreach (var (w, d) in new[] { (10f, 6f), (7, 5), (5, 5) })
                if (Put(_checkIn, new Want(ZoneKind.TicketOffice, w, d)) != null) break;
            foreach (int n in new[] { block, 3 })
                while (More(n * N.DeskPitch * (half + 1.5f)) && g.Place(n * N.DeskPitch, half, null, 0, 2.2f) is { } at)
                {
                    var (along, front) = (at.AxisX, at.AxisZ);
                    Desks(at.Origin - along * (n * N.DeskPitch / 2) - front * (half / 2), along, front, n, line);
                    g.Mark(new Rect(-n * N.DeskPitch / 2, -half / 2, n * N.DeskPitch / 2, half / 2 + 1.5f), at, solid: false);
                    g.Mark(new Rect(-n * N.DeskPitch / 2, -half / 2, n * N.DeskPitch / 2, N.DeskDepth - half / 2), at, solid: true);
                    left -= n * N.DeskPitch * (half + 1.5f);
                }
            // self-service by every way into the hall, between the doors and the queues
            int kiosks = Math.Clamp((int)MathF.Ceiling(served * N.KioskShare / N.PerKiosk), 2, 40);
            var ways = _doors.Where(d => d.Kind == DoorKind.Entrance && d.From == _checkIn).Select(d => d.At - d.Out * 9)
                .Concat(_links.Where(l => l.UpperZone == _checkIn).Select(l => l.Frame.Out(new Vector2(0, l.Run + 6)))).Append(new Vector2((_core.X0 + _bag) / 2, _core.Z0 + (_z1 - _core.Z0) * 0.45f)).ToList();
            for (int put = 0, turn = 0, missed = 0; put < kiosks && missed < ways.Count; turn++)
            {
                Turn? spot = null;
                int row4 = Math.Min(4, kiosks - put);
                for (; row4 > 0 && spot == null; row4 -= 2)
                {
                    spot = g.Place(row4 * 1.2f + 0.3f, 1.5f, ways[turn % ways.Count], 14, 2, lean: 0);
                    if (spot != null) break;
                }
                if (spot is not { } at) { missed++; continue; }
                missed = 0;
                for (int i = 0; i < row4; i++) Anchor(AnchorKind.Kiosk, _checkIn, at.Out(new Vector2((i - (row4 - 1) / 2f) * 1.2f, 0)), at.Yaw, 0.7f, 0.6f, name: $"{++put}", solid: true);
                // room to stand at them
                g.Mark(new Rect(-row4 * 0.6f, 0, row4 * 0.6f, 2), at, solid: false);
            }
        }

        /// <summary>
        /// A row of desks with its boards and its queues: <paramref name="from"/> the end it is counted from, at its back, <paramref name="along"/> the
        /// way it runs, <paramref name="front"/> where its passengers stand.
        /// </summary>
        private void Desks(Vector2 from, Vector2 along, Vector2 front, int n, float line)
        {
            float yaw = Turn.Facing(front);
            const int five = 5;
            for (int i = 0; i < n; i++)
            {
                var at = from + along * ((i + 0.5f) * N.DeskPitch);
                // blocks of ten; every other one of a block's first desks takes bags only
                Anchor(i % 10 >= 7 ? AnchorKind.BagDrop : AnchorKind.Desk, _checkIn, at + front * (N.DeskDepth / 2), yaw, N.DeskPitch - 0.02f, N.DeskDepth - 0.1f, name: $"{++_desks}", solid: true);
                if (i % five != 0) continue;
                int m = Math.Min(five, n - i);
                Anchor(AnchorKind.Board, _checkIn, at + along * ((m - 1) / 2f * N.DeskPitch) + front * 0.2f, yaw, m * N.DeskPitch - 0.6f, 0.1f, 2.6f, $"desks {_desks}-{_desks + m - 1}");
                float qw = m * N.DeskPitch - 0.8f;
                if (qw > 2.4f && line >= 2.4f)
                    Anchor(AnchorKind.Queue, _checkIn, at + along * ((m - 1) / 2f * N.DeskPitch) + front * (N.DeskDepth + 1.4f + line / 2), Turn.Facing(-front), qw, line, name: $"desks {_desks}");
            }
        }

        private void Lanes()
        {
            var room = new Rect(_bag, _z1, _sec, _z2);
            int n = Math.Max(1, (int)((room.W - 0.6f) / N.LanePitch));
            float pitch = Math.Min((room.W - 0.6f) / n, 6), depth = room.D, len = Math.Clamp(depth - 9, 4, N.LaneLength);
            float z = _z2 - 3 - len / 2, x = room.Center.X - pitch * n / 2;
            for (int i = 0; i < n; i++)
                Anchor(AnchorKind.Lane, _security, new Vector2(x + pitch * (i + 0.5f), z), 0, pitch, len, name: $"{i + 1}");
            // what the lanes leave at the sides is walled: nobody walks round an arch
            float side = x - room.X0;
            if (side > 0.35f)
                foreach (float sx in new[] { room.X0 + side / 2, room.X1 - side / 2 })
                    Anchor(AnchorKind.Sign, _security, new Vector2(sx, z), MathF.PI, side, 0.3f, name: "barrier", solid: true);
            float q = z - len / 2 - _z1 - 3;
            if (q >= 2.4f) Anchor(AnchorKind.Queue, _security, new Vector2(room.Center.X, _z1 + 1.8f + q / 2), 0, Math.Max(2.4f, pitch * n - 1), q, name: "security");
        }

        /// <summary>A row of booths and e-gates across a control room, passed in <paramref name="way"/>'s direction only.</summary>
        private void Booths(int zone, Vector2 way)
        {
            var piece = _zones[zone].Pieces.MaxBy(p => p.Area)!;
            var f = new Turn((piece.Min + piece.Max) / 2, Turn.Facing(way));
            var (a, b) = (f.In(piece.Min), f.In(piece.Max));
            float half = Math.Abs(a.X - b.X) / 2, deep = Math.Abs(a.Y - b.Y);
            float z = Math.Min(1.5f, deep / 2 - 3.2f);
            int booths = Math.Max(1, (int)(2 * half * (1 - _in.Country.EGateShare) / N.BoothPitch));
            float x = -half;
            var units = new List<(AnchorKind Kind, float W)>();
            for (int i = 0; i < booths; i++) units.Add((AnchorKind.PassportBooth, N.BoothPitch));
            while (units.Sum(u => u.W) + N.EGatePitch <= 2 * half) units.Add((AnchorKind.EGate, N.EGatePitch));
            float spare = 2 * half - units.Sum(u => u.W);
            int no = 0;
            foreach (var (kind, w) in units)
            {
                Anchor(kind, zone, f.Out(new Vector2(x + w / 2, z)), f.Yaw, w, 1.8f, name: $"{++no}", solid: true);
                x += w;
            }
            if (spare > 0.05f) Anchor(AnchorKind.Sign, zone, f.Out(new Vector2(half - spare / 2, z)), f.Yaw + MathF.PI, spare, 0.3f, name: "barrier", solid: true);
            float q = deep / 2 + z - 1.8f - 2.5f;
            if (q >= 2) Anchor(AnchorKind.Queue, zone, f.Out(new Vector2(0, -deep / 2 + 1.5f + q / 2)), f.Yaw, Math.Max(2.4f, 2 * half - 2), q, name: "passport");
        }

        private void Belts()
        {
            if (_reclaim < 0) return;
            var g = Grid(_reclaim);
            var b = _zones[_reclaim].Pieces.MaxBy(p => p.Area)!;
            float w = b.Max.X - b.Min.X, d = b.Max.Y - b.Min.Y;
            // as many as the hall holds, the long way of the hall's depth, at least one
            float len = Math.Clamp(d - 7, 6, 22), pitch = N.BeltWidth + 6;
            int n = Math.Clamp((int)((w - 3) / pitch), 1, 12);
            for (int i = 0, k = 0; i < n; i++)
            {
                float x = b.Min.X + w * (i + 0.5f) / n;
                for (float l = len; l >= 5; l -= 2)
                {
                    bool put = false;
                    for (float dx = 0; dx <= 3 && !put; dx += 1)
                        foreach (int s in dx == 0 ? new[] { 1 } : [1, -1])
                        {
                            var r = new Rect(x + s * dx - N.BeltWidth / 2, (b.Min.Y + b.Max.Y) / 2 - l / 2, x + s * dx + N.BeltWidth / 2, (b.Min.Y + b.Max.Y) / 2 + l / 2);
                            if (!g.Free(r) || !g.Joins(r)) continue;
                            Anchor(AnchorKind.Belt, _reclaim, r.Center, 0, r.W, r.D, name: $"{++k}", solid: true);
                            Anchor(AnchorKind.Board, _reclaim, r.Center, MathF.PI, 1.6f, 0.2f, 2.6f, $"belt {k}");
                            put = true;
                            break;
                        }
                    if (put) break;
                }
            }
            // a shallow hall: one along it, where the ways through leave the floor
            for (float l = 14; l >= 5 && !_anchors.Any(a => a.Kind == AnchorKind.Belt); l -= 1)
                if (g.Place(l, 3.4f, g.Frame.In((b.Min + b.Max) / 2), 2, 0, lean: 0) is { } at)
                {
                    Anchor(AnchorKind.Belt, _reclaim, at.Origin, at.Yaw + MathF.PI / 2, 3.4f, l, name: "1", solid: true);
                    Anchor(AnchorKind.Board, _reclaim, at.Origin, MathF.PI, 1.6f, 0.2f, 2.6f, "belt 1");
                }
            if (!_anchors.Any(a => a.Kind == AnchorKind.Belt)) _notes.Add("no room for a baggage belt");
            if (g.Place(4, 1.2f, null, 0, 0.5f) is { } t) { Anchor(AnchorKind.Trolleys, _reclaim, t.Origin, t.Yaw, 4, 1, solid: true); }
        }

        // ---- gates ----------------------------------------------------------------------------------------------------

        /// <summary>Gates counted so far, for those without a name.</summary>
        private int number;

        private void Gates()
        {
            var halls = _zones.Where(z => z.IsHall && z.Level == _top && z.Kind is ZoneKind.Pier or ZoneKind.Circulation && z.Access is Access.Airside or Access.International).ToList();
            var walls = halls.SelectMany(z => Facade(z.Id).Select(f => (Zone: z.Id, z.Access, f.A, f.B, f.Out))).Where(f => f.A.DistanceTo(f.B) >= 3).ToList();
            var wants = new List<(TerminalStand Stand, int Zone, Vector2 At, Vector2 Out, float Off)>();
            var bus = _stands.Where(s => !s.Contact).ToList();
            var stands = new Queue<TerminalStand>(_stands.Where(s => s.Contact).OrderBy(s => s.Door.X).ThenBy(s => s.Door.Y));
            while (stands.TryDequeue(out var s))
            {
                float best = float.MaxValue, off = 0;
                (int Zone, Vector2 At, Vector2 Out) at = (-1, default, default);
                foreach (var f in walls)
                {
                    float len = f.A.DistanceTo(f.B), m = Math.Min(2.5f, len / 2);
                    var d = (f.B - f.A) / len;
                    float u0 = Math.Clamp(d.Dot(s.Door - f.A), m, len - m);
                    // beside the gates already there: the nearest free place along the wall
                    foreach (float shift in Shifts)
                    {
                        float u = u0 + shift;
                        if (u < m - 0.01f || u > len - m + 0.01f) continue;
                        var p = f.A + d * u;
                        float dist = p.DistanceTo(s.Door);
                        float cost = dist + (s.International is { } abroad && abroad != (f.Access == Access.International) ? 25 : 0);
                        // a door behind the wall's back is reached round the corner
                        if (f.Out.Dot(s.Door - p) < -1) cost += 8;
                        if (!_zones[f.Zone].Holds(p - f.Out * 2.5f)) continue;
                        if (cost >= best) continue;
                        // and beside a passage or an escalator
                        if (!Grid(f.Zone).Unbuilt(new Rect(-3, -4, 3, -0.7f), new Turn(p, Turn.Facing(f.Out)), kept: false)) cost += 12;
                        if (cost >= best) continue;
                        if (wants.Any(w => w.At.DistanceTo(p) < 5)) continue;
                        (best, off, at) = (cost, dist, (f.Zone, p, f.Out));
                    }
                }
                if (at.Zone >= 0 && off <= 70 && WideBy(at.Zone, at.At - at.Out * 1.5f) == null)
                {
                    // a wall of a slit nobody walks out of: the next best one
                    walls.RemoveAll(f => f.Zone == at.Zone && f.Out == at.Out && Math.Abs((at.At - f.A).Dot(f.Out)) < 0.01f && (at.At - f.A).Dot(at.At - f.B) <= 0);
                    stands.Enqueue(s);
                    continue;
                }
                if (at.Zone < 0 || off > 70) { bus.Add(s); if (at.Zone >= 0) _notes.Add($"stand {s.Ref}: no airside wall within 70 m, served by bus"); continue; }
                wants.Add((s, at.Zone, at.At, at.Out, off));
            }
            var busFacade = _bus >= 0 ? new[] { _bus, _alsoBus }.Where(z => z >= 0).SelectMany(z => Facade(z).Select(f => (Zone: z, _zones[z].Access, f.A, f.B, f.Out))).Where(f => f.A.DistanceTo(f.B) >= 3).ToList() : walls;
            // stands without a wall of their own share doors to the buses (or to the apron on foot), one for three stands; each door
            // has the name the schedule has for them
            var called = bus.Select(s => s.Gate).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            int doors = called.Count == 0 || called.Count == bus.Count ? TerminalPlace.BusDoors(bus.Count) : Math.Min(8, called.Count);
            var reached = _in.BusWalls.Select(w => (At: Seen(_frame.In(w.At)), Ahead: Seen(_frame.In(w.At + w.Out)))).ToList();
            var spots = new List<(int Zone, Vector2 At, Vector2 Out)>();
            for (int i = 0; i < doors; i++)
            {
                float best = 0;
                (int Zone, Vector2 At, Vector2 Out) at = (-1, default, default);
                foreach (var f in busFacade)
                {
                    float len = f.A.DistanceTo(f.B);
                    var d = (f.B - f.A) / len;
                    for (float u = 2; u <= len - 2; u += 2)
                    {
                        var p = f.A + d * u;
                        if (!_zones[f.Zone].Holds(p - f.Out * 2.5f)) continue;
                        if (Shut(p, f.Out)) continue;
                        // (an upper floor's own bus doors have stairs down, but where that floor is the apron's one walks straight out)
                        if (OffGround(p, _in.Uphill == UphillSide.Apron ? _levels[_zones[f.Zone].Level].Y : 0) > (spots.Count == 0 ? 2.2f : DoorStep)) continue;
                        float room = 30;
                        foreach (var o in wants) room = Math.Min(room, o.At.DistanceTo(p));
                        foreach (var o in spots) room = Math.Min(room, o.At.DistanceTo(p) * 1.6f);
                        if (_bus < 0 && f.Access != Access.Airside) room -= 6;
                        if (f.Out.Y < -0.7f) room -= 10;   // not onto the street
                        room -= 0.01f * p.X;               // ties: from one side, always the same
                        if (room <= 5) continue;
                        // where a bus gets to before anywhere else
                        if (reached.Exists(w => (w.Ahead - w.At).Dot(f.Out) > 0.9f && w.At.DistanceTo(p) < 8)) room += 100;
                        if (room > best) (best, at) = (room, (f.Zone, p, f.Out));
                    }
                }
                if (at.Zone < 0) break;
                spots.Add(at);
            }
            // the ways out to doors on walkways stay free of other gates' lounges
            foreach (var w in wants.Select(w => (w.Zone, w.At, w.Out)).Concat(spots.Where(b => !(WideBy(b.Zone, b.At - b.Out * 1.5f) is { } near && near.At.DistanceTo(b.At) < 7))))
                if (!Grid(w.Zone).Open(Around(Grid(w.Zone).Frame.In(w.At - w.Out * 4), 3))) WideBy(w.Zone, w.At - w.Out * 1.5f, keep: true);
            static Rect Around(Vector2 p, float by) => new(p.X - by, p.Y - by, p.X + by, p.Y + by);
            var doorways = wants.Select(w => (w.Zone, w.At, w.Out)).Concat(spots).ToLookup(d => d.Zone, d => new Turn(d.At, Turn.Facing(d.Out)));
            DutyFree([.. doorways[_lounge]]);
            if (ToiletsFirst) Toilets(doorways);

            var placed = new List<(Turn F, Rect R, int Level)>();
            // numbered as they are walked past, along the building
            foreach (var w in wants.OrderBy(w => _zones[w.Zone].Access).ThenBy(w => _mirror ? -w.At.X : w.At.X).ThenBy(w => w.At.Y))
            {
                float gap = 48;
                foreach (var o in wants) if (o.Stand != w.Stand && o.Zone == w.Zone && o.Out.Dot(w.Out) > 0.5f) gap = Math.Min(gap, o.At.DistanceTo(w.At));
                float seats = w.Stand.Seats * N.LoadFactor * N.LoungeArea;
                number++;
                string name = w.Stand.Gate ?? $"{number}";
                int door = _doors.Count;
                _doors.Add(new TerminalDoor(DoorKind.Gate, _top, w.Zone, TerminalDoor.Outside, w.At, w.Out, 1.6f, 2.4f, false, name));
                Anchor(AnchorKind.BridgeDoor, w.Zone, w.At, Turn.Facing(w.Out), 1.6f, 0, name: name);
                int zone = GateLounge(w.Zone, w.At, w.Out, Math.Clamp(gap - 0.5f, 6, 26), seats, placed, name, ZoneKind.GateLounge);
                KeepFree(w.Zone, w.At, -w.Out, 1.6f);
                _gates.Add(new TerminalGate(name, w.Stand.Ref, true, _zones[w.Zone].Access, zone, door, w.Stand.Seats, w.Stand.Gate != null, w.Off));
            }
            if (bus.Count == 0) return;
            int made = 0;
            var ids = new List<(int Door, int Zone, string Name)>();
            foreach (var at in spots)
            {
                number++;
                string name = made < called.Count ? called[made] : $"{number}";
                int door = _doors.Count;
                _doors.Add(new TerminalDoor(DoorKind.Apron, _zones[at.Zone].Level, at.Zone, TerminalDoor.Outside, at.At, at.Out, 2.4f, 2.4f, false, name));
                Anchor(AnchorKind.BusDoor, at.Zone, at.At, Turn.Facing(at.Out), 2.4f, 0, name: name);
                int zone = GateLounge(at.Zone, at.At, at.Out, 14, 150, placed, name, ZoneKind.BusGate);
                KeepFree(at.Zone, at.At, -at.Out, 2.4f);
                ids.Add((door, zone, name));
                made++;
            }
            if (made == 0) { _notes.Add("no wall for a bus gate"); return; }
            for (int i = 0; i < bus.Count; i++)
            {
                var (door, zone, name) = bus[i].Gate is { } its && ids.FindIndex(d => d.Name == its) is >= 0 and var own ? ids[own] : ids[i % ids.Count];
                _gates.Add(new TerminalGate(bus[i].Gate ?? name, bus[i].Ref, false, _zones[_doors[door].From].Access, zone, door, bus[i].Seats, bus[i].Gate != null, 0));
            }
        }

        /// <summary>The big shop right behind security, before the lounges take the floor: a tenth of the common hall. Not before a gate's door.</summary>
        private void DutyFree(List<Turn> gates)
        {
            if (_lounge < 0) return;
            var z = _zones[_lounge];
            // (a small building on the apron has a kiosk, no duty free of its own)
            if (_in.Role == TerminalRole.Satellite && z.Area < 2500) return;
            var g = Grid(_lounge);
            g.Settle();
            var near = g.Frame.In(_security >= 0 ? new Vector2((_bag + _sec) / 2, _z2 + 8) : z.Middle);
            Programme(ZoneKind.DutyFree, out float w, out float d);
            // (what the lounges need comes first: a dock with a gate every 20 m has a small one)
            float seats = _in.Role == TerminalRole.Satellite ? _stands.Sum(q => q.Seats) * N.LoadFactor * N.LoungeArea : 0;
            float area = Math.Min(z.Area * 0.1f, Math.Max(0, z.Area * 0.6f - seats) * 0.25f);
            var held = gates.Select(f => g.Hold(new Rect(-3, -6, 3, -0.3f), f)).ToList();
            g.Settle();
            for (float s = Math.Clamp(MathF.Sqrt(area / 384), 0.45f, 2.4f); s >= 0.3f; s *= 0.8f)
                if (Put(_lounge, new Want(ZoneKind.DutyFree, MathF.Round(w * s), MathF.Round(d * MathF.Sqrt(s)), 6, near)) != null) break;
            foreach (var h in held) g.Release(h);
        }

        private readonly List<(int Level, Access Access, Vector2 At)> _washed = [];
        /// <summary>For a building whose lounges would leave no floor for one.</summary>
        public bool ToiletsFirst { get; init; }
        /// <summary>A hall larger than this has a toilet of its own, m².</summary>
        public const float Waiting = 250;

        /// <summary>
        /// A toilet in every hall past security before the lounges take the floor (#3171), clear of where these will be if it can be. A hall whose
        /// toilets a map knows waits for those.
        /// </summary>
        private void Toilets(ILookup<int, Turn> gates)
        {
            foreach (var z in _zones.Where(z => z.IsHall && z.Access is Access.Airside or Access.International && !Control(z.Kind) && !_levels[z.Level].Mezzanine && z.Area > Waiting).ToList())
            {
                if (_in.Pois.Any(p => p.Kind == ZoneKind.Toilets && z.Holds(Seen(_frame.In(p.At))))) continue;
                var g = Grid(z.Id);
                // clear of the lounges to come, else of the doors only
                foreach (var (wide, deep, least) in new[] { (9f, 9f, 40f), (3, 6, 0) })
                {
                    var held = gates[z.Id].Select(f => g.Hold(new Rect(-wide, -deep, wide, -0.3f), f)).ToList();
                    g.Settle();
                    bool put = Toilet(z, least);
                    foreach (var h in held) g.Release(h);
                    if (put) break;
                }
            }
        }

        /// <summary>A hall's next toilet, away from those it has: the usual size, else as small as one for both still is, else two stalls that
        /// fit anywhere. No more than a twentieth of the hall: a small dock's floor is for its lounges.</summary>
        private bool Toilet(TerminalZone z, float least = 0)
        {
            var g = Grid(z.Id);
            var apart = _washed.Where(o => o.Level == z.Level && o.Access == z.Access).Select(o => g.Frame.In(o.At)).ToList();
            // a hall's second one is worth its floor only where the first is a walk away
            float far = _zones.Exists(o => o.Parent == z.Id && o.Kind == ZoneKind.Toilets) ? 25 : 0;
            // not in the face of who comes through security: there they look for the way on
            var held = _doors.Where(d => d.Kind == DoorKind.OneWay && d.To == z.Id).Select(d => g.Hold(new Rect(-d.Width / 2 - 4, 0.3f, d.Width / 2 + 4, 20), new Turn(d.At, Turn.Facing(d.Out)))).ToList();
            Vector2? put = null;
            foreach (var (w, d) in new[] { (11f, 7f), (10, 5), (10, 4), (3, 3) })
                if (w * d >= least && (w * d <= z.Area * 0.05f || w * d < 10) && (put = Put(z.Id, new Want(ZoneKind.Toilets, w, d), apart, far)) != null) break;
            foreach (var h in held) g.Release(h);
            if (put is not { } at) return false;
            _washed.Add((z.Level, z.Access, at));
            return true;
        }

        /// <summary>The wide floor nearest a door by foot, in its hall or the one a walkway leads to; null for a slit nobody walks out of.</summary>
        private (int Hall, Vector2 At)? WideBy(int hall, Vector2 from, bool keep = false)
        {
            var seen = new HashSet<int>();
            while (seen.Add(hall))
            {
                var ways = _doors.Where(d => d.Kind == DoorKind.Opening && d.Ref == null && (d.From == hall && !seen.Contains(d.To) || d.To == hall && !seen.Contains(d.From))).ToList();
                if (Grid(hall).Mouth(from, ways.Select(d => d.At).ToList(), out int met, keep) is { } at) return (hall, at);
                if (met < 0) return null;
                var way = ways[met];
                bool on = way.From == hall;
                from = way.At + way.Out * (on ? 1 : -1);
                hall = on ? way.To : way.From;
            }
            return null;
        }

        private static readonly float[] Shifts = [0, 3, -3, 6, -6, 9, -9, 14, -14, 20, -20, 28, -28];

        /// <summary>
        /// A gate's lounge along the glass by its door: as wide as its neighbours leave, deep enough for its passengers, never
        /// over the way past it. Its zone, or the hall's when nothing fits.
        /// </summary>
        private int GateLounge(int hall, Vector2 at, Vector2 outward, float width, float area, List<(Turn F, Rect R, int Level)> placed, string name, ZoneKind kind)
        {
            var h = _zones[hall];
            var f = new Turn(at, Turn.Facing(outward));
            // how much floor there is straight in: past the lounge a way must stay
            float through = 0;
            while (through < 40 && h.Pieces.Any(p => p.Contains(at - outward * (through + 0.5f)))) through += 0.5f;
            float deepest = through < 12 ? through - 4.5f : (through - 5) / 2;
            // as deep as its passengers need, else as deep as it goes
            foreach (float share in new[] { 1, 0.7f, 0.45f, 0.25f })
                for (float w = width; w >= 5; w -= 1)
                {
                    float d = Math.Min(Math.Clamp(area / w, 4, 14), deepest) * share;
                    if (d < 3) continue;
                    // slid along the wall when a corner is near, off it by a step where it bends
                    foreach (var (dx, off) in new[] { (0, 0.3f), (0, 1), (w / 4, 0.3f), (-w / 4, 0.3f), (w / 2 - 1.2f, 0.3f), (1.2f - w / 2, 0.3f), (w / 2 - 1.2f, 1), (1.2f - w / 2, 1) })
                    {
                        var q = new Rect(dx - w / 2, -d - off, dx + w / 2, -off);
                        if (d + off > through - 1) continue;
                        if (!Inside(h, f, q) || !Grid(hall).Unbuilt(q, f, kept: false) || placed.Any(p => p.Level == h.Level && Meets(p.F, p.R, f, q))) continue;
                        placed.Add((f, q, h.Level));
                        int id = _zones.Count;
                        _zones.Add(new TerminalZone { Id = id, Kind = kind, Access = h.Access, Level = h.Level, Parent = hall, Patch = true, Frame = f, Room = q, Clear = h.Clear, Name = name });
                        Grid(hall).Mark(q, f, solid: false);
                        Seats(id, f, q);
                        return id;
                    }
                }
            // the door at the end of a walkway: the lounge is where the walkway leaves the hall
            if (WideBy(hall, at - outward * 1.5f) is { } wide)
            {
                var (room, mouth) = wide;
                var g = Grid(room);
                g.Settle();
                foreach (float share in new[] { 1, 0.7f, 0.45f, 0.3f })
                {
                    float d = MathF.Round(Math.Clamp(MathF.Sqrt(area * share / 1.7f), 5, 11)), w = MathF.Round(Math.Clamp(area * share / d, 7, 24));
                    if (g.Place(w, d, g.Frame.In(mouth), 30, -1) is not { } spot || spot.Origin.DistanceTo(mouth) > 60) continue;
                    var front = new Turn(spot.Out(new Vector2(0, d / 2)), spot.Yaw);
                    var q = new Rect(-w / 2, -d, w / 2, 0);
                    placed.Add((front, q, h.Level));
                    int id = _zones.Count;
                    _zones.Add(new TerminalZone { Id = id, Kind = kind, Access = h.Access, Level = h.Level, Parent = room, Patch = true, Frame = front, Room = q, Clear = h.Clear, Name = name });
                    g.Mark(q, front, solid: false);
                    Seats(id, front, q);
                    return id;
                }
            }
            _notes.Add($"gate {name}: no floor for a lounge");
            return hall;
        }

        /// <summary>A gate's desk and reader by its door, its seats in rows across, a way kept from the hall to the door.</summary>
        private void Seats(int zone, Turn f, Rect r)
        {
            bool right = r.X1 > -r.X0;    // the longer side of the door
            float s = right ? 1 : -1, side = right ? r.X1 : -r.X0;
            string name = _zones[zone].Name!;
            if (side >= 3.2f)
            {
                Anchor(AnchorKind.GateDesk, zone, f.Out(new Vector2(s * 2.6f, -1.6f)), f.Yaw + MathF.PI, 1.8f, 0.8f, name: name, solid: true);
                Anchor(AnchorKind.Board, zone, f.Out(new Vector2(s * 2.6f, -0.5f)), f.Yaw + MathF.PI, 1.8f, 0.1f, 2.7f, $"gate {name}");
            }
            Anchor(AnchorKind.GateReader, zone, f.Out(new Vector2(-s * 0.95f, -1.4f)), f.Yaw + MathF.PI, 0.35f, 0.5f, name: name, solid: true);
            // back-to-back pairs across the lounge, an aisle of 1.8 m between them, the door's way free down the middle
            for (float z = r.Z0 + 0.8f; z <= -3.6f; z += N.SeatRowPitch)
            {
                Row(r.X0 + 0.5f, -1.3f);
                Row(1.3f, r.X1 - 0.5f);
                void Row(float a, float b)
                {
                    int n = Math.Min((int)((b - a) / N.SeatPitch), 14);
                    if (n < 2) return;
                    float w = n * N.SeatPitch;
                    float x = a < 0 ? b - w / 2 : a + w / 2;
                    Anchor(AnchorKind.Seat, zone, f.Out(new Vector2(x, z)), f.Yaw, w, 1.4f, name: name, solid: true);
                }
            }
        }

        private static bool Inside(TerminalZone h, Turn f, Rect r)
        {
            const int n = 6;
            for (int i = 0; i <= n; i++)
                for (int j = 0; j <= n; j++)
                {
                    var p = f.Out(new Vector2(r.X0 + 0.05f + (r.W - 0.1f) * i / n, r.Z0 + 0.05f + (r.D - 0.1f) * j / n));
                    if (!h.Pieces.Any(q => q.Contains(p))) return false;
                }
            return true;
        }

        /// <summary>Whether two turned rectangles overlap (their four axes tried).</summary>
        internal static bool Meets(Turn fa, Rect a, Turn fb, Rect b)
        {
            static Vector2[] Corners(Turn f, Rect r) => [f.Out(new(r.X0, r.Z0)), f.Out(new(r.X1, r.Z0)), f.Out(new(r.X1, r.Z1)), f.Out(new(r.X0, r.Z1))];
            var (p, q) = (Corners(fa, a), Corners(fb, b));
            foreach (var axis in new[] { fa.AxisX, fa.AxisZ, fb.AxisX, fb.AxisZ })
            {
                float p0 = p.Min(axis.Dot), p1 = p.Max(axis.Dot), q0 = q.Min(axis.Dot), q1 = q.Max(axis.Dot);
                if (p1 <= q0 + 0.02f || q1 <= p0 + 0.02f) return false;
            }
            return true;
        }

        // ---- shops, food and the rest ---------------------------------------------------------------------------------

        private sealed record Want(ZoneKind Kind, float W, float D, float Pull = 0, Vector2? Near = null, string? Name = null, bool Mapped = false);

        private void Rooms()
        {
            foreach (var g in _grids.Values) g.Settle();
            // what a map knows is inside comes first, where it says; toilets over one another on floors that are one here, once
            foreach (var poi in _in.Pois)
            {
                if (!Programme(poi.Kind, out float w, out float d)) continue;
                var at = _frame.In(poi.At);
                if (_mirror) at = Flip(at);
                var hall = _zones.Where(z => z.IsHall && z.Access is Access.Landside or Access.Airside or Access.International && !Control(z.Kind) && (z.Kind != ZoneKind.WayOut || poi.Kind == ZoneKind.Toilets))
                    .Where(z => poi.Level is not { } l || z.Level == Math.Clamp((int)MathF.Round(l), 0, _top))
                    .FirstOrDefault(z => z.Holds(at));
                if (hall == null || poi.Kind == ZoneKind.Toilets && _washed.Exists(o => o.Level == hall.Level && o.At.DistanceTo(at) < 25)) continue;
                if (Put(hall.Id, new Want(poi.Kind, w, d, 30, at, poi.Name, true)) != null && poi.Kind == ZoneKind.Toilets) _washed.Add((hall.Level, hall.Access, at));
            }
            var halls = _zones.Where(z => z.IsHall && !Control(z.Kind) && z.Kind != ZoneKind.BusGate).OrderByDescending(z => z.Area).ToList();
            foreach (var z in halls) Fill(z);
        }

        private static bool Programme(ZoneKind kind, out float w, out float d)
        {
            (w, d) = kind switch
            {
                ZoneKind.DutyFree => (24f, 16f), ZoneKind.Shop => (9, 8), ZoneKind.Food => (13, 11), ZoneKind.Toilets => (11, 7), ZoneKind.Lounge => (18, 12),
                ZoneKind.Prayer => (6, 5), ZoneKind.KidsArea => (9, 8), ZoneKind.TicketOffice => (10, 6), ZoneKind.CarRental => (12, 6), ZoneKind.Observation => (12, 8), ZoneKind.Staff => (10, 7),
                _ => (0f, 0f),
            };
            return w > 0;
        }

        /// <summary>
        /// A hall's rooms: the ones it must have, then shops, food and toilets in turn until the share of floor built on is
        /// reached or nothing more fits. Doors, lounges and the ways between them stay free.
        /// </summary>
        private void Fill(TerminalZone z)
        {
            float area = z.Area;
            bool main = z.Id == _lounge || z.Id == _court || z.Id == _abroad || z.Id == _checkIn || z.Id == _arrivals;
            float share = z.Access switch { Access.Landside => 0.24f, Access.Staff => z.Id == _bags || z.Id == _offices ? 0.35f : 0.2f, Access.Arrived => 0.12f, _ => main ? 0.38f : 0.22f };
            if (_levels[z.Level].Mezzanine) share = 0.25f;
            var list = new List<Want>();
            int toilets = Math.Max(area > Waiting ? 1 : 0, (int)(area / 1600));
            var must = new List<Want>();
            void Add(ZoneKind k, float scale = 1, float pull = 0, Vector2? near = null)
            {
                Programme(k, out float w, out float d);
                must.Add(new Want(k, MathF.Round(w * scale), MathF.Round(d * MathF.Sqrt(scale)), pull, near));
            }
            if (z.Id == (_arrivals >= 0 ? _arrivals : _checkIn)) { for (int i = 0; i < Math.Clamp((int)(_pax / 700), 1, 4); i++) Add(ZoneKind.CarRental, 1, 3, z.Frame.In(new Vector2(_core.X1, _core.Z0))); }
            if (z.Id == _lounge)
            {
                if (area > 2500) Add(ZoneKind.Lounge, Math.Clamp(area / 6000, 0.8f, 2));
                if (area > 1800) Add(ZoneKind.KidsArea);
                if (area > 4000) Add(ZoneKind.Prayer);
            }
            if (z.Id == _abroad && area > 900) Add(ZoneKind.DutyFree, Math.Clamp(area / 4000, 0.45f, 1.2f));
            ZoneKind[] cycle = z.Kind == ZoneKind.WayOut ? [] : z.Access switch
            {
                Access.Staff => [ZoneKind.Staff],
                Access.Arrived => [],
                _ => [ZoneKind.Food, ZoneKind.Shop, ZoneKind.Shop, ZoneKind.Food, ZoneKind.Shop],
            };
            var grid = Grid(z.Id);
            foreach (var w in must) Put(z.Id, w);
            if (Lounges(z)) Pavilions(z, grid);
            int Has(ZoneKind k) => _zones.Count(o => o.Parent == z.Id && o.Kind == k);
            while (Has(ZoneKind.Toilets) < toilets && Toilet(z)) { }
            int misses = 0;
            for (int i = 0; misses < cycle.Length && i < 200; i++)
            {
                var (floor, built) = grid.Areas();
                if (built >= share * floor || floor < 120) break;
                var k = cycle[i % cycle.Length];
                Programme(k, out float w, out float d);
                // bigger units in a bigger hall, one step smaller where the first size has no place
                float s = Math.Clamp(MathF.Sqrt(area / 2500), 0.8f, 1.6f);
                misses = Put(z.Id, new Want(k, MathF.Round(w * s), MathF.Round(d * MathF.Sqrt(s)))) != null || Put(z.Id, new Want(k, MathF.Round(w * 0.7f), MathF.Round(d * 0.8f))) != null
                    // a counter with a few tables is something to eat, where there is nothing else
                    || k == ZoneKind.Food && Has(k) == 0 && Put(z.Id, new Want(k, 6, 5)) != null ? 0 : misses + 1;
            }
        }

        /// <summary>The halls people wait in past security, however large.</summary>
        private static bool Lounges(TerminalZone z) => z.IsHall && z.Access is Access.Airside or Access.International && !Control(z.Kind) && z.Kind != ZoneKind.WayOut;

        /// <summary>Something to eat, then a shop, in the middle of a floor so wide that its edges leave it bare (#3374): open to the hall, with a way all round.</summary>
        private void Pavilions(TerminalZone z, HallGrid g)
        {
            for (int i = 0; i < 8; i++)
            {
                var (w, d) = i % 2 == 0 ? (9f, 7f) : (8f, 6f);
                if (g.Amid(w, d, N.Bare, kept: true) is not { } at) return;
                Stand(z, g, at, new Want(i % 2 == 0 ? ZoneKind.Food : ZoneKind.Shop, w, d));
            }
        }

        /// <summary>
        /// Seats round a planter where a large hall is still bare (#3374), again until no floor is <see cref="N.Middle"/> from everything: the count follows
        /// the room by itself, and a small one gets none. What is left round each is wider than any way through a hall has to be.
        /// </summary>
        private void Islands(TerminalZone z, HallGrid g)
        {
            for (int i = 0; i < 60; i++)
            {
                // a square one, then a long one
                var (w, d) = i % 2 == 0 ? (2.4f, 2.4f) : (6f, 1.4f);
                const float deep = 0.7f, gap = 0.1f;
                float x = w / 2 + gap + deep, y = d / 2 + gap + deep;
                if (g.Amid(i % 2 == 0 ? 2 * x : w, 2 * y, N.Middle, kept: false) is not { } at) return;
                Anchor(AnchorKind.Planter, z.Id, at.Origin, at.Yaw, w, d, solid: true);
                for (int side = 0; side < 4; side++)
                {
                    bool end = side % 2 == 1;
                    if (end && i % 2 == 1) continue;
                    var to = side switch { 0 => new Vector2(0, 1), 1 => new(1, 0), 2 => new(0, -1), _ => new(-1, 0) };
                    Anchor(AnchorKind.Seat, z.Id, at.Out(to * ((end ? x : y) - deep / 2)), at.Yaw + side * MathF.PI / 2, end ? d : w, deep, solid: true);
                }
                g.Mark(new Rect(i % 2 == 0 ? -x : -w / 2, -y, i % 2 == 0 ? x : w / 2, y), at, solid: true);
            }
        }

        /// <summary>A room put in a hall, its door in its front; where its middle is, or null when there is no place.</summary>
        private Vector2? Put(int hall, Want want, IReadOnlyList<Vector2>? apart = null, float least = 0)
        {
            var z = _zones[hall];
            var g = Grid(hall);
            float glass = z.Access == Access.Staff ? 0 : 2.2f;
            return g.Place(want.W, want.D, want.Near, want.Pull, glass, apart, least: least) is { } at ? Stand(z, g, at, want) : null;
        }

        /// <summary>The room itself, at a place found for it.</summary>
        private Vector2 Stand(TerminalZone z, HallGrid g, Turn at, Want want)
        {
            int hall = z.Id;
            var half = new Vector2(want.W / 2, want.D / 2);
            g.Take(Box(new Turn(g.Frame.In(at.Origin), at.Yaw - g.Frame.Yaw), new Rect(-half.X, -half.Y, half.X, half.Y)));
            int id = _zones.Count;
            float clear = Math.Min(z.Clear - 0.05f, want.Kind is ZoneKind.DutyFree or ZoneKind.Food ? 3.6f : 3.2f);
            _zones.Add(new TerminalZone { Id = id, Kind = want.Kind, Access = z.Access, Level = z.Level, Parent = hall, Frame = at, Room = new Rect(-half.X, -half.Y, half.X, half.Y), Clear = clear, Name = want.Name, Mapped = want.Mapped });
            bool open = want.Kind is ZoneKind.DutyFree or ZoneKind.Shop or ZoneKind.Food or ZoneKind.CarRental or ZoneKind.TicketOffice;
            float w = open ? Math.Min(want.W - 1.6f, 8) : want.Kind == ZoneKind.Toilets ? 1.6f : 1.4f;
            _doors.Add(new TerminalDoor(want.Kind == ZoneKind.Staff ? DoorKind.Staff : DoorKind.Room, z.Level, hall, id, at.Out(new Vector2(0, half.Y)), -at.AxisZ, w, open ? 2.8f : 2.2f));
            g.Joined.Add(g.Frame.In(at.Out(new Vector2(0, half.Y + 1.6f))));
            g.Mark(new Rect(-w / 2, half.Y, w / 2, half.Y + 2), at, solid: false);
            return at.Origin;
        }

        // ---- the rest of the furniture --------------------------------------------------------------------------------

        private void Fittings()
        {
            // the counters in their rooms
            foreach (var z in _zones.Where(z => z.Kind is ZoneKind.TicketOffice or ZoneKind.CarRental && !z.IsHall).ToList())
            {
                var r = z.Room!.Value;
                int n = Math.Max(1, (int)((r.W - 1.5f) / 2.4f));
                for (int i = 0; i < n; i++)
                    Anchor(z.Kind == ZoneKind.CarRental ? AnchorKind.RentalDesk : AnchorKind.TicketDesk, z.Id, z.Frame.Out(new Vector2((i - (n - 1) / 2f) * 2.4f, r.Z0 + 2)), z.Frame.Yaw, 2.2f, 0.8f, name: $"{i + 1}", solid: true);
            }
            // a row of seats along the left wall of a room for prayer, clear of its door; its mats and its shelf are the interior's (#3296)
            foreach (var z in _zones.Where(z => z.Kind == ZoneKind.Prayer && z.Room is { W: >= 4.5f, D: >= 4 }).ToList())
                Anchor(AnchorKind.Seat, z.Id, z.Frame.Out(new Vector2(z.Room!.Value.X0 + 0.55f, z.Room.Value.Z0 + 1.75f)), z.Frame.Yaw + MathF.PI / 2, 4 * N.SeatPitch, 0.7f, solid: true);
            foreach (int hall in new[] { _checkIn, _arrivals })
            {
                if (hall < 0) continue;
                var g = Grid(hall);
                if (g.Place(4, 2, null, 0, 1.5f) is { } at)
                {
                    Anchor(AnchorKind.InfoDesk, hall, at.Origin, at.Yaw, 3.6f, 1.6f, solid: true);
                    // who asks there stands before it: no trolleys or seats (#3296)
                    g.Mark(new Rect(-2, 0.8f, 2, 3), at, solid: false);
                }
                if (g.Place(4, 1.2f, null, 0, 0.2f) is { } t) Anchor(AnchorKind.Trolleys, hall, t.Origin, t.Yaw, 4, 1, solid: true);
            }
            // seats on the floor that is left, in blocks of two back-to-back rows
            foreach (var z in _zones.Where(z => z.IsHall && z.Access is Access.Landside or Access.Airside or Access.International && !Control(z.Kind)).ToList())
            {
                var g = Grid(z.Id);
                if (z.Kind == ZoneKind.WayOut) { WallSeats(z, g); continue; }
                int n = Math.Clamp((int)(z.Area / (z.Access == Access.Landside ? 350 : 160)), 0, 60);
                g.Scatter(4.8f, 1.5f, n, 0, at =>
                {
                    Anchor(AnchorKind.Seat, z.Id, at.Origin, at.Yaw, 4.8f, 1.4f, solid: true);
                    // the aisles round it
                    g.Mark(new Rect(-3, -2, 3, 2), at, solid: false);
                });
                if (Lounges(z)) Islands(z, g);
            }
            // big boards over where the way divides: past the entrances, past security, past the way out
            foreach (var d in _doors.ToList())
            {
                if (d.Kind == DoorKind.Entrance) Table(d.From, d.At, -d.Out, 7, Turn.Facing(d.Out), 4, "departures");
                else if (d.Ref == "airside") Table(d.To, d.At, d.Out, 6, Turn.Facing(-d.Out), 5, "departures");
                else if (d.Ref == "arrivals") Table(d.To, d.At, d.Out, 6, Turn.Facing(d.Out), 4, "arrivals");
                // and a sign over every way on, read from both sides it may be passed from
                if (d.Kind is DoorKind.OneWay or DoorKind.Room or DoorKind.Gate or DoorKind.Apron)
                    Anchor(AnchorKind.Sign, d.From, d.At - d.Out * 0.25f, Turn.Facing(-d.Out), Math.Min(d.Width, 4), 0.1f, d.Height + 0.1f, d.Ref ?? (d.To >= 0 ? _zones[d.To].Kind.ToString() : null));
            }
            // a hall of shops is where people lose the time: the flights beside the cabin they came with, not before its own board
            if (_in.Role == TerminalRole.Satellite && _in.Stands.Count == 0 && _stations.Count > 0 && _doors[_stations[0].Door] is var cabin)
                Table(cabin.From, cabin.At + new Vector2(-cabin.Out.Y, cabin.Out.X) * 5.5f, -cabin.Out, 4, Turn.Facing(-cabin.Out), 4, "departures");
            foreach (var l in _links.Where(l => l.Kind != LinkKind.Travelator))
            {
                // (nobody goes up where only who lands comes down)
                Anchor(AnchorKind.Sign, l.LowerZone, l.Frame.Out(new Vector2(0, -0.1f)), l.Frame.Yaw + MathF.PI, l.Width, 0.1f, 2.6f,
                    _zones[l.LowerZone].Kind == ZoneKind.WayOut ? TerminalPlan.NoEntry : $"to {_zones[l.UpperZone].Kind}");
                Anchor(AnchorKind.Sign, l.UpperZone, l.Kind == LinkKind.Lift ? l.Frame.Out(new Vector2(0, -0.1f)) : l.Frame.Out(new Vector2(0, l.Run + 0.1f)), l.Kind == LinkKind.Lift ? l.Frame.Yaw + MathF.PI : l.Frame.Yaw, l.Width, 0.1f, 2.6f, $"to {_zones[l.LowerZone].Kind}");
            }
            // loudspeakers on a 14 m lattice of each hall
            foreach (var z in _zones.Where(z => z.IsHall && z.Access != Access.Staff).ToList())
            {
                var b = Grid(z.Id).Bounds;
                for (float x = b.X0 + 7; x < b.X1; x += 14)
                    for (float y = b.Z0 + 7; y < b.Z1; y += 14)
                        if (z.Holds(z.Frame.Out(new Vector2(x, y)))) Anchor(AnchorKind.Speaker, z.Id, z.Frame.Out(new Vector2(x, y)), 0, 0.3f, 0.3f, z.ClearAt(z.Frame.Out(new Vector2(x, y))) - 0.1f);
            }
        }

        /// <summary>The way of who lands is walked through: a single row now and then, its back to a wall, for who cannot go on at once.</summary>
        private void WallSeats(TerminalZone z, HallGrid g)
        {
            const float w = 2.4f, d = 0.7f, every = 40;
            var looked = new List<Vector2>();
            int put = 0, most = Math.Clamp((int)(z.Area / 600), 0, 5);
            // a wall of the hall or of a room in it: what else is solid there stands in the middle itself
            bool Wall(Vector2 p) => !z.Holds(p) || _zones.Exists(o => !o.IsHall && !o.Patch && o.Level == z.Level && o.Holds(p));
            for (int tries = 0; tries < 2 * most && put < most; tries++)
            {
                if (g.Place(w, 1, null, 0, 0, [.. looked.Select(g.Frame.In)], least: every) is not { } at) return;
                looked.Add(at.Origin);
                bool wall = true;
                foreach (float x in new[] { -w / 2 + 0.2f, 0, w / 2 - 0.2f })
                    wall &= Wall(at.Out(new Vector2(x, -0.75f))) || Wall(at.Out(new Vector2(x, -1)));
                if (!wall) continue;
                Anchor(AnchorKind.Seat, z.Id, at.Out(new Vector2(0, -0.5f + d / 2 + 0.05f)), at.Yaw, w, d, solid: true);
                g.Mark(new Rect(-w / 2 - 0.6f, -0.5f, w / 2 + 0.6f, 1.6f), at, solid: false);
                put++;
            }
        }

        // ---- the finished plan ----------------------------------------------------------------------------------------

        /// <summary>The plan walked from the street to every gate and room: seats a way has to go through are taken out.</summary>
        private static void Unblock(TerminalPlan plan)
        {
            // a gate's rows of seats know nothing of a cabin beside its lounge
            foreach (var c in plan.Anchors.Where(a => a.Kind == AnchorKind.Shuttle).ToList())
            {
                var round = new Rect(-c.W / 2, -c.D / 2, c.W / 2, c.D / 2).Grow(N.StationRound - 0.05f);
                plan.Anchors.RemoveAll(s =>
                {
                    if (s.Kind != AnchorKind.Seat || s.Level != c.Level || s.At.DistanceTo(c.At) > 16) return false;
                    int n = (int)MathF.Ceiling(s.W / 0.25f);
                    for (int k = 0; k <= n; k++)
                        foreach (float z in new[] { -s.D / 2, 0, s.D / 2 })
                            if (round.Holds(c.Frame.In(s.Frame.Out(new Vector2(-s.W / 2 + s.W * k / n, z))))) return true;
                    return false;
                });
            }
            var streets = plan.Doors.Where(d => d.Kind == DoorKind.Entrance || d.Ref == "link").ToList();
            if (streets.Count == 0) return;
            var street = streets[0];
            var start = street.At - street.Out * 0.9f;
            var gates = plan.Doors.Where(d => d.Kind is DoorKind.Gate or DoorKind.Apron).Select(d => (d.Level, At: d.At - d.Out * 0.9f)).ToList();
            var ends = gates
                .Concat(plan.Doors.Where(d => d.Kind == DoorKind.Room).Select(d => (d.Level, At: d.At - d.Out * 0.9f)))
                .Concat(plan.Stations.Select(s => plan.Doors[s.Door]).Select(d => (d.Level, At: d.At - d.Out * 0.9f))).ToList();
            var walk = new TerminalWalk(plan).From(street.Level, start);
            var shut = ends.Where(e => !float.IsFinite(walk.To(e.Level, e.At))).ToList();
            if (shut.Count > 0)
            {
                var through = new TerminalWalk(plan, soft: a => a.Kind == AnchorKind.Seat).From(street.Level, start);
                foreach (var (level, at) in shut) Clear(through.Path(level, at), 0.5f);
                walk = new TerminalWalk(plan).From(street.Level, start);
            }
            // no bench right inside a gate's door
            foreach (var d in plan.Doors.Where(d => d.Kind is DoorKind.Gate or DoorKind.Apron).ToList()) Clear([(d.Level, d.At - d.Out * 0.9f), (d.Level, d.At - d.Out * 1.6f)], TerminalWalk.Body);
            // and those a body would brush past where the way is narrowest
            foreach (var (level, at) in ends) Clear(walk.Path(level, at), TerminalWalk.Body);
            // the same for whoever takes the stairs and not the lift, and on the way out, which goes down others (#3346); and again with those
            // seats gone, for there may be a shorter way now, past other seats: until none goes
            for (int seats = -1; seats != plan.Anchors.Count;)
            {
                seats = plan.Anchors.Count;
                var afoot = new TerminalWalk(plan, lifts: false);
                // from every street door: the others' ways to the gates join the first one's only somewhere inside
                foreach (var d in streets)
                {
                    var from = d.At - d.Out * 0.9f;
                    var (inward, outward) = (afoot.From(d.Level, from), afoot.Toward([(d.Level, from)]));
                    foreach (var (level, at) in d == street ? ends : gates)
                    {
                        Clear(inward.Path(level, at), TerminalWalk.Body);
                        var way = outward.Path(level, at);
                        // (cell by cell: only where it turns)
                        Clear([.. way.Where((p, i) => i == 0 || i == way.Count - 1 || p.Level != way[i - 1].Level || p.Level != way[i + 1].Level
                            || p.At - way[i - 1].At != way[i + 1].At - p.At)], TerminalWalk.Body);
                    }
                }
            }

            void Clear(List<(int Level, Vector2 At)> way, float room)
            {
                for (int i = 1; i < way.Count; i++)
                {
                    if (way[i].Level != way[i - 1].Level) continue;
                    var (a, b) = (way[i - 1].At, way[i].At);
                    var (lo, hi) = (a.Min(b) - new Vector2(6, 6), a.Max(b) + new Vector2(6, 6));
                    plan.Anchors.RemoveAll(s =>
                    {
                        if (s.Kind != AnchorKind.Seat || s.Level != way[i].Level || s.At.X < lo.X || s.At.Y < lo.Y || s.At.X > hi.X || s.At.Y > hi.Y) return false;
                        var seat = new Rect(-s.W / 2, -s.D / 2, s.W / 2, s.D / 2).Grow(room);
                        int n = Math.Max(1, (int)(a.DistanceTo(b) / 0.2f));
                        for (int k = 0; k <= n; k++)
                            if (seat.Holds(s.Frame.In(a.Lerp(b, (float)k / n)))) return true;
                        return false;
                    });
                }
            }
        }

        public TerminalPlan Finish()
        {
            var plan = new TerminalPlan
            {
                Key = _in.Key, Role = _in.Role, Frame = _frame, Outline = _outline, BaseY = _in.BaseY, Height = _in.RoofY - _in.BaseY,
                Border = Border ? _in.Country.Border : BorderRule.None, PeakPassengers = _pax, Storey = _storey, Levels = _levels, Notes = _notes,
                Zones = _zones, Doors = _doors, Links = _links, Anchors = _anchors, Gates = _gates, Stations = _stations,
                Uphill = _in.Uphill, Rim = _in.Rim.Select(r => r with { At = _frame.In(r.At) }).ToList(), Beside = _in.Beside.Select(r => r.Map(_frame.In)).ToList(),
                Towers = _in.Towers.Select(r => r.Map(_frame.In)).ToList(),
            };
            if (!_mirror) { Unblock(plan); return plan; }
            // back from the mirror: places flip, and what looks right looks left
            Turn T(Turn t) => new(Flip(t.Origin), -t.Yaw);
            static Rect R(Rect r) => new(-r.X1, r.Z0, -r.X0, r.Z1);
            var seen = new TerminalPlan
            {
                Key = plan.Key, Role = plan.Role, Frame = plan.Frame, Outline = _outline.Map(Flip), BaseY = plan.BaseY, Height = plan.Height, Border = plan.Border,
                PeakPassengers = plan.PeakPassengers, Storey = plan.Storey, Levels = _levels, Notes = _notes, Uphill = plan.Uphill, Rim = plan.Rim, Beside = plan.Beside, Towers = _towers,
                Zones = _zones.Select(z => new TerminalZone
                {
                    Id = z.Id, Kind = z.Kind, Access = z.Access, Level = z.Level, Parent = z.Parent, Patch = z.Patch, Clear = z.Clear, Name = z.Name, Mapped = z.Mapped,
                    Pieces = z.Pieces.Select(p => p.Map(Flip)).ToList(), Arms = z.Arms.Select(p => p.Map(Flip, true)).ToList(), Body = z.Body.Select(p => p.Map(Flip)).ToList(), Frame = T(z.Frame), Room = z.Room is { } r ? R(r) : null,
                }).ToList(),
                Doors = _doors.Select(d => d with { At = Flip(d.At), Out = Flip(d.Out) }).ToList(),
                Links = _links.Select(l => l with { Frame = T(l.Frame) }).ToList(),
                Anchors = _anchors.Select(a => a with { At = Flip(a.At), Yaw = -a.Yaw }).ToList(),
                Gates = _gates, Stations = _stations,
            };
            Unblock(seen);
            return seen;
        }
    }
}

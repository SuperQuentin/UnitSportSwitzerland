using Godot;
using N = UnitSport.Airports.Terminal.TerminalNorms;

namespace UnitSport.Airports.Terminal;

public static partial class TerminalPlanner
{
    private sealed partial class Work
    {
        private readonly Dictionary<int, HallGrid> _grids = [];
        private readonly List<int> _open = [];    // halls whose neighbours of the same side are joined without a wall
        // the processor's halls, by what they do; -1 where this terminal has none
        private int _checkIn = -1, _arrivals = -1, _security = -1, _bags = -1, _offices = -1, _reclaim = -1, _exit = -1, _customs = -1;
        private int _lounge = -1, _abroad = -1, _passOut = -1, _passIn = -1, _bus = -1, _observation = -1, _mezzLounge = -1;

        private HallGrid Grid(int zone)
        {
            if (!_grids.TryGetValue(zone, out var g)) _grids[zone] = g = new HallGrid(_zones[zone], _outline);
            return g;
        }

        private float ClearAt(int level) => _levels[level].Clear;

        /// <summary>A hall over a rectangle of the processor, with the slivers of the outline beside it. -1 when nothing is left of it.</summary>
        private int Hall(int level, ZoneKind kind, Access access, Rect r, float? clear = null, bool slivers = true)
        {
            if (r.W < 0.5f || r.D < 0.5f) return -1;
            return Add(level, kind, access, Floor(r, slivers), 0, clear);
        }

        private List<Region> Floor(Rect r) => Floor(r, true);

        private List<Region> Floor(Rect r, bool slivers)
        {
            if (r.W < 0.5f || r.D < 0.5f) return [];
            var pieces = _outline.ClipRect(r);
            if (slivers)
            {
                var c = _core;
                var wide = new Rect(r.X0 <= c.X0 + 0.01f ? float.NegativeInfinity : r.X0, r.Z0 <= c.Z0 + 0.01f ? float.NegativeInfinity : r.Z0,
                    r.X1 >= c.X1 - 0.01f ? float.PositiveInfinity : r.X1, r.Z1 >= c.Z1 - 0.01f ? float.PositiveInfinity : r.Z1);
                foreach (var s in _slivers) pieces.AddRange(s.Area.ClipRect(wide).Where(p => p.Area > 0.3f));
            }
            return pieces;
        }

        private int Add(int level, ZoneKind kind, Access access, List<Region> pieces, float yaw, float? clear = null)
        {
            if (pieces.Count == 0) return -1;
            int id = _zones.Count;
            _zones.Add(new TerminalZone { Id = id, Kind = kind, Access = access, Level = level, Pieces = pieces, Frame = new Turn(Vector2.Zero, yaw), Clear = clear ?? ClearAt(level) });
            return id;
        }

        private void Halls()
        {
            var c = _core;
            float x0 = c.X0 + _sleeveL, x1 = c.X1 - _sleeveR;
            int t = _top;
            // a mezzanine over the controls band, when the hall is tall enough to look down from it
            float tall = ClearAt(t);
            bool mezz = tall >= 7.8f && c.W >= 50 && _z2 - _z1 >= 12;
            // the belts' hall, on the floor of the arrivals
            float wr = Math.Clamp(_pax * N.ReclaimArea * 1.6f / (_z2 - _z1), 24, Math.Max(24, 0.7f * c.W)), xl = MathF.Round(Math.Min(_claim, c.X1 - wr));
            bool below = Below(xl, out var booths);
            float low = mezz ? 4.0f : tall;

            _checkIn = Hall(t, ZoneKind.CheckIn, Access.Landside, new Rect(x0, c.Z0, Two ? x1 : _public, _z1));
            if (!Two) _arrivals = Hall(t, ZoneKind.ArrivalsHall, Access.Landside, new Rect(_public, c.Z0, x1, _z1));
            _bags = Hall(t, Two ? ZoneKind.Staff : ZoneKind.BaggageHall, Access.Staff, new Rect(x0, _z1, _bag, _z2), low);
            _security = Hall(t, ZoneKind.Security, Access.Airside, new Rect(_bag, _z1, _sec, _z2), low);
            _offices = Hall(t, ZoneKind.Staff, Access.Staff, new Rect(_sec, _z1, _claim, _z2), low);
            if (Two)
            {
                // the way down to the belts is as wide as its people need; the floor past it is for those who wait beside it (#3171)
                float end = MathF.Round(_claim + ExitWidth + _pax / 600);
                if (_cut is { } line) end = Math.Max(end, line + Strip);
                if (ClaimFirst || x1 - end < CourtLeast) end = x1;
                _exit = Hall(t, ZoneKind.Circulation, Access.Arrived, new Rect(_claim, _z1, end, _z2), low);
                if (end < x1) _court = Hall(t, ZoneKind.Circulation, Border ? Access.International : Access.Airside, new Rect(end, _z1, x1, _z2), low);
            }
            else
            {
                float zc = _z1 + Math.Min(CustomsDepth, (_z2 - _z1) * 0.35f);
                _customs = Hall(t, ZoneKind.Customs, Access.Arrived, new Rect(_claim, _z1, x1, zc), low);
                _reclaim = Hall(t, ZoneKind.Reclaim, Access.Arrived, new Rect(_claim, zc, x1, _z2), low);
            }
            if (_sleeveL > 0) Hall(t, ZoneKind.Pier, Access.Airside, new Rect(c.X0, c.Z0, x0, _z2));
            if (_sleeveR > 0) Hall(t, ZoneKind.Pier, Border ? Access.International : Access.Airside, new Rect(x1, c.Z0, c.X1, _z2));

            if (_cut is { } cut)
            {
                float b = cut + Strip, depth = c.Z1 - _z2;
                _lounge = Hall(t, ZoneKind.Circulation, Access.Airside, new Rect(c.X0, _z2, cut, c.Z1));
                if (below)
                {
                    // who lands goes down to the border
                    _passOut = Hall(t, ZoneKind.PassportOut, Access.International, new Rect(cut, _z2, b, c.Z1));
                    _abroad = Hall(t, ZoneKind.Circulation, Access.International, new Rect(b, _z2, c.X1, c.Z1));
                }
                else if (ClaimFirst)
                {
                    float zp = _z2 + Math.Min(PassInDepth, depth * 0.4f);
                    _passOut = Hall(t, ZoneKind.PassportOut, Access.International, new Rect(cut, _z2, b, c.Z1));
                    _passIn = Hall(t, ZoneKind.PassportIn, Access.Arrived, new Rect(b, _z2, x1, zp), Math.Min(tall, 5));
                    if (_sleeveR > 0) Hall(t, ZoneKind.Pier, Access.International, new Rect(x1, _z2, c.X1, zp));
                    _abroad = Hall(t, ZoneKind.Circulation, Access.International, new Rect(b, zp, c.X1, c.Z1));
                }
                else
                {
                    // (who lands comes by the hundred, who leaves one by one)
                    float zm = MathF.Round(_z2 + depth * 0.6f);
                    _passIn = Hall(t, ZoneKind.PassportIn, Access.Airside, new Rect(cut, _z2, b, zm));
                    _passOut = Hall(t, ZoneKind.PassportOut, Access.International, new Rect(cut, zm, b, c.Z1));
                    _abroad = Hall(t, ZoneKind.Circulation, Access.International, new Rect(b, _z2, c.X1, c.Z1));
                }
            }
            else _lounge = Hall(t, ZoneKind.Circulation, Access.Airside, new Rect(c.X0, _z2, c.X1, c.Z1));

            foreach (var g in _wings)
            {
                var a = g.Access!.Value;
                Add(t, a switch { Access.Landside => ZoneKind.Circulation, Access.Staff => ZoneKind.Staff, _ => ZoneKind.Pier }, a, g.Pieces, g.Yaw);
            }

            if (Two)
            {
                float w = c.W;
                float zc = _z1 + CustomsDepth;
                _arrivals = Hall(0, ZoneKind.ArrivalsHall, Access.Landside, new Rect(c.X0, c.Z0, c.X1, _z1));
                _customs = Hall(0, ZoneKind.Customs, Access.Arrived, new Rect(xl, _z1, c.X1, zc));
                _reclaim = Hall(0, ZoneKind.Reclaim, Access.Arrived, new Rect(xl, zc, c.X1, _z2));
                int store = Hall(0, ZoneKind.BaggageHall, Access.Staff, new Rect(c.X0, _z1, xl, _z2));
                // the floor on the apron's ground is this one, or the one over it: there the way up from the arrivals and the way down to the
                // belts pass through halls of their own (#3177). Without a floor between, the buses are boarded from the gates'.
                if (_top > 1)
                {
                    _landing = Hall(1, ZoneKind.Circulation, Access.Landside, new Rect(c.X0, c.Z0, c.X1, _z1));
                    _down = Hall(1, ZoneKind.Circulation, Access.Arrived, new Rect(xl, _z1, c.X1, _z2));
                    Hall(1, ZoneKind.BaggageHall, Access.Staff, new Rect(c.X0, _z1, xl, _z2));
                }
                int remote = _apron == _top ? 0 : _stands.Count(s => !s.Contact);
                float xb = c.X0;
                if (remote > 0)
                {
                    // under the lounge where that has a wall to the apron (else under a pier: BusLinks)
                    xb = MathF.Round(c.X0 + Math.Clamp(remote * 6, Math.Min(24, 0.4f * w), 0.4f * w));
                    _bus = Hall(_apron, ZoneKind.BusGate, Access.Airside, new Rect(c.X0, _z2, xb, c.Z1));
                    if (Facade(_bus).Where(f => f.Out.Y > -0.7f).Sum(f => f.A.DistanceTo(f.B)) < 14)
                    {
                        _zones.RemoveAt(_bus);
                        _bus = -1;
                        xb = c.X0;
                    }
                }
                if (below) Landed(_top - 1, booths, Math.Min(xb, booths.X0));
                else if (!Common(_top - 1, xb, c.X1)) Hall(_top - 1, ZoneKind.BaggageHall, Access.Staff, new Rect(xb, _z2, c.X1, c.Z1));
                if (_top > 1)
                {
                    foreach (var g in _wings) if (!_under.Contains(g)) Under(1, g);
                    Hall(0, ZoneKind.BaggageHall, Access.Staff, new Rect(c.X0, _z2, c.X1, c.Z1));
                    _under.Clear();
                }
                _ = store;
                foreach (var g in _wings) if (!_under.Contains(g)) Under(0, g);
            }
            _mezz = mezz;

            void Under(int level, Wing g) => Add(level, g.Access == Access.Landside ? ZoneKind.Circulation : ZoneKind.Staff, g.Access == Access.Landside ? Access.Landside : Access.Staff, g.Pieces, g.Yaw);
        }

        private bool _mezz;
        private const float ExitWidth = 30, CourtLeast = 14;
        private int _landing = -1, _down = -1;        // on a floor between the arrivals and the departures: the way up, the way to the belts
        private int _court = -1;                      // shops and tables beside the lounge, over the belts

        /// <summary>
        /// The floor over the controls band, open to the halls either side: a lounge over the security, a gallery to look down
        /// from beside it. Each only where stairs up to it have a place; without either the rooms below keep the hall's height.
        /// </summary>
        private void Mezzanine()
        {
            if (!_mezz) return;
            int t = _top;
            float low = _zones[_security].Clear, tall = ClearAt(t);
            var level = new TerminalLevel(_levels.Count, _levels[t].Y + low + N.Slab, tall - low - N.Slab, Mezzanine: true);
            _levels.Add(level);
            var over = new Rect(_core.X0 + _sleeveL, _z1, _sec, _z2);
            var gallery = new Rect(_sec, _z1, _core.X1 - _sleeveR, _z2);
            int street = _arrivals >= 0 && !Two ? _arrivals : _checkIn;
            if (Stair(_lounge, over, _z2, -1) is { } up) Put(_lounge, _mezzLounge = Hall(level.Index, ZoneKind.Lounge, Access.Airside, over, slivers: false), up);
            if (Stair(street, gallery, _z1, 1) is { } side) Put(street, _observation = Hall(level.Index, ZoneKind.Observation, Access.Landside, gallery, slivers: false), side);
            if (_mezzLounge >= 0 || _observation >= 0) return;
            _levels.RemoveAt(level.Index);
            foreach (var z in _zones) if (z.Level == t) z.Clear = Math.Max(z.Clear, z.Clear == low ? tall : 0);

            void Put(int hall, int mezz, Turn f)
            {
                float width = GalleryKinds.Sum(k => WidthOf(k) + 0.3f) + 0.3f, rise = level.Y - _levels[t].Y, run = N.EscalatorRun(rise);
                this.Put(hall, mezz, GalleryKinds, f, width, run, rise, hole: false);
                KeepFree(mezz, f.Out(new Vector2(0, run)), f.AxisZ, width);
                _doors.Add(new TerminalDoor(DoorKind.Opening, level.Index, mezz, TerminalDoor.Outside, f.Out(new Vector2(0, run)), -f.AxisZ, width, 2.6f, false, "gallery"));
            }
        }

        /// <summary>Metres of a region's edge on the building's outside.</summary>
        private float Walls(Region r)
        {
            float sum = 0;
            foreach (var (a, b) in r.Edges())
                if (!_outline.Contains((a + b) / 2 + Outward(a, b) * 0.05f)) sum += a.DistanceTo(b);
            return sum;
        }

        /// <summary>Metres of a region's edge with the apron right outside, level with the floor on it: where a door to a bus can be.</summary>
        private float Out(Region r)
        {
            float sum = 0, y = _levels[_apron].Y;
            foreach (var (a, b) in r.Edges())
            {
                float len = a.DistanceTo(b);
                var o = Outward(a, b);
                int n = Math.Max(1, (int)(len / 2));
                for (int i = 0; i < n; i++)
                    if (a.Lerp(b, (i + 0.5f) / n) is var p && !_outline.Contains(p + o * 0.05f) && OffGround(p, y) <= DoorStep && !Shut(p, o)) sum += len / n;
            }
            return sum;
        }

        /// <summary>How many of the places a bus gets to are at a region's wall.</summary>
        private int Stops(Region r) => _in.BusWalls.Count(w => r.EdgeDistance(Seen(_frame.In(w.At))) < 3);

        // ---- doors ----------------------------------------------------------------------------------------------------

        /// <summary>The stretches of wall between two halls with floor to stand on either side: not the slits an uneven outline leaves along a wall.</summary>
        private IEnumerable<(Vector2 S, Vector2 E, float Len)> Runs(int a, int b)
        {
            foreach (var p in _zones[a].Pieces)
                foreach (var q in _zones[b].Pieces)
                    foreach (var (s, e, len) in Region.SharedRuns(p, q))
                    {
                        if (len < 1.8f) continue;
                        var d = (e - s) / len;
                        var o = new Vector2(d.Y, -d.X);
                        int n = Math.Max(4, (int)MathF.Ceiling(len / 0.5f)), from = -1;
                        for (int i = 0; i <= n; i++)
                        {
                            var at = s + d * (len * (i + 0.5f) / n);
                            bool deep = i < n && _zones[a].Holds(at - o * 1.5f) && _zones[b].Holds(at + o * 1.5f);
                            if (deep && from < 0) from = i;
                            if (deep || from < 0) continue;
                            float t0 = len * from / n, t1 = len * i / n;
                            from = -1;
                            if (t1 - t0 >= 1.8f) yield return (s + d * t0, s + d * t1, t1 - t0);
                        }
                    }
        }

        /// <summary>A door in the wall two halls share, as near <paramref name="near"/> as it goes; its floor either side kept free.</summary>
        private int Door(int a, int b, DoorKind kind, float width, Vector2 near, bool oneWay = false, float height = 2.5f, string? name = null)
        {
            if (a < 0 || b < 0) return -1;
            float best = float.MaxValue, w = 0;
            Vector2 at = default, dir = default;
            var (ga, gb) = (Grid(a), Grid(b));
            foreach (var (s, e, len) in Runs(a, b))
            {
                float wide = Math.Min(width, len - 0.8f), m = wide / 2 + 0.4f;
                var d = (e - s) / len;
                float want = Math.Clamp(d.Dot(near - s), m, len - m);
                var side = new Vector2(d.Y, -d.X);
                // from the wanted place outwards along the wall, past what already stands before it on either side
                for (float off = 0; off <= len; off += 0.5f)
                {
                    bool put = false;
                    foreach (float u in off == 0 ? new[] { want } : [want - off, want + off])
                    {
                        if (u < m - 0.01f || u > len - m + 0.01f) continue;
                        var x = s + d * u;
                        float cost = x.DistanceTo(near) + (width - wide) * 4;
                        if (cost >= best) continue;
                        var before = new Rect(-wide / 2, 0.3f, wide / 2, 2.2f);
                        if (!ga.Unbuilt(before, new Turn(x, Turn.Facing(-side))) || !gb.Unbuilt(before, new Turn(x, Turn.Facing(side)))) continue;
                        (best, w, at, dir) = (cost, wide, x, d);
                        put = true;
                    }
                    if (put) break;
                }
            }
            if (best == float.MaxValue) return -1;
            var o = new Vector2(dir.Y, -dir.X);
            _doors.Add(new TerminalDoor(kind, _zones[a].Level, a, b, at, o, w, height, oneWay, name));
            KeepFree(a, at, -o, w);
            KeepFree(b, at, o, w);
            return _doors.Count - 1;
        }

        /// <summary>The floor in front of a door, a hall's own side of it.</summary>
        private void KeepFree(int zone, Vector2 at, Vector2 into, float width, float depth = 3)
        {
            var g = Grid(zone);
            g.Mark(new Rect(-width / 2 - 0.5f, -0.5f, width / 2 + 0.5f, depth), new Turn(at, Turn.Facing(into)), solid: false);
            g.Joined.Add(g.Frame.In(at + into * 2));
        }

        /// <summary>
        /// Walkways to the gates and bays that stick out of a high hall under the roof are one storey high (<see cref="TerminalArm"/>):
        /// a building is not as high as its body where it is three metres wide.
        /// </summary>
        private void Arms()
        {
            foreach (var z in _zones)
            {
                if (!z.IsHall || z.Level != _top || z.Clear < TerminalArm.Clear + 0.5f || _levels[_top].Y + TerminalArm.Roof + TerminalArm.Step > _in.RoofY - _in.BaseY) continue;
                var body = new List<Region>();
                foreach (var p in z.Pieces)
                {
                    var (rest, arms) = TerminalArm.Of(p, (a, b) => a.DistanceTo(b) < 0.02f || !_outline.Contains((a + b) / 2 + Outward(a, b) * 0.05f));
                    body.Add(rest);
                    z.Arms.AddRange(arms);
                }
                z.Body = body;
            }
        }

        private float HeadroomAt(int zone, Vector2 p)
        {
            while (_zones[zone].Patch && _zones[zone].Parent >= 0) zone = _zones[zone].Parent;
            return _zones[zone].ClearAt(p);
        }

        /// <summary>The way to a control tower's lift stays free.</summary>
        private void Lifts()
        {
            foreach (var l in _in.Lifts)
            {
                var (at, to) = (_frame.In(l.At), _frame.In(l.At + l.Out));
                if (_mirror) (at, to) = (Flip(at), Flip(to));
                var o = (to - at).Normalized();
                if (_zones.Find(z => z.IsHall && z.Level == 0 && z.Holds(at + o)) is { } hall) KeepFree(hall.Id, at, o, 1.6f);
                else _notes.Add("no floor before the tower's lift");
            }
        }

        /// <summary>Halls of one side that touch are one floor: no wall between them.</summary>
        private void OpenBetween(int a, int b)
        {
            if (a < 0 || b < 0) return;
            // (a hall laid in several pieces has one opening past them all, not one a piece with a post between)
            var runs = new List<(Vector2 S, Vector2 E)>();
            foreach (var (s, e, _) in Runs(a, b))
            {
                var (from, to) = (s, e);
                for (int i = runs.Count - 1; i >= 0; i--)
                {
                    var r = runs[i];
                    if (Math.Abs((r.E - r.S).Normalized().Cross(to - from)) > 0.02f) continue;
                    if (r.E.DistanceTo(from) < 0.05f) from = r.S;
                    else if (r.S.DistanceTo(to) < 0.05f) to = r.E;
                    else continue;
                    runs.RemoveAt(i);
                    i = runs.Count;
                }
                runs.Add((from, to));
            }
            foreach (var (s, e) in runs)
            {
                float len = s.DistanceTo(e);
                if (len < 2) continue;
                var d = (e - s) / len;
                var o = new Vector2(d.Y, -d.X);
                var at = (s + e) / 2;
                _doors.Add(new TerminalDoor(DoorKind.Opening, _zones[a].Level, a, b, at, o, len, 99));
                if (len < 3) continue;
                float w = Math.Min(len - 1, 8);
                KeepFree(a, at, -o, w);
                KeepFree(b, at, o, w);
            }
        }

        private void Connect()
        {
            int t = _top;
            float zMid1 = (_core.Z0 + _z1) / 2, zMid3 = (_z2 + _core.Z1) / 2;
            // one floor where nothing is checked between two halls
            for (int i = 0; i < _zones.Count; i++)
                for (int j = i + 1; j < _zones.Count; j++)
                {
                    var (p, q) = (_zones[i], _zones[j]);
                    if (p.Level != q.Level || p.Access != q.Access || _levels[p.Level].Mezzanine) continue;
                    if (Control(p.Kind) || Control(q.Kind)) continue;
                    if (p.Access == Access.Staff) continue;
                    OpenBetween(i, j);
                }
            Entrances(Two && _in.Uphill != UphillSide.Street ? _arrivals : _checkIn, Two ? 1f : 0.6f, _bag);
            if (!Two) Entrances(_arrivals, 0.4f, (_public + _core.X1) / 2);

            float sx = (_bag + _sec) / 2, wide = Math.Min(12, Math.Max(1.6f, _sec - _bag - 1.4f));
            Door(_checkIn, _security, DoorKind.OneWay, wide, new Vector2(sx, _z1), true, 2.8f, "security");
            Door(_security, _lounge, DoorKind.OneWay, wide, new Vector2(sx, _z2), true, 2.8f, "airside");
            int down = Two ? _exit : _reclaim;
            float commonEnd = _cut ?? _core.X1 - _sleeveR;
            Door(_lounge, down, DoorKind.OneWay, Math.Clamp(commonEnd - _claim - 3, 2, 8), new Vector2(Math.Min((_claim + commonEnd) / 2, _claim + 14), _z2), true, 2.8f, "exit");
            if (_common >= 0) NoWayDown |= Door(_common, _down >= 0 ? _down : _reclaim, DoorKind.OneWay, 6, _commonOut, true, 2.8f, "exit") < 0;
            if (Border)
            {
                float b = _cut!.Value + Strip;
                Door(_lounge, _passOut, DoorKind.OneWay, 8, new Vector2(_cut.Value, zMid3 + (ClaimFirst ? 0 : 99)), true, 2.8f, "passport out");
                Door(_passOut, _abroad, DoorKind.OneWay, 8, new Vector2(b, zMid3 + (ClaimFirst ? 0 : 99)), true, 2.8f, "abroad");
                if (_landed >= 0) BorderBelow();
                else if (ClaimFirst)
                {
                    float px = (b + _core.X1 - _sleeveR) / 2;
                    Door(_abroad, _passIn, DoorKind.OneWay, 8, new Vector2(px, _z2 + 99), true, 2.8f, "passport in");
                    Door(_passIn, down, DoorKind.OneWay, 8, new Vector2(px, _z2), true, 2.8f, "exit");
                }
                else
                {
                    Door(_abroad, _passIn, DoorKind.OneWay, 8, new Vector2(b, _z2), true, 2.8f, "passport in");
                    Door(_passIn, _lounge, DoorKind.OneWay, 8, new Vector2(_cut.Value, _z2), true, 2.8f, "airside");
                }
            }
            var way = _zones[_customs].Middle;
            Door(_reclaim, _customs, DoorKind.OneWay, 6, way, true, 2.8f, "customs");
            Door(_customs, _arrivals, DoorKind.OneWay, 6, way, true, 2.8f, "arrivals");
        }

        private void StaffDoors()
        {
            // staff: every closed hall one way in from its own kind if there is one, and one from the public or the lounge
            var staff = _zones.Where(z => z.Access == Access.Staff).ToList();
            foreach (var z in staff)
            {
                foreach (var o in staff)
                    if (o.Id > z.Id && o.Level == z.Level) Door(z.Id, o.Id, DoorKind.Staff, 1.6f, z.Middle, height: 2.2f);
                // (the bags' room from the lounge: the desks stand along its street side)
                var from = _zones.Where(o => o.Level == z.Level && o.IsHall && o.Access is Access.Landside or Access.Airside or Access.International && !Control(o.Kind))
                    .OrderBy(o => z.Id == _bags && o.Access == Access.Landside ? 9 : (int)o.Access).ToList();
                foreach (var o in from)
                    if (Door(o.Id, z.Id, DoorKind.Staff, 1.2f, o.Access == Access.Landside && z.Id == _offices ? new Vector2(_sec, _z1) : z.Middle, height: 2.2f) >= 0) break;
            }
            if (_bus >= 0)
                foreach (var z in staff) if (z.Level == _apron) Door(_bus, z.Id, DoorKind.Staff, 1.2f, z.Middle, height: 2.2f);
            // one with no way in from the building is entered from the apron
            foreach (var z in staff)
            {
                var met = new HashSet<int> { z.Id };
                for (bool more = true; more;)
                {
                    more = false;
                    foreach (var d in _doors)
                        if (d.Kind == DoorKind.Staff && (met.Contains(d.From) != met.Contains(d.To))) { met.Add(d.From); met.Add(d.To); more = true; }
                }
                // (under gates a storey up, whoever works at the aircraft comes out of there too)
                bool within = met.Any(i => i < 0 || _zones[i].Access != Access.Staff);
                if (within && !(_raised && z.Level == _apron)) continue;
                var wall = Facade(z.Id).Where(f => f.A.DistanceTo(f.B) >= 2.4f).OrderBy(f => Shut((f.A + f.B) / 2, f.Out)).ThenBy(f => OffGround((f.A + f.B) / 2, _levels[z.Level].Y) > DoorStep).ThenByDescending(f => f.Out.Y > -0.7f).ThenByDescending(f => f.A.DistanceTo(f.B)).FirstOrDefault();
                if (wall.Out == default || within && (Shut((wall.A + wall.B) / 2, wall.Out) || OffGround((wall.A + wall.B) / 2, _levels[z.Level].Y) > DoorStep)) continue;
                _doors.Add(new TerminalDoor(DoorKind.Staff, z.Level, z.Id, TerminalDoor.Outside, (wall.A + wall.B) / 2, wall.Out, 1.2f, 2.2f));
                KeepFree(z.Id, (wall.A + wall.B) / 2, -wall.Out, 1.2f);
            }
            // the controls room and reclaim: a staff door each to their neighbour
            Door(_security, _offices, DoorKind.Staff, 1.2f, new Vector2(_sec, _z2), height: 2.2f);
        }

        public static bool Control(ZoneKind k) => k is ZoneKind.Security or ZoneKind.PassportIn or ZoneKind.PassportOut or ZoneKind.Customs or ZoneKind.Reclaim;

        /// <summary>The stretches of a hall's edge on the building's outside, each with the way out.</summary>
        private IEnumerable<(Vector2 A, Vector2 B, Vector2 Out)> Facade(int zone)
        {
            foreach (var piece in _zones[zone].Pieces)
                foreach (var (a, b) in piece.Edges())
                {
                    float len = a.DistanceTo(b);
                    if (len < 0.3f) continue;
                    var o = Outward(a, b);
                    // a wing may meet a part of the edge only: the outline has a corner where it ends
                    var d = (b - a) / len;
                    float from = -1, last = 0;
                    foreach (float stop in Corners(a, d, len))
                    {
                        var mid = a + d * ((last + stop) / 2);
                        bool open = !_outline.Contains(mid + o * 0.05f) && !_towers.Exists(t => t.Contains(mid + o * 0.25f));
                        if (open && from < 0) from = last;
                        if (!open && from >= 0) { yield return (a + d * from, a + d * last, o); from = -1; }
                        last = stop;
                    }
                    if (from >= 0) yield return (from == 0 ? a : a + d * from, b, o);
                }
        }

        /// <summary>How far along an edge the outline's corners on it are, and its end.</summary>
        private List<float> Corners(Vector2 a, Vector2 d, float len)
        {
            var stops = new List<float>();
            foreach (var ring in _outline.Holes.Prepend(_outline.Outer))
                foreach (var p in ring)
                {
                    float u = (p - a).Dot(d);
                    if (u > 0.3f && u < len - 0.3f && Math.Abs((p - a).Cross(d)) < 0.1f) stops.Add(u);
                }
            stops.Sort();
            stops.Add(len);
            return stops;
        }

        /// <summary>How far the ground outside a place on the wall is from a height: more than a metre and a half is no place for a door one walks out of. 0 where nobody knows it.</summary>
        private float OffGround(Vector2 wall, float y)
        {
            if (_in.Rim.Count == 0) return 0;
            var p = _frame.Out(_mirror ? Flip(wall) : wall);
            return Math.Abs(_in.Rim.MinBy(r => r.At.DistanceSquaredTo(p)).Y - y);
        }

        /// <summary>Whether another building stands right before a place on the wall: a door there opens into it.</summary>
        private bool Shut(Vector2 wall, Vector2 way)
        {
            if (_in.Beside.Count == 0) return false;
            var side = new Vector2(-way.Y, way.X) * 0.8f;
            foreach (float off in new[] { 0.3f, 1.2f, 2.4f })
                for (int k = -1; k <= 1; k++)
                {
                    var q = wall + way * off + side * k;
                    var p = _frame.Out(_mirror ? Flip(q) : q);
                    foreach (var o in _in.Beside) if (o.Contains(p)) return true;
                }
            return false;
        }

        /// <summary>A step the ground before a door takes up by itself, metres.</summary>
        private const float DoorStep = 1.5f;

        /// <summary>The street's doors of a hall: one every 45 m of its front, 4 m wide, the first by the kerb's middle or <paramref name="x"/>.</summary>
        private void Entrances(int zone, float share, float x)
        {
            if (zone < 0) return;
            var front = Facade(zone).Where(f => f.Out.Y < -0.6f && f.A.DistanceTo(f.B) >= 3).ToList();
            if (front.Count == 0) front = Facade(zone).Where(f => f.Out.Y < 0.3f && f.A.DistanceTo(f.B) >= 3).ToList();
            if (front.Count == 0) { _notes.Add("no street front for an entrance"); return; }
            float length = front.Sum(f => f.A.DistanceTo(f.B)), x0 = front.Min(f => Math.Min(f.A.X, f.B.X)), x1 = front.Max(f => Math.Max(f.A.X, f.B.X));
            int n = Math.Clamp((int)MathF.Round(length / 45), 1, 8);
            var near = new List<Vector2>();
            if (_in.Station is { } st) near.Add(_mirror ? Flip(_frame.In(st)) : _frame.In(st));
            for (int i = 0; i < n; i++) near.Add(new Vector2(n == 1 ? Math.Clamp(x, x0, x1) : x0 + (x1 - x0) * (i + 0.5f) / n, _core.Z0));
            var put = new List<Vector2>();
            float floor = _levels[_zones[zone].Level].Y;
            foreach (var want in near)
            {
                float best = float.MaxValue, w = 0;
                Vector2 at = default, o = default;
                foreach (var f in front)
                {
                    float len = f.A.DistanceTo(f.B), wide = Math.Min(N.EntranceWidth, len - 1), m = wide / 2 + 0.5f;
                    var d = (f.B - f.A) / len;
                    float u0 = Math.Clamp(d.Dot(want - f.A), m, len - m);
                    // along the wall to where the street is at the floor's height, if it is not here
                    for (float off = 0; off <= len; off += 3)
                    {
                        bool level = false;
                        foreach (float u in off == 0 ? new[] { u0 } : [u0 - off, u0 + off])
                        {
                            if (u < m - 0.01f || u > len - m + 0.01f) continue;
                            var p = f.A + d * u;
                            bool shut = Shut(p, f.Out);
                            float step = OffGround(p, floor), cost = p.DistanceTo(want) + (N.EntranceWidth - wide) * 5 + (step > DoorStep ? 1000 * step : 0) + (shut ? 1e5f : 0);
                            level |= step <= DoorStep && !shut;
                            if (cost < best) (best, w, at, o) = (cost, wide, p, f.Out);
                        }
                        if (level) break;
                    }
                }
                if (put.Any(p => p.DistanceTo(at) < 9)) continue;
                if (put.Count > 0 && (OffGround(at, floor) > DoorStep || Shut(at, o))) continue;
                put.Add(at);
                _doors.Add(new TerminalDoor(DoorKind.Entrance, _zones[zone].Level, zone, TerminalDoor.Outside, at, o, w, 2.6f, false, $"{_doors.Count(q => q.Kind == DoorKind.Entrance) + 1}"));
                KeepFree(zone, at, -o, w, 5);
            }
        }

        // ---- between floors -------------------------------------------------------------------------------------------

        private void LevelLinks()
        {
            // the desks' row and its queues stay where the bags are behind them
            var row = DeskRow();
            if (row is { } r) Grid(_checkIn).Reserve(new Rect(r.X0, r.Z0 - 9, r.X1, r.Z1));
            if (Two)
            {
                float x = (_bag + _claim) / 2 + 10;
                foreach (var (lower, upper) in _landing < 0 ? new[] { (_arrivals, _checkIn) } : [(_arrivals, _landing), (_landing, _checkIn)])
                {
                    bool up = Machines(lower, upper, UpDown, new Vector2(_sec + 12, (_core.Z0 + _z1) / 2), quarter: [1, 3, 0, 2]);
                    if (_core.W > 160) Machines(lower, upper, UpDown, new Vector2(_core.X0 + 0.2f * _core.W, (_core.Z0 + _z1) / 2), quarter: [1, 3, 0, 2]);
                    Machines(lower, upper, [LinkKind.Lift], new Vector2(x, _z1 - 4), quarter: [0, 2, 1, 3]);
                    CutOff |= _landing >= 0 && !up;
                }
                foreach (var (lower, upper) in _down < 0 ? new[] { (_reclaim, _exit) } : [(_reclaim, _down), (_down, _exit)])
                {
                    bool down = Machines(lower, upper, [LinkKind.EscalatorDown, LinkKind.EscalatorDown, LinkKind.Stairs], new Vector2(_claim + 14, _z2 - 9), quarter: [0, 1, 3], up: false);
                    Machines(lower, upper, [LinkKind.Lift], new Vector2(_claim + 5, _z2 - 5), quarter: [0, 2, 1, 3]);
                    CutOff |= _down >= 0 && !down;
                }
                if (_apron < _top && _stands.Any(s => !s.Contact)) BusLinks();
                if (_landed >= 0)
                {
                    // from beside the cabins and the gates of the hall itself
                    var near = new Vector2(_cut!.Value + Strip + 14, _z2 + PassInDepth + WayBefore / 2);
                    NoWayDown |= !Machines(_landed, _abroad, [LinkKind.EscalatorDown, LinkKind.EscalatorDown, LinkKind.Stairs], near, quarter: [1, 3, 0, 2], up: false);
                    Machines(_landed, _abroad, [LinkKind.Lift], near, quarter: [0, 2, 1, 3]);
                }
                WaysDown();
            }
            Mezzanine();
        }

        /// <summary>Whether a pier's lower floor can be the buses' hall.</summary>
        private bool BusUnder(Wing g) => g.Access == Access.Airside && g.Area.Area >= 220 && Walls(g.Area) >= 24 && (!_raised || Out(g.Area) >= 24);

        private static readonly LinkKind[] UpDown = [LinkKind.EscalatorUp, LinkKind.EscalatorDown, LinkKind.Stairs];

        /// <summary>
        /// The bus gates' way down: under the lounge when that was given a hall, else under the smallest pier with a wall to
        /// the apron that has room for the stairs. Without any the buses are boarded from the gates' own floor.
        /// </summary>
        private void BusLinks()
        {
            if (_bus >= 0 && Down(_bus, _lounge, new Vector2(_core.X0 + 12, _z2 + 8))) return;
            if (_bus >= 0) (_zones[_bus].Kind, _zones[_bus].Access) = (ZoneKind.BaggageHall, Access.Staff);
            _bus = -1;
            foreach (var g in _wings.Where(BusUnder).OrderBy(g => g.Area.Area))
            {
                // (not where who lands walks)
                if (_zones.Find(z => z.Level == _apron && z.IsHall && z.Pieces[0] == g.Area && z.Kind != ZoneKind.WayOut) is not { } floor) continue;
                int below = floor.Id, above = _zones.Find(z => z.Level == _top && z.IsHall && z.Pieces[0] == g.Area)!.Id;
                if (!Down(below, above, Grid(below).Frame.Out(Grid(below).Bounds.Center))) continue;
                _bus = below;
                (_zones[below].Kind, _zones[below].Access) = (ZoneKind.BusGate, Access.Airside);
                return;
            }
            _notes.Add("no floor for a bus gate at the apron's level");

            bool Down(int lower, int upper, Vector2 near)
            {
                bool ok = Machines(lower, upper, [LinkKind.EscalatorUp, LinkKind.EscalatorDown, LinkKind.Stairs], near, quarter: [1, 3, 0, 2])
                    || Machines(lower, upper, [LinkKind.Stairs], near, quarter: [1, 3, 0, 2]);
                if (ok) Machines(lower, upper, [LinkKind.Lift], near, quarter: [0, 2, 1, 3]);
                return ok;
            }
        }

        /// <summary>
        /// Machines side by side between two halls over each other: where both have the floor, nearest a point. False (and a
        /// note) when there is no such place.
        /// </summary>
        private bool Machines(int lower, int upper, LinkKind[] kinds, Vector2 near, int[] quarter, bool up = true)
        {
            if (lower < 0 || upper < 0) return false;
            float rise = _levels[_zones[upper].Level].Y - _levels[_zones[lower].Level].Y;
            bool lift = kinds[0] == LinkKind.Lift;
            float run = lift ? 2.4f : N.EscalatorRun(rise), width = kinds.Sum(k => WidthOf(k) + 0.3f) + 0.3f;
            var (gl, gu) = (Grid(lower), Grid(upper));   // over each other, so in one frame
            var b = gl.Bounds;
            near = gl.Frame.In(near);
            // every place both floors have it, the nearest first; the first one that cuts nobody off
            for (float land = 3; land >= 2; land -= 1)
            {
                var places = new List<(float Cost, Turn At)>();
                for (int pass = 0; pass < quarter.Length; pass++)
                {
                    var f0 = new Turn(Vector2.Zero, quarter[pass] * MathF.PI / 2);
                    for (float x = b.X0; x <= b.X1; x += 1)
                        for (float z = b.Z0; z <= b.Z1; z += 1)
                        {
                            var f = f0 with { Origin = new Vector2(x, z) };
                            var body = Box(f, new Rect(-width / 2, 0, width / 2, run));
                            if (!gl.Free(body) || !gu.Free(body)) continue;
                            var (foot, head) = Ends(f, land);
                            if (!gl.Open(foot) || !gu.Open(head)) continue;
                            // (a lift stands right against something or a way apart: who squeezes by in between brushes its corner)
                            places.Add((f.Origin.DistanceTo(near) + pass * 3 + (lift && (Slit(gl, body) || Slit(gu, body)) ? 12 : 0), f));
                        }
                }
                places.Sort((p, q) => p.Cost.CompareTo(q.Cost));
                int step = Math.Max(1, places.Count / 60);
                for (int i = 0; i < places.Count; i += i < 20 ? 1 : step)
                {
                    var f = places[i].At;
                    var body = Box(f, new Rect(-width / 2, 0, width / 2, run));
                    var (foot, head) = Ends(f, land);
                    gl.Joined.Add(foot.Center);
                    gu.Joined.Add(head.Center);
                    bool ok = gl.Joins(body) && gu.Joins(body);
                    gl.Joined.RemoveAt(gl.Joined.Count - 1);
                    gu.Joined.RemoveAt(gu.Joined.Count - 1);
                    if (!ok) continue;
                    Put(lower, upper, kinds, new Turn(gl.Frame.Out(f.Origin), gl.Frame.Yaw + f.Yaw), width, run, rise, hole: true);
                    return true;
                }
            }
            _notes.Add($"no room for {string.Join(" + ", kinds)} from {_zones[lower].Kind} to {_zones[upper].Kind}");
            return false;

            static bool Slit(HallGrid g, Rect body) => g.Holds(body.Grow(1)) && !g.Holds(body.Grow(0.4f));

            (Rect Foot, Rect Head) Ends(Turn f, float land)
            {
                var foot = Box(f, new Rect(-width / 2, -land, width / 2, 0));
                return (foot, lift ? foot : Box(f, new Rect(-width / 2, run, width / 2, run + land)));
            }
        }

        private static float WidthOf(LinkKind k) => k switch { LinkKind.Stairs => N.StairsWidth, LinkKind.Lift => 2.4f, _ => N.EscalatorWidth };

        private void Put(int lower, int upper, LinkKind[] kinds, Turn at, float width, float run, float rise, bool hole)
        {
            var gf = Grid(lower).Frame;
            var body = Box(new Turn(gf.In(at.Origin), at.Yaw - gf.Yaw), new Rect(-width / 2, 0, width / 2, run));
            bool lift = kinds[0] == LinkKind.Lift;
            Grid(lower).Take(body);
            KeepFree(lower, at.Origin, -at.AxisZ, width);
            if (hole)
            {
                Grid(upper).Take(body);
                if (lift) KeepFree(upper, at.Origin, -at.AxisZ, width); else KeepFree(upper, at.Out(new Vector2(0, run)), at.AxisZ, width);
            }
            float x = -width / 2 + 0.3f;
            foreach (var k in kinds)
            {
                float w = WidthOf(k);
                _links.Add(new TerminalLink(k, _zones[lower].Level, _zones[upper].Level, lower, upper, new Turn(at.Out(new Vector2(x + w / 2, 0)), at.Yaw), w, run, rise, hole));
                x += w + 0.3f;
            }
        }

        /// <summary>
        /// Moving walkways down the middle of a long pier, one each way side by side, in stretches with a gap to step off at; under it both go to the way out.
        /// Placed once the gates have their lounges and before any shop: they keep the way they lie in.
        /// </summary>
        private void Travelators()
        {
            const float pair = 2 * N.TravelatorWidth + 0.4f, gap = 9;
            foreach (var z in _zones.Where(z => z.IsHall && (z.Kind == ZoneKind.WayOut || z.Level == _top && z.Kind is ZoneKind.Pier or ZoneKind.Circulation) && z.Access is Access.Airside or Access.International).ToList())
            {
                var g = Grid(z.Id);
                g.Settle();
                var b = g.Bounds;
                Vector2? to = z.Kind == ZoneKind.WayOut && _corridors.FindIndex(k => k.Zone == z.Id) is >= 0 and var own ? _corridors[own].To : null;
                bool across = b.W > b.D;
                float len = across ? b.W : b.D, wide = across ? b.D : b.W;
                if (len < N.TravelatorPier) continue;
                Rect Box(float u, float v, float run) => across ? new Rect(u, v - pair / 2, u + run, v + pair / 2) : new Rect(v - pair / 2, u, v + pair / 2, u + run);
                float u0 = across ? b.X0 : b.Z0, u1 = u0 + len, v0 = across ? b.Z0 : b.X0;
                for (float u = u0 + 6; u < u1 - N.TravelatorShort - 6;)
                {
                    (float V, float Run) best = (0, 0);
                    for (float run = N.TravelatorLong; run >= N.TravelatorShort && best.Run == 0; run -= 5)
                    {
                        // the most room on both sides of it
                        float room = 0;
                        for (float v = v0 + pair / 2; v <= v0 + wide - pair / 2; v += 0.5f)
                        {
                            var r = Box(u, v, run);
                            if (!g.Free(r)) continue;
                            float side = 0;
                            while (side < 6 && g.Open(r.Grow(side + 0.5f))) side += 0.5f;
                            if (side <= room || side < 2.5f || !g.Joins(r)) continue;
                            (room, best) = (side, (v, run));
                        }
                    }
                    if (best.Run == 0) { u += 3; continue; }
                    var body = Box(u, best.V, best.Run);
                    // a way along both sides: people walk past, and step off
                    g.Take(body);
                    g.Reserve(body.Grow(2));
                    var c = body.Center;
                    foreach (int way in new[] { 1, -1 })
                    {
                        // keep right: each runs the way of the people on its side
                        float yaw = (across ? MathF.PI / 2 : 0) + (way > 0 ? 0 : MathF.PI), aside = -1;
                        // (nobody walks back in a way out)
                        if (to is { } exit && (exit - g.Frame.Out(c)).Dot(new Turn(default, g.Frame.Yaw + yaw).AxisZ) < 0) (yaw, aside) = (yaw + MathF.PI, 1);
                        var f = new Turn(c, yaw);
                        var at = f.Out(new Vector2(aside * (N.TravelatorWidth + 0.4f) / 2, -best.Run / 2));
                        _links.Add(new TerminalLink(LinkKind.Travelator, z.Level, z.Level, z.Id, z.Id, new Turn(g.Frame.Out(at), g.Frame.Yaw + yaw), N.TravelatorWidth, best.Run, 0, false));
                        KeepFree(z.Id, g.Frame.Out(f.Out(new Vector2(0, best.Run / 2))), new Turn(default, g.Frame.Yaw + yaw).AxisZ, pair, 4);
                    }
                    u += best.Run + gap;
                }
            }
        }

        private static readonly LinkKind[] GalleryKinds = [LinkKind.EscalatorUp, LinkKind.EscalatorDown, LinkKind.Stairs];

        /// <summary>Where stairs and escalators go from a tall hall's floor up to a mezzanine's edge along its side (no hole: their head meets it), or null.</summary>
        private Turn? Stair(int hall, Rect mezz, float edge, int way)
        {
            if (hall < 0 || mezz.W < 12) return null;
            var g = Grid(hall);
            float rise = _levels[^1].Y - _levels[_top].Y, run = N.EscalatorRun(rise), width = GalleryKinds.Sum(k => WidthOf(k) + 0.3f) + 0.3f;
            float from = Math.Max(mezz.X0, g.Bounds.X0) + width / 2 + 1, to = Math.Min(mezz.X1, g.Bounds.X1) - width / 2 - 1;
            for (float x = MathF.Ceiling(from); x <= to; x += 1)
            {
                // off the wall by a hand, so the machine never cuts it
                var f = new Turn(new Vector2(x, edge - way * run), way > 0 ? 0 : MathF.PI);
                var body = Box(f, new Rect(-width / 2, 0, width / 2, run - 0.5f));
                if (!g.Free(body)) continue;
                var foot = Box(f, new Rect(-width / 2, -3, width / 2, 0));
                if (!g.Open(foot)) continue;
                g.Joined.Add(foot.Center);
                bool ok = g.Joins(body);
                g.Joined.RemoveAt(g.Joined.Count - 1);
                if (ok) return f;
            }
            return null;
        }

        /// <summary>A turned frame's rectangle as an axis-aligned one (quarter turns only).</summary>
        private static Rect Box(Turn f, Rect r)
        {
            var (a, b) = (f.Out(new Vector2(r.X0, r.Z0)), f.Out(new Vector2(r.X1, r.Z1)));
            return new Rect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }

        /// <summary>
        /// The cabin of a way to another building (#2977): a block <see cref="N.Station"/> m square in a hall, its doors at the front and the
        /// floor before them free. A dock has its place for one even while nobody knows where it leads.
        /// </summary>
        private bool Station(int hall, Vector2 near, TerminalPassage? way, string name, float lean = 1)
        {
            const float half = N.Station / 2;
            var g = Grid(hall);
            if (g.Place(N.Station, N.Station, g.Frame.In(near), 40, 0, lean: lean) is not { } at) { _notes.Add("no room for the way up from the link"); return false; }
            var body = Box(new Turn(Vector2.Zero, 0) with { Origin = g.Frame.In(at.Origin) }, new Rect(-half, -half, half, half));
            g.Take(body);
            g.Reserve(body.Grow(N.StationRound));
            var o = at.AxisZ;
            _doors.Add(new TerminalDoor(DoorKind.Opening, _zones[hall].Level, hall, TerminalDoor.Outside, at.Out(new Vector2(0, half)), -o, 4, 2.6f, false, name));
            KeepFree(hall, at.Out(new Vector2(0, half)), o, 4, N.StationFront);
            if (way == null) return true;
            _stations.Add(new TerminalStation(way, _doors.Count - 1));
            Anchor(AnchorKind.Shuttle, hall, at.Origin, at.Yaw, N.Station, N.Station, name: way.To, solid: true);
            // over its doors, as large as the hall is high
            const float low = 2.6f;
            float wide = Math.Clamp((HeadroomAt(hall, at.Out(new Vector2(0, half + 0.1f))) - 0.1f - low) / 0.36f, 1.5f, 3.6f);
            Anchor(AnchorKind.Board, hall, at.Out(new Vector2(0, half + 0.12f)), at.Yaw, wide, 0.2f, low, name: $"cabin {_stations.Count}");
            return true;
        }

        /// <summary>A terminal's cabins to its docks, past security: the busiest dock's first, all as near as they go to where one comes out of it.</summary>
        private void Stations()
        {
            if (_lounge < 0) return;
            var near = new Vector2((_bag + _sec) / 2, Math.Min(_z2 + 14, (_z2 + _core.Z1) / 2));
            foreach (var way in _in.Ways)
            {
                // behind the passports, as soon as one is through them
                bool abroad = way.Abroad && _cut != null && _abroad >= 0;
                var at = abroad ? new Vector2(_cut!.Value + Strip + 12, (_z2 + _core.Z1) / 2) : near;
                int hall = abroad ? _abroad : _lounge, notes = _notes.Count;
                // where the hall is full, the nearest pier on from it
                foreach (int h in _zones.Where(z => z.IsHall && z.Level == _top && z.Access == _zones[hall].Access && z.Kind is ZoneKind.Circulation or ZoneKind.Pier && z.Id != _court)
                    .OrderBy(z => z.Id == hall ? 0 : 1).ThenBy(z => z.Pieces.Min(p => Away(p, at))).Select(z => z.Id).ToList())
                    if (Station(h, at, way, $"link {way.To}")) { _notes.RemoveRange(notes, _notes.Count - notes); break; }
            }
        }

        private void Satellite()
        {
            _core = new Rect(_outline.Min.X, _outline.Min.Y, _outline.Max.X, _outline.Max.Y);
            float height = Math.Max(4.2f, _in.RoofY - _in.BaseY);
            bool abroad = _in.Country.Border != BorderRule.None && _stands.Count > 0 && (_stands.Count(s => s.International == true) * 2 > _stands.Count || _in.Ways.Any(w => w.Abroad));
            var side = abroad ? Access.International : Access.Airside;
            float yaw = MainYaw(_outline);
            var way = _in.Ways.Count > 0 ? _in.Ways[0] : null;
            if (Raises(0, DockHall) && Ground(yaw, out var hall, out var rest))
            {
                float y1 = TerminalLevelling.MinStorey;
                _levels.Add(new TerminalLevel(0, 0, y1 - N.Slab));
                _levels.Add(new TerminalLevel(1, y1, Math.Min(Hall(height - y1), height - y1 - N.Slab)));
                (_top, _raised) = (1, true);
                _lounge = Add(1, ZoneKind.Pier, side, [_outline], yaw);
                Arms();
                int below = Add(0, ZoneKind.Circulation, side, [hall], yaw);
                if (_stands.Exists(s => !s.Contact))
                {
                    BusHall(below, rest, side, yaw);
                    // (a small dock has the one hall for both, and where there are two, the buses come to either)
                    if (Out(hall) >= 14) (_bus, _alsoBus) = _bus < 0 ? (below, -1) : (_bus, below);
                }
                var to = (hall.Min + hall.Max) / 2;
                var ways = new List<int>();
                List<Region> all = [hall, .. rest];
                var (lo, hi) = (_outline.Map(new Turn(Vector2.Zero, yaw).In).Min, _outline.Map(new Turn(Vector2.Zero, yaw).In).Max);
                bool wide = hi.X - lo.X >= hi.Y - lo.Y;
                if (_bus >= 0 && _bus != below) all.Add(_zones[_bus].Pieces[0]);
                foreach (var r in rest)
                {
                    bool Leads(Region way) => Region.Shared(way, hall, out _, out _) >= 4 || _bus >= 0 && _bus != below && Region.Shared(way, _zones[_bus].Pieces[0], out _, out _) >= 4;
                    var here = GatesOf(r, all);
                    if (!Corridor(r, yaw, here, to, out var under, out var left, out var downs, wide) || !Leads(under))
                    {
                        Add(0, ZoneKind.Staff, Access.Staff, [r], MainYaw(r));
                        continue;
                    }
                    // jet bridges along the other side too, and the pier wide enough: a way of their own there, the staff between the two
                    var across = here.Where(g => left.Exists(l => Away(l, g) < Away(under, g))).ToList();
                    float each = MathF.Min(WayWide, (Across(r, yaw, wide) - WayBetween) / 2);
                    if (left.Count > 0 && across.Count >= 2 && each >= WayNarrow && Corridor(r, yaw, [.. here.Except(across)], to, out var one, out var rest1, out var downs1, wide, each)
                        && rest1.MaxBy(l => l.Area) is { } most && Corridor(most, yaw, across, to, out var there, out var middle2, out var downs2, wide, each) && Leads(one) && Leads(there))
                    {
                        (under, downs) = (one, downs1);
                        left = [.. rest1.Where(l => l != most), .. middle2];
                        ways.Add(Add(0, ZoneKind.WayOut, side, [there, .. Thin(there)], yaw));
                        _corridors.Add((ways[^1], _lounge, downs2, to));
                    }
                    else if (across.Count >= 2 && each < WayNarrow && Leads(r)) (under, left) = (r, []);
                    ways.Add(Add(0, ZoneKind.WayOut, side, [under, .. Thin(under)], yaw));
                    _corridors.Add((ways[^1], _lounge, downs, to));
                    foreach (var l in left) Add(0, ZoneKind.Staff, Access.Staff, [l], yaw);

                    // a leftover too narrow to walk in goes to the corridor beside it
                    List<Region> Thin(Region way)
                    {
                        var its = left.Where(l => 2 * l.Area / l.Edges().Sum(e => e.A.DistanceTo(e.B)) < 1.2f && Region.Shared(way, l, out _, out _) >= 2).ToList();
                        left = [.. left.Except(its)];
                        return its;
                    }
                }
                if (_bus >= 0 && _bus != below && !Mixed)
                {
                    // the gates over the buses' hall
                    var (f, busy) = (new Turn(Vector2.Zero, yaw), _zones[_bus].Pieces[0]);
                    var c = f.In((busy.Min + busy.Max) / 2);
                    var over = Clusters(GatesOf(busy, all).Select(g => wide ? f.In(g).X : f.In(g).Y)).Select(u => f.Out(wide ? new Vector2(u, c.Y) : new Vector2(c.X, u))).ToList();
                    if (over.Count > 0) _corridors.Add((_bus, _lounge, over, to));
                }
                if (_alsoBus >= 0) OpenBetween(below, _bus);
                foreach (int id in ways)
                    if (Door(id, below, DoorKind.OneWay, 6, _zones[id].Middle, true, 2.8f, "way out") < 0 && Door(id, _bus, DoorKind.OneWay, 6, _zones[id].Middle, true, 2.8f, "way out") < 0) NoWayDown = true;
                var middle = Grid(below).Frame.Out(Grid(below).Bounds.Center);
                // the way under the apron comes up on the ground, and the gates are over it
                CutOff = !Station(below, middle, way, "link");
                // nothing between the board over its doors and who comes towards it
                if (_anchors.Find(a => a.Kind == AnchorKind.Shuttle) is { } cabin) Grid(below).Mark(new Rect(-3, cabin.D / 2, 3, cabin.D / 2 + N.StationFront + 2), cabin.Frame, solid: false);
                // the stairs begin where one comes out of the cabin, beside it and rising back past it, else away from it
                int[] quarter = [0, 2, 1, 3];
                if (_anchors.Find(a => a.Kind == AnchorKind.Shuttle) is { } its)
                {
                    middle = its.Frame.Out(new Vector2(0, its.D / 2 + 3));
                    int back = Enumerable.Range(0, 4).MinBy(q => new Turn(Vector2.Zero, Grid(below).Frame.Yaw + q * MathF.PI / 2).AxisZ.Dot(its.Frame.AxisZ));
                    quarter = [back, (back + 2) % 4, (back + 1) % 4, (back + 3) % 4];
                }
                CutOff |= !Machines(below, _lounge, UpDown, middle, quarter);
                if (_pax > SecondStairs) Machines(below, _lounge, UpDown, middle, quarter);
                Machines(below, _lounge, [LinkKind.Lift], middle, quarter);
                WaysDown();
                StaffDoors();
            }
            else
            {
                _levels.Add(new TerminalLevel(0, 0, Hall(height)));
                _lounge = Add(0, ZoneKind.Pier, side, [_outline], yaw);
                Arms();
                // where the way under the apron comes up: nearest the middle
                Station(_lounge, (_outline.Min + _outline.Max) / 2, way, "link");
            }
            Lifts();
            Gates();
            Travelators();
            Rooms();
            Fittings();
        }

        private int _alsoBus = -1;

        /// <summary>Passengers an hour one pair of escalators in a dock is enough for.</summary>
        private const float SecondStairs = 1500;

        /// <summary>
        /// A dock's ground floor under its gates (#3177): the hall one comes to by the cabin, right across the building where it is deep enough for the cabin
        /// and the stairs, nearest its middle, and what is left either side. False where it is nowhere.
        /// </summary>
        private bool Ground(float yaw, out Region hall, out List<Region> rest)
        {
            (hall, rest) = (_outline, []);
            var f = new Turn(Vector2.Zero, yaw);
            var here = _outline.Map(f.In);
            var (lo, hi) = (here.Min, here.Max);
            bool wide = hi.X - lo.X >= hi.Y - lo.Y;
            Vector2 along = wide ? new(1, 0) : new(0, 1);
            float u0 = wide ? lo.X : lo.Y, u1 = wide ? hi.X : hi.Y, v0 = wide ? lo.Y : lo.X, v1 = wide ? hi.Y : hi.X, middle = (u0 + u1) / 2;
            float length = MathF.Round(Math.Clamp(_pax / 60, 26, 44));
            Vector2 P(float u, float v) => wide ? new(u, v) : new(v, u);
            // a clear floor this large, with whole metres for the rooms' lattice
            const float room = 22, deep = 14;
            foreach (float off in Enumerable.Range(0, (int)((u1 - u0) / 4) + 1).SelectMany(i => new[] { i * 2f, -i * 2f }))
            {
                float u = MathF.Round(middle + off);
                if (u - room / 2 < u0 || u + room / 2 > u1) continue;
                float run = 0;
                Vector2? at = null;
                for (float v = v0 + 0.5f; v < v1 && at == null; v += 1)
                {
                    bool clear = true;
                    for (float x = -room / 2; x <= room / 2 && clear; x += 2) clear = here.Contains(P(u + x, v));
                    run = clear ? run + 1 : 0;
                    if (run >= deep) at = P(u, v);
                }
                if (at is not { } inside) continue;
                float a = u - length / 2, b = u + length / 2;
                // (no strip left over at an end)
                if (a - u0 < 12) a = u0 - 1;
                if (u1 - b < 12) b = u1 + 1;
                var slab = here.ClipHalf(along, a).SelectMany(r => r.ClipHalf(-along, -b)).ToList();
                if (slab.Find(r => r.Contains(inside)) is not { } its) continue;
                hall = its.Map(f.Out);
                rest = slab.Where(r => r != its).Concat(here.ClipHalf(-along, -a)).Concat(here.ClipHalf(along, b)).Where(r => r.Area > 0.5f).Select(r => r.Map(f.Out)).ToList();
                return true;
            }
            return false;
        }

        /// <summary>The bus gates' hall, beside the hall below: from the neighbour with the most places a bus gets to, or the most wall, as much as its doors need.</summary>
        private void BusHall(int below, List<Region> rest, Access side, float yaw)
        {
            int remote = _stands.Count(s => !s.Contact);
            var f = new Turn(Vector2.Zero, yaw);
            var hall = _zones[below].Pieces[0];
            var next = rest.Where(r => Region.Shared(r, hall, out _, out _) >= 4).OrderByDescending(Stops).ThenByDescending(Out).FirstOrDefault();
            if (next == null || Out(next) < 14) return;
            var (its, mine) = (next.Map(f.In), hall.Map(f.In));
            bool wide = Math.Abs((its.Min + its.Max).X - (mine.Min + mine.Max).X) >= Math.Abs((its.Min + its.Max).Y - (mine.Min + mine.Max).Y);
            Vector2 away = wide ? new(Math.Sign((its.Min + its.Max).X - (mine.Min + mine.Max).X), 0) : new(0, Math.Sign((its.Min + its.Max).Y - (mine.Min + mine.Max).Y));
            float near = Math.Min(away.Dot(its.Min), away.Dot(its.Max)), far = Math.Max(away.Dot(its.Min), away.Dot(its.Max)), end = near + Math.Clamp(remote * 6, 18, 60);
            var parts = far - end < 12 ? [next] : its.ClipHalf(-away, -end).Select(r => r.Map(f.Out)).ToList();
            var bus = parts.MaxBy(r => Region.Shared(r, hall, out _, out _))!;
            if (Region.Shared(bus, hall, out _, out _) < 4 || Out(bus) < 14) return;
            rest.Remove(next);
            rest.AddRange(parts.Where(r => r != bus));
            if (bus != next) rest.AddRange(its.ClipHalf(away, end).Select(r => r.Map(f.Out)));
            _bus = Add(0, ZoneKind.BusGate, side, [bus], yaw);
        }
    }
}

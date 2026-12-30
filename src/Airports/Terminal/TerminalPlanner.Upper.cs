using Godot;
using N = UnitSport.Airports.Terminal.TerminalNorms;

namespace UnitSport.Airports.Terminal;

// The doors at a street on a deck before the building (#3177): who is set down up there walks in on that floor.
public static partial class TerminalPlanner
{
    private sealed partial class Work
    {
        /// <summary>A deck farther than this from the wall is no way to a door, metres.</summary>
        private const float UpperReach = 45;
        /// <summary>The deck may lie this far over the sill, and no more under it than a ramp from the landing makes up before the street (<see cref="TerminalDoor.Rise"/>).</summary>
        private const float UpperSill = 0.02f, StreetHalf = 3;
        private const int UpperMost = 4;
        /// <summary>The deck lies this far before the door, over its whole width, metres.</summary>
        private const float UpperLanding = TerminalDoor.Landing;
        /// <summary>The deck near the building may rise this far over its middle height and still be one floor's.</summary>
        private const float UpperUneven = 0.4f;
        /// <summary>From the street to the wall it may fall or rise this far, metres: what is farther off is another level.</summary>
        private const float UpperSlopes = 1.5f;

        /// <summary>
        /// The deck's height where it is a storey's: a floor whose height nobody mapped is level with the street before it. A street is never quite
        /// level: with its highest part near the building, so that from every door one goes down to it, and none stands in a hollow.
        /// </summary>
        private float? Deck()
        {
            if (_in.Upper.Count < 2 || _in.UpperDecks.Count == 0) return null;
            float y = _in.Upper.Select(r => r.Y).Order().ElementAt(_in.Upper.Count / 2);
            if (y is < 3.5f or > 9) return null;
            if (_in.UpperWall.Where(r => MathF.Abs(r.Y - y) <= UpperSlopes).ToList() is { Count: > 0 } near) return near.Max(r => r.Y);
            var walls = new Region(_in.Outline);
            return _in.Upper.Where(r => r.Y <= y + UpperUneven && walls.EdgeDistance(r.At) < UpperReach).Select(r => r.Y).DefaultIfEmpty(y).Max();
        }

        /// <summary>
        /// On the floor nearest the deck's height, where a hall everybody may enter looks at it: a door every 45 m of the wall that does, none where the way
        /// there would be steeper than a wheelchair takes. No deck before the wall itself, no door: it would open over a drop.
        /// </summary>
        private void UpperEntrances()
        {
            if (_in.Upper.Count < 2 || _in.UpperDecks.Count == 0) return;
            var kerb = _in.Upper.Select(r => (At: _mirror ? Flip(_frame.In(r.At)) : _frame.In(r.At), r.Y)).ToList();
            var found = new List<(int Zone, Vector2 At, Vector2 Out, float Width, float Rise)>();
            foreach (var z in _zones.Where(z => z.IsHall && z.Access == Access.Landside && z.Level > 0 && !_doors.Exists(d => d.Kind == DoorKind.Entrance && d.Level == z.Level)).ToList())
                foreach (var (a, b, o) in Facade(z.Id))
                {
                    float len = a.DistanceTo(b), wide = Math.Min(N.EntranceWidth, len - 1), m = wide / 2 + 0.5f;
                    if (len < 3) continue;
                    var d = (b - a) / len;
                    int n = Math.Max(1, (int)((len - 2 * m) / 3) + 1);
                    for (int i = 0; i < n; i++)
                    {
                        var p = a + d * (n == 1 ? len / 2 : m + (len - 2 * m) * i / (n - 1));
                        if (Shut(p, o) || !Lies(p, o, d * (wide / 2), UpperLanding) || Before(p, o) is not { } deck) continue;
                        float rise = _levels[z.Level].Y - AtWall(p, o, deck.Y);
                        // (level with it, the pavement itself is the way)
                        if (rise >= -UpperSill && (rise <= UpperSill || UpperLanding + rise / TerminalDoor.Grade <= deck.Far - StreetHalf && Ramp(p, o, d * (wide / 2), rise))) found.Add((z.Id, p, o, wide, Math.Max(0, rise)));
                    }
                }
            if (found.Count == 0) { _notes.Add("a street on a deck before it, and no floor at its height"); return; }
            // one floor has them, the one most of the wall says
            int level = found.GroupBy(f => _zones[f.Zone].Level).OrderByDescending(g => g.Count()).ThenBy(g => g.Average(f => f.Rise)).First().Key;
            found.RemoveAll(f => _zones[f.Zone].Level != level);
            found.Sort((p, q) => (p.At.X, p.At.Y).CompareTo((q.At.X, q.At.Y)));
            float x0 = found[0].At.X, x1 = found[^1].At.X;
            int doors = Math.Clamp((int)MathF.Round((x1 - x0) / 45), 1, UpperMost);
            var put = new List<Vector2>();
            for (int i = 0; i < doors; i++)
            {
                float x = x0 + (x1 - x0) * (i + 0.5f) / doors;
                var f = found.MinBy(q => Math.Abs(q.At.X - x) + (N.EntranceWidth - q.Width) * 5);
                if (put.Any(p => p.DistanceTo(f.At) < 9)) continue;
                put.Add(f.At);
                _doors.Add(new TerminalDoor(DoorKind.Entrance, level, f.Zone, TerminalDoor.Outside, f.At, f.Out, f.Width, 2.6f, false, $"{TerminalDoor.UpperRef}{put.Count}") { Rise = MathF.Round(f.Rise, 2) });
                KeepFree(f.Zone, f.At, -f.Out, f.Width, 5);
            }

            // how high the deck is where one steps out, which need not be the street's height
            float AtWall(Vector2 p, Vector2 way, float street)
            {
                var at = _frame.Out(_mirror ? Flip(p + way * UpperLanding) : p + way * UpperLanding);
                var near = _in.UpperWall.Count == 0 ? default : _in.UpperWall.MinBy(r => r.At.DistanceSquaredTo(at));
                return near.At.DistanceTo(at) < 4 && _in.UpperWall.Count > 0 ? near.Y : street;
            }

            // the ramp goes straight out, also where the street is off to a side
            bool Ramp(Vector2 p, Vector2 way, Vector2 half, float rise)
            {
                float end = UpperLanding + rise / TerminalDoor.Grade;
                for (float s = UpperLanding + 1; s < end; s += 1) if (!Lies(p, way, half, s)) return false;
                return Lies(p, way, half, end);
            }

            bool Lies(Vector2 p, Vector2 way, Vector2 half, float off)
            {
                foreach (var q in new[] { p - half, p, p + half })
                    if (_frame.Out(_mirror ? Flip(q + way * off) : q + way * off) is var at && !_in.UpperDecks.Any(r => r.Contains(at))) return false;
                return true;
            }

            // the street straight before a place on the wall, with none of the building between and the deck all the way
            (float Far, float Y)? Before(Vector2 p, Vector2 way)
            {
                (float Far, float Y)? best = null;
                for (int i = 1; i < kerb.Count; i++)
                {
                    var (a, b) = (kerb[i - 1], kerb[i]);
                    float long2 = a.At.DistanceSquaredTo(b.At), t = long2 < 0.01f ? 0 : Math.Clamp((p - a.At).Dot(b.At - a.At) / long2, 0, 1);
                    var q = a.At.Lerp(b.At, t);
                    float far = p.DistanceTo(q);
                    if (far > UpperReach || best is { } had && had.Far <= far || (q - p).Dot(way) < 0.7f * far || !Carried(p, q)) continue;
                    best = (far, a.Y + (b.Y - a.Y) * t);
                }
                if (best is { } found)
                    for (float s = 1; s < found.Far; s += 1) if (_outline.Contains(p + way * s)) return null;
                return best;
            }

            bool Carried(Vector2 from, Vector2 to)
            {
                float far = from.DistanceTo(to);
                for (float s = UpperLanding; s < far - StreetHalf; s += 1)
                    if (from.Lerp(to, s / far) is var q && _frame.Out(_mirror ? Flip(q) : q) is var at && !_in.UpperDecks.Any(r => r.Contains(at))) return false;
                return true;
            }
        }
    }
}

using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.People;

public enum CrowdPropKind : byte { Case, Tray }

/// <summary>Luggage on its own way: on a scale, through the X-ray, round a belt.</summary>
public sealed record CrowdProp(CrowdPropKind Kind, CrowdTrack Track)
{
    /// <summary>The reclaim belt it goes round on, by its number, 0 for none.</summary>
    public int Belt { get; init; }
    /// <summary>A cabin case, not a checked one.</summary>
    public bool Small { get; init; }
}

public enum CrowdRole : byte
{
    Departs, Arrives, Staff,
    /// <summary>Came from the street to meet somebody who lands (#3251).</summary>
    Meets,
}

/// <summary>Somebody in the building.</summary>
public sealed record CrowdPerson(CrowdRole Role, CrowdTrack Track, string Flight)
{
    /// <summary>Through the gate, or out of the last door.</summary>
    public bool Done { get; init; }
    /// <summary>When the building let them go, ms.</summary>
    public int Until { get; init; }
    public ServerKind? Post { get; init; }
    /// <summary>A passenger's looks, one of <see cref="CrowdPlan.Looks"/>: who waits or sits side by side does not share them.</summary>
    public int Look { get; init; }
    /// <summary>The number of the name on their board, below <see cref="CrowdPlan.Boards"/>; -1 without one. No two have the same at a time.</summary>
    public int Board { get; init; } = -1;
}

/// <summary>
/// Everybody in a terminal for a part of a day (#2609), worked out from its flights alone. The building is played from the
/// day's quietest hour on, event after event: a passenger joins the shortest line, waits for who is before them, takes a
/// seat nobody has. Whole milliseconds, whole-number dice and one order of events, so every peer gets the same people
/// whatever it asked before, and where one part of the day ends the next goes on.
/// </summary>
public sealed class CrowdPlan
{
    /// <summary>How long one part of a day is, and how long before the day the building is empty, ms.</summary>
    public const int Length = 2 * 60 * CrowdFlight.Minute, WarmUp = 3 * 60 * CrowdFlight.Minute;
    /// <summary>How many names there are for the boards of who waits in an arrivals hall: as many as <c>LuggageModel</c> has.</summary>
    public const int Boards = 16;
    /// <summary>Flights are asked for by their blocks from this many hours before the day to this many after the part's end.</summary>
    public const int HoursBefore = 5, HoursAfter = 6;

    /// <summary>How many looks passengers have.</summary>
    public const int Looks = 18;

    /// <summary>
    /// The day a moment belongs to and the part of it: a day starts at three in the morning by the sun at the airport, when a
    /// terminal is as good as empty, and its <see cref="Length"/>s are counted from there.
    /// </summary>
    public static (DateTime Day, int Part) When(DateTime now, double longitude)
    {
        var shift = TimeSpan.FromMinutes(Math.Round(longitude * 4) - 180);
        var day = (now + shift).Date - shift;
        return (day, (int)((now - day).TotalMilliseconds / Length));
    }

    public required CrowdPerson[] People { get; init; }
    public required CrowdProp[] Props { get; init; }
    /// <summary>Who goes out of a gate's door to an aircraft, or comes in, in this part or so near it that they are on their way then (#3049).</summary>
    public BridgeWalker[] Walkers { get; init; } = [];
    /// <summary>Who came for a bag from a belt in this part, and of them who found no way or no place there and left without it (#3196).</summary>
    public int Claims { get; init; }
    public int WithoutBag { get; init; }

    /// <param name="flights">Their times from the day's start on (<see cref="When"/>), in any order; the outcome does not depend on it.</param>
    /// <param name="from">The part wanted, ms of the day.</param>
    public static CrowdPlan Of(CrowdPlaces places, IEnumerable<CrowdFlight> flights, int from, int to)
    {
        // the places keep the ways they found
        lock (places)
        {
            if (places.Other is not { } other) return new Sim(places, flights, from, to).Run();
            // a terminal of two countries (#3027): each part has its own passengers, who use its desks, lanes and belts, and its own staff
            var all = flights.ToList();
            // (one whose gate is not reached from there, behind the passports, goes with the others)
            bool There(CrowdFlight f) => f.Second && other.Serves(f);
            var (a, b) = (new Sim(places, all.Where(f => !There(f)), from, to).Run(), new Sim(other, all.Where(There), from, to).Run());
            return new CrowdPlan { People = [.. a.People, .. b.People], Props = [.. a.Props, .. b.Props], Claims = a.Claims + b.Claims, WithoutBag = a.WithoutBag + b.WithoutBag };
        }
    }

    /// <summary>A number for every key of everybody: two peers with the same one see the same people.</summary>
    public ulong Fingerprint()
    {
        if (_print is { } known) return known;
        ulong h = 14695981039346656037;
        void B(uint v) => h = (h ^ v) * 1099511628211;
        void Track(CrowdTrack t)
        {
            B((uint)t.Id); B((uint)(t.Id >> 32));
            foreach (ref readonly var k in t.Keys.AsSpan())
            {
                B((uint)k.T); B(BitConverter.SingleToUInt32Bits(k.X)); B(BitConverter.SingleToUInt32Bits(k.Y)); B(BitConverter.SingleToUInt32Bits(k.Z));
                B(float.IsNaN(k.Yaw) ? 1 : BitConverter.SingleToUInt32Bits(k.Yaw)); B((uint)k.Act << 8 | (uint)k.Carry);
            }
        }
        foreach (var p in People) { Track(p.Track); B((uint)p.Look); B((uint)p.Board); }
        foreach (var p in Props) Track(p.Track);
        _print = h;
        return h;
    }
    private ulong? _print;

    private sealed class Person
    {
        public required int Seq { get; init; }
        public required ulong Id { get; init; }
        public required CrowdFlight Flight { get; init; }
        public required int Start { get; init; }
        /// <summary>Its own dice, and those its party decides by.</summary>
        public CrowdDice Dice, Shared;
        public float Speed;
        public int Side;
        public IEnumerator<int> Life = null!;
        public readonly List<CrowdKey> Keys = [];
        public CrowdSpot Here = null!;
        public CrowdCarry Carry;
        public CrowdServer? Got;
        public int Until = -1;
        public bool Done;
        public int T => Keys[^1].T;
        public bool Waiting;
        // what it decided before it came
        public bool Drops, Bag;
        public int Party, Look = -1;
        /// <summary>The looks of everybody they waited or sat beside, a bit each.</summary>
        public uint Near;
        public ulong PartyId;
        /// <summary>Came for a party of the flight, not with it.</summary>
        public bool Meets;
        /// <summary>The name on their board, by its number.</summary>
        public int Board = -1;
    }

    /// <summary>Somebody waits for a party that lands (#3251). Who comes first waits for the others, then all go out together.</summary>
    private sealed class Meeting
    {
        /// <summary>How many land, how many of them are there, and how many went on.</summary>
        public int Size, There, Went;
        public bool Bag;
        /// <summary>Who waits is in the building, at their place; or will not come: the party was out before, or there was no room.</summary>
        public bool Begun, Here, Off;
        public CrowdMeeting? Place;
        public readonly List<Person> Waits = [];
    }

    private sealed class Sim
    {
        /// <summary>Who comes this soon after the end is counted already: the desks open for them.</summary>
        private const int Ahead = 60 * CrowdFlight.Minute;
        private const int Never = int.MaxValue, Minute = CrowdFlight.Minute;
        private readonly CrowdPlaces _p;
        private readonly int _from, _end;
        private readonly CrowdFlight[] _flights;
        private readonly List<Person> _people = [];
        private readonly PriorityQueue<Person, (int T, int Seq)> _due = new();
        private readonly bool[] _taken;
        // who has each spot, and the looks of the last who came: of each flight, of all
        private readonly Person?[] _on;
        private readonly Dictionary<string, int[]> _came = [];
        private readonly int[] _last = [-1, -1, -1];
        private int _lasts;
        private readonly List<Person>[] _line;
        private readonly int[] _coming;
        private readonly Person?[] _served;
        private readonly List<(int From, int To)>[] _open;
        private readonly Dictionary<ulong, (CrowdLine Line, int T)> _partyLine = [];
        private readonly List<CrowdProp> _props = [];
        private int _now, _claims, _without;
        // what lies where on each belt, by its number: a bag keeps its place on the slats while it goes round
        private readonly Dictionary<int, List<(int From, int To)>[]> _slats = [];
        private readonly HashSet<string> _leftOver = [];
        /// <summary>Who waits in the hall for a place at a belt, by its number, the first first.</summary>
        private readonly Dictionary<int, List<Person>> _waits = [];
        private readonly Dictionary<ulong, Meeting> _meet = [];
        /// <summary>The floor taken in the arrivals hall by those who wait and those who are met, and the names on boards there.</summary>
        private readonly List<(Person Who, CrowdStand Stand)> _stands = [];
        private uint _names;

        private bool Clear(in CrowdStand s)
        {
            foreach (var o in _stands) if (!s.Clear(o.Stand)) return false;
            return true;
        }

        private void Leaves(Person p) => _stands.RemoveAll(s => s.Who == p);

        public Sim(CrowdPlaces places, IEnumerable<CrowdFlight> flights, int from, int to)
        {
            _p = places;
            (_from, _end) = (from, to);
            _flights = [.. flights.Where(f => f.To > -WarmUp && f.From < to + Ahead).OrderBy(f => f.Id, StringComparer.Ordinal)];
            _taken = new bool[places.Spots];
            _on = new Person?[places.Spots];
            _line = [.. places.Lines.Select(_ => new List<Person>())];
            _coming = new int[places.Lines.Count];
            _served = new Person?[places.Servers.Count];
            _open = [.. places.Servers.Select(_ => new List<(int, int)>())];
        }

        public CrowdPlan Run()
        {
            foreach (var f in _flights)
            {
                if (_p.Serves(f)) Passengers(f);
            }
            Shifts();
            foreach (var p in _people) _due.Enqueue(p, (p.Start, p.Seq));
            while (_due.TryDequeue(out var p, out var at))
            {
                if (at.T >= _end) break;
                _now = at.T;
                p.Waiting = false;
                if (p.Look < 0) p.Look = Look(p);
                // what they waited for came now, not when they began to wait
                if (p.Keys.Count > 0 && p.T < _now) Key(p, _now, p.Keys[^1].Act, p.Keys[^1].Yaw);
                if (!p.Life.MoveNext()) continue;
                int next = p.Life.Current;
                if (next == Never) { p.Waiting = p.Got == null; if (!p.Waiting) _due.Enqueue(p, (Math.Max(_now, p.T), p.Seq)); }
                else _due.Enqueue(p, (Math.Max(_now, next), p.Seq));
            }
            var people = new List<CrowdPerson>();
            foreach (var p in _people)
            {
                if (p.Keys.Count == 0) continue;
                // whoever is still at it when the chunk ends stays as they are
                if (!p.Done) { if (p.T < _end) Key(p, _end, p.Keys[^1].Act, p.Keys[^1].Yaw); }
                if (p.T <= _from || p.Keys.Count < 2) continue;
                people.Add(new CrowdPerson(p.Meets ? CrowdRole.Meets : p.Flight.Arrives ? CrowdRole.Arrives : CrowdRole.Departs, new CrowdTrack { Id = p.Id, Keys = Cut(p.Keys) }, p.Flight.Id) { Done = p.Done, Until = p.Until, Look = p.Look, Board = p.Board });
            }
            Staff(people);
            return new CrowdPlan { People = [.. people], Props = [.. _props.Where(p => p.Track.To > _from && p.Track.From < _end)], Walkers = Walkers(), Claims = _claims, WithoutBag = _without };
        }

        private BridgeWalker[] Walkers()
        {
            var l = new List<BridgeWalker>();
            foreach (var p in _people)
            {
                var f = p.Flight;
                if (f.Gate < 0 || f.Cabin >= 0 || f.Strolls || p.Meets) continue;
                if (!f.Arrives) { if (p.Done && p.Until > _from - BridgeCrowd.Longest) l.Add(new(p.Id, p.Look, f.Id, f.Gate, p.Until, true, p.Carry)); continue; }
                if (p.Start <= _from || p.Start >= _end + BridgeCrowd.Longest || !_p.Gates[f.Gate].Leaves) continue;
                // (who comes to the door after the part's end has not begun: the same first throw as when they do)
                var dice = p.Dice;
                var carry = p.Keys.Count > 0 ? p.Keys[0].Carry : Carries(ref dice, p.Bag);
                l.Add(new(p.Id, p.Look >= 0 ? p.Look : Look(p), f.Id, f.Gate, p.Start, false, carry));
            }
            // in file, not through each other
            var last = new Dictionary<int, int>();
            var all = l.OrderBy(w => w.At).ThenBy(w => w.Id).ToArray();
            for (int i = 0; i < all.Length; i++)
            {
                if (!all[i].Boards) continue;
                int at = last.TryGetValue(all[i].Gate, out int before) ? Math.Max(all[i].At, before + BridgeCrowd.Apart) : all[i].At;
                last[all[i].Gate] = at;
                all[i] = all[i] with { Lag = at - all[i].At };
            }
            return all;
        }

        /// <summary>What an arriving passenger has in their hand.</summary>
        private static CrowdCarry Carries(ref CrowdDice dice, bool bag) => dice.Chance(bag ? 30 : 65) ? CrowdCarry.Cabin : CrowdCarry.None;

        /// <summary>Without what was over before the chunk began.</summary>
        private CrowdKey[] Cut(List<CrowdKey> keys)
        {
            int from = 0;
            while (from + 2 < keys.Count && keys[from + 1].T <= _from) from++;
            return [.. keys.Skip(from)];
        }

        // ---- what they look like: told by who came before them alone, so that every part of the day says the same ----------

        private int Look(Person p)
        {
            if (!_came.TryGetValue(p.Flight.Id, out var mine)) Array.Fill(_came[p.Flight.Id] = mine = new int[10], -1);
            int look = (int)(p.Id >> 20) & 0xffff;
            do look = (look + 1) % Looks; while (Array.IndexOf(mine, look) >= 0 || Array.IndexOf(_last, look) >= 0);
            Array.Copy(mine, 0, mine, 1, mine.Length - 1);
            mine[0] = _last[_lasts++ % _last.Length] = look;
            return look;
        }

        private readonly List<Person> _beside = [];

        /// <summary>
        /// They come to wait beside <see cref="_beside"/>: they take other looks than those there and those they waited with before (where one
        /// <paramref name="stays"/> a while the ones there count for more), unless they have been seen already in a part of the day before this one.
        /// </summary>
        private void Meet(Person p, bool stays)
        {
            uint there = 0;
            foreach (var o in _beside) there |= 1u << o.Look;
            if ((there >> p.Look & 1) != 0 && Math.Max(0, p.Start) / CrowdPlan.Length == Math.Max(0, _now) / CrowdPlan.Length)
                foreach (uint not in stackalloc[] { there | p.Near, stays ? there : uint.MaxValue })
                {
                    int look = p.Look, i = 1;
                    for (; i < Looks; i++) if ((not >> (look = (look + 7) % Looks) & 1) == 0) break;
                    if (i == Looks) continue;
                    p.Look = look;
                    break;
                }
            p.Near |= there;
            foreach (var o in _beside) o.Near |= 1u << p.Look;
            _beside.Clear();
        }

        private void Take(CrowdSpot s, Person p)
        {
            foreach (int o in _p.Beside[s.Id]) if (_taken[o] && _on[o] is { } who) _beside.Add(who);
            Meet(p, true);
            (_taken[s.Id], _on[s.Id]) = (true, p);
        }

        /// <summary>Somebody of the same looks is right beside this place.</summary>
        private bool Alike(CrowdSpot s, Person p)
        {
            foreach (int o in _p.Beside[s.Id]) if (_taken[o] && _on[o]!.Look == p.Look) return true;
            return false;
        }

        // ---- who comes, and when ------------------------------------------------------------------------------------------

        private void Passengers(CrowdFlight f)
        {
            int n = f.People, party = 0, left = 0, off = f.DoorsOpen;
            ulong flight = CrowdDice.Seed(f.Id);
            for (int i = 0; i < n; i++)
            {
                var dice = new CrowdDice(CrowdDice.Seed(f.Id, i + 1));
                if (left == 0)
                {
                    party++;
                    int d = new CrowdDice(flight + (ulong)party * 77).Next(100);
                    left = d < 52 ? 1 : d < 84 ? 2 : d < 94 ? 3 : 4;
                }
                left--;
                var shared = new CrowdDice(flight ^ (ulong)party * 0x9E3779B97F4A7C15);
                if (f.Strolls && !shared.Chance(f.StrollPercent)) continue;
                bool bag = shared.Chance(f.Border ? 65 : 45);
                int start;
                if (f.Arrives) { off += CabinTimes.Gap(ref dice); start = off + (f.Cabin >= 0 ? CrowdFlight.Across / 2 : 0); }
                else
                {
                    // more in the middle than at the ends of the hour they come in
                    int late = bag ? 62 : 50, early = bag ? 112 : 98, extra = f.Border ? 28 : 0;
                    int lead = (shared.Between(late, early) + shared.Between(late, early)) / 2 + extra;
                    start = f.Meant - lead * Minute - shared.Next(Minute);
                    if (bag) start = Math.Clamp(start, f.CheckInOpens - 4 * Minute, Math.Max(f.CheckInOpens - 4 * Minute, f.CheckInCloses - 16 * Minute));
                    start += i % 7 * 900;
                    // they come from the terminal where they checked in
                    if (f.Strolls) start = f.BackBy - shared.Between(20, 75) * Minute - shared.Next(Minute) + i % 7 * 900;
                    else if (_p.Away) start = Math.Min(start + 24 * Minute, Math.Max(start, f.Boarding - 3 * Minute));
                }
                if (start >= _end + Ahead || start < -WarmUp && f.To <= 0) continue;
                var p = new Person { Seq = _people.Count, Id = CrowdDice.Seed(f.Id, i + 1), Flight = f, Start = start, Dice = dice, Shared = shared, Drops = bag, Bag = bag, PartyId = flight + (ulong)party };
                var pace = new CrowdDice(p.PartyId * 3 + 1);
                p.Speed = 1.05f + pace.Next(40) * 0.01f + p.Dice.Next(5) * 0.01f;
                p.Side = p.Dice.Next(5) - 2;
                p.Party = party;
                p.Life = (f.Arrives ? Arrives(p) : f.Strolls ? Strolls(p) : Departs(p)).GetEnumerator();
                _people.Add(p);
                if (!f.Arrives || _p.Meetings.Length == 0 || !new CrowdDice(p.PartyId * 5 + 3).Chance(MetPercent)) continue;
                if (!_meet.TryGetValue(p.PartyId, out var m)) _meet[p.PartyId] = m = new Meeting { Bag = bag };
                m.Size++;
                if (m.Size == 1) Meeter(f, p, m);
            }
        }

        /// <summary>How many of a hundred parties that land are met.</summary>
        private const int MetPercent = 16;

        /// <summary>Who meets a party: in the hall a little before their flight's first bag, or before the first can be out when they have none.</summary>
        private void Meeter(CrowdFlight f, Person first, Meeting m)
        {
            ulong id = CrowdDice.Seed(f.Id, 1000 + first.Party);
            var dice = new CrowdDice(id);
            int due = m.Bag && f.FirstBag > f.DoorsOpen ? f.FirstBag : f.DoorsOpen + 4 * Minute;
            var p = new Person { Seq = _people.Count, Id = id, Flight = f, Start = due - dice.Between(3, 10) * Minute - dice.Next(Minute), Dice = dice, Shared = new CrowdDice(id + 1), PartyId = first.PartyId, Party = first.Party, Meets = true };
            p.Speed = first.Speed;
            p.Side = p.Dice.Next(5) - 2;
            p.Life = Meets(p, m).GetEnumerator();
            _people.Add(p);
        }

        private const int Slot = 15 * Minute, DeskSeconds = 75;

        /// <summary>Which desks, lanes and booths are open when: as many as those who are due then need, half an hour ahead.</summary>
        private void Shifts()
        {
            int from = -WarmUp - 2 * Slot, n = (_end - from) / Slot + 3;
            var lanes = new int[n + 8];
            var outward = new int[n + 8];
            var inward = new int[n + 8];
            void Count(int[] into, int at) { int k = (at - from) / Slot; if (k >= 0 && k < into.Length) into[k]++; }
            foreach (var p in _people)
            {
                if (p.Meets) continue;
                if (p.Flight.Arrives) { if (InBy(p.Flight)) Count(inward, p.Start + 3 * Minute); continue; }
                Count(lanes, p.Start + (p.Drops ? 9 : 4) * Minute);
                if (OutBy(p.Flight)) Count(outward, p.Start + 15 * Minute);
            }
            Man(_p.Lanes, lanes, 23);
            Man(_p.BoothsOut, outward, 30);
            Man(_p.BoothsIn, inward, 30);

            void Man(CrowdServer[] all, int[] due, int seconds)
            {
                // from the middle outward; the e-gates stand open by themselves
                var order = all.Where(s => s.Kind != ServerKind.EGate).Select((s, i) => (s, i)).ToList();
                order = [.. order.OrderBy(o => Math.Abs(2 * o.i - (order.Count - 1))).ThenBy(o => o.i)];
                int alone = all.Count(s => s.Kind == ServerKind.EGate);
                foreach (var s in all) if (s.Kind == ServerKind.EGate) _open[s.Id].Add((int.MinValue, int.MaxValue));
                for (int k = 0; k < due.Length; k++)
                {
                    int most = due[k];
                    if (k > 0) most = Math.Max(most, due[k - 1]);
                    if (k + 1 < due.Length) most = Math.Max(most, due[k + 1]);
                    int need = Math.Clamp((most * seconds * 10 / 8 + Slot / 1000 - 1) / (Slot / 1000) - alone, alone > 0 && most == 0 ? 0 : 1, Math.Max(1, order.Count));
                    for (int i = 0; i < Math.Min(need, order.Count); i++) Open(order[i].s, from + k * Slot, from + (k + 1) * Slot);
                }
            }

            foreach (var f in _flights)
            {
                if (f.Arrives || f.Cabin >= 0) continue;
                var g = _p.Gates[f.Gate];
                Open(g.Line.Servers[0], f.Boarding - 4 * Minute, f.OffBlocks);
            }
            if (_p.DeskCount == 0) return;
            // an airline's flights share its desks: as many of them open as all its bags need, the first one from check-in on
            foreach (var block in _flights.Where(f => !f.Arrives).GroupBy(f => (First: (Math.Max(1, f.FirstDesk) - 1) % _p.DeskCount, Count: Math.Clamp(f.Desks, 1, _p.DeskCount))).OrderBy(b => b.Key))
            {
                var ids = block.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
                var due = new int[n + 8];
                foreach (var p in _people) if (p.Drops && ids.Contains(p.Flight.Id)) Count(due, p.Start + 3 * Minute);
                var desks = Enumerable.Range(0, block.Key.Count).Select(k => _p.Desks.First(s => s.Number == (block.Key.First + k) % _p.DeskCount + 1)).ToList();
                for (int k = 0; k < n; k++)
                {
                    int t0 = from + k * Slot, most = Math.Max(due[k], Math.Max(k > 0 ? due[k - 1] : 0, due[k + 1]));
                    if (most == 0 && !block.Any(f => f.CheckInOpens < t0 + Slot && f.CheckInCloses > t0)) continue;
                    int need = Math.Clamp(most * DeskSeconds * 10 / 8 / (Slot / 1000) + 1, 1, desks.Count);
                    for (int i = 0; i < need; i++) Open(desks[i], t0, t0 + Slot);
                }
            }
        }

        private void Open(CrowdServer s, int from, int to)
        {
            var l = _open[s.Id];
            l.Add((from, to));
        }

        private bool IsOpen(CrowdServer s, int t)
        {
            foreach (var (a, b) in _open[s.Id]) if (t >= a && t < b) return true;
            return false;
        }

        // ---- moving -------------------------------------------------------------------------------------------------------

        private static void Key(Person p, int t, CrowdAct act, float yaw)
        {
            var k = p.Keys[^1];
            (k.T, k.Act, k.Yaw, k.Carry) = (t, act, yaw, p.Carry);
            if (p.Keys[^1].T == t) p.Keys[^1] = k; else p.Keys.Add(k);
        }

        /// <summary>From the last key on they stay there and do this.</summary>
        private static void Stay(Person p, CrowdAct act, float yaw, int ms = 0)
        {
            Key(p, p.T, act, yaw);
            if (ms > 0) Key(p, p.T + ms, act, yaw);
        }

        private static void Move(Person p, float x, float y, float z, float speed, CrowdAct act = CrowdAct.Walk)
        {
            Key(p, p.T, act, float.NaN);
            var k = p.Keys[^1];
            float dx = x - k.X, dy = y - k.Y, dz = z - k.Z, len = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            if (len < 0.02f) return;
            (k.X, k.Y, k.Z) = (x, y, z);
            k.T += Math.Max(1, (int)(len / speed * 1000));
            p.Keys.Add(k);
        }

        private void Step(Person p, CrowdSpot to, float slower = 1)
        {
            Move(p, to.At.X, _p.Plan.Levels[to.Level].Y, to.At.Y, p.Speed * slower);
            p.Here = to;
        }

        private void Go(Person p, List<TerminalWalk.WayPoint> way, CrowdSpot to)
        {
            float pace = p.Speed * (p.Carry is CrowdCarry.Cart or CrowdCarry.LoadedCart ? 0.88f : 1);
            for (int i = 1; i < way.Count; i++)
            {
                var w = way[i];
                var ride = way[i - 1].Ride;
                var at = w.At;
                // side by side, not all on one line
                if (ride == null && w.Ride == null && i + 1 < way.Count && p.Side != 0)
                {
                    var along = way[i + 1].At - way[i - 1].At;
                    float len = along.Length();
                    if (len > 1)
                    {
                        var q = at + new Vector2(-along.Y, along.X) / len * (p.Side * 0.28f);
                        var last = p.Keys[^1];
                        if (_p.Walk.Clear(LevelAt(w.Y), new Vector2(last.X, last.Z), q) && w.Y == last.Y && way[i + 1].Y == w.Y && _p.Walk.Clear(LevelAt(w.Y), q, way[i + 1].At)) at = q;
                    }
                }
                if (ride == null) Move(p, at.X, w.Y, at.Y, pace);
                else if (ride is LinkKind.EscalatorUp or LinkKind.EscalatorDown) Move(p, at.X, w.Y, at.Y, TerminalMotion.EscalatorSpeed, CrowdAct.Ride);
                else if (ride == LinkKind.Travelator) Move(p, at.X, w.Y, at.Y, TerminalMotion.TravelatorSpeed + pace);
                else Move(p, at.X, w.Y, at.Y, 0.62f);
            }
            p.Here = to;
        }

        private int LevelAt(float y)
        {
            for (int i = 0; i < _p.Plan.Levels.Count; i++) if (_p.Plan.Levels[i].Y == y) return i;
            return 0;
        }

        /// <summary>Walks there; false when there is no way.</summary>
        private bool Go(Person p, int flow, CrowdSpot to)
        {
            if (_p.Way(flow, p.Here, to) is not { } way) return false;
            Go(p, way, to);
            return true;
        }

        private int Time(Person p, int flow, CrowdSpot from, CrowdSpot to) => _p.Aside(flow, from, to) is { } w ? (int)(CrowdPlaces.Length(w) / p.Speed * 1150) : Never / 4;

        private CrowdSpot? Free(IReadOnlyList<CrowdSpot> spots, int first, Person p)
        {
            CrowdSpot? any = null;
            for (int i = 0; i < spots.Count; i++)
            {
                var s = spots[(first + i) % spots.Count];
                if (_taken[s.Id]) continue;
                if (!Alike(s, p)) return s;
                any ??= s;
            }
            return any;
        }

        // ---- lines --------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Joins the shortest line of these (of <paramref name="more"/> when those are full), waits, and comes to who serves it:
        /// <see cref="Person.Got"/> then, on the way to the first place there.
        /// </summary>
        private IEnumerable<int> Queue(Person p, int flow, CrowdServer[] servers, CrowdServer[]? more = null)
        {
            CrowdLine best;
            // a party stays together
            if (_partyLine.TryGetValue(p.PartyId, out var with) && _now - with.T < 12000 && !Full(with.Line) && servers.Any(s => s.Line == with.Line)) best = with.Line;
            else best = Shortest(p, servers, more);
            // no room left in any: they wait near by until there is
            if (Full(best) && _p.Holds.TryGetValue(flow, out var holds) && Free(holds, p.Dice.Next(Math.Max(1, holds.Length)), p) is { } hold && _p.Way(flow, p.Here, hold) is { } aside)
            {
                Take(hold, p);
                Go(p, aside, hold);
                Stay(p, CrowdAct.Queue, hold.Yaw);
                if (p.T > _now) yield return p.T;
                while (Full(best = Shortest(p, servers, more)))
                {
                    Stay(p, CrowdAct.Queue, hold.Yaw, 3000 + p.Dice.Next(3000));
                    yield return p.T;
                }
                _taken[hold.Id] = false;
            }
            _partyLine[p.PartyId] = (best, _now);
            var line = _line[best.Id];
            int rank = Math.Min(line.Count + _coming[best.Id], best.Slots.Length - 1);
            _coming[best.Id]++;
            Approach(p, flow, best, rank);
            if (p.T > _now) yield return p.T;
            _coming[best.Id]--;
            int place = Math.Min(line.Count, best.Slots.Length - 1);
            for (int i = Math.Max(0, line.Count - 2); i < line.Count; i++) _beside.Add(line[i]);
            Meet(p, false);
            line.Add(p);
            // it got shorter or longer on the way: along it, round its corners
            for (int i = rank; i != place;) Step(p, best.Slots[i += i < place ? 1 : -1], 0.8f);
            Stay(p, CrowdAct.Queue, best.Slots[place].Yaw);
            Serve(best);
            while (p.Got == null) yield return Never;
            if (p.T > _now) yield return p.T;
        }

        private bool Full(CrowdLine l) => Length(l) >= l.Slots.Length;

        private CrowdLine Shortest(Person p, CrowdServer[] servers, CrowdServer[]? more)
        {
            CrowdLine? best = null;
            int least = int.MaxValue;
            // those that are open; failing that any
            for (int pass = 0; pass < 2 && best == null; pass++)
                for (int set = 0; set < 2 && (best == null || Full(best)); set++)
                    foreach (var s in (set == 0 ? servers : more) ?? [])
                    {
                        if (pass == 0 && !IsOpen(s, _now)) continue;
                        int k = 0;
                        foreach (var o in s.Line.Servers) if (IsOpen(o, _now)) k++;
                        int price = Length(s.Line) * 60 / Math.Max(1, k) + (int)s.Line.Mouth.At.DistanceTo(p.Here.At) + (Full(s.Line) ? 100000 : 0);
                        // behind somebody else than their double
                        if (_line[s.Line.Id] is { Count: > 0 } l && l[^1].Look == p.Look) price += 90;
                        if (price < least) (least, best) = (price, s.Line);
                    }
            return best!;
        }

        private int Length(CrowdLine l) => _line[l.Id].Count + _coming[l.Id];

        private void Approach(Person p, int flow, CrowdLine line, int rank)
        {
            var slot = line.Slots[rank];
            if (rank >= line.Taped)
            {
                if (Go(p, flow, slot)) return;
                // no way round to it: up to the front and back along the line
                if (Go(p, flow, line.Mouth)) { for (int i = 0; i <= rank; i++) Step(p, line.Slots[i]); return; }
            }
            else
            {
                Go(p, flow, line.Mouth);
                Step(p, slot);
                return;
            }
            Step(p, slot);
        }

        /// <summary>The first of a line go to whoever is free, the others move up.</summary>
        private void Serve(CrowdLine line)
        {
            var l = _line[line.Id];
            while (l.Count > 0)
            {
                CrowdServer? free = null;
                bool any = false;
                foreach (var s in line.Servers)
                {
                    bool open = IsOpen(s, _now);
                    any |= open;
                    if (_served[s.Id] == null && open) { free = s; break; }
                }
                // the last ones in line are still served after hours
                if (free == null && !any) foreach (var s in line.Servers) if (_served[s.Id] == null) { free = s; break; }
                if (free == null) return;
                var first = l[0];
                l.RemoveAt(0);
                _served[free.Id] = first;
                first.Got = free;
                if (first.Waiting) { first.Waiting = false; _due.Enqueue(first, (Math.Max(_now, first.T), first.Seq)); }
                for (int r = 0; r < l.Count; r++)
                {
                    var q = l[r];
                    if (r + 1 >= line.Slots.Length) continue;
                    var to = line.Slots[r];
                    int at = Math.Max(q.T, _now + 300 * (r + 1));
                    if (at > q.T) Key(q, at, CrowdAct.Queue, line.Slots[r + 1].Yaw);
                    Step(q, to, 0.75f);
                    Stay(q, CrowdAct.Queue, to.Yaw);
                }
            }
        }

        private void Release(Person p)
        {
            var s = p.Got!;
            p.Got = null;
            _served[s.Id] = null;
            Serve(s.Line);
        }

        // ---- a departure --------------------------------------------------------------------------------------------------

        private void Begin(Person p, CrowdSpot at, CrowdAct act = CrowdAct.Walk)
        {
            p.Here = at;
            p.Keys.Add(new CrowdKey { T = Math.Max(p.Start, _now), X = at.At.X, Y = _p.Plan.Levels[at.Level].Y, Z = at.At.Y, Yaw = float.NaN, Act = act, Carry = p.Carry });
        }

        /// <summary>Whether one goes out, or comes in, through the passports for a flight.</summary>
        private bool OutBy(CrowdFlight f) => f.Cabin >= 0 ? _p.Cabins[f.Cabin].Abroad : _p.Gates[f.Gate].Abroad;
        private bool InBy(CrowdFlight f) => f.Cabin >= 0 ? _p.Cabins[f.Cabin].ArrivesAbroad : _p.Gates[f.Gate].ArrivesAbroad;

        private IEnumerable<int> Departs(Person p)
        {
            var f = p.Flight;
            // to a gate, or to the cabin to the building with the gate
            var c = f.Cabin >= 0 ? _p.Cabins[f.Cabin] : null;
            var g = c == null ? _p.Gates[f.Gate] : null;
            p.Carry = p.Drops && _p.DeskCount > 0 && _p.ToSecurity >= 0 ? CrowdCarry.Case : p.Dice.Chance(62) ? CrowdCarry.Cabin : CrowdCarry.None;
            bool cabin = p.Dice.Chance(35);
            int call = Call(p) - (c != null ? CrowdFlight.Across : 0), flow = c?.FlowId ?? g!.FlowId;
            var last = c?.Front ?? g!.Line.Mouth;
            var visits = c?.Visits ?? g!.Visits;
            if (_p.ToSecurity >= 0)
            {
                var doors = _p.Doors;
                var (inside, outside) = doors[p.Shared.Next(doors.Length)];
                if (!_p.Reaches(_p.ToSecurity, inside)) (inside, outside) = doors.First(d => _p.Reaches(_p.ToSecurity, d.In));
                int land = _p.ToSecurity, desk = _p.ToDesks >= 0 && _p.Reaches(_p.ToDesks, inside) ? _p.ToDesks : land;
                // some come from their car with a trolley, and leave it at a stand before they join a line
                var back = p.Carry == CrowdCarry.Case && p.Dice.Chance(15) ? Stand(inside, inside, desk) : null;
                if (back != null) p.Carry = CrowdCarry.LoadedCart;
                Begin(p, outside);
                Step(p, inside);
                if (back != null) foreach (int t in Leave(p, desk, back)) yield return t;
                // a few still have to buy their ticket
                if (_p.Tickets.Length > 0 && p.Shared.Chance(5) && call - _now > 45 * Minute)
                    foreach (int t in Counter(p, desk, _p.Tickets, 90, 240)) yield return t;
                // or ask the way first
                else if (_p.AsksOut.Length > 0 && p.Shared.Chance(4) && call - _now > 40 * Minute)
                    foreach (int t in Counter(p, desk, _p.AsksOut, 25, 70)) yield return t;
                if (p.Drops ? p.Shared.Chance(25) : p.Shared.Chance(30))
                {
                    if (Kiosk(p, desk) is { } kiosk && _p.Way(desk, p.Here, kiosk) != null)
                    {
                        Take(kiosk, p);
                        Go(p, desk, kiosk);
                        Stay(p, CrowdAct.Busy, kiosk.Yaw, p.Dice.Between(35, 75) * 1000);
                        yield return p.T;
                        _taken[kiosk.Id] = false;
                    }
                }
                if (p.Drops && _p.DeskCount > 0)
                {
                    var desks = _p.Desks.Where(s => Ours(s, f)).ToArray();
                    // where the airline's own lines have no room the next counters help
                    foreach (int t in Queue(p, desk, desks.Length > 0 ? desks : _p.Desks, _p.Desks)) yield return t;
                    var s = p.Got!;
                    Step(p, s.Way[0]);
                    int ms = p.Dice.Between(DeskSeconds - 28, DeskSeconds + 28) * 1000;
                    int at = p.T;
                    Stay(p, CrowdAct.Busy, s.Way[0].Yaw, 7000);
                    p.Carry = cabin ? CrowdCarry.Cabin : CrowdCarry.None;
                    Stay(p, CrowdAct.Stand, s.Way[0].Yaw, ms - 7000);
                    OnScale(p, s, at + 6500, p.T - 9000);
                    yield return p.T;
                    Release(p);
                }
                // time for a coffee before security, for a few
                if (_p.LandVisits.Length > 0 && p.Shared.Chance(14) && call - _now > 55 * Minute)
                {
                    // any of them; where one is too far, or has no way from here, the next
                    int first = p.Shared.Next(_p.LandVisits.Length);
                    for (int k = 0; k < Math.Min(6, _p.LandVisits.Length); k++)
                    {
                        var room = _p.LandVisits[(first + k) % _p.LandVisits.Length];
                        if (Time(p, land, p.Here, room.Spots[0]) > 5 * Minute) continue;
                        foreach (int t in Visit(p, land, room, call - 40 * Minute)) yield return t;
                        break;
                    }
                }
                // and a seat for some who are early
                if (_p.LandSeats.TryGetValue(p.Here.Level, out var seats) && call - _now > 55 * Minute && p.Shared.Chance(40) && Rest(p, seats, land) is { } early)
                {
                    Take(early, p);
                    Go(p, land, early);
                    Sit(p, early, Math.Max(p.T + 20000, Math.Min(call - 45 * Minute, p.T + p.Shared.Between(6, 18) * Minute)));
                    yield return p.T;
                    _taken[early.Id] = false;
                    Rise(p, early);
                }
                foreach (int t in Queue(p, land, _p.Lanes)) yield return t;
                foreach (int t in Lane(p)) yield return t;
                int calm = 0;
                if (OutBy(f))
                {
                    for (int k = 0; k < 2 && call - _now > 42 * Minute && p.Shared.Chance(65); k++)
                        if (Choose(p, _p.MidVisits, _p.ToBorderOut, calm++) is { } v) foreach (int t in Visit(p, _p.ToBorderOut, v)) yield return t;
                    foreach (int t in Queue(p, _p.ToBorderOut, _p.BoothsOut)) yield return t;
                    foreach (int t in Border(p)) yield return t;
                }
                else if (_now < f.GateShown && Rest(p, _p.MidSeats, flow) is { } wait)
                {
                    // the gate is not on the board yet
                    Take(wait, p);
                    Go(p, flow, wait);
                    Sit(p, wait, f.GateShown + p.Shared.Next(4 * Minute));
                    yield return p.T;
                    _taken[wait.Id] = false;
                    Rise(p, wait);
                }
                for (int k = 0; k < 3; k++)
                {
                    int walk = Time(p, flow, p.Here, last);
                    if (call - _now - walk < 9 * Minute || !p.Shared.Chance(k == 0 ? 78 : 45)) break;
                    if (Choose(p, visits, flow, k) is not { } v) break;
                    foreach (int t in Visit(p, flow, v, call - walk - 5 * Minute)) yield return t;
                }
                if (c != null)
                {
                    foreach (int t in Ride(p, c)) yield return t;
                    yield break;
                }
            }
            else
            {
                // a satellite: out of the passage from the main building
                if (_p.Away) foreach (int t in Alight(p, _p.Cabins[0])) yield return t;
                else
                {
                    var (inside, outside) = _p.Doors[p.Shared.Next(_p.Doors.Length)];
                    Begin(p, outside);
                    Step(p, inside);
                }
                if (call - _now > 25 * Minute && Choose(p, visits, flow, 0) is { } v) foreach (int t in Visit(p, flow, v, call - 12 * Minute)) yield return t;
            }
            // the gate: a seat until the group is called
            if (call - _now > 90000 + Time(p, flow, p.Here, last) && Rest(p, g!.Waits, flow) is { } seat)
            {
                Take(seat, p);
                Go(p, flow, seat);
                Sit(p, seat, Math.Max(call, p.T + 20000));
                yield return p.T;
                _taken[seat.Id] = false;
                Rise(p, seat);
            }
            foreach (int t in Queue(p, flow, [g!.Line.Servers[0]])) yield return t;
            var reader = p.Got!;
            Step(p, reader.Way[0]);
            Stay(p, CrowdAct.Busy, reader.Way[0].Yaw, p.Dice.Between(3500, 6500));
            yield return p.T;
            Release(p);
            Go(p, flow, g.Door);
            var door = _p.Plan.Doors[g.Gate.Door];
            var o = door.At + door.Out * 0.45f;
            Move(p, o.X, p.Keys[^1].Y, o.Y, p.Speed);
            p.Done = true;
            p.Until = p.T;
        }

        /// <summary>Over to a hall of shops and back: some of them, a meal, a seat, as long as there is time.</summary>
        private IEnumerable<int> Strolls(Person p)
        {
            var c = _p.Cabins[0];
            int back = p.Flight.BackBy + p.Shared.Next(4) * Minute;
            p.Carry = p.Dice.Chance(62) ? CrowdCarry.Cabin : CrowdCarry.None;
            foreach (int t in Alight(p, c)) yield return t;
            for (int k = 0; k < 8 && back - _now - Time(p, c.FlowId, p.Here, c.Front) > 3 * Minute; k++)
            {
                int walk = Time(p, c.FlowId, p.Here, c.Front);
                if (p.Shared.Chance(75) && Choose(p, _p.MidVisits, c.FlowId, k) is { } v) foreach (int t in Visit(p, c.FlowId, v, back - walk)) yield return t;
                else if (Rest(p, _p.MidSeats, c.FlowId) is { } seat)
                {
                    Take(seat, p);
                    Go(p, c.FlowId, seat);
                    Sit(p, seat, Math.Max(p.T + 20000, Math.Min(back - walk, p.T + p.Shared.Between(4, 14) * Minute)));
                    yield return p.T;
                    _taken[seat.Id] = false;
                    Rise(p, seat);
                }
            }
            foreach (int t in Ride(p, c)) yield return t;
        }

        /// <summary>To a cabin, into it when its doors are open, and away with it.</summary>
        private IEnumerable<int> Ride(Person p, CrowdCabin c)
        {
            var wait = Free(c.Waits, p.Shared.Next(Math.Max(1, c.Waits.Length)), p);
            if (wait != null && Go(p, c.FlowId, wait)) Take(wait, p);
            else { wait = null; Go(p, c.FlowId, c.Front); }
            yield return p.T;
            var (open, shut) = TerminalMotion.NextShuttle(p.T, c.Way, 8000);
            // those who get out first
            int into = Math.Max(p.T, Math.Min(open + p.Dice.Between(2500, 7000), shut - 7000));
            if (into > p.T) { Stay(p, CrowdAct.Stand, p.Here.Yaw, into - p.T); yield return p.T; }
            if (wait != null) _taken[wait.Id] = false;
            var place = Free(c.Inside, 0, p);
            if (place != null) Take(place, p);
            Step(p, c.Front);
            Step(p, c.Sill);
            Step(p, place ?? c.Inside[p.Dice.Next(c.Inside.Length)]);
            // away with it until those of the other end stand here
            Stay(p, CrowdAct.Stand, p.Here.Yaw, Math.Max(400, shut + (int)(TerminalMotion.ShuttleDoors * 1000) + TerminalMotion.HalfRide(c.Way) - p.T));
            yield return p.T;
            if (place != null) _taken[place.Id] = false;
            p.Done = true;
            p.Until = p.T;
        }

        /// <summary>Out of a cabin that comes in.</summary>
        private IEnumerable<int> Alight(Person p, CrowdCabin c)
        {
            int open = TerminalMotion.NextShuttle(_now, c.Way, 9000).Open, half = open - (int)(TerminalMotion.ShuttleDoors * 1000) - TerminalMotion.HalfRide(c.Way);
            if (half > _now) yield return half;
            var place = Free(c.Inside, p.Dice.Next(c.Inside.Length), p);
            if (place != null) Take(place, p);
            Begin(p, place ?? c.Inside[p.Dice.Next(c.Inside.Length)]);
            Stay(p, CrowdAct.Stand, p.Here.Yaw, Math.Max(0, open - Math.Max(p.Start, _now)) + p.Dice.Between(300, 4200));
            yield return p.T;
            if (place != null) _taken[place.Id] = false;
            Step(p, c.Sill);
            Step(p, c.Front);
            yield return p.T;
        }

        /// <summary>When somebody's group is called: four groups, each a quarter of the time later, and the eager ones before.</summary>
        private int Call(Person p)
        {
            var f = p.Flight;
            int span = Math.Max(4 * Minute, f.GateClosed - f.Boarding), n = f.People, serve = n * 7500;
            int apart = Math.Clamp((span - serve - 3 * Minute) / 4, 20000, 5 * Minute), group = p.Shared.Next(4);
            return f.Boarding + group * apart + p.Dice.Next(45000) - (group == 0 && p.Dice.Chance(40) ? 3 * Minute : 0);
        }

        private bool Ours(CrowdServer s, CrowdFlight f)
        {
            int k = (s.Number - Math.Max(1, f.FirstDesk) + 200 * _p.DeskCount) % _p.DeskCount;
            return k < Math.Clamp(f.Desks, 1, _p.DeskCount) && IsOpen(s, _now);
        }

        /// <summary>The nearest free check-in machine; where the floor they came in on has none, the nearest to where they come up to them.</summary>
        private CrowdSpot? Kiosk(Person p, int flow)
        {
            var (level, from) = (p.Here.Level, p.Here.At);
            if (!Array.Exists(_p.Kiosks, k => k.Level == level))
                foreach (var k in _p.Kiosks)
                {
                    if (_p.Way(flow, p.Here, k) is not { } way) continue;
                    level = k.Level;
                    for (int i = 1; i < way.Count; i++) if (way[i - 1].Ride != null) from = way[i].At;
                    break;
                }
            CrowdSpot? best = null;
            float near = float.MaxValue;
            foreach (var s in _p.Kiosks)
                if (!_taken[s.Id] && s.Level == level && s.At.DistanceTo(from) is var d && d < near) (near, best) = (d, s);
            return best;
        }

        /// <summary>To a desk of the ticket office, or one for information, nobody else is at: one is served so many seconds, those with them wait beside.</summary>
        private IEnumerable<int> Counter(Person p, int flow, CrowdVisit[] desks, int least, int most)
        {
            int first = p.Shared.Next(desks.Length), ms = p.Shared.Between(least, most) * 1000;
            for (int i = 0; i < desks.Length; i++)
            {
                var spots = desks[(first + i) % desks.Length].Spots;
                if (_taken[spots[0].Id] && _on[spots[0].Id]?.PartyId != p.PartyId) continue;
                if (Array.Find(spots, s => !_taken[s.Id]) is not { } at || _p.Aside(flow, p.Here, at) is not { } way) continue;
                Take(at, p);
                Go(p, way, at);
                Stay(p, at == spots[0] ? CrowdAct.Busy : CrowdAct.Stand, at.Yaw, ms);
                yield return p.T;
                _taken[at.Id] = false;
                yield break;
            }
        }

        private CrowdVisit? Choose(Person p, CrowdVisit[] all, int flow, int round)
        {
            if (all.Length == 0) return null;
            // three thrown, the nearest of them taken: most go where they pass anyway
            CrowdVisit? best = null;
            int least = int.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                var v = all[p.Shared.Next(all.Length)];
                int t = Time(p, flow, p.Here, v.Spots[0]);
                if (t < least) (least, best) = (t, v);
            }
            return least < 6 * Minute ? best : null;
        }

        private IEnumerable<int> Visit(Person p, int flow, CrowdVisit v, int before = Never)
        {
            if (Free(v.Spots, p.Dice.Next(v.Spots.Length), p) is not { } s || _p.Aside(flow, p.Here, s) is not { } way) yield break;
            int ms = v.Kind switch
            {
                ZoneKind.Toilets => p.Dice.Between(100, 240), ZoneKind.Food => p.Dice.Between(150, 420), ZoneKind.Lounge or ZoneKind.Observation or ZoneKind.KidsArea => p.Dice.Between(500, 1100),
                ZoneKind.Prayer => p.Dice.Between(240, 420), _ => p.Dice.Between(80, 330),
            } * 1000;
            if (before != Never)
            {
                ms = Math.Min(ms, before - _now - Time(p, flow, p.Here, s));
                if (ms < 40000) yield break;
            }
            Take(s, p);
            Go(p, way, s);
            if (s.Hides) Stay(p, CrowdAct.Hidden, s.Yaw, ms);
            else
                for (int left = ms, turn = 0; left > 0; turn++)
                {
                    // looks along the shelf
                    int part = Math.Min(left, 9000 + p.Dice.Next(14000));
                    if (left - part < 3000) part = left;
                    Stay(p, turn % 3 == 1 ? CrowdAct.Busy : CrowdAct.Stand, s.Yaw + (p.Dice.Next(5) - 2) * 0.22f, part);
                    left -= part;
                }
            yield return p.T;
            _taken[s.Id] = false;
        }

        /// <summary>A free seat, beside nobody when there is one, that can be walked to.</summary>
        private CrowdSpot? Rest(Person p, CrowdSpot[] seats, int flow)
        {
            CrowdSpot? any = null;
            // how much is wrong with it: a double beside it, no seat, somebody beside it
            int wrong = 8;
            int first = p.Shared.Next(Math.Max(1, Math.Min(seats.Length, 60)));
            for (int i = 0; i < seats.Length; i++)
            {
                int k = (first + i) % seats.Length;
                var s = seats[k];
                if (_taken[s.Id]) continue;
                bool room = (k == 0 || !_taken[seats[k - 1].Id]) && (k + 1 >= seats.Length || !_taken[seats[k + 1].Id]);
                int bad = (s.Seat == null ? 2 : 0) + (room ? 0 : 1);
                if (bad >= wrong) continue;
                if (Alike(s, p)) bad += 4;
                if (bad >= wrong || _p.Way(flow, p.Here, s) == null) continue;
                (any, wrong) = (s, bad);
                if (bad == 0 || bad == 1 && i > 40) return s;
            }
            return any;
        }

        private static void Sit(Person p, CrowdSpot s, int until)
        {
            if (s.Seat is { } seat)
            {
                Key(p, p.T, CrowdAct.Stand, s.Yaw);
                var k = p.Keys[^1];
                (k.X, k.Z, k.T, k.Act) = (seat.X, seat.Y, k.T + 900, CrowdAct.Sit);
                p.Keys.Add(k);
                Stay(p, CrowdAct.Sit, s.Yaw, Math.Max(1000, until - p.T));
            }
            else Stay(p, CrowdAct.Stand, s.Yaw, Math.Max(1000, until - p.T));
        }

        private static void Rise(Person p, CrowdSpot s)
        {
            if (s.Seat == null) return;
            Key(p, p.T, CrowdAct.Stand, s.Yaw);
            var k = p.Keys[^1];
            (k.X, k.Z, k.T) = (s.At.X, s.At.Y, k.T + 800);
            p.Keys.Add(k);
        }

        private IEnumerable<int> Lane(Person p)
        {
            var s = p.Got!;
            var bag = p.Carry;
            Step(p, s.Way[0]);
            Step(p, s.Way[1]);
            int put = p.T + 5000;
            Stay(p, CrowdAct.Busy, s.Way[1].Yaw, 5000);
            p.Carry = CrowdCarry.None;
            Stay(p, CrowdAct.Busy, s.Way[1].Yaw, p.Dice.Between(4000, 8000));
            Step(p, s.Way[2], 0.8f);
            Stay(p, CrowdAct.Stand, s.Way[2].Yaw, 1200);
            Step(p, s.Way[3], 0.7f);
            yield return p.T;
            Release(p);
            Step(p, s.Way[4]);
            int take = Math.Max(p.T + p.Dice.Between(3500, 7000), put + 14000);
            Stay(p, CrowdAct.Busy, s.Way[4].Yaw, take - p.T);
            Tray(p, s, put, take, bag == CrowdCarry.Cabin);
            p.Carry = bag;
            Step(p, s.Way[5]);
            yield return p.T;
        }

        private IEnumerable<int> Border(Person p)
        {
            var s = p.Got!;
            Step(p, s.Way[0]);
            Step(p, s.Way[1]);
            Stay(p, s.Kind == ServerKind.EGate ? CrowdAct.Stand : CrowdAct.Busy, s.Way[1].Yaw, (s.Kind == ServerKind.EGate ? p.Dice.Between(7, 13) : p.Dice.Between(14, 32)) * 1000);
            yield return p.T;
            Step(p, s.Way[2]);
            yield return p.T;
            Release(p);
        }

        // ---- an arrival ---------------------------------------------------------------------------------------------------

        private IEnumerable<int> Arrives(Person p)
        {
            var f = p.Flight;
            var g = f.Cabin >= 0 ? null : _p.Gates[f.Gate];
            p.Carry = Carries(ref p.Dice, p.Bag);
            if (g == null) foreach (int t in Alight(p, _p.Cabins[f.Cabin])) yield return t;
            else
            {
                var door = _p.Plan.Doors[g.Gate.Door];
                Begin(p, g.Door with { At = door.At + door.Out * 0.45f });
                Step(p, g.Door);
                if (_p.Away)
                {
                    foreach (int t in OnTheWayOut(p, _p.Cabins[0].FlowId)) yield return t;
                    foreach (int t in Ride(p, _p.Cabins[0])) yield return t;
                    yield break;
                }
            }
            if (InBy(f))
            {
                foreach (int t in OnTheWayOut(p, _p.ToBorderIn)) yield return t;
                foreach (int t in Queue(p, _p.ToBorderIn, _p.BoothsIn)) yield return t;
                foreach (int t in Border(p)) yield return t;
            }
            var ways = _p.Exits.Where(e => _p.Way(e.Flow, p.Here, e.In) != null).ToArray();
            if (ways.Length == 0) ways = _p.Exits;
            var exit = ways[p.Shared.Next(ways.Length)];
            if (!InBy(f)) foreach (int t in OnTheWayOut(p, exit.Flow)) yield return t;
            if (p.Bag && _p.Belts.Length > 0 && f.Belt > 0 && _p.Belts.FirstOrDefault(b => b.Number == (f.Belt - 1) % _p.Belts.Length + 1) is { } belt && belt.Spots.Length > 0)
            {
                bool counts = p.T >= _from;
                if (counts) _claims++;
                bool cart = p.Shared.Chance(22);
                int first = p.Shared.Next(belt.Spots.Length);
                CrowdSpot? Place() => Free(belt.Spots, first, p) ?? Free(belt.Behind, 0, p);
                if (!_waits.TryGetValue(belt.Number, out var waits)) _waits[belt.Number] = waits = [];
                // (nobody goes past those who wait already)
                var place = waits.Count > 0 ? null : Place();
                bool inside = belt.Away.Any(s => !_taken[s.Id]);
                if (place == null && Free(inside ? belt.Away : belt.Before, 0, p) is { } away && _p.Way(inside ? belt.FlowId : belt.BeforeFlow, p.Here, away) is { } off)
                {
                    // every place there is taken: they wait further back, or before the hall, until one is free (#3490)
                    Take(away, p);
                    Go(p, off, away);
                    Stay(p, CrowdAct.Stand, away.Yaw);
                    waits.Add(p);
                    while (waits[0] != p || (place = Place()) == null) yield return Never;
                    waits.RemoveAt(0);
                    _taken[away.Id] = false;
                    Next(waits);
                }
                if (cart && _p.Trolleys.Where(t => _p.Plan.Zones[ZoneOf(t)].Kind == ZoneKind.Reclaim).ToArray() is { Length: > 0 } stands && Go(p, belt.FlowId, stands[p.Dice.Next(stands.Length)]))
                {
                    Stay(p, CrowdAct.Busy, p.Here.Yaw, 3500);
                    p.Carry = CrowdCarry.Cart;
                }
                if (place is { } at && _p.Way(belt.FlowId, p.Here, at) is { } to)
                {
                    Take(at, p);
                    Go(p, to, at);
                    // its bag goes round until it is taken
                    if (_leftOver.Add(f.Id)) LeftOver(f, belt);
                    int taken = Bag(p, belt, at, Comes(f, ref p.Dice), p.T + 1500);
                    Stay(p, CrowdAct.Stand, at.Yaw, taken - 900 - p.T);
                    yield return taken - 900;
                    var (on, _) = belt.Point(at.Along);
                    if (on.DistanceTo(at.At) > 1.35f)
                    {
                        // from a row behind up to the belt
                        var near = on + (at.At - on) * (1.0f / on.DistanceTo(at.At));
                        Move(p, near.X, p.Keys[^1].Y, near.Y, 1.1f);
                    }
                    if (p.T < taken) Stay(p, CrowdAct.Busy, at.Yaw, taken - p.T);
                    p.Carry = p.Carry == CrowdCarry.Cart ? CrowdCarry.LoadedCart : CrowdCarry.Case;
                    Stay(p, CrowdAct.Busy, at.Yaw, 1500);
                    yield return p.T;
                    _taken[at.Id] = false;
                    Next(waits);
                    Step(p, at);
                }
                else if (counts) _without++;
            }
            if (_meet.TryGetValue(p.PartyId, out var meets) && !meets.Off)
            {
                // out before anybody came for them: they do not wait
                if (!meets.Begun) meets.Off = true;
                else
                {
                    var place = meets.Place!;
                    var met = _p.Exits[place.Exit];
                    // the first place where neither they nor what they bring stand in anybody; without one they do not stop
                    var stops = p.Carry is CrowdCarry.Cart or CrowdCarry.LoadedCart ? place.Trolleys : place.Theirs;
                    var before = Array.Find(stops, s => Clear(new CrowdStand(s.At, s.Yaw, p.Carry)) && _p.Way(met.Flow, p.Here, s) != null);
                    bool there = before != null;
                    if (there)
                    {
                        _stands.Add((p, new CrowdStand(before!.At, before.Yaw, p.Carry)));
                        Go(p, met.Flow, before);
                        Stay(p, CrowdAct.Stand, before.Yaw);
                        yield return p.T;
                    }
                    meets.There++;
                    Together(meets);
                    if (there)
                    {
                        if (!meets.Here || meets.There < meets.Size) { meets.Waits.Add(p); yield return Never; }
                        // a word, then after who came for them, one behind the other
                        Stay(p, CrowdAct.Stand, before!.Yaw, 3500 + ++meets.Went * 900);
                        yield return p.T;
                        Leaves(p);
                        exit = met;
                        Go(p, exit.Flow, exit.In);
                        Step(p, exit.Out);
                        p.Done = true;
                        p.Until = p.T;
                        yield break;
                    }
                }
            }
            // some have waited for it since they were on board; no trolley goes into a shop
            else if (_p.WayVisits.Length + _p.AsksIn.Length > 0 && p.Carry is not (CrowdCarry.Cart or CrowdCarry.LoadedCart) && p.Shared.Next(100) is < 23 and var wants)
            {
                if (wants >= 18 && _p.AsksIn.Length > 0) foreach (int t in Counter(p, exit.Flow, _p.AsksIn, 25, 70)) yield return t;
                ZoneKind? kind = wants < 9 ? ZoneKind.Toilets : wants < 14 ? ZoneKind.Food : wants < 18 ? ZoneKind.Shop : null;
                var some = _p.WayVisits.Where(v => v.Kind == kind && _p.Way(exit.Flow, p.Here, v.Spots[0]) != null).ToArray();
                if (some.Length > 0) foreach (int t in Visit(p, exit.Flow, some[p.Shared.Next(some.Length)])) yield return t;
            }
            if (_p.Rentals.Length > 0 && p.Shared.Chance(8) && _p.Rentals[p.Shared.Next(_p.Rentals.Length)] is var rent)
                foreach (int t in Visit(p, exit.Flow, rent)) yield return t;
            // half of the trolleys are left inside, the others go along to the car
            if (p.Carry == CrowdCarry.LoadedCart && p.Dice.Chance(50) && Stand(p.Here, exit.In, exit.Flow) is { } stand)
                foreach (int t in Leave(p, exit.Flow, stand)) yield return t;
            Go(p, exit.Flow, exit.In);
            Step(p, exit.Out);
            p.Done = true;
            p.Until = p.T;
        }

        /// <summary>One in eleven stops at one of the rooms along the way of who lands, any they can go to and leave from as they would have.</summary>
        private IEnumerable<int> OnTheWayOut(Person p, int flow)
        {
            if (_p.OutVisits.Length == 0 || !p.Dice.Chance(9)) yield break;
            var pass = _p.OutVisits.Where(v => _p.Aside(flow, p.Here, v.Spots[0]) != null).ToArray();
            if (pass.Length > 0) foreach (int t in Visit(p, flow, pass[p.Dice.Next(pass.Length)])) yield return t;
        }

        /// <summary>Who waits longest for a place at a belt looks for one, if they are there.</summary>
        private void Next(List<Person> waits)
        {
            if (waits.Count == 0 || !waits[0].Waiting) return;
            waits[0].Waiting = false;
            _due.Enqueue(waits[0], (Math.Max(_now, waits[0].T), waits[0].Seq));
        }

        /// <summary>When everybody is there those who wait for the others go on.</summary>
        private void Together(Meeting m)
        {
            if (!m.Here || m.There < m.Size) return;
            foreach (var q in m.Waits)
                if (q.Waiting) { q.Waiting = false; _due.Enqueue(q, (Math.Max(_now, q.T), q.Seq)); }
            m.Waits.Clear();
        }

        private IEnumerable<int> Meets(Person p, Meeting m)
        {
            if (m.Off) yield break;
            // near the front for who comes first, not all from the one side
            CrowdMeeting? place = null;
            int first = p.Dice.Next(Math.Min(4, _p.Meetings.Length));
            for (int i = 0; i < _p.Meetings.Length && place == null; i++)
                if (_p.Meetings[(first + i) % _p.Meetings.Length] is var o && !_taken[o.At.Id] && Clear(new CrowdStand(o.At.At, o.At.Yaw, CrowdCarry.None))) place = o;
            if (place == null) { m.Off = true; yield break; }
            var exit = _p.Exits[place.Exit];
            (m.Begun, m.Place) = (true, place);
            Take(place.At, p);
            _stands.Add((p, new CrowdStand(place.At.At, place.At.Yaw, CrowdCarry.None)));
            if (p.Dice.Chance(30))
                for (int i = 0, n = (int)(p.Id % Boards); i < Boards && p.Board < 0; i++, n = (n + 1) % Boards)
                    if ((_names & 1u << n) == 0) { p.Board = n; _names |= 1u << n; p.Carry = CrowdCarry.Board; }
            Begin(p, exit.Out);
            Step(p, exit.In);
            Go(p, exit.Flow, place.At);
            Stay(p, CrowdAct.Stand, place.At.Yaw);
            yield return p.T;
            m.Here = true;
            Together(m);
            if (m.There < m.Size) { m.Waits.Add(p); yield return Never; }
            Stay(p, CrowdAct.Stand, place.At.Yaw, 3500);
            yield return p.T;
            _taken[place.At.Id] = false;
            Leaves(p);
            Go(p, exit.Flow, exit.In);
            Step(p, exit.Out);
            p.Done = true;
            p.Until = p.T;
            if (p.Board < 0) yield break;
            // the name is free once it is out of the building
            yield return p.T;
            _names &= ~(1u << p.Board);
        }

        /// <summary>A free place at a trolley stand of the halls before security, the nearest to a place on its floor; null without a way there.</summary>
        private CrowdSpot? Stand(CrowdSpot from, CrowdSpot near, int flow) => _p.Trolleys.Where(s => s.Level == near.Level && !_taken[s.Id] && _p.Plan.Zones[ZoneOf(s)].Access == Access.Landside)
            .OrderBy(s => (int)(s.At.DistanceTo(near.At) * 4)).ThenBy(s => s.Id).FirstOrDefault(s => _p.Reaches(flow, s) && _p.Way(flow, from, s) != null);

        /// <summary>Puts a trolley back, and goes on with the case in the hand.</summary>
        private IEnumerable<int> Leave(Person p, int flow, CrowdSpot stand)
        {
            // (somebody else may have come to it since)
            if (!_taken[stand.Id]) Take(stand, p);
            Go(p, flow, stand);
            Stay(p, CrowdAct.Busy, stand.Yaw, 3500);
            yield return p.T;
            if (_on[stand.Id] == p) _taken[stand.Id] = false;
            p.Carry = CrowdCarry.Case;
        }

        private int ZoneOf(CrowdSpot s) => Math.Max(0, _p.Walk.ZoneIn(s.Level, s.At));

        // ---- luggage on its own -------------------------------------------------------------------------------------------

        private sealed class Track(ulong id)
        {
            private readonly List<CrowdKey> _k = [];
            public void Put(int t, Vector2 at, float y, float yaw)
            {
                if (_k.Count > 0 && t <= _k[^1].T) t = _k[^1].T + 1;
                _k.Add(new CrowdKey { T = t, X = at.X, Y = y, Z = at.Y, Yaw = yaw, Act = CrowdAct.Stand });
            }
            public int T => _k[^1].T;
            public CrowdTrack Done => new() { Id = id, Keys = [.. _k] };
        }

        private void Add(CrowdPropKind kind, Track t, bool small = false, int belt = 0) { if (t.T > _from) _props.Add(new CrowdProp(kind, t.Done) { Small = small, Belt = belt }); }

        /// <summary>A checked bag: on the scale, back over the belt behind it and away along the row.</summary>
        private void OnScale(Person p, CrowdServer s, int from, int to)
        {
            var a = s.Anchor;
            var f = a.Frame;
            bool alone = s.Kind == ServerKind.BagDrop;
            float x = alone ? 0 : 0.49f, z = a.D / 2, y = _p.Plan.Levels[a.Level].Y, yaw = a.Yaw + MathF.PI / 2;
            Vector2 P(float px, float pz) => f.Out(new Vector2(px, pz));
            var t = new Track(p.Id);
            t.Put(from, P(x, z - 0.45f), y + (alone ? 0.33f : 0.265f), yaw);
            t.Put(Math.Max(from + 4000, to), P(x, z - 0.45f), y + (alone ? 0.33f : 0.265f), yaw);
            t.Put(t.T + 2200, P(x, z - 1.15f), y + 0.345f, yaw);
            float back = a.D - 1.5f;
            t.Put(t.T + (int)(back / 0.45f * 1000), P(x, -z + 0.8f), y + 0.345f, yaw);
            t.Put(t.T + 1100, P(x, -z + 0.36f), y + 0.447f, yaw);
            // along the row to its end, where the belt goes through the wall
            var end = a.At;
            foreach (var d in _p.Desks) if (d.Anchor.Zone == a.Zone && Math.Abs(f.In(d.Anchor.At).Y) < 0.5f && f.In(d.Anchor.At).X < f.In(end).X) end = d.Anchor.At;
            float way = f.In(end).X - a.W / 2 + 0.3f;
            t.Put(t.T + (int)((x - way) / 0.55f * 1000), P(way, -z + 0.36f), y + 0.447f, yaw);
            Add(CrowdPropKind.Case, t);
        }

        private void Tray(Person p, CrowdServer s, int from, int to, bool bag)
        {
            var a = s.Anchor;
            float x = -a.W / 2 + 0.85f, z0 = -a.D / 2 + 1.1f, z1 = a.D / 2 - 1.1f, y = _p.Plan.Levels[a.Level].Y + 0.815f;
            foreach (int k in bag ? new[] { 0, 1 } : [0])
            {
                var t = new Track(p.Id + (ulong)k);
                float off = k * 0.62f;
                t.Put(from - 2500 + k * 2000, a.Frame.Out(new Vector2(x, z0 - off * 0.5f)), y, a.Yaw);
                t.Put(from + 3500 + k * 1200, a.Frame.Out(new Vector2(x, z0 - off * 0.5f)), y, a.Yaw);
                t.Put(from + 12500 + k * 1200, a.Frame.Out(new Vector2(x, z1 - off)), y, a.Yaw);
                t.Put(to - (k == 1 ? 900 : 0), a.Frame.Out(new Vector2(x, z1 - off)), y, a.Yaw);
                Add(k == 0 ? CrowdPropKind.Tray : CrowdPropKind.Case, t, small: k == 1);
            }
        }

        /// <summary>When a bag of a flight's comes: with one of its carts, which are emptied one after the other, the last by its last bag.</summary>
        private static int Comes(CrowdFlight f, ref CrowdDice dice)
        {
            int all = Math.Max(1, f.LastBag - f.FirstBag), cart = Math.Min(CrowdBelt.CartMs, all), carts = Math.Clamp(1 + f.Seats / 55, 2, 5);
            return f.FirstBag + (int)((long)(all - cart) * dice.Next(carts) / (carts - 1)) + dice.Next(cart);
        }

        /// <summary>A bag round the belt: out of the hood at about <paramref name="comes"/>, taken when it passes who waits for it. When that is.</summary>
        private int Bag(Person p, CrowdBelt belt, CrowdSpot at, int comes, int ready)
        {
            float along = belt.Mouth.Along, round = belt.Round, to = at.Along - along;
            while (to < 0) to += round;
            // (some see it only as it goes by)
            bool misses = p.Dice.Chance(CrowdBelt.Missed);
            float Way(int start)
            {
                float way = to;
                while (Reached(start, way) < ready) way += round;
                return misses ? way + round : way;
            }
            int from = Lay(belt, comes, p.Flight.FirstBag, p.Flight.LastBag, start => Reached(start, Way(start)));
            return Math.Max(GoRound(p.Id, belt, from, Way(from), false), ready);
        }

        /// <summary>Bags nobody has come for yet: they go round a while after the last, and in again under the hood.</summary>
        private void LeftOver(CrowdFlight f, CrowdBelt belt)
        {
            var dice = new CrowdDice(CrowdDice.Seed(f.Id, 77001));
            int n = f.Seats < 60 ? dice.Next(2) : 1 + dice.Next(3);
            for (int i = 0; i < n; i++)
            {
                ulong id = dice.Roll();
                int until = f.LastBag + dice.Between(4, 11) * Minute;
                float Way(int start) => belt.Round * Math.Max(1, (int)((until - start) / 1000f * CrowdBelt.Speed / belt.Round));
                int from = Lay(belt, Comes(f, ref dice), f.FirstBag, f.LastBag, start => Reached(start, Way(start)));
                GoRound(id, belt, from, Way(from), true);
            }
        }

        private static int Reached(int start, float way) => start + (int)(way / CrowdBelt.Speed * 1000);

        /// <summary>
        /// The moment a bag comes down on the belt: about when it is wanted, where none lies while it is there. The belt's places go by the hood
        /// one after the other, each the same slats all day.
        /// </summary>
        /// <param name="leaves">When it is off the belt again if it comes down then.</param>
        private int Lay(CrowdBelt belt, int comes, int first, int last, Func<int, int> leaves)
        {
            int places = Math.Max(1, (int)(belt.Round / CrowdBelt.Pitch));
            if (!_slats.TryGetValue(belt.Number, out var slats)) _slats[belt.Number] = slats = [.. Enumerable.Range(0, places).Select(_ => new List<(int, int)>())];
            // a place every so many ms; the n-th since the day began is place n mod all of them
            double every = belt.Round / places / CrowdBelt.Speed * 1000;
            long want = (long)Math.Ceiling((comes + CrowdBelt.DownMs) / every), lo = (long)Math.Ceiling((first + CrowdBelt.DownMs) / every), hi = Math.Max(lo, (long)Math.Floor((last + CrowdBelt.DownMs) / every));
            want = Math.Clamp(want, lo, hi);
            for (int k = 0; k <= 2 * (hi - lo); k++)
            {
                // the next ones first, by turns with those before
                long n = want + (k % 2 == 1 ? (k + 1) / 2 : -k / 2);
                if (n < lo || n > hi) continue;
                int at = (int)Math.Round(n * every), off = leaves(at);
                var here = slats[(int)((n % places + places) % places)];
                if (here.Exists(h => at < h.To + 500 && off + 500 > h.From)) continue;
                here.Add((at, off));
                return at;
            }
            // (a belt with no place left: on top of another)
            return (int)Math.Round(want * every);
        }

        /// <summary>Its track: out of the hood, down on the belt at <paramref name="start"/>, so many metres round, and back under the hood or in a hand.</summary>
        private int GoRound(ulong id, CrowdBelt belt, int start, float way, bool under)
        {
            float y = _p.Plan.Levels[belt.Anchor.Level].Y;
            var (hatch, along) = belt.Mouth;
            var t = new Track(id);
            t.Put(start - CrowdBelt.DownMs, hatch, y + 0.76f, belt.Point(along).Yaw);
            t.Put(start, belt.Point(along).At, y + CrowdBelt.High, belt.Point(along).Yaw);
            for (float m = belt.Next(along); m < way; m += belt.Next(along + m)) t.Put(Reached(start, m), belt.Point(along + m).At, y + CrowdBelt.High, belt.Point(along + m).Yaw);
            t.Put(Reached(start, way), belt.Point(along + way).At, y + CrowdBelt.High, belt.Point(along + way).Yaw);
            if (under) t.Put(t.T + CrowdBelt.DownMs, hatch, y + 0.76f, belt.Point(along).Yaw);
            Add(CrowdPropKind.Case, t, belt: belt.Number);
            return t.T;
        }

        // ---- who works here -----------------------------------------------------------------------------------------------

        private void Staff(List<CrowdPerson> people)
        {
            if (_flights.Length == 0) return;
            foreach (var s in _p.Servers)
            {
                var a = s.Anchor;
                var hours = Merged(_open[s.Id]);
                float z = a.D / 2;
                foreach (var (from, to) in hours)
                    switch (s.Kind)
                    {
                        case ServerKind.Desk: Post(s.Kind, a, -0.5f, z - 1.25f, 0, CrowdAct.ClerkSits, from, to); break;
                        case ServerKind.Lane:
                            // one watches the arch from behind it, one the trays before the tunnel
                            Post(s.Kind, a, TerminalFootprint.ArchX(a) + 1.0f, 1.0f, -MathF.PI * 0.75f, CrowdAct.ClerkStands, from, to);
                            if (a.D > 7) Post(s.Kind, a, -a.W / 2 + 1.84f, -1.9f, -MathF.PI / 2, CrowdAct.ClerkStands, from, to, 1);
                            break;
                        case ServerKind.Booth: Post(s.Kind, a, a.W / 2 - 2 * TerminalFootprint.ArchHalf - 0.62f, 0.1f, MathF.PI / 2, CrowdAct.ClerkStands, from, to); break;
                        case ServerKind.Reader:
                            // on the other side of the reader from those who pass
                            Post(s.Kind, a, a.Frame.In(s.Way[0].At).X > 0 ? -0.55f : 0.55f, 0.05f, a.Frame.In(s.Way[0].At).X > 0 ? 0.6f : -0.6f, CrowdAct.ClerkStands, from - 8 * Minute, to - 4 * Minute);
                            break;
                    }
            }
            foreach (var a in _p.Plan.Anchors.Where(a => _p.Mine(a.Zone)))
            {
                if (a.Kind is AnchorKind.TicketDesk or AnchorKind.RentalDesk) Post(null, a, 0, -a.D / 2 - 0.32f, 0, CrowdAct.ClerkStands, -WarmUp, _end);
                if (a.Kind == AnchorKind.InfoDesk) Post(null, a, 0, -0.1f, 0, CrowdAct.ClerkSits, -WarmUp, _end);
                if (a.Kind == AnchorKind.GateDesk)
                    foreach (var (from, to) in Merged([.. _flights.Where(f => !f.Arrives && f.Gate >= 0 && _p.Gates[f.Gate].Gate.Zone == a.Zone).Select(StaffHours.Gate).Distinct()]))
                        Post(ServerKind.Reader, a, -0.3f, -a.D / 2 - 0.3f, 0, CrowdAct.ClerkStands, from, to);
                if (a.Kind == AnchorKind.CustomsBench && StaffHours.HasOfficer(_p.Plan, a))
                    foreach (var (from, to) in Merged([.. _flights.Select(StaffHours.Customs).OfType<(int, int)>()]))
                        Post(ServerKind.Booth, a, 0, -a.D / 2 - 0.35f, 0, CrowdAct.ClerkStands, from, to);
            }

            foreach (var k in _p.Keepers) At(null, k.Level, k.At, k.Yaw, CrowdAct.ClerkStands, -WarmUp, _end, 7);

            void Post(ServerKind? kind, TerminalAnchor a, float x, float z, float yaw, CrowdAct act, int from, int to, int more = 0) =>
                At(kind, a.Level, a.Frame.Out(new Vector2(x, z)), a.Yaw + yaw, act, from, to, more, a.At);

            void At(ServerKind? kind, int level, Vector2 at, float yaw, CrowdAct act, int from, int to, int more, Vector2? of = null)
            {
                (from, to) = (Math.Max(from, _from), Math.Min(to, _end));
                if (to <= _from || from >= _end || to <= from) return;
                float y = _p.Plan.Levels[level].Y;
                var post = of ?? at;
                CrowdKey K(int t) => new() { T = t, X = at.X, Y = y, Z = at.Y, Yaw = yaw, Act = act };
                // another one each shift of the day would do; the post alone says who, so nobody changes at a chunk's edge
                ulong id = CrowdDice.Seed(_p.Plan.Key, (int)(post.X * 8) * 5003 + (int)(post.Y * 8) * 11 + level * 3 + more);
                people.Add(new CrowdPerson(CrowdRole.Staff, new CrowdTrack { Id = id, Keys = [K(from), K(to)] }, "") { Post = kind });
            }
        }

        private static List<(int From, int To)> Merged(List<(int From, int To)> l)
        {
            var o = new List<(int From, int To)>();
            foreach (var (a, b) in l.OrderBy(x => x.From).ThenBy(x => x.To))
                if (o.Count > 0 && a <= o[^1].To + 12 * Minute) o[^1] = (o[^1].From, Math.Max(o[^1].To, b));
                else o.Add((a, b));
            return o;
        }
    }
}

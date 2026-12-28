using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>A place at a terminal's wall a bus stops before: <paramref name="Facing"/> out of the wall, degrees from north.</summary>
public readonly record struct BusWall(SitePoint At, double Facing);

/// <summary>
/// Where along the terminals' walls a bus stands and gets to and away from (#3082), known before any building is planned: the plans put
/// their doors to the buses there, and a building without such a wall leaves the remote stands to those that have one. From the airport's
/// network alone, so every peer has the same. Searched once for a network's content in this process (every system that loads the airports has its
/// own copy of them, #3107): up to seconds, for a worker.
/// </summary>
public static class BusWalls
{
    /// <summary>Between two places tried along a wall, m.</summary>
    private const double Apart = 8;
    /// <summary>So many places with room for a bus and no way there, and the rest of the building is not looked at: each costs a long search.</summary>
    private const int Missed = 40;
    private static readonly RampSize Bus = RampKit.Of(RampVehicle.Bus);
    private static readonly float Middle = (Bus.Front - Bus.Rear) / 2;
    /// <summary>What was found by the network's content, and which that is for a copy of it: a network does not change once somebody asks for its buses.</summary>
    private static readonly ConcurrentDictionary<string, Lazy<Found>> Known = new(StringComparer.Ordinal);
    private static readonly ConditionalWeakTable<AirportSite, Lazy<Found>> Copies = new();

    /// <summary>By the terminal's id; without those no bus gets to. Empty where no stand needs a bus.</summary>
    public static IReadOnlyDictionary<string, List<BusWall>> Of(AirportSite site) => Got(site).Walls;

    /// <summary>Makes the same ground between an apron's mapped edge and the walls drivable that they were found with.</summary>
    internal static void Open(ServiceRoads roads)
    {
        if (Got(roads.Site).Opened is { Count: > 0 } opened) roads.Join(opened, Half);
    }
    /// <summary>To either side of a wall's place, m.</summary>
    private const float Half = 9;

    /// <summary>The stands that need a bus and lie where none gets to from any building's wall: beyond a runway. None where no wall is known at all.</summary>
    public static IReadOnlySet<string> Cut(AirportSite site) => Got(site).Cut;

    private sealed record Found(Dictionary<string, List<BusWall>> Walls, List<RampPose> Opened, HashSet<string> Cut);
    private static Found Got(AirportSite site) => Copies.GetValue(site, static s => Known.GetOrAdd(Content(s), _ => new(() => Find(s)))).Value;
    private static string Content(AirportSite site) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(site.ToJson())));
    /// <summary>Whether somebody asked for a network of this content before.</summary>
    internal static bool Asked(AirportSite site) => Known.ContainsKey(Content(site));

    /// <summary>A building's places in the order they are tried, and how far that is.</summary>
    private sealed class Side(string id, List<BusWall> tried, int want)
    {
        public readonly string Id = id;
        public readonly List<BusWall> Tried = tried, Found = [];
        public readonly int Want = want;
        /// <summary>By place: whether a bus gets there and away, null where there is no room for one or another is right beside; none yet: not known.</summary>
        public readonly Dictionary<int, bool?> Said = new();
        public int Given, Missed, Working;
        private int _next;

        public bool Open => Found.Count < Want && Missed < BusWalls.Missed && Given < Tried.Count;
        public bool Beside(BusWall w) => Found.Exists(f => f.At.DistanceTo(w.At) < Apart / 2);

        /// <summary>Takes what is known in the order of the places, whoever was done first: the same is found with any number of workers.</summary>
        public void Take()
        {
            for (; _next < Tried.Count && Found.Count < Want && Missed < BusWalls.Missed && Said.TryGetValue(_next, out bool? good); _next++)
            {
                if (good == null || Beside(Tried[_next])) continue;
                if (good.Value) Found.Add(Tried[_next]); else Missed++;
            }
        }
    }

    private static Found Find(AirportSite site)
    {
        var all = new Dictionary<string, List<BusWall>>(StringComparer.Ordinal);
        var opened = new List<RampPose>();
        var remote = ApronBuses.Remote(site);
        if (remote.Count == 0) return new(all, opened, []);
        var roads = new ServiceRoads(site);
        // of the buildings with a gate for the buses, where any is mapped; the mapped gates first, and what is near them
        var gates = site.Gates.Where(g => g.Stand == null && g.Terminal != null).OrderBy(g => g.Id, StringComparer.Ordinal).ToLookup(g => g.Terminal!, StringComparer.Ordinal);
        var open = new List<(string Id, List<BusWall> Tried, int Want)>();
        foreach (var t in ApronBuses.Terminals(site).Where(t => gates.Count == 0 || gates.Contains(t.Id)))
        {
            var its = gates[t.Id].ToList();
            open.Add((t.Id, [.. its.Select(g => new BusWall(g.At, g.Facing)), .. Along(t.Outline.Outer)
                .OrderBy(w => its.Count == 0 ? 0 : (int)its.Min(g => g.At.DistanceTo(w.At))).ThenBy(w => w.At.X).ThenBy(w => w.At.Y)],
                its.Count > 0 ? Math.Min(its.Count, Terminal.TerminalPlace.BusDoorsMost) : Terminal.TerminalPlace.BusDoorsMost));
        }
        Look();
        // the apron's edge is mapped short of many a wall: a bus drives up over what lies between
        open = [.. open.Select(o => (o.Id, o.Tried.Where(w => ApronBuses.Short(roads, w.At, w.Facing)).ToList(), o.Want)).Where(o => o.Item2.Count > 0)];
        if (open.Count > 0)
        {
            opened.AddRange(open.SelectMany(o => o.Tried).Select(w => ServiceRoads.Pose(w.At, w.Facing)));
            roads.Join(opened, Half);
            Look();
        }
        var before = all.Values.Select(w => ServiceRoads.Pose(w[0].At, w[0].Facing).Move(5).At).ToList();
        return new(all, opened, before.Count == 0 ? [] : [.. remote.Where(s => !before.Exists(p => ApronBuses.Hubs(s).Any(h => roads.Line(p, h.At) != null))).Select(s => s.Id)]);

        // the workers take one place after another, of the building the fewest are at: one long wall would keep one worker for most of the time
        void Look()
        {
            var sides = open.ConvertAll(o => new Side(o.Id, o.Tried, o.Want));
            var reach = new BusReach(roads, remote);
            var gate = new object();
            int workers = Math.Clamp(System.Environment.ProcessorCount / 3, 1, 6);
            Parallel.For(0, workers, new ParallelOptions { MaxDegreeOfParallelism = workers }, _ =>
            {
                BusReach? own = null;
                (Side Side, int Place, List<RampPose> Poses)? job = null;
                bool good = false;
                while (true)
                {
                    lock (gate)
                    {
                        if (job is { } done)
                        {
                            done.Side.Said[done.Place] = good;
                            done.Side.Working--;
                            done.Side.Take();
                        }
                        job = Next();
                    }
                    if (job is not { } now) return;
                    own ??= new BusReach(roads.Copy(), reach);
                    good = now.Poses.Exists(own.Serves);
                }
            });
            foreach (var s in sides) if (s.Found.Count > 0) all[s.Id] = s.Found;
            open.RemoveAll(o => all.ContainsKey(o.Id));

            (Side, int, List<RampPose>)? Next()
            {
                while (sides.Where(s => s.Open).MinBy(s => s.Working) is { } s)
                {
                    int i = s.Given++;
                    if (!s.Beside(s.Tried[i]) && Places(roads, s.Tried[i]).ToList() is { Count: > 0 } poses)
                    {
                        s.Working++;
                        return (s, i, poses);
                    }
                    s.Said[i] = null;
                    s.Take();
                }
                return null;
            }
        }

        // before the wall as near as there is room, one way and the other
        static IEnumerable<RampPose> Places(ServiceRoads roads, BusWall w)
        {
            foreach (float off in new[] { 3.2f, 4.5f, 6f, 8f })
            {
                bool any = false;
                foreach (int way in new[] { 1, -1 })
                {
                    var p = ServiceRoads.Pose(w.At, w.Facing).Move(off);
                    p = new RampPose(p.At, RampPose.Wrap(p.Heading + way * MathF.PI / 2)).Move(-Middle);
                    if (!ApronBuses.Stands(roads, p)) continue;
                    any = true;
                    yield return p;
                }
                if (any) yield break;
            }
        }
    }

    private static IEnumerable<BusWall> Along(IReadOnlyList<SitePoint> ring)
    {
        for (int i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            double length = a.DistanceTo(b);
            if (length < 4) continue;
            int n = Math.Max(1, (int)(length / Apart));
            for (int k = 0; k < n; k++) yield return new(a + (b - a) * ((k + 0.5) / n), SiteGeometry.OutwardHeading(ring, i));
        }
    }
}

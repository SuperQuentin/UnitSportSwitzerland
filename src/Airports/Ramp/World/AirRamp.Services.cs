using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Traffic;
using UnitSport.Audio;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Ui.Bubbles;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// The fire engines, the follow-me cars and the airside guard of an airport in the world (#3006). Their own drives go by the clock; what calls them out comes
/// from the server (<see cref="AirCalls"/>), a few bytes a call. Every peer plans the drives from it by itself, on a worker, one after the other.
/// See <c>docs/notes/world/airport-services.md</c>.
/// </summary>
public partial class AirRamp
{
    /// <summary>The siren is heard so far, a word on the field said to those so near, m.</summary>
    private const float SirenM = 900, WordM = 45;

    private sealed class Airside
    {
        public required bool Wail;
        public Task<Start>? Making;
        public Start? Made;
        public ServiceView? View;
        /// <summary>Of each vehicle its number among the plain ones, which of those it is one of now, its last move, and what is solid of it.</summary>
        public (int Far, RampFleet? In, int Moves)[] Plain = [];
        public AnimatableBody3D?[] Solid = [];

        /// <summary>All that is planned and not over yet.</summary>
        public readonly List<ServiceRun> Runs = [];
        public long Day = long.MinValue;
        public Task<Action>? Work;
        /// <summary>What is still to be planned: each is asked here what goes on, does its work on a worker, and gives back what to do about it here.</summary>
        public readonly Queue<Func<Func<Action>>> ToDo = new();
        public required RampPool Pool;
        public int Version = -1;
        /// <summary>The calls answered so far, and whether each was over by then.</summary>
        public readonly Dictionary<int, bool> Answered = [];
        public readonly Dictionary<ushort, TaxiCall> Ways = [];
        public readonly List<Leading> Led = [];
        public readonly List<Speech> Said = [];
        /// <summary>The runways lent that are planned already (#3006); the crackers heard so far of the round that is on.</summary>
        public readonly HashSet<(int, double)> Lent = [];
        public (ServiceRun? Of, int Heard) Crackers;
        public AudioStreamPlayer3D? Cracker;
        public MeshInstance3D? Puff;
        public readonly AudioStreamPlayer3D?[] Sirens = new AudioStreamPlayer3D?[2];
        public bool Settled => Made is { Fire: null } || View != null && Work == null && ToDo.Count == 0 && View.Count == View.Planned;
    }

    /// <summary>What an airport's services are, planned once.</summary>
    private sealed record Start(FireService Fire, AirfieldPatrol Patrol, Ploughs Ploughs, long Day, List<ServiceRun> Runs);

    /// <summary>An aircraft on its way to its stand, and who is there for it.</summary>
    private sealed class Leading
    {
        public required TaxiCall Way;
        public required string Name;
        public EscortDrive? Car;
        public int Number;
        /// <summary>Where it is saluted, along its way, m.</summary>
        public float Spot;
        public TaxiTrack? Track;
        public bool Passed;
        public double Last = double.NaN;
    }

    private sealed class Speech
    {
        public required int Call;
        public required Vector2 At;
        public required int Car;
        public required List<(double At, string Text)> Lines;
        public int Next;
    }

    /// <summary>When the day begins at an airport, on the clock: by the sun there, near enough.</summary>
    private static (long Day, double Midnight) DayAt(double lon, double now)
    {
        double ahead = lon * 240;
        long day = (long)Math.Floor((now + ahead) / 86400);
        return (day, day * 86400.0 - ahead);
    }

    private void Services(Place p, double now, double delta, bool look, bool hurdles)
    {
        if (p.Pool is not { } pool || p.Bridges is not { } bridges) return;
        if (p.Airside is not { } a) p.Airside = a = new Airside { Wail = ServiceSounds.Wails(p.Site.Code), Pool = pool };
        // the rows are others since another day: laid out anew once nobody is out
        if (a.Pool != pool)
        {
            if (a.Pool.Same(pool)) a.Pool = pool;
            else if (a.Settled && !a.Runs.Exists(r => now > r.Begins - 5 && now < r.Ends + 5))
            {
                foreach (var b in a.Plain) b.In?.Hide(b.Far);
                foreach (var b in a.Solid) b?.QueueFree();
                a.View?.QueueFree();
                p.Airside = null;
                return;
            }
        }
        if (a.Made == null)
        {
            if (a.Making == null)
            {
                var (site, wail, lon) = (p.Site, a.Wail, p.Field.Wire.Lon);
                var rows = pool.Places.Select(v => v.Box).ToList();
                var kept = p.BusKept;
                a.Making = Aside(() =>
                {
                    var from = System.Diagnostics.Stopwatch.StartNew();
                    ServiceSounds.Warm(wail);
                    var roads = new ServiceRoads(site);
                    roads.Block(rows);
                    var fire = new FireService(roads, AirfieldPlan.Of(site));
                    // off the stands, for their own vehicles come and go there, off the buses' ways and out of the engines'
                    var taken = site.Stands.Select(s => new RampBox(ServiceRoads.Pose(s.At, s.Heading), 75, 30, 60)).Concat(kept).ToList();
                    for (int i = 0; i < fire.Bays.Count; i++) taken.Add(new RampBox(fire.Bays[i], 10, 32, 14));
                    var near = fire.Bays.Count > 0 ? fire.Bays[0] : ServiceRoads.Pose(site.Stands[0].At, site.Stands[0].Heading);
                    var patrol = new AirfieldPatrol(roads, near, taken);
                    var car = RampKit.Of(RampVehicle.FollowMe);
                    var ploughs = new Ploughs(roads, near, [.. taken, .. patrol.Posts.Select(q => new RampBox(q, car.Rear + 2, car.Front + 14, car.Width + 2))]);
                    var (day, midnight) = DayAt(lon, now);
                    var runs = fire.Day(day, midnight);
                    GD.Print(FormattableString.Invariant($"[airramp] {site.Code}: {fire.Bays.Count} fire engines, {patrol.Posts.Count} cars, {ploughs.Park.Count} ploughs, drives today at {string.Join(" ", runs.Select(r => AirTraffic.At(r.Begins).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)))} UTC, in {from.Elapsed.TotalSeconds:0.0} s"));
                    return new Start(fire, patrol, ploughs, day, runs);
                });
                return;
            }
            if (!a.Making.IsCompleted) return;
            if (!a.Making.IsCompletedSuccessfully)
            {
                if (!look) return;
                GD.PushError($"[airramp] {p.Site.Code}, the services: {a.Making.Exception?.GetBaseException()}");
                a.Made = new Start(null!, null!, null!, 0, []);
                return;
            }
            a.Made = a.Making.Result;
            a.Making = null;
            a.Day = a.Made.Day;
            a.Runs.AddRange(a.Made.Runs);
            var parked = Enumerable.Range(0, a.Made.Fire.Bays.Count).Select(i => (RampVehicle.FireEngine, i, a.Made.Fire.Home(i)))
                .Concat(a.Made.Patrol.Posts.Select((q, i) => (i == a.Made.Patrol.Posts.Count - 1 && i > 0 ? RampVehicle.BirdCar : RampVehicle.FollowMe, i == a.Made.Patrol.Posts.Count - 1 && i > 0 ? 0 : i, q)))
                .Concat(a.Made.Ploughs.Park.Select((q, i) => (RampVehicle.Plough, i, q)));
            a.View = ServiceView.Begin(parked);
            (a.View.WholeM, a.View.OutWholeM, a.View.Ground) = (Headless ? (0, 0) : (PartsM + 20, PartsOut + 25), Headless ? (0, 0) : (260, 300), p.High);
            a.View.Name = "Airside";
            (a.Plain, a.Solid) = (new (int, RampFleet?, int)[a.View.Planned], new AnimatableBody3D?[a.View.Planned]);
            Array.Fill(a.Plain, (-1, null, -1));
            p.Root.AddChild(a.View);
            return;
        }
        if (a.View is not { } view) return;
        // one model a frame; what they do only once all are there
        if (view.Count < view.Planned)
        {
            if (!_made) { view.Make(); _made = true; }
            if (view.Count == view.Planned) GiveAll(a);
        }
        else Plan(p, a, now, look);
        if (hurdles) view.Look(p.Mine);
        Lead(p, a, now, delta);
        var eye = p.Back * _at[0];
        view.Show(now, eye);
        for (int i = 0; i < view.Count && !Headless; i++)
        {
            var (plain, moves) = view.Drawn(i);
            ref var b = ref a.Plain[i];
            if (moves == b.Moves && plain == (b.In != null)) continue;
            var (kind, at, _) = view[i];
            if (b.Far < 0) b.Far = Math.Max(p.Near!.Add(kind), p.Fleet!.Add(kind));
            var to = !plain ? null : at.Origin.DistanceTo(eye) < ShadowsM ? p.Near : p.Fleet;
            if (b.In != to) b.In?.Hide(b.Far);
            (b.In = to)?.Put(b.Far, at);
            b.Moves = moves;
        }
        Speak(p, a, now);
        if (look) { Sound(a, now); Scare(p, a, now); }
    }

    private static void GiveAll(Airside a)
    {
        foreach (var kind in new[] { RampVehicle.FireEngine, RampVehicle.FollowMe, RampVehicle.BirdCar, RampVehicle.Plough })
            for (int i = 0; i < a.View!.Planned; i++)
                if (a.Runs.Exists(r => r.Vehicle == kind && r.Number == i)) a.View.Give(kind, i, a.Runs.Where(r => r.Vehicle == kind && r.Number == i));
    }

    /// <summary>Puts outings in the place of those of the same name.</summary>
    private static void Give(Airside a, string name, IReadOnlyList<ServiceRun> runs)
    {
        var who = a.Runs.Where(r => r.For == name).Concat(runs).Select(r => (r.Vehicle, r.Number)).Distinct().ToList();
        a.Runs.RemoveAll(r => r.For == name);
        a.Runs.AddRange(runs);
        foreach (var (kind, number) in who) a.View!.Give(kind, number, a.Runs.Where(r => r.Vehicle == kind && r.Number == number));
    }

    // ---- what is to be done -----------------------------------------------------------------------------

    private void Plan(Place p, Airside a, double now, bool look)
    {
        if (a.Work is { IsCompleted: true } done)
        {
            a.Work = null;
            if (done.IsCompletedSuccessfully) done.Result();
            else if (done.Exception is { } e) GD.PushError($"[airramp] {p.Site.Code}, on a call: {e.GetBaseException()}");
        }
        if (look)
        {
            a.Runs.RemoveAll(r => now > r.Ends + 120);
            var (fire, patrol) = (a.Made!.Fire, a.Made.Patrol);
            var (day, midnight) = DayAt(p.Field.Wire.Lon, now);
            if (day != a.Day)
            {
                a.Day = day;
                a.ToDo.Enqueue(() => () =>
                {
                    var runs = fire.Day(day, midnight);
                    return () => { foreach (var g in runs.GroupBy(r => (r.Vehicle, r.Number))) { a.Runs.AddRange(g); a.View!.Give(g.Key.Vehicle, g.Key.Number, a.Runs.Where(r => r.Vehicle == g.Key.Vehicle && r.Number == g.Key.Number)); } };
                });
            }
            if (AirCalls.Instance?.Of(p.Site.Code) is { } desk && desk.Version != a.Version)
            {
                a.Version = desk.Version;
                foreach (var c in desk.Calls)
                {
                    if (a.Answered.TryGetValue(c.Id, out bool over) && over == !c.Open) continue;
                    bool known = a.Answered.ContainsKey(c.Id);
                    a.Answered[c.Id] = !c.Open;
                    // over long before this peer heard of it
                    if (known || c.Open || now - c.Over < 400) a.ToDo.Enqueue(() => { var runs = a.Runs.ToList(); return () => Called(a, runs, fire, patrol, c); });
                }
                foreach (var w in desk.Works)
                    if (now < w.Until && a.Lent.Add((w.Id, w.Said)))
                        a.ToDo.Enqueue(() => { var runs = a.Runs.ToList(); return () => Lent(a, runs, w); });
                foreach (var w in desk.Ways)
                {
                    if (a.Ways.TryGetValue(w.Craft, out var had) && ReferenceEquals(had, w)) continue;
                    a.Ways[w.Craft] = w;
                    if (now < w.From + w.Takes) a.ToDo.Enqueue(() =>
                    {
                        string name = FormattableString.Invariant($"craft {w.Craft}");
                        double since = AirTraffic.Clock;
                        // it goes another way than was said: who is out already comes home, and nobody new goes
                        if (a.Led.Find(l => l.Name == name && !l.Passed) is { } had && a.Runs.Exists(r => r.For == name && r.Begins < since + 5)) return () => () => SendHome(a, had);
                        var others = a.Runs.Where(r => r.For != name).ToList();
                        return () => Leads(a, others, fire, patrol, w, name, since);
                    });
                }
            }
        }
        // one at a time: the next has to know where the one before sends whom
        if (a.Work == null && a.ToDo.TryDequeue(out var next)) a.Work = Aside(next());
    }

    /// <summary>On a worker; the runs are only changed by what this gives back, which nothing else overtakes.</summary>
    private static Action Called(Airside a, List<ServiceRun> runsNow, FireService fire, AirfieldPatrol patrol, AirCall c)
    {
        string name = FormattableString.Invariant($"call {c.Id}");
        var others = runsNow.Where(r => r.For != name).ToList();
        if (c.Kind != AirCallKind.Blocked)
        {
            var runs = fire.On(c, others);
            GD.Print(FormattableString.Invariant($"[airramp] {c.Kind} {c.Id}, {(c.Open ? "called" : "over")}: {runs.Count} engines{(runs.Count > 0 ? $", there after {runs.Max(r => r.Legs[0].To) - c.Begins:0} s" : "")}"));
            return () =>
            {
                if (runs.Count > 0)
                    foreach (int n in a.Runs.Where(r => r.Vehicle == RampVehicle.FireEngine && FireService.GivesWay(r, c)).Select(r => r.Number).Distinct().ToList())
                    {
                        a.Runs.RemoveAll(r => r.Vehicle == RampVehicle.FireEngine && r.Number == n && FireService.GivesWay(r, c));
                        a.View!.Give(RampVehicle.FireEngine, n, a.Runs.Where(r => r.Vehicle == RampVehicle.FireEngine && r.Number == n));
                    }
                Give(a, name, runs);
            };
        }
        var car = patrol.On(c, others);
        if (car == null) return () => { };
        var lines = AirfieldPatrol.Says(c, car, patrol.OnRunway(c.At));
        return () =>
        {
            Give(a, name, [car]);
            int next = a.Said.Find(s => s.Call == c.Id)?.Next ?? 0;
            a.Said.RemoveAll(s => s.Call == c.Id);
            // who has been thanked is not asked again
            double now = AirTraffic.Clock;
            while (next < lines.Count && lines[next].At < now - 3) next++;
            a.Said.Add(new Speech { Call = c.Id, At = c.At, Car = car.Number, Lines = lines, Next = next });
        };
    }

    /// <summary>A runway lent to the ploughs or the bird control: as much of it as they can do in the time.</summary>
    private static Action Lent(Airside a, List<ServiceRun> others, RunwayWork w)
    {
        var from = System.Diagnostics.Stopwatch.StartNew();
        var (patrol, ploughs) = (a.Made!.Patrol, a.Made.Ploughs);
        List<ServiceRun> runs = w.Task == RunwayTask.Plough ? ploughs.On(w, others) : patrol.Birds(w, others) is { } round ? [round] : [];
        GD.Print(FormattableString.Invariant($"[airramp] runway {w.Runway} lent for {w.Task} {w.Turn}: {runs.Count} go{(runs.Count == 0 ? $" ({(w.Task == RunwayTask.Plough ? ploughs.Why : patrol.Why)})" : "")}, planned in {from.Elapsed.TotalSeconds:0.0} s"));
        return () => Give(a, FormattableString.Invariant($"runway {w.Id}"), [.. runs]);
    }

    private static Action Leads(Airside a, List<ServiceRun> others, FireService fire, AirfieldPatrol patrol, TaxiCall w, string name, double now)
    {
        var track = w.Track();
        bool Free(RampVehicle v, int n, double from, double to) => !others.Exists(o => o.Vehicle == v && o.Number == n && o.Ends > from - 30 && o.Begins < to + 30);
        if (w.Salute)
        {
            var runs = fire.Salute(name, track, w.Span, now);
            bool comes = runs.Count == 2 && runs.All(r => Free(r.Vehicle, r.Number, r.Begins, r.Ends));
            GD.Print($"[airramp] a salute for {name}, off the runway in {w.From - now:0} s, planned in {AirTraffic.Clock - now:0}: {(comes ? "two engines go" : runs.Count == 2 ? "the engines are out" : "no place they get to in time")}");
            if (!comes) return () => { };
            float spot = track.After(runs[0].Moment);
            // the water waits for the aircraft, and they for its passing
            var waiting = runs.Select(r => Changed(r, r.Legs[1].From + 600, double.NaN)).ToList();
            return () =>
            {
                a.Led.RemoveAll(l => l.Name == name);
                a.Led.Add(new Leading { Way = w, Name = name, Track = track, Spot = spot });
                Give(a, name, waiting);
            };
        }
        for (int car = 0; car < 2; car++)
        {
            if (patrol.Lead(track, car) is not { } e) continue;
            double go = Math.Max(now + 3, track.When(e.Join - AirfieldPatrol.Ahead) - 50 - e.Out.Seconds);
            if (!Free(RampVehicle.FollowMe, car, go, w.From + w.Takes + 240)) continue;
            var run = new ServiceRun { Vehicle = RampVehicle.FollowMe, Number = car, For = name };
            run.Legs.Add(new(go, e.Out, ServiceAct.Lead, ServiceAct.Lead));
            var back = patrol.Back(car, e.Along.Start);
            if (back == null) continue;
            run.Legs.Add(new(Math.Max(run.Ends, w.From) + 600, back, ServiceAct.Lead, ServiceAct.Wait));
            int number = car;
            return () =>
            {
                a.Led.RemoveAll(l => l.Name == name);
                a.Led.Add(new Leading { Way = w, Name = name, Car = new EscortDrive(e), Number = number });
                Give(a, name, [run]);
            };
        }
        return () => { };
    }

    /// <summary>The same outing going home at another time, and with another moment.</summary>
    private static ServiceRun Changed(ServiceRun r, double home, double moment)
    {
        var c = new ServiceRun { Vehicle = r.Vehicle, Number = r.Number, For = r.For, Moment = moment, Throw = r.Throw };
        c.Legs.Add(r.Legs[0]);
        c.Legs.Add(r.Legs[1] with { From = Math.Max(home, r.Legs[0].To + 1) });
        return c;
    }

    private static void SendHome(Airside a, Leading l)
    {
        double now = AirTraffic.Clock;
        l.Passed = true;
        if (l.Car is { Leads: true, Over: false } car)
        {
            // its aircraft is gone from behind it: home from where it is
            var (at, patrol, busy) = (car.State.Pose, a.Made!.Patrol, a.Runs.Find(r => r.For == l.Name));
            a.ToDo.Enqueue(() => () =>
            {
                var back = patrol.Back(l.Number, at);
                return () =>
                {
                    var home = new ServiceRun { Vehicle = RampVehicle.FollowMe, Number = l.Number, For = l.Name };
                    // no way: it is back in its place, as if it had been fetched
                    if (back != null) home.Legs.Add(new(AirTraffic.Clock, back, ServiceAct.Wait, ServiceAct.Wait));
                    a.View!.Let(RampVehicle.FollowMe, l.Number, back != null ? at : patrol.Posts[l.Number]);
                    if (busy != null) a.Runs.Remove(busy);
                    Give(a, l.Name, back != null ? [home] : []);
                };
            });
            return;
        }
        Give(a, l.Name, [.. a.Runs.Where(r => r.For == l.Name && r.Legs.Count == 2 && r.Begins <= now + 5).Select((r, i) => Changed(r, now + 3 + i * 8, r.Moment))]);
    }

    // ---- with an aircraft -------------------------------------------------------------------------------

    /// <summary>Those who go by where an aircraft is now.</summary>
    private static void Lead(Place p, Airside a, double now, double delta)
    {
        for (int i = a.Led.Count - 1; i >= 0; i--)
        {
            var l = a.Led[i];
            if (l.Passed || !p.Field.Craft.TryGetValue(l.Way.Craft, out var c) || c.Gone || !c.Track.Any)
            {
                if (!l.Passed && now > l.Way.From - 60) SendHome(a, l);
                if (l.Passed || now > l.Way.From + 900) a.Led.RemoveAt(i);
                continue;
            }
            var at = c.Track.At(now);
            double dt = double.IsNaN(l.Last) ? 0 : Math.Clamp(now - l.Last, 0, 0.5);
            l.Last = now;
            // in the air it is over the taxiways too
            if (at.H > 1 || at.Speed > 32) continue;
            var nose = new Vector2(at.X, at.Y) + new Vector2(MathF.Sin(at.Heading), MathF.Cos(at.Heading)) * (float)c.Frame.Wheelbase;
            if (l.Car is { } car)
            {
                var run = a.Runs.Find(r => r.For == l.Name);
                if (run == null) { l.Passed = true; continue; }
                bool there = now >= run.Legs[0].To;
                if (!car.Leads && !there) { if (at.Speed > 1 && Near(car.Escort.Track, nose) > car.Escort.Join - 10) SendHome(a, l); continue; }
                bool led = car.Leads;
                car.Step(dt, nose, a.View!.Doing(RampVehicle.FollowMe, l.Number).Blocked);
                if (car.Late) { SendHome(a, l); continue; }
                if (car.Leads && !led) a.View.Lead(RampVehicle.FollowMe, l.Number, _ => car.State);
                if (!car.Over) continue;
                // it lets it go, and drives home
                a.View.Let(RampVehicle.FollowMe, l.Number, car.State.Pose);
                var home = new ServiceRun { Vehicle = RampVehicle.FollowMe, Number = l.Number, For = l.Name };
                home.Legs.Add(new(now, car.Escort.Home, ServiceAct.Wait, ServiceAct.Wait));
                Give(a, l.Name, [home]);
                l.Passed = true;
                continue;
            }
            if (l.Track is not { } track) continue;
            float s = Near(track, nose);
            if (s < 0 || at.Speed < 0.5f) continue;
            double passes = now + (l.Spot - s) / Math.Max(3, at.Speed);
            var saluting = a.Runs.Where(r => r.For == l.Name).ToList();
            if (passes - now < FireService.Before) foreach (var r in saluting) if (double.IsNaN(r.Moment)) r.Moment = passes;
            if (s < l.Spot + 40) continue;
            l.Passed = true;
            Give(a, l.Name, [.. saluting.Select((r, k) => Changed(r, now + FireService.After + 10 + k * 20, r.Moment))]);
        }
    }

    private static float Near(TaxiTrack t, Vector2 nose)
    {
        float best = -1, near = 14 * 14;
        for (float s = 0; s <= t.Length; s += 8) if (t.At(s).At.DistanceSquaredTo(nose) is var d && d < near) (best, near) = (s, d);
        return best;
    }

    // ---- what is said and heard ---------------------------------------------------------------------------

    /// <summary>What the guard says shows over the car; whoever is meant reads it as well.</summary>
    private void Speak(Place p, Airside a, double now)
    {
        for (int i = a.Said.Count - 1; i >= 0; i--)
        {
            var s = a.Said[i];
            if (s.Next >= s.Lines.Count) { if (now > s.Lines.Select(l => l.At).DefaultIfEmpty(0).Max() + 60) a.Said.RemoveAt(i); continue; }
            if (now < s.Lines[s.Next].At) continue;
            string text = s.Lines[s.Next++].Text;
            FootPlayer? mine = null;
            bool anybody = false;
            foreach (var f in _players())
            {
                if (!IsInstanceValid(f) || !f.IsInsideTree() || f.Bot || f.Npc || f.Global.Body != Core.BodyId.Earth) continue;
                var q = p.Back * f.GlobalPosition;
                if (new Vector2(q.X, -q.Z).DistanceTo(s.At) > WordM) continue;
                anybody = true;
                if (f.IsMultiplayerAuthority()) mine = f;
            }
            // an empty car stands there: nobody to talk to
            if (!anybody || a.View!.NodeOf(RampVehicle.FollowMe, s.Car) is not { } node) continue;
            GD.Print($"[airramp] {p.Site.Code} call {s.Call}, the guard: {text}");
            Words++;
            ChatBubbles.Instance?.SaidByNpc(FormattableString.Invariant($"airside{p.Site.Code}{s.Car}"), node, 2.6f, text);
            if (mine != null) ItemController.Instance?.Toast($"Airside: {text}");
        }
    }

    /// <summary>For the checks: what these cost in a frame since the last look, ms: mean and most.</summary>
    internal (double Mean, double Most) ServiceMs { get { var r = (_serviceSum / Math.Max(1, _serviceFrames), _serviceMost); (_serviceSum, _serviceFrames, _serviceMost) = (0, 0, 0); return r; } }
    private double _serviceSum, _serviceMost;
    private int _serviceFrames;

    /// <summary>For the checks: an airport's own vehicles are there and know their day.</summary>
    internal bool Serving => _places.Exists(p => p.Airside is { Settled: true, Made.Fire: not null });

    /// <summary>For the checks: how often a guard has spoken to somebody on this peer.</summary>
    internal int Words { get; private set; }

    /// <summary>The siren of the first two engines on their way to a wreck.</summary>
    private void Sound(Airside a, double now)
    {
        for (int i = 0; i < a.Sirens.Length; i++)
        {
            var run = a.Runs.Find(r => r.Vehicle == RampVehicle.FireEngine && r.Number == i && r.Throw > 0 && now >= r.Begins && now < r.Legs[0].To);
            bool on = run != null && !_away && a.View!.NodeOf(RampVehicle.FireEngine, i) != null;
            if (!on) { if (a.Sirens[i] is { Playing: true } was) was.Stop(); continue; }
            if (a.Sirens[i] is not { } player)
            {
                a.View!.NodeOf(RampVehicle.FireEngine, i)!.AddChild(player = a.Sirens[i] = new AudioStreamPlayer3D
                {
                    Name = "Siren", Stream = ServiceSounds.Siren(a.Wail), Bus = SfxBus.Name, UnitSize = 28, MaxDistance = SirenM, VolumeDb = -4, Position = new Vector3(0, 3.6f, -6),
                });
            }
            // not both on the same beat
            if (!player.Playing) player.Play(i * 0.7f);
        }
    }

    /// <summary>Beside the runway the bird control lets three crackers off: the birds near it flee, on every peer by its own ears.</summary>
    /// <summary>For the checks: when the last cracker went off here.</summary>
    internal double Cracked { get; private set; } = double.NegativeInfinity;

    private void Scare(Place p, Airside a, double now)
    {
        ServiceRun? run = null;
        foreach (var r in a.Runs) if (r.Vehicle == RampVehicle.BirdCar && now >= r.Begins && now <= r.Ends) run = r;
        if (run == null || run.At(now) is not { Act: ServiceAct.Scare } s) return;
        if (a.Crackers.Of != run) a.Crackers = (run, 0);
        if (a.Crackers.Heard > 2 || s.Doing < 6 + a.Crackers.Heard * 13) return;
        // one of long ago is not let off now
        bool late = s.Doing > 12 + a.Crackers.Heard * 13;
        a.Crackers.Heard++;
        if (late || a.View!.NodeOf(RampVehicle.BirdCar, run.Number) is not { } car) return;
        var from = System.Diagnostics.Stopwatch.StartNew();
        int fled = Birds.BirdLife.Instance?.Scare(car.GlobalPosition) ?? 0;
        double asked = from.Elapsed.TotalMilliseconds;
        if (Headless) { GD.Print($"[airramp] {p.Site.Code}: a cracker, {fled} birds flee"); return; }
        if (a.Cracker == null) car.AddChild(a.Cracker = new AudioStreamPlayer3D { Name = "Cracker", Stream = ServiceSounds.Bang, Bus = SfxBus.Name, UnitSize = 30, MaxDistance = 1100, Position = new Vector3(0, 12, 0) });
        a.Cracker.Play();
        Cracked = now;
        // its smoke, for a moment
        if (a.Puff == null) car.AddChild(a.Puff = new MeshInstance3D { Name = "Puff", Mesh = RampModels.Puff(), MaterialOverride = RampRig.Look, Position = new Vector3(0, 12, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        a.Puff.Visible = true;
        a.Puff.Scale = Vector3.One * 0.2f;
        var smoke = a.Puff.CreateTween();
        smoke.TweenProperty(a.Puff, "scale", Vector3.One, 0.35);
        smoke.TweenProperty(a.Puff, "scale", new Vector3(1.4f, 1.2f, 1.4f), 1.6);
        smoke.TweenProperty(a.Puff, "scale", Vector3.One * 0.05f, 0.6);
        smoke.TweenProperty(a.Puff, "visible", false, 0);
        if (AirfieldSky.Often) GD.Print(FormattableString.Invariant($"[airramp] {p.Site.Code}: a cracker, {fled} birds flee, {asked:0.00} ms, heard after {from.Elapsed.TotalMilliseconds:0.00}"));
    }

    // ---- to bump into, and for the checks ----------------------------------------------------------------

    private void Touch(Place p, Airside a)
    {
        for (int i = 0; i < a.View!.Count; i++)
        {
            var (kind, at, _) = a.View[i];
            if (a.View.Drawn(i).Moves == 0 || !Touches(p, new Vector2(at.Origin.X, -at.Origin.Z), TouchM)) { a.Solid[i]?.QueueFree(); a.Solid[i] = null; continue; }
            (a.Solid[i] ??= Solid(p, kind)[0]).GlobalTransform = p.At * at;
        }
    }

    /// <summary>What <see cref="AirRampShots"/> looks for, of these.</summary>
    private (float Off, RampPose At, float Reach, string What)? Service(Place p, Sight what)
    {
        if (p.Airside is not { Made: { } made, View: { } view } a || made.Fire == null) return null;
        double now = AirTraffic.Clock;
        if (what == Sight.Station) return made.Fire.Bays.Count == 0 ? null : (Off(p, made.Fire.Bays[0].At), made.Fire.Bays[0].Move(-3), 24, $"the fire station, {made.Fire.Bays.Count} engines");
        foreach (var r in a.Runs)
        {
            if (now < r.Begins || now > r.Ends) continue;
            bool there = now >= r.Legs[0].To && r.Legs.Count == 2 && now < r.Legs[1].From, wanted = what switch
            {
                Sight.Engine => r.For is "drive" or "drill" && r.Vehicle == RampVehicle.FireEngine && (there || r.Legs[0].Way.After((float)(now - r.Legs[0].From)).V > 8),
                Sight.Escort => a.Led.Exists(l => l.Name == r.For && l.Car is { Leads: true, Over: false }),
                Sight.Guard => there && r.Vehicle == RampVehicle.FollowMe && r.For.StartsWith("call ", StringComparison.Ordinal),
                Sight.Wreck => there && r.Throw > 0,
                Sight.Salute => a.Led.Exists(l => l.Name == r.For && l.Way.Salute) && now > r.Moment - 9 && now < r.Moment + 6,
                Sight.Standby => there && r.Vehicle == RampVehicle.FireEngine && r.Throw == 0 && r.For.StartsWith("call ", StringComparison.Ordinal),
                Sight.Plough => r.Vehicle == RampVehicle.Plough && r.At(now) is { Act: ServiceAct.Sweep, V: > 8 },
                Sight.Birds => r.Vehicle == RampVehicle.BirdCar && r.At(now) is { Act: ServiceAct.Scare },
                _ => false,
            };
            if (!wanted || view.NodeOf(r.Vehicle, r.Number) is not { } node) continue;
            // one that is far from everybody stays where it was seen last: by its plan, but for a car that goes by its aircraft
            var at = what != Sight.Escort && r.At(now) is { } plan ? plan.Pose : new RampPose(new Vector2(node.Position.X, -node.Position.Z), -node.Rotation.Y);
            return (Off(p, at.At), at, what switch { Sight.Guard => 12, Sight.Birds => 26, Sight.Salute => 55, Sight.Plough => 34, _ => 24 }, FormattableString.Invariant($"{r.Vehicle} {r.Number} for {r.For}, {now - r.Begins:0} s out"));
        }
        return null;
    }

    /// <summary>For the checks: every bus and every service vehicle that is out, <c>code vehicle what-for x y lag seen drawn-at</c>, one line each, and all the places of the rows as one line.</summary>
    internal IEnumerable<string> ServiceLines()
    {
        double now = AirTraffic.Clock;
        foreach (var p in _places)
        {
            if (p.Pool is { } pool && pool.Places.Count > 0)
            {
                // all of them in one number: another vehicle, or 1 cm elsewhere, is another
                uint sum = 2166136261;
                foreach (var v in pool.Places)
                    foreach (int n in new[] { (int)v.Vehicle, (int)MathF.Round(v.Pose.At.X * 100), (int)MathF.Round(v.Pose.At.Y * 100), (int)MathF.Round(v.Pose.Heading * 1000) }) sum = (sum ^ (uint)n) * 16777619;
                yield return FormattableString.Invariant($"{p.Site.Code} rows {pool.Places.Count}_{sum:x8} 0 0 0 1 0");
            }
            foreach (var (view, bus) in new[] { (p.Buses, true), (p.Airside?.View, false) })
                for (int i = 0; i < (view?.Count ?? 0); i++)
                {
                    var c = view!.Report(i);
                    if (!c.Out) continue;
                    string why = bus ? "bus" : p.Airside!.Runs.Find(r => r.Vehicle == c.Kind && r.Number == c.Number && now >= r.Begins && now <= r.Ends)?.For.Replace(' ', '_') ?? "led";
                    yield return FormattableString.Invariant($"{p.Site.Code} {c.Kind}{c.Number} {why} {c.At.X:0.00} {c.At.Y:0.00} {c.Lag:0.00} {(c.Seen ? 1 : 0)} {c.Drawn:0.000}");
                }
        }
    }
}

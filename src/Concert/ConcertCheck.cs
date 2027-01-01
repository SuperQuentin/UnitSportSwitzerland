using Godot;
using UnitSport.Terrain.Stadiums;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertcheck</c> (#885): the concert generator without a world. The same seed makes the same
/// event; a few hundred seeds reach every layout, screen set and genre; every rig patches without a
/// fixture straddling a universe; every stage stands inside the stadium's seating front and clear of
/// the stands; the desk's DMX decodes back to what it wrote (16-bit pan and tilt, colour), and each
/// section of a song lights something (or nothing, the blackout). Prints the first seeds' events, so
/// a seed can be picked for <c>--concert N</c>. RESULT line last.
/// </summary>
public static class ConcertCheck
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--concertcheck") >= 0;

    /// <summary>
    /// Montreux Jazz's nights (#1394): the sixteen nights' stages fit the lawn, the crowd sits on it and in no crew zone (a few hundred, a centre aisle kept),
    /// the rig is the small one (no strobe, blinder, pyro), and the light desk plays a whole set: calm to peak without a strobe, the call dark, the bis lit.
    /// </summary>
    private static void JazzNights(Action<bool, FormattableString> expect)
    {
        var venue = StadiumCatalog.MontreuxJazzOpenAir;
        string? bad = null;
        int people = 0, fixtures = 0;
        for (int night = 1; night <= 16 && bad == null; night++)
        {
            var e = ConcertPlanner.Jazz(venue, 2026, night);
            var plan = new StagePlan(e);
            fixtures = plan.Patch.Fixtures.Count;
            foreach (var b in plan.Boxes)
            {
                float c = MathF.Abs(MathF.Cos(b.Yaw)), sn = MathF.Abs(MathF.Sin(b.Yaw));
                float ex = c * b.Size.X / 2 + sn * b.Size.Z / 2, ez = sn * b.Size.X / 2 + c * b.Size.Z / 2;
                if (MathF.Abs(b.Centre.X) + ex > venue.FrontHalfU + 0.5f || MathF.Abs(b.Centre.Z) + ez > venue.FrontHalfV + 0.5f)
                {
                    bad = FormattableString.Invariant($"night {night}: a box at {b.Centre} size {b.Size} leaves the lawn");
                    break;
                }
            }
            if (plan.Patch.Fixtures.Any(f => f.Type.Kind is FixtureKind.Strobe or FixtureKind.Blinder or FixtureKind.Flame or FixtureKind.Co2 or FixtureKind.Gerb or FixtureKind.Airburst))
                bad ??= $"night {night}: a strobe, blinder or pyro head on the jazz rig";
            var crowd = new ConcertCrowd(plan);
            var places = crowd.Places();
            crowd.Free();
            people = places.Count;
            if (people < 300 || people > 1000) bad ??= $"night {night}: {people} people on the lawn";
            foreach (var (t, _) in places)
            {
                var p = new Vector2(t.Origin.X, t.Origin.Z);
                if (MathF.Abs(p.X) > venue.FrontHalfU || MathF.Abs(p.Y) > venue.FrontHalfV) bad ??= $"night {night}: someone at {t.Origin} off the lawn";
                if (MathF.Abs((p - plan.Origin).Dot(new Vector2(-plan.Forward.Y, plan.Forward.X))) < 1.0f) bad ??= $"night {night}: someone in the centre aisle at {t.Origin}";
                foreach (var z in plan.Zones)
                    if (z.Contains(p)) { bad ??= $"night {night}: someone at {t.Origin} in the {z.Name} zone"; break; }
            }
        }
        expect(bad == null, $"jazz: 16 nights' stages fit the lawn, {people} seated, none in an aisle or a crew zone, {fixtures} fixtures, no strobe, blinder or pyro{(bad != null ? ": " + bad : "")}");

        // one set on the desk: every part, no strobe lit, the call dark, the bis lit
        var ev = ConcertPlanner.Jazz(venue, 2026, 3);
        var pl = new StagePlan(ev);
        var desk = new LightDesk(pl);
        double beatSeconds = 60.0 / ev.Bpm;
        var seen = new Dictionary<JazzPart, int>();
        var lit = new Dictionary<JazzPart, float>();
        bool strobed = false;
        for (double beat = 0; beat < JazzSet.SetBars(ev.SetSongs) * 4.0; beat += 1.0)
        {
            desk.Write(beat * beatSeconds + 0.01);
            var part = desk.Jazz.Part;
            seen[part] = seen.GetValueOrDefault(part) + 1;
            float dim = 0f;
            foreach (var f in pl.Patch.Fixtures)
            {
                if (f.Type.Kind == FixtureKind.Strobe && pl.Patch.Get01(f, Attr.Dimmer) > 0.01f) strobed = true;
                if (f.Type.Kind is FixtureKind.Wash or FixtureKind.Spot) dim = MathF.Max(dim, pl.Patch.Get01(f, Attr.Dimmer));
            }
            lit[part] = MathF.Max(lit.GetValueOrDefault(part), dim);
        }
        expect(seen.Count == 5 && seen.ContainsKey(JazzPart.Call) && seen.ContainsKey(JazzPart.Bis), $"jazz: a set plays every part ({string.Join(", ", seen.Select(kv => $"{kv.Key} {kv.Value}"))})");
        expect(!strobed, $"jazz: no strobe lit through a whole set");
        expect(lit.GetValueOrDefault(JazzPart.Call) < 0.01f && lit.GetValueOrDefault(JazzPart.Song) > 0.4f && lit.GetValueOrDefault(JazzPart.Bis) > 0.4f,
            $"jazz: the call is dark ({(int)(lit.GetValueOrDefault(JazzPart.Call) * 100)} %), the songs ({(int)(lit.GetValueOrDefault(JazzPart.Song) * 100)} %) and the bis ({(int)(lit.GetValueOrDefault(JazzPart.Bis) * 100)} %) are lit");
    }

    public static int Run()
    {
        int failures = 0;
        void Expect(bool ok, FormattableString what)
        {
            if (!ok) failures++;
            GD.Print($"[concertcheck] {(ok ? "ok  " : "FAIL")} {FormattableString.Invariant(what)}");
        }

        var s = StadiumCatalog.Geneva;
        Expect(ConcertPlanner.Plan(s, 42).ToString() == ConcertPlanner.Plan(s, 42).ToString(), $"seed 42 makes the same event twice");
        Expect(ConcertPlanner.Seed(s.Name, new DateTime(2026, 10, 19)) == ConcertPlanner.Seed(s.Name, new DateTime(2026, 10, 19))
            && ConcertPlanner.Seed(s.Name, new DateTime(2026, 10, 19)) != ConcertPlanner.Seed(s.Name, new DateTime(2026, 10, 20)),
            $"tonight's seed is stable through the day and changes the next");

        var layouts = new HashSet<StageLayout>();
        var screens = new HashSet<ScreenSet>();
        var genres = new HashSet<Genre>();
        int worstChannels = 0, worstFixtures = 0;
        for (int seed = 1; seed <= 300; seed++)
        {
            var e = ConcertPlanner.Plan(s, seed);
            layouts.Add(e.Layout); screens.Add(e.Screens); genres.Add(e.Genre);
            var plan = new StagePlan(e);
            var patch = plan.Patch;
            worstChannels = Math.Max(worstChannels, patch.ChannelsUsed);
            worstFixtures = Math.Max(worstFixtures, patch.Fixtures.Count);
            // where to look: the front-of-house desk and the far camera, stadium frame (u, height, v)
            if (seed <= 24) GD.Print(FormattableString.Invariant($"[concertcheck] seed {seed}: {e}; desk {plan.Desk:F1}, far camera {plan.FarCamera?.ToString("F1") ?? "none"}"));
            foreach (var f in patch.Fixtures)
                if (f.Address + f.Type.Footprint > DmxPatch.Channels)
                    Expect(false, $"seed {seed}: fixture {f.Id} straddles universe {f.Universe}");
            // the stage on the pitch: inside the seating front (a little run-off left), under the roof
            foreach (var b in plan.Boxes)
            {
                float c = MathF.Abs(MathF.Cos(b.Yaw)), sn = MathF.Abs(MathF.Sin(b.Yaw));
                float ex = c * b.Size.X / 2 + sn * b.Size.Z / 2, ez = sn * b.Size.X / 2 + c * b.Size.Z / 2;
                if (MathF.Abs(b.Centre.X) + ex > s.FrontHalfU + 0.5f || MathF.Abs(b.Centre.Z) + ez > s.FrontHalfV + 0.5f
                    || b.Centre.Y + b.Size.Y / 2 > s.RoofInner - 1f)
                {
                    Expect(false, $"seed {seed} ({e.Layout}): a box at {b.Centre} size {b.Size} leaves the pitch or reaches the roof");
                    break;
                }
            }
        }
        // every venue (#948): its stages inside its floor and under its roof, in 60 shows each
        foreach (var venue in StadiumCatalog.All)
        {
            string? bad = null;
            for (int seed = 1; seed <= 60 && bad == null; seed++)
            {
                var e = ConcertPlanner.Plan(venue, seed);
                var plan = new StagePlan(e);
                foreach (var b in plan.Boxes)
                {
                    float c = MathF.Abs(MathF.Cos(b.Yaw)), sn = MathF.Abs(MathF.Sin(b.Yaw));
                    float ex = c * b.Size.X / 2 + sn * b.Size.Z / 2, ez = sn * b.Size.X / 2 + c * b.Size.Z / 2;
                    bool outside = MathF.Abs(b.Centre.X) + ex > venue.FrontHalfU + 0.5f || MathF.Abs(b.Centre.Z) + ez > venue.FrontHalfV + 0.5f;
                    // under a roof: all of an arena's floor; a stadium's only where its roof overhangs the pitch
                    bool covered = venue.Kind == VenueKind.Arena
                        || venue.Kind == VenueKind.Stadium && (MathF.Abs(b.Centre.X) + ex > venue.FrontHalfU + venue.RoofInset || MathF.Abs(b.Centre.Z) + ez > venue.FrontHalfV + venue.RoofInset);
                    bool roof = covered && b.Centre.Y + b.Size.Y / 2 > venue.RoofInner - venue.RoofThickness - 0.5f;
                    if (outside || roof)
                    {
                        bad = FormattableString.Invariant($"seed {seed} ({e.Layout}, {e.Width:F0} x {e.Depth:F0} m, roof {e.RoofHeight:F0}): a box at {b.Centre} size {b.Size} {(outside ? "leaves the floor" : "reaches the roof")}");
                        break;
                    }
                }
            }
            Expect(bad == null, $"{venue.Name}: 60 stages fit {(venue.Kind == VenueKind.Arena ? "under its roof and " : "")}on its floor{(bad != null ? ": " + bad : "")}");
        }
        // #956: a stadium's pitch boarded for the crowd, its stage on the grass; arenas and open airs keep their own ground
        foreach (var venue in StadiumCatalog.All)
        {
            string? bad = null;
            for (int seed = 1; seed <= 60 && bad == null; seed++)
            {
                var plan = new StagePlan(ConcertPlanner.Plan(venue, seed));
                var g = new StadiumBuilder.Geo(mesh: true, collision: true);
                ConcertFloor.Build(plan, 0.1f, g);
                var deck = plan.Boxes[0].Centre;
                if (venue.Kind != VenueKind.Stadium) { if (g.Vertices.Count > 0) bad = $"seed {seed}: a floor laid"; }
                else if (g.Vertices.Count == 0 || g.Faces.Count == 0) bad = $"seed {seed}: no floor";
                else if (!plan.OnGrass(new Vector2(deck.X, deck.Z))) bad = $"seed {seed} ({plan.Event.Layout}): the deck is off the grass";
                else if (plan.OnGrass(new Vector2(plan.Desk.X, plan.Desk.Z))) bad = $"seed {seed} ({plan.Event.Layout}): the front of house is on the grass";
            }
            Expect(bad == null, $"{venue.Name}: {(venue.Kind == VenueKind.Stadium ? "boards for the crowd, grass under the stage" : "no protection floor")}{(bad != null ? ": " + bad : "")}");
        }
        // #3144: the pitch of every stadium: lines flat on the grass inside the pitch, solid goals of
        // 7.32 x 2.44 m on the goal lines and inside the seating front, a track only on an oval front
        foreach (var venue in StadiumCatalog.All.Where(v => v.Kind == VenueKind.Stadium))
        {
            Vector3 At(Vector2 uv, float y) => new(uv.X, y, uv.Y);
            var lines = new StadiumBuilder.Geo(mesh: true, collision: true);
            StadiumPitch.Markings(venue, lines, At);
            var goals = new StadiumBuilder.Geo(mesh: true, collision: true);
            StadiumPitch.Goals(venue, goals, At);
            int lanes = StadiumPitch.Lanes(venue);
            float halfU = venue.PitchWidth / 2, halfV = venue.PitchLength / 2;
            bool paint = lines.Faces.Count == 0 && lines.Vertices.All(p => (p.Y == StadiumPitch.LineY || p.Y == StadiumPitch.TrackY)
                && MathF.Abs(p.X) <= venue.FrontHalfU && MathF.Abs(p.Z) <= venue.FrontHalfV
                && (p.Y == StadiumPitch.TrackY || MathF.Abs(p.X) <= halfU + 0.001f && MathF.Abs(p.Z) <= halfV + 0.001f));
            // the solid faces are the posts and bars: their inner sides give the goal's mouth
            float mouth = goals.Faces.Where(p => p.Y < 1f).Min(p => MathF.Abs(p.X)) * 2f;
            float under = goals.Faces.Where(p => p.Y > 2f && p.Y < 2.55f).Min(p => p.Y);
            bool placed = goals.Faces.All(p => MathF.Abs(MathF.Abs(p.Z) - (halfV - 0.06f)) < 0.07f)
                && goals.Vertices.All(p => MathF.Abs(p.Z) <= venue.FrontHalfV);
            Expect(paint && placed && MathF.Abs(mouth - StadiumPitch.GoalWidth) < 0.01f && MathF.Abs(under - StadiumPitch.GoalHeight) < 0.01f
                    && lanes == (venue == StadiumCatalog.Letzigrund ? 8 : 0),
                $"{venue.Name}: pitch lines{(paint ? "" : " WRONG")}, goals {mouth:F2} x {under:F2} m{(placed ? "" : " MISPLACED")}, {lanes} lanes");
        }
        // #985: the crew's ground. Every venue, every layout in two seeds: nobody of the crowd stands in a
        // crew zone, the zones hold front of house and the cameras' tracks and jib, barriers stand round
        // them, three work the desk and an operator stands at every crewed camera
        foreach (var venue in StadiumCatalog.All)
        {
            string? bad = null;
            var seen = new Dictionary<StageLayout, int>();
            int plans = 0, panels = 0, people = 0;
            // an open air builds in one place: its one layout
            int layoutsHere = venue.StageAt != null ? 1 : Enum.GetValues<StageLayout>().Length;
            for (int seed = 1; seed <= 400 && bad == null && plans < layoutsHere * 2; seed++)
            {
                var e = ConcertPlanner.Plan(venue, seed);
                if (seen.GetValueOrDefault(e.Layout) >= 2) continue;
                seen[e.Layout] = seen.GetValueOrDefault(e.Layout) + 1;
                var plan = new StagePlan(e);
                plans++;
                panels += (plan.Boxes.Count - plan.FenceFrom) / 4;
                var crowd = new ConcertCrowd(plan);
                var places = crowd.Places();
                crowd.Free();
                people += places.Count;
                foreach (var (t, _) in places)
                    foreach (var z in plan.Zones)
                        if (z.Contains(new Vector2(t.Origin.X, t.Origin.Z)))
                        {
                            bad ??= FormattableString.Invariant($"seed {seed} ({e.Layout}): someone at {t.Origin} in the {z.Name} zone");
                            break;
                        }
                var rigs = CameraRig.For(plan);
                var posts = ConcertCrew.Posts(plan, rigs);
                int atDesk = posts.Count(p => p.Role != CrewRole.Camera && p.Feet.DistanceTo(plan.Desk) < 3f && MathF.Abs(p.Feet.Y - plan.Desk.Y) < 0.01f);
                int crewed = rigs.Count(r => r.Crewed > 0 && !r.Hidden), operators = posts.Count(p => p.Role == CrewRole.Camera);
                if (atDesk != 3) bad ??= $"seed {seed} ({e.Layout}): {atDesk} at the desk";
                else if (operators != crewed || crewed < 6) bad ??= $"seed {seed} ({e.Layout}): {operators} operators for {crewed} crewed cameras";
                else if (!plan.Zones.Any(z => z.Name == "front of house") || !plan.Zones.Any(z => z.Name == "Side track") || !plan.Zones.Any(z => z.Name == "Jib"))
                    bad ??= $"seed {seed} ({e.Layout}): zones {string.Join(", ", plan.Zones.Select(z => z.Name))}";
                else if (plan.Boxes.Count == plan.FenceFrom) bad ??= $"seed {seed} ({e.Layout}): no crew barrier";
            }
            Expect(bad == null && seen.Count == layoutsHere,
                $"{venue.Name}: {plans} stages ({seen.Count} layouts), {people} people, none in a crew zone, {panels} barrier panels, crew at the desk and the cameras{(bad != null ? ": " + bad : "")}");
        }

        var day = ConcertPlanner.Plan(s, 7);
        Expect(!day.Standing(3) && day.Standing(ConcertEvent.BuildHour) && day.Standing(day.StartHour) && !day.Standing(day.EndHour),
            $"the stage is built by {ConcertEvent.BuildHour}h and struck at the show's end ({day.EndHour}h)");
        Expect(layouts.Count == Enum.GetValues<StageLayout>().Length, $"300 seeds reach every layout ({layouts.Count})");
        Expect(screens.Count == Enum.GetValues<ScreenSet>().Length, $"and every screen set ({screens.Count})");
        Expect(genres.Count == Enum.GetValues<Genre>().Length - 1 && !genres.Contains(Genre.Jazz), $"and every genre but jazz, which only a festival forces ({genres.Count})");
        JazzNights(Expect);
        Expect(worstChannels <= 4 * DmxPatch.Channels, $"the biggest rig: {worstFixtures} fixtures on {worstChannels} channels");

        // the desk: DMX written decodes back, and the sections light the rig as they should
        var ev = ConcertPlanner.Plan(s, 7);
        var pl = new StagePlan(ev);
        var desk = new LightDesk(pl);
        var head = pl.Patch.Fixtures.First(f => f.Type.Kind == FixtureKind.Beam);
        pl.Patch.Set16(head, Attr.Pan, Attr.PanFine, 0.73215f);
        Expect(MathF.Abs(pl.Patch.Get16(head, Attr.Pan, Attr.PanFine) - 0.73215f) < 1f / 65535f, $"16-bit pan round-trips");
        var lit = new Dictionary<ShowSection, float>();
        for (double t = -10; t < 900; t += 0.5)
        {
            desk.Write(t);
            float sum = 0;
            foreach (var f in pl.Patch.Fixtures)
                if (f.Type.Kind is FixtureKind.Spot or FixtureKind.Beam or FixtureKind.Wash) sum += pl.Patch.Get01(f, Attr.Dimmer);
            lit[desk.Section] = Math.Max(lit.GetValueOrDefault(desk.Section), sum);
        }
        Expect(lit.GetValueOrDefault(ShowSection.Blackout, -1f) == 0f, $"the blackout between songs is dark");
        Expect(lit.GetValueOrDefault(ShowSection.Chorus) > lit.GetValueOrDefault(ShowSection.Calm) && lit.GetValueOrDefault(ShowSection.Calm) > 0,
            $"a chorus lights more than a calm verse ({Fmt(lit)})");
        Expect(lit.ContainsKey(ShowSection.WalkIn) && lit.ContainsKey(ShowSection.Peak) && lit.ContainsKey(ShowSection.Groove),
            $"walk-in, groove and peak all play");

        // the music: a setlist from the library (no personal CD), and a song's sections drive the desk
        var lib = new[]
        {
            new Audio.Cd.CdInfo(3, "a", 200f, 120f, 0.1f, Audio.Cd.MusicStyle.Pop, 0.5f),
            new Audio.Cd.CdInfo(-5, "personal", 200f, 120f, 0.1f, Audio.Cd.MusicStyle.Pop, 0.5f),
            new Audio.Cd.CdInfo(4, "too short", 12f, 120f, 0.1f, Audio.Cd.MusicStyle.Pop, 0.5f),
            new Audio.Cd.CdInfo(9, "b", 180f, 95f, 0.2f, Audio.Cd.MusicStyle.Rock, 0.5f),
        };
        var set = ConcertMusic.SetlistOf(ev, lib);
        Expect(set.Length == 2 && set.All(c => c.Id is 3 or 9), $"the setlist takes the library's songs, not a personal or a 12 s one ({string.Join(",", set.Select(c => c.Id))})");

        // the setlist moved by hand (#994): a song cue starts song i at an instant and the set runs on from it
        var two = new[] { lib[0], lib[3] };   // 200 s, then 180 s, a 6 s gap after each: a 392 s loop
        Expect(ConcertMusic.At(two, ConcertMusic.Position(two, 1000.0, null)) is (1, var o1, false) && Math.Abs(o1 - 10) < 1e-6,
            $"on the clock alone: 1000 s is 10 s into the second song");
        Expect(ConcertMusic.At(two, ConcertMusic.Position(two, 1000.0, new SongCue(1, 990.0, false))) is (1, var o2, false) && Math.Abs(o2 - 10) < 1e-6,
            $"a cue on song 2 ten seconds ago: 10 s into it");
        Expect(ConcertMusic.At(two, ConcertMusic.Position(two, 1000.0 + 180 + 3, new SongCue(1, 1000.0, false))) is (1, _, true),
            $"after it, its gap");
        Expect(ConcertMusic.At(two, ConcertMusic.Position(two, 1000.0 + 186 + 50, new SongCue(1, 1000.0, false))) is (0, var o3, false) && Math.Abs(o3 - 50) < 1e-6,
            $"then the set loops on to the first song");
        Expect(ConcertMusic.Position(two, 500.0, new SongCue(0, 900.0, false)) is >= 0 and < 392,
            $"a cue in the future (a peer's clock behind) still lands in the set");
        // the set the server holds (#2127): an edit keeps the song playing at its second, wherever it moves
        var held = new HeldSet([3, 9], [200f, 180f], new SongCue(1, 990.0, false));
        var moved = held.Swap(0, 1, 1000.0);
        Expect(moved.Ids is [9, 3] && moved.Now(1000.0) is (0, var m1, false) && Math.Abs(m1 - 10) < 1e-6, $"moving the song playing up keeps it at its second ({moved.Now(1000.0)})");
        var gone = held.Remove(1, 1000.0);
        Expect(gone.Ids is [3] && gone.Now(1000.0) is (0, var g1, false) && g1 < 1e-6, $"removing it starts the song in its place now ({gone.Now(1000.0)})");
        var added = held.Add(12, 100f, 1000.0);
        Expect(added.Count == 3 && added.Now(1000.0) is (1, var a1, false) && Math.Abs(a1 - 10) < 1e-6, $"adding a CD at the end keeps it playing ({added.Now(1000.0)})");
        var mixed = held.Shuffle(new Random(1), 1000.0);
        Expect(mixed.Ids[mixed.Now(1000.0).Index] == 9 && Math.Abs(mixed.Now(1000.0).Into - 10) < 1e-6, $"and a shuffle ({string.Join(",", mixed.Ids)})");
        Expect(new HeldSet([3, 9], [200f, 180f], new SongCue(0, 1000.0, false)).Now(1000.0 + 203) is (0, _, true), $"a held set has its gaps too");
        desk.Music = new MusicMoment(ShowSection.Peak, 37.5f, 0.9f, 0.8f, 3, true, 0f);
        desk.Write(100);
        Expect(desk.Section == ShowSection.Peak && MathF.Abs(desk.Beat - 37.5f) < 1e-4f && desk.SectionBar == 3 && desk.LastSection,
            $"a song's section and beat drive the desk ({desk.Section}, beat {desk.Beat})");
        desk.HeldSection = ShowSection.Calm;
        desk.Write(100);
        Expect(desk.Section == ShowSection.Calm, $"and an operator's held section wins over the song");
        desk.HeldSection = null;

        // the song's finer bands (CD analysis v2): a build lifts the beams and runs the strobes, the drop
        // hits the blinders and fires the CO2
        Fixture[] Of(RigGroup g) => pl.Patch.Fixtures.Where(f => f.Group == g).ToArray();
        float Mean(RigGroup g, Func<Fixture, float> v) => Of(g) is { Length: > 0 } fs ? fs.Average(v) : 0f;
        float Tilt() => Mean(RigGroup.MidTruss, f => MathF.Abs(pl.Patch.Get01(f, Attr.Tilt) - 0.5f));
        float Strobe() => Mean(RigGroup.Strobes, f => pl.Patch.Get01(f, Attr.Dimmer));
        float Blind() => Mean(RigGroup.Blinders, f => pl.Patch.Get(f, 0) / 255f);
        float Co2() => Mean(RigGroup.Co2, f => pl.Patch.Get01(f, Attr.Fire));
        var groove = new MusicMoment(ShowSection.Groove, 40.1f, 0.3f, 0.7f, 2, false, 0f, HasBands: true);
        desk.Music = groove;
        desk.Write(100);
        float tilt0 = Tilt(), strobe0 = Strobe(), blind0 = Blind();
        desk.Music = groove with { Build = 0.9f };
        desk.Write(100);
        float tilt1 = Tilt(), strobe1 = Strobe();
        desk.Music = groove with { SinceDrop = 0.1f };
        desk.Write(100);
        float blind1 = Blind(), co2 = Co2();
        desk.Music = groove with { Snare = 0.9f };
        desk.Write(100);
        float snare = Strobe();
        bool hasStrobes = Of(RigGroup.Strobes).Length > 0, hasBlinders = Of(RigGroup.Blinders).Length > 0, hasCo2 = Of(RigGroup.Co2).Length > 0;
        Expect(tilt1 > tilt0 + 0.05f && (!hasStrobes || strobe1 > strobe0 + 0.5f),
            $"a build lifts the beams (tilt {tilt0:F2} -> {tilt1:F2}) and runs the strobes ({strobe0:F2} -> {strobe1:F2})");
        Expect((!hasBlinders || blind1 > blind0 + 0.5f) && (!hasCo2 || co2 > 0.5f),
            $"the drop hits the blinders ({blind0:F2} -> {blind1:F2}) and fires the CO2 ({co2:F2})");
        Expect(!hasStrobes || snare > strobe0 + 0.5f, $"a snare hit pops the strobes ({strobe0:F2} -> {snare:F2})");

        // a strobe burst at the end of a build: the strobes at 12 Hz, the heads' shutters strobing with them
        desk.Music = groove with { Build = 0.9f };
        desk.Write(100);
        float rate = Mean(RigGroup.Strobes, f => pl.Patch.Get01(f, Attr.Rate));
        var beam = Of(RigGroup.MidTruss).FirstOrDefault(f => f.Type.Offset(Attr.Shutter) >= 0 && pl.Patch.Get01(f, Attr.Dimmer) > 0.05f);
        int shutter = beam != null ? pl.Patch.Get(beam, beam.Type.Offset(Attr.Shutter)) : -1;
        Expect(desk.Strobing && (!hasStrobes || MathF.Abs(1f + 24f * rate - 12f) < 0.3f) && (beam == null || shutter is > 16 and < 132),
            $"a build's last quarter strobes: 12 Hz ({1f + 24f * rate:F1} Hz), the heads' shutters too ({shutter})");
        desk.Music = groove;
        desk.Write(100);
        Expect(!desk.Strobing, $"and a plain groove does not");
        desk.Music = null;

        // MVR (#941): a generated rig out and back the same; and onto another set's stage, whose screens
        // and effects it lacks stay
        {
            var ev13 = ConcertPlanner.Plan(StadiumCatalog.Geneva, 13);
            var src = new StagePlan(ev13);
            var data = Mvr.RigData.FromPatch(src.Patch, "check");
            var lights = new Mvr.RigData { Source = "lights", Types = data.Types };
            lights.Fixtures = data.Fixtures.Where(f => (FixtureKind)data.Types[f.Type].Kind is FixtureKind.Spot or FixtureKind.Beam or FixtureKind.Wash).ToList();
            var import = Mvr.MvrFile.Read(Mvr.MvrFile.Write(data, "check"), "check.mvr", out string? error);
            Expect(import != null && import.OursStadiumFrame, $"the rig's MVR reads back ({error})");
            if (import != null)
            {
                var back = new StagePlan(ev13);
                back.UseRig(import.Rig);
                bool same = back.Patch.Fixtures.Count == src.Patch.Fixtures.Count
                    && back.Patch.Fixtures.Zip(src.Patch.Fixtures).All(p => p.First.Type.Name == p.Second.Type.Name && p.First.Universe == p.Second.Universe
                        && p.First.Address == p.Second.Address && p.First.Position.DistanceTo(p.Second.Position) < 0.002f);
                Expect(same, $"export then import gives the same patch ({back.Patch.Fixtures.Count} of {src.Patch.Fixtures.Count})");
                var d2 = new LightDesk(back);
                d2.Write(100);
                Expect(back.Imported == "check.mvr", $"and the desk drives it");
            }
            var other = new StagePlan(ConcertPlanner.Plan(StadiumCatalog.Geneva, 5));
            int walls = other.Patch.Fixtures.Count(f => f.Type.Kind == FixtureKind.Screen);
            other.UseRig(lights);
            Expect(other.Patch.Fixtures.Count(f => f.Type.Kind == FixtureKind.Screen) == walls
                && other.Patch.Fixtures.Count(f => f.Type.Kind is FixtureKind.Spot or FixtureKind.Beam or FixtureKind.Wash) == lights.Fixtures.Count,
                $"a lights-only rig on another stage keeps its {walls} screens and its effects ({other.Patch.Fixtures.Count} fixtures)");
        }
        CheckWristbands(Expect);
        CheckScreens(Expect);

        GD.Print(failures == 0 ? "[concertcheck] RESULT: ok" : $"[concertcheck] RESULT: FAILED ({failures})");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// The wristbands (#986): every venue's rigs patch IR heads, floods and a transmitter (no more
    /// emitters than the shader's slots); an IR head the desk aims at a point of the crowd points there
    /// once its motors arrive; a groove sweeps with the heads, a chorus opens with every band on and
    /// then chases the floods, a calm verse of a fast song and the blackout between songs are dark, and
    /// the bands hold their colour half a second after the IR goes.
    /// </summary>
    private static void CheckWristbands(Action<bool, FormattableString> expect)
    {
        string? bad = null;
        foreach (var venue in StadiumCatalog.All)
            for (int seed = 1; seed <= 60 && bad == null; seed++)
            {
                var fx = new StagePlan(ConcertPlanner.Plan(venue, seed)).Patch.Fixtures;
                int heads = fx.Count(f => f.Type.Kind == FixtureKind.IrHead), floods = fx.Count(f => f.Type.Kind == FixtureKind.IrFlood);
                if (heads < 4 || floods < 4 || heads + floods > Wristbands.Max || fx.Count(f => f.Type.Kind == FixtureKind.Wristbands) != 1)
                    bad = FormattableString.Invariant($"{venue.Name} seed {seed}: {heads} heads, {floods} floods");
            }
        expect(bad == null, $"every venue's rig patches 4+ IR heads, 4+ IR floods (at most {Wristbands.Max} emitters) and one transmitter{(bad != null ? ": " + bad : "")}");

        foreach (int seed in new[] { 7, 3 })
        {
            var e = ConcertPlanner.Plan(StadiumCatalog.Geneva, seed);
            var pl = new StagePlan(e);
            var desk = new LightDesk(pl);
            var p = pl.Patch;
            var bands = new Wristbands(p);
            Fixture[] Of(FixtureKind k) => p.Fixtures.Where(f => f.Type.Kind == k).ToArray();
            float On(FixtureKind k) => Of(k).Sum(f => p.Get01(f, Attr.Dimmer));
            MusicMoment At(ShowSection s, int bar) => new(s, bar * 4f + 0.2f, 0.5f, 0.8f, bar, false, 0f);

            desk.Music = At(ShowSection.Groove, 3);
            desk.Write(100);
            float heads = On(FixtureKind.IrHead);
            // a groove's head aimed where the desk meant it: step the motors until they arrive
            for (int i = 0; i < 300; i++) bands.Step(1f / 60f, Transform3D.Identity);
            var head = Of(FixtureKind.IrHead)[0];
            var dir = ConcertRig.Direction(head, (p.Get16(head, Attr.Pan, Attr.PanFine) - 0.5f) * head.Type.PanRange, (p.Get16(head, Attr.Tilt, Attr.TiltFine) - 0.5f) * head.Type.TiltRange);
            var beam = new Vector3(bands.Emitters[1].X, bands.Emitters[1].Y, bands.Emitters[1].Z);
            float down = dir.Y;
            expect(heads > 3f && bands.Count >= 4 && beam.AngleTo(dir) < 0.02f && down < -0.1f,
                $"set {seed} ({e.Layout}): a groove sweeps the IR heads ({heads:F1} on, {bands.Count} lit), aimed down into the crowd ({Mathf.RadToDeg(dir.AngleTo(Vector3.Down)):F0}° off vertical) as the motors arrive");

            desk.Music = At(ShowSection.Chorus, 0);
            desk.Write(100);
            float all = On(FixtureKind.Wristbands);
            desk.Music = At(ShowSection.Chorus, 5);
            desk.Write(100);
            float flood = On(FixtureKind.IrFlood);
            expect(all > 0.9f && flood > 0.9f, $"set {seed}: a chorus opens with every band on ({all:F2}), then chases the floods ({flood:F2})");

            desk.Music = At(ShowSection.Peak, 3) with { SinceDrop = 1f };
            desk.Write(100);
            bool drop = On(FixtureKind.Wristbands) > 0.9f && Wristbands.EffectOf(p.Get(Of(FixtureKind.Wristbands)[0], 4)) == Wristbands.Solid;
            desk.Music = null;
            desk.HeldSection = ShowSection.Blackout;
            desk.Write(100);
            float dark = On(FixtureKind.IrHead) + On(FixtureKind.IrFlood) + On(FixtureKind.Wristbands);
            bands.Step(0.3f, Transform3D.Identity);
            int held = bands.Count;
            float heldAll = bands.All.W;
            bands.Step(0.3f, Transform3D.Identity);
            expect(drop && dark == 0f && held > 0 && bands.Count == 0 && bands.All.W == 0f,
                $"set {seed}: the drop lights every band; between songs every emitter is off ({dark:F2}), the bands holding 0.3 s ({held} cones) and dark at 0.6 s ({bands.Count}, all {heldAll:F2} -> {bands.All.W:F2})");
            if (e.Genre != Genre.Ballad && e.Bpm >= 90f)
            {
                desk.HeldSection = null;
                desk.Music = At(ShowSection.Calm, 3);
                desk.Write(100);
                expect(On(FixtureKind.IrHead) + On(FixtureKind.IrFlood) + On(FixtureKind.Wristbands) == 0f, $"set {seed}: a fast song's calm verse leaves the bands dark");
            }
        }
    }

    /// <summary>Which screens the desk gives the camera (#2597): a lone centre wall in some big moments, every screen under a held effect.</summary>
    private static void CheckScreens(Action<bool, FormattableString> expect)
    {
        var events = Enumerable.Range(1, 300).Select(n => ConcertPlanner.Plan(StadiumCatalog.Geneva, n)).Where(x => x.Genre is not (Genre.Jazz or Genre.Ballad)).ToArray();
        static (LightDesk Desk, Func<int> OnCamera, int Screens, DmxPatch Patch) Rig(ConcertEvent e)
        {
            var pl = new StagePlan(e);
            var screens = pl.Patch.Fixtures.Where(f => f.Group == RigGroup.Screens).ToArray();
            GD.Print($"[concertcheck] screens of {e.Screens}: {string.Join(", ", screens.Select(f => FormattableString.Invariant($"{f.ScreenSize.X:F1}x{f.ScreenSize.Y:F1}")))}");
            // lit and on the camera clip, as the rig reads it
            return (new LightDesk(pl), () => screens.Count(f => pl.Patch.Get(f, f.Type.Offset(Attr.Clip)) / 32 == LightDesk.CameraClip && pl.Patch.Get01(f, Attr.Dimmer) > 0.05f), screens.Length, pl.Patch);
        }
        static MusicMoment At(ShowSection s, int startBar) => new(s, startBar * 4f + 0.2f, 0.5f, 0.8f, 0, false, 0f, SectionStartBar: startBar);

        var (desk, camera, _, patch) = Rig(events.First(x => x.Screens == ScreenSet.Center));
        int Film(ShowSection s, int startBar)
        {
            desk.Music = At(s, startBar);
            desk.Write(100);
            return camera();
        }
        int choruses = 0, grooves = 0;
        for (int k = 1; k <= 40; k++)
        {
            choruses += Film(ShowSection.Chorus, k * 4);
            grooves += Film(ShowSection.Groove, k * 4);
        }
        expect(choruses is > 8 and < 32 && grooves == 0, $"a lone centre wall films about half of the choruses' openings ({choruses} of 40), no groove ({grooves})");
        // no snare pop while the wall films (the pop would hold its effect off to the end of the bar), the usual ones otherwise
        var strobes = patch.Fixtures.Where(f => f.Group == RigGroup.Strobes).ToArray();
        int popsFilmed = 0, popsElse = 0, bare = 0;
        for (int k = 1; k <= 40; k++)
        {
            desk.Music = At(ShowSection.Chorus, k * 4) with { Snare = 0.9f, HasBands = true };
            desk.Write(100);
            bool popped = strobes.Any(f => patch.Get01(f, Attr.Dimmer) > 0.5f);
            if (camera() > 0) popsFilmed += popped ? 1 : 0;
            else { bare++; popsElse += popped ? 1 : 0; }
        }
        expect(strobes.Length == 0 || popsFilmed == 0 && popsElse == bare, $"no snare pop while it films ({popsFilmed}), the others pop ({popsElse} of {bare}, {strobes.Length} strobes)");
        desk.ScreenHeld = true;
        int held = Film(ShowSection.Groove, 4);
        desk.HeldSection = ShowSection.Blackout;
        int black = Film(ShowSection.Groove, 4);
        desk.HeldSection = null;
        desk.ScreenHeld = false;
        expect(held == 1 && black == 0 && Film(ShowSection.Groove, 4) == 0, $"a held effect puts it on camera ({held}), not between songs ({black}); released, its graphics again");

        // a stage whose centre wall is a wide one (a low roof's narrow wall counts as a side screen)
        var mixed = events.First(x => x.Screens == ScreenSet.CenterAndSides && new StagePlan(x).Patch.Fixtures.Any(f => f.Group == RigGroup.Screens && f.ScreenSize.X >= 15f));
        int wide = new StagePlan(mixed).Patch.Fixtures.Count(f => f.Group == RigGroup.Screens && f.ScreenSize.X >= 15f);
        var (both, onSides, n, mixedPatch) = Rig(mixed);
        var patches = mixedPatch.Fixtures;
        desk = both;
        camera = onSides;
        // side screens film every big moment: no snare pop in its bars, the usual ones outside them
        bool Pops(ShowSection s, int startBar, int bar)
        {
            desk.Music = At(s, startBar) with { Beat = (startBar + bar) * 4f + 0.2f, SectionBar = bar, Snare = 0.9f, HasBands = true };
            desk.Write(100);
            return patches.Where(f => f.Group == RigGroup.Strobes).Any(f => mixedPatch.Get01(f, Attr.Dimmer) > 0.5f);
        }
        int opening = 0, later = 0, plain = 0;
        for (int k = 1; k <= 20; k++)
        {
            opening += Pops(ShowSection.Chorus, k * 8, 0) ? 1 : 0;
            later += Pops(ShowSection.Chorus, k * 8, 6) ? 1 : 0;
            plain += Pops(ShowSection.Groove, k * 8, 0) ? 1 : 0;
        }
        expect(opening == 0 && later == 20 && plain == 20, $"with side screens: no snare pop as a chorus comes in ({opening} of 20), pops later in it ({later}) and in a groove ({plain})");
        int chorus = Enumerable.Range(1, 8).Max(k => Film(ShowSection.Chorus, k * 4)), groove = Film(ShowSection.Groove, 4), calm = Film(ShowSection.Calm, 4);
        desk.ScreenHeld = true;
        int all = Film(ShowSection.Groove, 4);
        expect(chorus == n - wide && groove == n - wide && calm == n && all == n,
            $"with side screens: they film groove and chorus ({groove}, {chorus}), every screen a calm verse ({calm} of {n}) and a held effect ({all})");
    }

    private static string Fmt(Dictionary<ShowSection, float> d) =>
        string.Join(", ", d.Select(kv => FormattableString.Invariant($"{kv.Key} {kv.Value:F1}")));
}

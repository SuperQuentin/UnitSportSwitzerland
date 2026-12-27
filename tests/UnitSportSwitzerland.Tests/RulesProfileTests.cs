using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using UnitSport.World;
using UnitSport.World.Rules;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The rules profile (#2216, Ontario P4 of #2183): the table, the leaf's stored profile (old leaves Swiss, Swiss bytes
/// unchanged), the build's decision from boundaries and its stamping pass, and the civil zones' maths.
/// </summary>
[Collection(Collection)]
public class RulesProfileTests
{
    /// <summary><see cref="PlaceRules"/> is static: the tests that set it run one at a time.</summary>
    public const string Collection = "PlaceRules";

    private static GlobalPos At(double lat, double lon) => GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(new Geodetic(lat, lon, 250)));

    private const double LondonLat = 42.9849, LondonLon = -81.2453;

    // ------------------------------------------------------------------ the table

    [Fact]
    public void Every_row_is_at_its_id_and_parses_by_name()
    {
        for (int i = 0; i < RulesProfile.All.Count; i++)
        {
            var p = RulesProfile.All[i];
            Assert.Equal(i, (int)p.Id);
            Assert.Same(p, RulesProfile.Of(p.Id));
            Assert.Same(p, RulesProfile.Of((byte)i));
            Assert.True(RulesProfile.TryParse(p.Name.ToUpperInvariant(), out var id));
            Assert.Equal(p.Id, id);
            Assert.True(RulesProfile.TryParse(i.ToString(System.Globalization.CultureInfo.InvariantCulture), out id));
            Assert.Equal(p.Id, id);
        }
        Assert.Equal(RulesProfile.All.Count, RulesProfile.All.Select(p => p.Name).Distinct().Count());
        Assert.False(RulesProfile.TryParse("quebec", out _));
    }

    [Fact]
    public void A_missing_or_unknown_profile_is_Switzerland()
    {
        Assert.Equal(RulesProfileId.Switzerland, default(RulesProfileId));
        Assert.Same(RulesProfile.Switzerland, RulesProfile.Of((byte)0));
        // a leaf from a newer build, with a profile this one does not know
        Assert.Same(RulesProfile.Switzerland, RulesProfile.Of((byte)200));
    }

    [Fact]
    public void Airport_signs_have_a_look_of_their_own_in_each_profile()
    {
        Assert.Equal(AirportSignLook.DarkPanel, RulesProfile.Switzerland.AirportSigns);
        Assert.Equal(AirportSignLook.YellowPanel, RulesProfile.Ontario.AirportSigns);
    }

    [Fact]
    public void Switzerland_is_every_rule_the_game_had_before_profiles()
    {
        var ch = RulesProfile.Switzerland;
        Assert.Equal(SignalHeadSide.NearSide, ch.SignalHeads);
        Assert.False(ch.RightTurnOnRed);
        Assert.Equal(MinorFourWayControl.PriorityToRight, ch.MinorFourWay);
        Assert.Equal(CentreLineColour.White, ch.CentreLine);
        Assert.Equal(SignSet.SwissSsv, ch.Signs);
        Assert.Equal(MarkingSet.SwissSsv, ch.Markings);
        Assert.Equal(HouseCatalogue.Swiss, ch.Houses);
        Assert.Same(CivilZone.Zurich, ch.Zone);
        Assert.False(ch.SlabGuards);
        // OsmSpeed's CH:* values
        Assert.Equal(50, RulesProfile.ImplicitSpeed("CH:urban"));
        Assert.Equal(80, RulesProfile.ImplicitSpeed("CH:rural"));
        Assert.Equal(100, RulesProfile.ImplicitSpeed("CH:trunk"));
        Assert.Equal(120, RulesProfile.ImplicitSpeed("CH:motorway"));
    }

    [Fact]
    public void Ontario_has_its_own_row()
    {
        var on = RulesProfile.Ontario;
        Assert.Equal(SignalHeadSide.FarSide, on.SignalHeads);
        Assert.True(on.RightTurnOnRed);
        Assert.Equal(MinorFourWayControl.FirstToArrive, on.MinorFourWay);
        Assert.Equal(CentreLineColour.Yellow, on.CentreLine);
        Assert.Equal(SignSet.OntarioOtm, on.Signs);
        Assert.Equal(MarkingSet.OntarioOtm, on.Markings);
        Assert.True(on.SlabGuards);
        Assert.Equal(HouseCatalogue.Ontario, on.Houses);
        Assert.Equal("America/Toronto", on.Zone.Iana);
        Assert.Equal(50, RulesProfile.ImplicitSpeed("CA:ON:urban"));
        Assert.Equal(80, RulesProfile.ImplicitSpeed("CA:ON:rural"));
        Assert.Null(RulesProfile.ImplicitSpeed("CA:ON"));
        Assert.Null(RulesProfile.ImplicitSpeed("CH:urbanx"));
        Assert.Null(RulesProfile.ImplicitSpeed("50"));
    }

    // ------------------------------------------------------------------ the zones

    /// <summary>SwissTime's rule before #2216, kept here to hold <see cref="CivilZone.Zurich"/> to it.</summary>
    private static bool OldSwissSummer(DateTime utc)
    {
        static DateTime LastSunday(int y, int m)
        {
            var last = new DateTime(y, m, DateTime.DaysInMonth(y, m), 0, 0, 0, DateTimeKind.Utc);
            return last.AddDays(-(int)last.DayOfWeek);
        }
        return utc >= LastSunday(utc.Year, 3).AddHours(1) && utc < LastSunday(utc.Year, 10).AddHours(1);
    }

    [Fact]
    public void Zurich_is_SwissTime_as_it_was()
    {
        for (var utc = new DateTime(2024, 1, 1, 0, 30, 0, DateTimeKind.Utc); utc.Year < 2031; utc = utc.AddMinutes(97))
        {
            Assert.Equal(OldSwissSummer(utc), CivilZone.Zurich.InSummerTime(utc));
            Assert.Equal(OldSwissSummer(utc) ? 2 : 1, SwissTime.Offset(utc));
        }
        for (var d = new DateOnly(2026, 1, 1); d.Year < 2028; d = d.AddDays(3))
            for (double h = 0; h < 24; h += 0.75)
            {
                var local = d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(h);
                var summer = local.AddHours(-2);
                var old = OldSwissSummer(summer) ? summer : local.AddHours(-1);
                Assert.Equal(old, SwissTime.ToUtc(d, h));
            }
    }

    [Theory]
    // 2027: summer time from Sunday 14 March 02:00 EST (07:00 UTC) to Sunday 7 November 02:00 EDT (06:00 UTC)
    [InlineData(2027, 3, 14, 6, 59, -300)]
    [InlineData(2027, 3, 14, 7, 0, -240)]
    [InlineData(2027, 11, 7, 5, 59, -240)]
    [InlineData(2027, 11, 7, 6, 0, -300)]
    // 2026: 8 March to 1 November
    [InlineData(2026, 3, 8, 7, 0, -240)]
    [InlineData(2026, 11, 1, 6, 0, -300)]
    [InlineData(2026, 7, 15, 12, 0, -240)]
    [InlineData(2026, 12, 12, 12, 0, -300)]
    public void Toronto_changes_on_the_North_American_dates(int y, int mo, int d, int h, int mi, int offset)
    {
        var utc = new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Utc);
        Assert.Equal(offset, CivilZone.Toronto.OffsetMinutes(utc));
        Assert.Equal(offset == -240 ? "EDT" : "EST", CivilZone.Toronto.Abbrev(utc));
    }

    [Fact]
    public void Toronto_wall_hours_turn_to_UTC_and_back()
    {
        var z = CivilZone.Toronto;
        Assert.Equal(new DateTime(2027, 7, 15, 16, 0, 0, DateTimeKind.Utc), z.ToUtc(new DateOnly(2027, 7, 15), 12));
        Assert.Equal(new DateTime(2027, 1, 15, 17, 0, 0, DateTimeKind.Utc), z.ToUtc(new DateOnly(2027, 1, 15), 12));
        // the hour the spring change skips reads as standard time: 02:30 EST is 03:30 EDT
        var gap = z.ToUtc(new DateOnly(2027, 3, 14), 2.5);
        Assert.Equal(new DateTime(2027, 3, 14, 7, 30, 0, DateTimeKind.Utc), gap);
        Assert.Equal(3.5, z.ToLocal(gap).TimeOfDay.TotalHours, 9);
        // the hour the autumn change repeats is its first, summer-time, occurrence
        Assert.Equal(new DateTime(2027, 11, 7, 5, 30, 0, DateTimeKind.Utc), z.ToUtc(new DateOnly(2027, 11, 7), 1.5));
        for (var d = new DateOnly(2026, 1, 1); d.Year < 2029; d = d.AddDays(5))
            for (double h = 0; h < 24; h += 1.25)
            {
                var utc = z.ToUtc(d, h);
                var back = z.ToLocal(utc);
                if (back.Date == d.ToDateTime(TimeOnly.MinValue).Date && Math.Abs(back.TimeOfDay.TotalHours - h) < 1e-9) continue;
                // only the skipped spring hour may come back otherwise
                Assert.True(z.InSummerTime(utc) && d.Month == 3 && h >= 2 && h < 3, $"{d} {h}: {back}");
            }
    }

    /// <summary>The host's zone database, where it has one: on Windows through ICU, none under invariant globalisation.</summary>
    private static TimeZoneInfo? Host(string iana)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(iana); }
        catch (TimeZoneNotFoundException) { return null; }
        catch (InvalidTimeZoneException) { return null; }
    }

    [Theory]
    [InlineData("Europe/Zurich")]
    [InlineData("America/Toronto")]
    public void The_rules_agree_with_the_hosts_zone_database(string iana)
    {
        var zone = iana == "Europe/Zurich" ? CivilZone.Zurich : CivilZone.Toronto;
        if (Host(iana) is not { } tz) return; // no database here: the rules are all there is, which is the point
        for (var utc = new DateTime(2024, 1, 1, 0, 15, 0, DateTimeKind.Utc); utc.Year < 2031; utc = utc.AddMinutes(53))
            Assert.Equal((int)tz.GetUtcOffset(utc).TotalMinutes, zone.OffsetMinutes(utc));
    }

    // ------------------------------------------------------------------ the clock's face

    [Fact]
    public void A_civil_face_turns_the_Swiss_hour_into_Toronto_time()
    {
        var face = ClockZone.Of(CivilZone.Toronto);
        Assert.False(face.IsSwiss);
        Assert.Equal("Toronto time", face.Label);
        Assert.True(ClockZone.Of(CivilZone.Zurich).IsSwiss);
        // 18:00 CEST is 16:00 UTC is 12:00 EDT; 18:00 CET is 17:00 UTC is 12:00 EST
        var july = new DateOnly(2027, 7, 15);
        var january = new DateOnly(2027, 1, 15);
        Assert.Equal(12, face.FromSwiss(18, july), 9);
        Assert.Equal(12, face.FromSwiss(18, january), 9);
        Assert.Equal(18, face.ToSwiss(12, july), 9);
        Assert.Equal(18, face.ToSwiss(12, january), 9);
        // past Swiss midnight it is still the evening before in Toronto
        Assert.Equal(18.5, face.FromSwiss(0.5, july), 9);
        Assert.Equal(0.5, face.ToSwiss(18.5, july), 9);
        Assert.Equal("12:00 Toronto time (18:00 Swiss time)", TimeCommand.Describe(18, face, july));
        // between the two countries' changes (Toronto on summer time from 14 March, Switzerland from 28 March) the gap is 5 h
        Assert.Equal(7, face.FromSwiss(12, new DateOnly(2027, 3, 20)), 9);
    }

    [Fact]
    public void Round_trips_hold_on_every_day_but_the_changes()
    {
        var face = ClockZone.Of(CivilZone.Toronto);
        // the gap between the two clocks, in hours, at noon UTC of a day
        static int Gap(DateOnly d)
        {
            var noon = d.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
            return CivilZone.Toronto.OffsetMinutes(noon) - CivilZone.Zurich.OffsetMinutes(noon);
        }
        int checkedDays = 0;
        for (var d = new DateOnly(2026, 1, 1); d.Year < 2028; d = d.AddDays(1))
        {
            // an hour past Swiss midnight lands on the next day: where the gap changes in between, a day alone cannot say which
            if (Gap(d.AddDays(-1)) != Gap(d.AddDays(2))) continue;
            checkedDays++;
            for (double h = 0; h < 24; h += 0.5)
                Assert.Equal(h, face.FromSwiss(face.ToSwiss(h, d), d), 6);
        }
        Assert.True(checkedDays > 700);
    }

    [Fact]
    public void The_zone_where_one_stands_comes_from_the_leafs_profile()
    {
        var london = At(LondonLat, LondonLon);
        var geneva = At(46.2044, 6.1432);
        Assert.Equal(ClockZone.Of(CivilZone.Toronto), LocalHours.ZoneAt(london, realSun: true, RulesProfileId.Ontario));
        // with no profile known (the fill, a leaf not read yet): the nautical zone, as before #2216
        Assert.Equal(new ClockZone(-5), LocalHours.ZoneAt(london, realSun: true, null));
        // the fixed sun is Switzerland's everywhere, its hours too
        Assert.True(LocalHours.ZoneAt(london, realSun: false, RulesProfileId.Ontario).IsSwiss);
        Assert.True(LocalHours.ZoneAt(geneva, realSun: true, RulesProfileId.Switzerland).IsSwiss);
        Assert.True(LocalHours.ZoneAt(geneva, realSun: true, null).IsSwiss);
    }

    [Fact]
    public void PlaceRules_reads_the_leaf_under_a_place()
    {
        var london = At(LondonLat, LondonLon);
        var leaf = CubeKey.FromEcef(london.ToEcef(), PlaceRules.LeafLevel);
        var before = (PlaceRules.Leaves, PlaceRules.Override);
        try
        {
            PlaceRules.Leaves = null;
            PlaceRules.Override = null;
            Assert.Null(PlaceRules.KnownAt(london));
            Assert.Same(RulesProfile.Switzerland, PlaceRules.At(london));

            PlaceRules.Leaves = k => k == leaf ? RulesProfileId.Ontario : null;
            Assert.Equal(RulesProfileId.Ontario, PlaceRules.KnownAt(london));
            Assert.Same(RulesProfile.Ontario, PlaceRules.At(london));
            Assert.Equal(ClockZone.Of(CivilZone.Toronto), LocalHours.ZoneAt(london, realSun: true));
            // a place on another leaf knows nothing
            Assert.Null(PlaceRules.KnownAt(At(LondonLat + 0.05, LondonLon)));

            PlaceRules.Override = RulesProfileId.Ontario;
            Assert.Same(RulesProfile.Ontario, PlaceRules.At(At(46.95, 7.44)));
        }
        finally
        {
            (PlaceRules.Leaves, PlaceRules.Override) = before;
        }
    }

    /// <summary>
    /// #2367, #2403: the street's and the venues' language comes from the place's profile. Read at the Swiss rule alone, London
    /// (west of E 2'570'000 in LV95 notation) would be Romandie: its leaf's Ontario profile makes it English.
    /// </summary>
    [Fact]
    public void PlaceRules_language_is_the_places_profile()
    {
        var london = At(LondonLat, LondonLon);
        var leaf = CubeKey.FromEcef(london.ToEcef(), PlaceRules.LeafLevel);
        var before = (PlaceRules.Leaves, PlaceRules.Override);
        try
        {
            PlaceRules.Override = null;
            PlaceRules.Leaves = null;
            Assert.Equal(StreetLanguage.French, PlaceRules.LanguageAt(london));   // the old fall-back: what #2367 fixed
            PlaceRules.Leaves = k => k == leaf ? RulesProfileId.Ontario : null;
            Assert.Equal(StreetLanguage.English, PlaceRules.LanguageAt(london));
            // Switzerland keeps its regions: Lausanne, Zurich, Lugano
            Assert.Equal(StreetLanguage.French, PlaceRules.LanguageAt(At(46.5197, 6.6323)));
            Assert.Equal(StreetLanguage.German, PlaceRules.LanguageAt(At(47.3769, 8.5417)));
            Assert.Equal(StreetLanguage.Italian, PlaceRules.LanguageAt(At(46.0037, 8.9511)));
        }
        finally
        {
            (PlaceRules.Leaves, PlaceRules.Override) = before;
        }
    }

    // ------------------------------------------------------------------ the leaf

    private static CubeLeaf Leaf(CubeKey key, RulesProfileId profile = RulesProfileId.Switzerland) => new()
    {
        Key = key,
        Profile = profile,
        Sections = { new LeafSection(LeafKind.Fields, 1, 0, [1, 2, 3, 4, 5]) },
    };

    [Fact]
    public void A_Swiss_leaf_has_the_bytes_it_had_before_profiles()
    {
        var key = CubeKey.FromLatLon(46.2, 6.14, 14);
        var bytes = CubeLeafCodec.Encode(Leaf(key));
        // the old head: magic, version, count, face, level, a reserved zero word, x, y
        Assert.Equal(0, bytes[10]);
        Assert.Equal(0, bytes[11]);
        Assert.Equal(RulesProfileId.Switzerland, CubeLeafCodec.ReadProfile(bytes));
        Assert.Equal(RulesProfileId.Switzerland, CubeLeafCodec.Decode(bytes).Profile);
    }

    [Fact]
    public void The_profile_survives_decode_replace_and_the_content()
    {
        var key = CubeKey.FromLatLon(LondonLat, LondonLon, 14);
        var bytes = CubeLeafCodec.Encode(Leaf(key, RulesProfileId.Ontario));
        Assert.Equal(1, bytes[CubeLeafCodec.ProfileOffset]);
        Assert.Equal(RulesProfileId.Ontario, CubeLeafCodec.Decode(bytes).Profile);
        var replaced = CubeLeafCodec.Replace(bytes, [new LeafSection(LeafKind.Photo, 1, 0, [9])]);
        Assert.Equal(RulesProfileId.Ontario, CubeLeafCodec.ReadProfile(replaced));
        // stamping changes the head alone
        var swiss = CubeLeafCodec.WithProfile(bytes, RulesProfileId.Switzerland);
        Assert.Equal(CubeLeafCodec.Encode(Leaf(key)), swiss);

        var content = new CubeLeafContent
        {
            Key = key,
            Profile = RulesProfileId.Ontario,
            Roads = new RoadTile { Segments = [] },
            Buildings = new BuildingTile { Buildings = [] },
        };
        var back = CubeLeafContent.Decode(content.Encode());
        Assert.Equal(RulesProfileId.Ontario, back.Profile);
        Assert.Equal(RulesProfileId.Ontario, back.Roads!.Profile);
        Assert.Equal(RulesProfileId.Ontario, back.Buildings!.Profile);
        Assert.Equal(RulesProfileId.Ontario, back.Roads.WithId(new TileId(1, 2)).Profile);
    }

    // ------------------------------------------------------------------ the build's decision

    /// <summary>A square of latitude and longitude round London, ±0.5°, with a hole ±0.1° round 43.4 N, 81.25 W.</summary>
    private static RulesBoundary Square() => new(RulesProfileId.Ontario, "test",
    [
        [42.5, -81.75, 42.5, -80.75, 43.5, -80.75, 43.5, -81.75],
        [43.3, -81.35, 43.3, -81.15, 43.5, -81.15, 43.5, -81.35],
    ]);

    [Fact]
    public void A_boundary_holds_by_the_even_odd_rule()
    {
        var b = Square();
        Assert.True(b.Contains(LondonLat, LondonLon));
        Assert.False(b.Contains(43.4, -81.25)); // in the hole
        Assert.False(b.Contains(42.4, -81.25));
        Assert.False(b.Contains(46.95, 7.44));
    }

    [Fact]
    public void A_boundary_file_reads_back()
    {
        string path = Path.Combine(Path.GetTempPath(), $"rules-boundary-{Guid.NewGuid():N}.json");
        try
        {
            Square().Save(path);
            var back = RulesBoundary.Load(path);
            Assert.Equal(RulesProfileId.Ontario, back.Profile);
            Assert.Equal("test", back.Source);
            Assert.Equal(Square().Rings.Select(r => r.ToList()), back.Rings.Select(r => r.ToList()));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_leaf_takes_Switzerland_first_then_the_boundaries_else_none()
    {
        var p = new LeafProfiles([Square()], (lat, lon) => Math.Abs(lat - 46.8) < 1 && Math.Abs(lon - 8.2) < 2);
        Assert.Equal((RulesProfileId.Ontario, LeafProfiles.Why.Boundary), p.Decide(CubeKey.FromLatLon(LondonLat, LondonLon, 14)));
        Assert.Equal((RulesProfileId.Switzerland, LeafProfiles.Why.Switzerland), p.Decide(CubeKey.FromLatLon(46.95, 7.44, 14)));
        // Paris: in no boundary, Swiss rules (what a missing profile means)
        Assert.Equal((RulesProfileId.Switzerland, LeafProfiles.Why.Unclaimed), p.Decide(CubeKey.FromLatLon(48.86, 2.35, 14)));
    }

    [Fact]
    public void Ontario_from_OSM_holds_London_and_not_its_neighbours()
    {
        const string file = "E:/UnitSportSwitzerland/data/ontario/boundary/ontario-admin4.json";
        if (!File.Exists(file)) return; // the extracted boundary is data, not in the repo (docs/notes/world/rules-profile.md)
        var on = RulesBoundary.Load(file);
        Assert.Equal(RulesProfileId.Ontario, on.Profile);
        Assert.True(on.Contains(LondonLat, LondonLon));
        Assert.True(on.Contains(43.6532, -79.3832));  // Toronto
        Assert.True(on.Contains(45.4215, -75.6972));  // Ottawa
        Assert.True(on.Contains(42.3149, -83.0364));  // Windsor
        Assert.False(on.Contains(42.3314, -83.0458)); // Detroit, across the river from Windsor
        Assert.False(on.Contains(42.8864, -78.8784)); // Buffalo
        Assert.False(on.Contains(45.5017, -73.5673)); // Montreal
        Assert.False(on.Contains(46.95, 7.44));        // Bern
    }

    [Fact]
    public void The_stamping_pass_sets_heads_and_the_manifest_lists_them()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"rules-region-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var london = CubeKey.FromLatLon(LondonLat, LondonLon, 14);
            var outside = CubeKey.FromLatLon(42.30, LondonLon, 14);
            var bundles = new[] { london, outside }.GroupBy(k => k.AncestorAt(9));
            var before = new Dictionary<CubeKey, byte[]>();
            foreach (var g in bundles)
            {
                var tiles = g.OrderBy(k => k.Y).ThenBy(k => k.X).Select(k => (k, CubeLeafCodec.Encode(Leaf(k)))).ToList();
                foreach (var (k, b) in tiles) before[k] = b;
                CubeBundle.Write(Path.Combine(dir, CubeBundle.LeafFileName(g.Key)), g.Key, tiles, CubeBundle.LeafMagic);
            }

            var stats = new LeafProfiles([Square()]).Stamp(dir, 2);
            Assert.Equal(2, stats.Leaves);
            Assert.Equal(1, stats.Changed);
            Assert.Equal(1, stats.Unclaimed);

            var after = Directory.EnumerateFiles(dir, "*.cubl").SelectMany(f => CubeBundle.ReadAllEntries(f)).ToDictionary(e => e.Key, e => e.Bytes);
            Assert.Equal(RulesProfileId.Ontario, CubeLeafCodec.ReadProfile(after[london]));
            Assert.Equal(before[outside], after[outside]);
            // only the head's byte moved
            Assert.Equal(CubeLeafCodec.WithProfile(before[london], RulesProfileId.Ontario), after[london]);

            // a second pass changes nothing
            Assert.Equal(0, new LeafProfiles([Square()]).Stamp(dir, 2).Changed);

            var manifest = LeafWriter.WriteManifest(dir, 14, 9, ["test"]);
            Assert.Equal(["ontario"], manifest.Profiles);
            Assert.Equal("ontario", manifest.Tiles.Single(t => t.Key == london.ToString()).Profile);
            Assert.Null(manifest.Tiles.Single(t => t.Key == outside.ToString()).Profile);
            var json = File.ReadAllText(Path.Combine(dir, CubeManifest.FileName));
            var read = CubeManifest.FromJson(json);
            Assert.Equal(RulesProfileId.Ontario, read.Tiles.Single(t => t.Key == london.ToString()).ProfileId);
            Assert.Equal(RulesProfileId.Switzerland, read.Tiles.Single(t => t.Key == outside.ToString()).ProfileId);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void A_Swiss_manifest_says_nothing_of_profiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"rules-swiss-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var bern = CubeKey.FromLatLon(46.95, 7.44, 14);
            CubeBundle.Write(Path.Combine(dir, CubeBundle.LeafFileName(bern.AncestorAt(9))), bern.AncestorAt(9),
                [(bern, CubeLeafCodec.Encode(Leaf(bern)))], CubeBundle.LeafMagic);
            LeafWriter.WriteManifest(dir, 14, 9, ["test"]);
            string json = File.ReadAllText(Path.Combine(dir, CubeManifest.FileName));
            Assert.DoesNotContain("profile", json);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}

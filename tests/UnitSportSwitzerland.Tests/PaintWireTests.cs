using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The paint arena's wire format (#2408 phase 2, src/PaintArena/PaintWire.cs, linked in): round trips, bounds, and input that must be refused.</summary>
public class PaintWireTests
{
    private static readonly ArenaLayout Dorf = ArenaLayout.Dorfplatz();

    private static Random Rng(int seed = 3) => new(seed);

    private static PackedSplat RandomSplat(Random r) => new(
        r.Next(PaintPoint.MinX, PaintPoint.MaxX + 1), r.Next(PaintPoint.MinY, PaintPoint.MaxY + 1), r.Next(PaintPoint.MinZ, PaintPoint.MaxZ + 1),
        (PaintKind)r.Next(8), r.Next(2) == 0 ? PaintTeam.A : PaintTeam.B);

    [Fact]
    public void Splats_at_the_extreme_corners_of_the_range_round_trip_and_keep_their_seed()
    {
        var buf = new byte[PaintWire.SplatHeader + 8 * PaintWire.SplatSize];
        var corners = new List<PackedSplat>();
        foreach (int x in new[] { PaintPoint.MinX, PaintPoint.MaxX })
            foreach (int y in new[] { PaintPoint.MinY, PaintPoint.MaxY })
                foreach (int z in new[] { PaintPoint.MinZ, PaintPoint.MaxZ })
                    corners.Add(new PackedSplat(x, y, z, PaintKind.Burst, PaintTeam.B));
        int len = PaintWire.PackSplats(1, 0, corners.ToArray(), buf);
        Assert.True(len > 0);
        Assert.True(PaintWire.TrySplats(buf.AsSpan(0, len), out _, out _, out int n));
        Assert.Equal(8, n);
        for (int i = 0; i < n; i++)
        {
            Assert.Equal(corners[i], PaintWire.SplatAt(buf, i));
            Assert.Equal(PaintWire.SeedOf(corners[i]), PaintWire.SeedOf(PaintWire.SplatAt(buf, i)));
        }
        Assert.Equal(new PaintPoint(PaintPoint.MinX, PaintPoint.MinY, PaintPoint.MinZ), PaintPoint.FromBits(new PaintPoint(PaintPoint.MinX, PaintPoint.MinY, PaintPoint.MinZ).Bits()));
        Assert.Equal(new PaintPoint(PaintPoint.MaxX, PaintPoint.MaxY, PaintPoint.MaxZ), PaintPoint.FromBits(new PaintPoint(PaintPoint.MaxX, PaintPoint.MaxY, PaintPoint.MaxZ).Bits()));
    }

    [Fact]
    public void A_splat_is_five_bytes_and_round_trips_with_the_same_seed()
    {
        var r = Rng();
        Span<byte> b = stackalloc byte[5];
        for (int i = 0; i < 2000; i++)
        {
            var s = RandomSplat(r);
            Assert.Equal(5, PaintWire.Pack(s, b));
            Assert.True(PaintWire.TryUnpack(b, out PackedSplat back));
            Assert.Equal(s, back);
            Assert.Equal(s.ToSplat(), back.ToSplat());
        }
    }

    [Fact]
    public void The_radius_comes_from_the_kind_and_the_seed_from_the_bits()
    {
        Assert.Equal(35, PaintWire.RadiusCm(PaintKind.Drip));
        Assert.Equal(80, PaintWire.RadiusCm(PaintKind.Impact));
        Assert.Equal(250, PaintWire.RadiusCm(PaintKind.Burst));
        Assert.Equal(130, PaintWire.RadiusCm(PaintKind.Charge0));
        Assert.Equal(230, PaintWire.RadiusCm(PaintKind.Charge3));
        Assert.True(PaintWire.RadiusCm(PaintKind.Charge1) < PaintWire.RadiusCm(PaintKind.Charge2));
        var a = new PackedSplat(100, 0, 200, PaintKind.Impact, PaintTeam.A);
        Assert.Equal(PaintWire.SeedOf(a), PaintWire.SeedOf(a with { }));
        var seeds = new HashSet<ushort>();
        var r = Rng();
        for (int i = 0; i < 300; i++) seeds.Add(PaintWire.SeedOf(RandomSplat(r)));
        Assert.True(seeds.Count > 250, "the hash should spread");
        Assert.NotEqual(PaintWire.SeedOf(a), PaintWire.SeedOf(a with { Team = PaintTeam.B }));
    }

    [Fact]
    public void Splats_clamp_to_the_range_and_refuse_no_team_and_a_short_buffer()
    {
        Span<byte> b = stackalloc byte[5];
        var far = PackedSplat.At(new Vector3(500f, 90f, -900f), PaintKind.Drip, PaintTeam.A);
        Assert.Equal(PaintPoint.MaxX, far.X); Assert.Equal(PaintPoint.MaxY, far.Y); Assert.Equal(PaintPoint.MinZ, far.Z);
        Assert.Equal(5, PaintWire.Pack(new PackedSplat(99999, -99999, 99999, PaintKind.Burst, PaintTeam.B), b));
        Assert.True(PaintWire.TryUnpack(b, out PackedSplat back));
        Assert.Equal((PaintPoint.MaxX, PaintPoint.MinY, PaintPoint.MaxZ), (back.X, back.Y, back.Z));
        Assert.Equal(0, PaintWire.Pack(new PackedSplat(0, 0, 0, PaintKind.Drip, PaintTeam.None), b));
        Assert.Equal(0, PaintWire.Pack(new PackedSplat(0, 0, 0, PaintKind.Drip, PaintTeam.A), new byte[4]));
    }

    [Fact]
    public void A_splat_of_the_wrong_length_or_with_the_spare_bit_set_is_refused()
    {
        for (int n = 0; n < 12; n++) if (n != 5) Assert.False(PaintWire.TryUnpack(new byte[n], out PackedSplat _));
        Assert.True(PaintWire.TryUnpack(new byte[5], out PackedSplat _));
        Assert.False(PaintWire.TryUnpack(new byte[] { 0, 0, 0, 0, 0x80 }, out PackedSplat _));
    }

    [Fact]
    public void A_batch_round_trips_and_malformed_ones_are_refused_without_allocating_from_the_count()
    {
        var r = Rng();
        var list = new List<PackedSplat>();
        for (int i = 0; i < 40; i++) list.Add(RandomSplat(r));
        var buf = new byte[5 + 40 * 5];
        Assert.Equal(buf.Length, PaintWire.PackSplats(7, 123456u, list.ToArray(), buf));
        Assert.True(PaintWire.TrySplats(buf, out byte match, out uint first, out int count));
        Assert.Equal((7, 123456u, 40), (match, first, count));
        for (int i = 0; i < 40; i++) Assert.Equal(list[i], PaintWire.SplatAt(buf, i));
        Assert.True(PaintWire.TrySplats(buf.AsSpan(0, 5), out _, out _, out count) && count == 0);

        Assert.False(PaintWire.TrySplats(buf.AsSpan(0, 4), out _, out _, out _));              // no header
        Assert.False(PaintWire.TrySplats(buf.AsSpan(0, buf.Length - 1), out _, out _, out _)); // truncated
        var bad = (byte[])buf.Clone();
        bad[5 + 3 * 5 + 4] = 0xFF;                                                            // a spare bit in the fourth splat
        Assert.False(PaintWire.TrySplats(bad, out _, out _, out _));
        var huge = new byte[5 + (PaintWire.MaxBatch + 1) * 5];
        Assert.False(PaintWire.TrySplats(huge, out _, out _, out _));
        Assert.Equal(0, PaintWire.PackSplats(1, 0, new PackedSplat[PaintWire.MaxBatch + 1], new byte[huge.Length]));
        Assert.Equal(0, PaintWire.PackSplats(1, 0, list.ToArray(), new byte[10]));
    }

    [Fact]
    public void Directions_survive_the_octahedral_map_to_a_hair_in_every_octant()
    {
        var r = Rng();
        for (int i = 0; i < 3000; i++)
        {
            var d = new Vector3((float)r.NextDouble() * 2 - 1, (float)r.NextDouble() * 2 - 1, (float)r.NextDouble() * 2 - 1).Normalized();
            PaintWire.EncodeDir(d, out short a, out short b);
            var back = PaintWire.DecodeDir(a, b);
            Assert.True(back.Dot(d) > 0.9995f, $"{d} -> {back}");
            Assert.InRange(back.Length(), 0.999f, 1.001f);
        }
        foreach (var d in new[] { Vector3.Up, Vector3.Down, Vector3.Left, Vector3.Right, Vector3.Forward, Vector3.Back })
        {
            PaintWire.EncodeDir(d, out short a, out short b);
            Assert.True(PaintWire.DecodeDir(a, b).Dot(d) > 0.9999f);
        }
        Assert.InRange(PaintWire.DecodeDir(short.MinValue, short.MinValue).Length(), 0.99f, 1.01f);   // any bits decode to a unit vector
    }

    [Fact]
    public void Every_fixed_message_round_trips_and_refuses_each_wrong_length()
    {
        var muzzle = PaintPoint.At(new Vector3(-12.34f, 1.5f, 7.89f));
        var fire = new FireMsg(65535, muzzle, -32767, 32767, 255, 15);
        var shot = new ShotMsg(7, muzzle, 5, -5, 9);
        var claim = new ClaimMsg(40000, 3, muzzle, 90);
        var vitals = new VitalsMsg(12, 100, 0, 255, true);
        var resync = new ResyncMsg(3, uint.MaxValue);
        var check = new CheckMsg(77, 0xDEADBEEF);
        var down = new DownMsg(2, 5, 123456);
        var up = new UpMsg(5, 3, 654321);
        var hit = new HitTold(1, 70, 999);
        var buf = new byte[32];

        Assert.Equal(PaintWire.FireSize, PaintWire.Pack(fire, buf)); Assert.True(PaintWire.TryUnpack(buf.AsSpan(0, 13), out FireMsg f)); Assert.Equal(fire, f);
        Assert.Equal(PaintWire.ShotSize, PaintWire.Pack(shot, buf)); Assert.True(PaintWire.TryUnpack(buf.AsSpan(0, 11), out ShotMsg sh)); Assert.Equal(shot, sh);
        Assert.Equal(PaintWire.ClaimSize, PaintWire.Pack(claim, buf)); Assert.True(PaintWire.TryUnpack(buf.AsSpan(0, 9), out ClaimMsg cl)); Assert.Equal(claim, cl);
        Assert.Equal(PaintWire.VitalsSize, PaintWire.Pack(vitals, buf)); Assert.True(PaintWire.TryUnpack(buf.AsSpan(0, 6), out VitalsMsg v)); Assert.Equal(vitals, v);
        Assert.Equal(PaintWire.ResyncSize, PaintWire.Pack(resync, buf)); Assert.True(PaintWire.TryUnpack(buf.AsSpan(0, 5), out ResyncMsg rs)); Assert.Equal(resync, rs);
        Assert.Equal(PaintWire.CheckSize, PaintWire.Pack(check, buf)); Assert.True(PaintWire.TryUnpack(buf.AsSpan(0, 8), out CheckMsg ck)); Assert.Equal(check, ck);
        Assert.Equal(PaintWire.DownSize, PaintWire.Pack(down, buf)); Assert.True(PaintWire.TryUnpack(buf.AsSpan(0, 6), out DownMsg dn)); Assert.Equal(down, dn);
        Assert.Equal(PaintWire.UpSize, PaintWire.Pack(up, buf)); Assert.True(PaintWire.TryUnpack(buf.AsSpan(0, 6), out UpMsg u)); Assert.Equal(up, u);
        Assert.Equal(PaintWire.HitSize, PaintWire.Pack(hit, buf)); Assert.True(PaintWire.TryUnpack(buf.AsSpan(0, 4), out HitTold h)); Assert.Equal(hit, h);

        for (int n = 0; n < 24; n++)
        {
            var z = new byte[n];
            if (n != 13) Assert.False(PaintWire.TryUnpack(z, out FireMsg _));
            if (n != 11) Assert.False(PaintWire.TryUnpack(z, out ShotMsg _));
            if (n != 9) Assert.False(PaintWire.TryUnpack(z, out ClaimMsg _));
            if (n != 6) Assert.False(PaintWire.TryUnpack(z, out VitalsMsg _));
            if (n != 5) Assert.False(PaintWire.TryUnpack(z, out ResyncMsg _));
            if (n != 8) Assert.False(PaintWire.TryUnpack(z, out CheckMsg _));
            if (n != 6) Assert.False(PaintWire.TryUnpack(z, out DownMsg _));
            if (n != 6) Assert.False(PaintWire.TryUnpack(z, out UpMsg _));
            if (n != 4) Assert.False(PaintWire.TryUnpack(z, out HitTold _));
        }
        Assert.Equal(0, PaintWire.Pack(fire, new byte[11]));
    }

    [Fact]
    public void Messages_that_name_a_player_that_cannot_exist_or_set_a_spare_bit_are_refused()
    {
        var b = new byte[13];
        PaintWire.Pack(new ShotMsg(7, default, 0, 0, 0), b);
        b[0] = 8;
        Assert.False(PaintWire.TryUnpack(b.AsSpan(0, 11), out ShotMsg _));
        Assert.Equal(0, PaintWire.Pack(new ShotMsg(8, default, 0, 0, 0), b));
        Assert.Equal(0, PaintWire.Pack(new DownMsg(8, 0, 0), b));
        Assert.Equal(0, PaintWire.Pack(new DownMsg(0, 9, 0), b));
        Assert.Equal(0, PaintWire.Pack(new UpMsg(8, 0, 0), b));
        Assert.Equal(0, PaintWire.Pack(new HitTold(8, 0, 0), b));
        Assert.Equal(0, PaintWire.Pack(new ClaimMsg(0, 8, default, 0), b));
        Assert.Equal(0, PaintWire.Pack(new VitalsMsg(0, 101, 0, 0, true), b));
        // a muzzle whose spare bits are set, a vitals byte over 100, a flag that is not 0 or 1
        PaintWire.Pack(new FireMsg(1, default, 0, 0, 0), b);
        b[6] = 0xFF;
        Assert.False(PaintWire.TryUnpack(b.AsSpan(0, 13), out FireMsg _));
        PaintWire.Pack(new FireMsg(1, default, 0, 0, 0), b);
        b[12] = 16;   // an edge counter has 4 bits
        Assert.False(PaintWire.TryUnpack(b.AsSpan(0, 13), out FireMsg _));
        PaintWire.Pack(new VitalsMsg(0, 50, 50, 0, true), b);
        b[2] = 101;
        Assert.False(PaintWire.TryUnpack(b.AsSpan(0, 6), out VitalsMsg _));
        PaintWire.Pack(new VitalsMsg(0, 50, 50, 0, true), b);
        b[5] = 2;
        Assert.False(PaintWire.TryUnpack(b.AsSpan(0, 6), out VitalsMsg _));
    }

    [Fact]
    public void The_pose_int_round_trips_every_field_and_refuses_stray_bits_and_no_team()
    {
        foreach (var team in new[] { PaintTeam.None, PaintTeam.A, PaintTeam.B })
            for (int bits = 0; bits < 256; bits++)
            {
                var p = new PaintPose(team, (bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits >> 3) & 3, (bits & 32) != 0, (bits & 64) != 0, (bits & 128) != 0, bits % 8);
                Assert.True(PaintPose.TryUnpack(p.Pack(), out var back));
                Assert.Equal(p, back);
                Assert.InRange(p.Pack(), 0, (1 << 13) - 1);
            }
        // the dive-edge counter rides above the aim and survives the aim being replaced
        var edged = new PaintPose(PaintTeam.B, true, true, false, 0, false, false, true, 3, 11);
        int withAim = PaintPose.WithAim(edged.Pack(), 40);
        Assert.True(PaintPose.TryUnpack(withAim, out var e2));
        Assert.Equal((11, 40), (e2.Edge, PaintPose.AimOf(withAim)));
        Assert.False(PaintPose.TryUnpack(1 << 23, out _));
        Assert.False(PaintPose.TryUnpack(-1, out _));
        Assert.False(PaintPose.TryUnpack(3, out _));
    }

    [Fact]
    public void The_final_round_trips_and_malformed_ones_are_refused()
    {
        var f = new PaintFinal(1234, 1200, [new(0, PaintTeam.A, 500, 12, 3), new(5, PaintTeam.B, 700, 40, 9)]);
        var b = PaintWire.PackFinal(f);
        Assert.Equal(PaintWire.FinalHeader + 2 * PaintWire.FinalPlayerSize, b.Length);
        Assert.True(PaintWire.TryUnpackFinal(b, out var back));
        Assert.Equal(f.CellsA, back!.CellsA); Assert.Equal(f.Players, back.Players);
        Assert.False(PaintWire.TryUnpackFinal(b.AsSpan(0, b.Length - 1), out _));
        Assert.False(PaintWire.TryUnpackFinal(new byte[b.Length + 1], out _));
        Assert.False(PaintWire.TryUnpackFinal(new byte[3], out _));
        var many = (byte[])b.Clone(); many[8] = 255;                                         // a count the length does not hold
        Assert.False(PaintWire.TryUnpackFinal(many, out _));
        var slot = (byte[])b.Clone(); slot[PaintWire.FinalHeader] = 9;
        Assert.False(PaintWire.TryUnpackFinal(slot, out _));
        var team = (byte[])b.Clone(); team[PaintWire.FinalHeader + 1] = 0;
        Assert.False(PaintWire.TryUnpackFinal(team, out _));
        var neg = (byte[])b.Clone(); neg[3] = 0x80;
        Assert.False(PaintWire.TryUnpackFinal(neg, out _));
    }

    private static PaintGrid Painted()
    {
        var g = new PaintGrid(Dorf);
        var r = Rng(9);
        for (int i = 0; i < 400; i++)
        {
            var s = RandomSplat(r);
            g.Apply(new Splat(s.X % 2300, Math.Abs(s.Y % 250), s.Z % 1500, 80, s.Team, (ushort)i));
        }
        return g;
    }

    [Fact]
    public void A_snapshot_gives_the_same_checksum_counters_and_is_small()
    {
        var g = Painted();
        Assert.True(g.Count(PaintTeam.A) > 0 && g.Count(PaintTeam.B) > 0);
        var data = PaintWire.PackSnapshot(4242, g);
        Assert.True(data.Length < g.Cells.Length / 4, $"{data.Length} bytes");
        var other = new PaintGrid(Dorf);
        Assert.True(PaintWire.TryLoadSnapshot(other, data, out uint number));
        Assert.Equal(4242u, number);
        Assert.Equal(g.Checksum(), other.Checksum());
        for (var t = PaintTeam.None; t <= PaintTeam.B; t++) Assert.Equal(g.Count(t), other.Count(t));
    }

    [Fact]
    public void A_malformed_snapshot_is_refused_and_leaves_the_grid_alone()
    {
        var g = Painted();
        var data = PaintWire.PackSnapshot(1, g);
        var target = new PaintGrid(Dorf);
        target.Apply(new Splat(0, 0, 0, 100, PaintTeam.B, 1));
        uint sum = target.Checksum();
        int rawLen = (target.Cells.Length + 3) / 4;

        Assert.False(PaintWire.TryLoadSnapshot(target, data.AsSpan(0, 4), out _));           // header only
        Assert.False(PaintWire.TryLoadSnapshot(target, ReadOnlySpan<byte>.Empty, out _));
        Assert.False(PaintWire.TryLoadSnapshot(target, data.AsSpan(0, data.Length / 2), out _));   // truncated
        Assert.False(PaintWire.TryLoadSnapshot(target, new byte[4 + rawLen + 5000], out _));   // longer than any honest one
        var junk = new byte[400]; new Random(1).NextBytes(junk);
        Assert.False(PaintWire.TryLoadSnapshot(target, junk, out _));
        Assert.Equal(sum, target.Checksum());

        // a bomb: a few hundred bytes that inflate to tens of megabytes
        using var ms = new MemoryStream();
        ms.Write(new byte[4]);
        using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true)) z.Write(new byte[40_000_000]);
        var bomb = ms.ToArray();
        Assert.True(bomb.Length < 100_000);
        Assert.False(PaintWire.TryLoadSnapshot(target, bomb, out _));

        // inflates short, and inflates to a cell value that is no team
        using var short_ = new MemoryStream();
        short_.Write(new byte[4]);
        using (var z = new DeflateStream(short_, CompressionLevel.Optimal, true)) z.Write(new byte[rawLen - 1]);
        Assert.False(PaintWire.TryLoadSnapshot(target, short_.ToArray(), out _));
        using var three = new MemoryStream();
        three.Write(new byte[4]);
        using (var z = new DeflateStream(three, CompressionLevel.Optimal, true)) { var raw = new byte[rawLen]; raw[10] = 0xFF; z.Write(raw); }
        Assert.False(PaintWire.TryLoadSnapshot(target, three.ToArray(), out _));
        Assert.Equal(sum, target.Checksum());
    }

    [Fact]
    public void Random_bytes_of_every_length_never_throw_in_any_unpack()
    {
        var r = Rng(21);
        var g = new PaintGrid(Dorf);
        for (int i = 0; i < 4000; i++)
        {
            var b = new byte[r.Next(0, 70)];
            r.NextBytes(b);
            PaintWire.TryUnpack(b, out PackedSplat _);
            PaintWire.TryUnpack(b, out FireMsg _);
            PaintWire.TryUnpack(b, out ShotMsg _);
            PaintWire.TryUnpack(b, out ClaimMsg _);
            PaintWire.TryUnpack(b, out VitalsMsg _);
            PaintWire.TryUnpack(b, out ResyncMsg _);
            PaintWire.TryUnpack(b, out CheckMsg _);
            PaintWire.TryUnpack(b, out DownMsg _);
            PaintWire.TryUnpack(b, out UpMsg _);
            PaintWire.TryUnpack(b, out HitTold _);
            PaintWire.TrySplats(b, out _, out _, out _);
            PaintWire.TryUnpackFinal(b, out _);
            PaintWire.TryLoadSnapshot(g, b, out _);
            PaintPose.TryUnpack(r.Next(), out _);
        }
    }
}

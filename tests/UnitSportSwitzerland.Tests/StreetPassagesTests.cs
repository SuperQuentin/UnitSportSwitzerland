using System.Numerics;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;
using Street = UnitSport.Terrain.Format.StreetPassages.Street;

namespace UnitSportSwitzerland.Tests;

/// <summary>Buildings a public street runs through (#3056): which are opened, and that a car then fits.</summary>
public class StreetPassagesTests
{
    /// <summary>A closed box, 20 by 12 m.</summary>
    private static Building Box(float bottom = 1.2f, float top = 9f, params (float Bottom, float Top)[] more)
    {
        var t = new List<float>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { foreach (var p in new[] { a, b, c, a, c, d }) t.AddRange([p.X, p.Y, p.Z]); }
        foreach (var (lo, hi) in more.Prepend((bottom, top)))
        {
            Vector2[] ring = [new(0, 0), new(20, 0), new(20, 12), new(0, 12)];
            foreach (float y in new[] { lo, hi }) Quad(new(0, y, 0), new(20, y, 0), new(20, y, 12), new(0, y, 12));
            for (int i = 0; i < 4; i++)
            {
                var (p, q) = (ring[i], ring[(i + 1) % 4]);
                Quad(new(p.X, lo, p.Y), new(q.X, lo, q.Y), new(q.X, hi, q.Y), new(p.X, hi, p.Y));
            }
        }
        return new Building { Kind = BuildingKind.Annex, MinY = bottom, MaxY = more.Select(m => m.Top).Append(top).Max(), Triangles = [.. t] };
    }

    private static Street Lane(params Vector3[] line) => new(line, 1.5f);

    private static List<StreetPassages.Passage> Through(Building b, params Street[] streets) => StreetPassages.Through(b, streets, []);

    /// <summary>Whether a segment goes through a face.</summary>
    private static bool Hits(Building b, Vector3 from, Vector3 to)
    {
        var d = to - from;
        for (int i = 0; i + 8 < b.Triangles.Length; i += 9)
        {
            Vector3 V(int k) => new(b.Triangles[i + k], b.Triangles[i + k + 1], b.Triangles[i + k + 2]);
            var (e1, e2) = (V(3) - V(0), V(6) - V(0));
            var p = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, p);
            if (MathF.Abs(det) < 1e-8f) continue;
            var s = from - V(0);
            float u = Vector3.Dot(s, p) / det;
            var q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(d, q) / det, w = Vector3.Dot(e2, q) / det;
            if (u >= 0 && v >= 0 && u + v <= 1 && w is >= 0 and <= 1) return true;
        }
        return false;
    }

    [Fact]
    public void ACarFitsThroughAndSeesNoEmptyShell()
    {
        var b = Box();
        var p = Assert.Single(Through(b, Lane(new(8, 0.1f, -20), new(8, 0.1f, 30))));
        Assert.Equal(StreetPassages.Clear + 0.1f, p.Top, 2);
        var open = StreetPassages.Open(b, [p]);
        Assert.True(open.Passage);
        foreach (float x in new[] { 6.2f, 8, 9.8f })
            foreach (float y in new[] { 0.3f, 1.3f, 2.5f, 4.4f })
            {
                Assert.True(!Hits(open, new(x, y, -5), new(x, y, 20)), $"{x} {y}");
                // from inside there is a wall on both sides, and a ceiling
                Assert.True(Hits(open, new(x, y, 6), new(x - 5, y, 6)) && Hits(open, new(x, y, 6), new(x + 5, y, 6)));
                Assert.True(Hits(open, new(x, y, 6), new(x, 7, 6)));
            }
        // beside it and over it the front is as it was
        Assert.True(Hits(open, new(3, 3, -5), new(3, 3, 1)) && Hits(open, new(8, 6, -5), new(8, 6, 1)) && Hits(open, new(15, 3, -5), new(15, 3, 1)));
    }

    [Fact]
    public void ItsOwnFacesAreSeenFromInsideAndEndWithTheBuilding()
    {
        // aslant, as at Geneva: a building's faces are drawn from one side only, and whole steps end short of a slanting front
        var b = Box();
        var p = Assert.Single(Through(b, Lane(new(4, 0.1f, -10), new(14, 0.1f, 22))));
        var open = StreetPassages.Open(b, [p]);
        var along = Vector3.Normalize(new Vector3(10, 0, 32));
        var across = new Vector3(-along.Z, 0, along.X);
        float ceiling = 0;
        var (from, to) = (new[] { 99f, 99f }, new[] { -99f, -99f });
        for (int i = open.ShellCount * 9; i < open.Triangles.Length; i += 9)
        {
            Vector3 V(int k) => new(open.Triangles[i + k], open.Triangles[i + k + 1], open.Triangles[i + k + 2]);
            var n = Vector3.Cross(V(3) - V(0), V(6) - V(0));
            var middle = (V(0) + V(3) + V(6)) / 3;
            float beside = Vector3.Dot(middle - new Vector3(4, 0, -10), across);
            // clockwise is the seen side: the normal by the right hand points away from the lane
            if (MathF.Abs(Vector3.Normalize(n).Y) > 0.9f) { Assert.True(n.Y > 0); ceiling += n.Length() / 2; continue; }
            Assert.True(Vector3.Dot(n, across) * beside > 0);
            int side = beside > 0 ? 1 : 0;
            foreach (int k in new[] { 0, 3, 6 }) (from[side], to[side]) = (Math.Min(from[side], V(k).Z), Math.Max(to[side], V(k).Z));
        }
        // both walls from front to back, and the ceiling as large as the lane is under the building
        foreach (int side in new[] { 0, 1 }) { Assert.Equal(0, from[side], 0.05f); Assert.Equal(12, to[side], 0.05f); }
        Assert.Equal(12 / along.Z * 2 * p.Half, ceiling, 0.1f);   // (the roof alone lies over it, the floor is lower)
    }

    [Fact]
    public void ItIsOpenUpToTheBuildingsOwnUnderside()
    {
        // a low mass, air, and the roof over it, as at Geneva
        var b = Box(1.2f, 4.1f, (7.3f, 8.5f));
        var p = Assert.Single(Through(b, Lane(new(8, 0.1f, -20), new(8, 0.1f, 30))));
        Assert.Equal(7.27f, p.Top, 2);   // (its ceiling just under the roof's own face)
        var open = StreetPassages.Open(b, [p]);
        Assert.False(Hits(open, new(8, 0.2f, 6), new(8, 7.2f, 6)));
        Assert.True(Hits(open, new(8, 7.2f, 6), new(8, 7.29f, 6)));
        // its walls close the air between the two as well
        foreach (float y in new[] { 1, 3, 5, 7 }) Assert.True(Hits(open, new(8, y, 6), new(5, y, 6)) && Hits(open, new(8, y, 6), new(11, y, 6)), $"{y}");
    }

    [Fact]
    public void AStreetThatOnlyTouchesOrEndsInsideOpensNothing()
    {
        var b = Box();
        Assert.Empty(Through(b, Lane(new(-10, 0, 0.5f), new(40, 0, 0.5f))));      // half of it along the wall
        Assert.Empty(Through(b, Lane(new(-3, 0, 2), new(2, 0, -3))));              // a corner
        Assert.Empty(Through(b, Lane(new(8, 0, -20), new(8, 0, 6))));              // a dead end inside
        Assert.Empty(Through(b, Lane(new(8, 0, -20), new(8, 0, -1))));             // up to the wall
    }

    [Fact]
    public void AStreetOverheadOrUnderALowRoofOpensNothing()
    {
        Assert.Empty(Through(Box(0, 20), Lane(new(8, 3.2f, -20), new(8, 3.2f, 30))));
        Assert.Empty(Through(Box(0, 4.6f), Lane(new(8, 0, -20), new(8, 0, 30))));
    }

    [Fact]
    public void ADeckThatStandsClearStaysAsItIs()
    {
        // (its base is the foot of its posts, beside the street)
        Building Deck(float bottom) => new() { Kind = BuildingKind.Annex, MinY = 0, MaxY = 9, Triangles = Box(bottom, 9).Triangles };
        var street = Lane(new(8, 0.5f, -20), new(8, 0.5f, 30));
        Assert.Empty(Through(Deck(5), street));
        Assert.Single(Through(Deck(3), street));
    }

    [Fact]
    public void AnOpenSquareUnderADeckIsNotWalled()
    {
        // a deck 9 m up on a front wing at the ground, the street through both
        Building Part(float bottom, float z0, float z1) { var b = Box(bottom, 12); return new() { Kind = b.Kind, MinY = 0, MaxY = 12, Triangles = b.Triangles.Select((v, i) => i % 3 == 2 ? z0 + v / 12 * (z1 - z0) : v).ToArray() }; }
        var both = new Building { Kind = BuildingKind.Annex, MinY = 0, MaxY = 12, Triangles = [.. Part(0, 0, 8).Triangles, .. Part(9, 8, 24).Triangles] };
        var open = StreetPassages.Open(both, [Assert.Single(Through(both, Lane(new(8, 0, -20), new(8, 0, 40))))]);
        Assert.True(Hits(open, new(8, 2, 4), new(4, 2, 4)));
        Assert.False(Hits(open, new(8, 2, 16), new(-5, 2, 16)));
    }

    [Fact]
    public void PiecesThatMeetInsideAreOneStreet()
    {
        var b = Box();
        var first = Lane(new(8, 0, -20), new(8, 0, 2));
        Assert.Single(Through(b, first, Lane(new(8, 0, 30), new(8, 0, 2))));
        // a junction inside: straight on, not round the corner
        Street on = Lane(new(8, 0, 9), new(8, 0, 30)), round = Lane(new(12, 0, 5), new(40, 0, 5));
        Assert.Empty(StreetPassages.Through(b, [first, on], []));
        var p = Assert.Single(StreetPassages.Through(b, [first, round, on], [new(new(8, 5.5f), 4)]));
        Assert.True(p.Line[0].Z < 0 ^ p.Line[^1].Z < 0);
        Assert.All(p.Line, q => Assert.Equal(8, q.X, 1));
    }

    [Fact]
    public void HomesShopsAndWorksStayClosed()
    {
        foreach (var kind in Enum.GetValues<BuildingKind>())
            foreach (uint egid in new uint[] { 0, 5 })
                Assert.Equal(kind == BuildingKind.Annex || kind == BuildingKind.Other && egid == 0,
                    StreetPassages.MayOpen(new Building { Kind = kind, Egid = egid, MinY = 0, MaxY = 9, Triangles = [] }));
    }

    [Fact]
    public void ACopyIsStillOpen()
    {
        var b = Box();
        var open = StreetPassages.Open(b, Through(b, Lane(new(8, 0, -20), new(8, 0, 30))));
        var tile = LeafStandIn.Buildings(new BuildingTile { Buildings = [open] }, default);
        Assert.Equal(open.Lining, Assert.Single(tile.Buildings).Lining);
        Assert.True(open.Lining > 0 && open.Lining < open.TriangleCount);
    }

    [Fact]
    public void ThePassagesWallsAreNoEave()
    {
        var b = Box();
        var open = StreetPassages.Open(b, Through(b, Lane(new(8, 0, -20), new(8, 0, 30))));
        Assert.Equal(PlanBox.Of(b)!.Value.Eave, PlanBox.Of(open)!.Value.Eave, 3);
        Assert.Equal(b.TriangleCount, StreetPassages.Open(b, []).ShellCount);
        Assert.Equal(open.TriangleCount - open.Lining, open.ShellCount);
    }
}

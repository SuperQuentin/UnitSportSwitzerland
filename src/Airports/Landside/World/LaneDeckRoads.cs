using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.World;

namespace UnitSport.Airports.Landside;

/// <summary>
/// A leaf's roads with the streets over a lowered lane as decks (<see cref="LaneDecks"/>, #3112): the region's pieces become bridges, which
/// have no bank, and one more bridge joins them. A bridge's parapet is drawn only, so a railing that collides stands in each.
/// </summary>
public static class LaneDeckRoads
{
    private const float Near = 0.4f, Same = 1, Beam = 0.5f, Inside = 0.12f, RailTop = 1.0f;

    /// <summary>Whether a deck may lie on this leaf: its points are within 600 m of its anchor.</summary>
    public static bool Any(CubeKey leaf, AirportSite site)
    {
        if (site.Landside.Decks.Count == 0) return false;
        var (x, _, z) = site.Frame().ToLocal(leaf.Anchor.ToEcef(0, 0, 0));
        return site.Landside.Decks.Any(d => d.Line.Concat(d.Pieces.SelectMany(p => new[] { p.From, p.To })).Any(p => p.DistanceTo(new(x, -z)) < 600));
    }

    /// <param name="roads">The leaf's own copy, changed in place.</param>
    public static void Lay(CubeKey leaf, RoadTile roads, AirportSite site)
    {
        if (site.Landside.Decks.Count == 0) return;
        var (anchor, plane) = (leaf.Anchor, site.Frame());
        Vector3 At(SitePoint p, double up) { var (x, y, z) = anchor.ToLocal(plane.ToEcef(p.X, up, -p.Y)); return new((float)x, (float)y, (float)z); }
        foreach (var d in site.Landside.Decks)
        {
            RoadSegment? from = null;
            var (first, last) = (At(d.Line[0], d.Up[0]), At(d.Line[^1], d.Up[^1]));
            foreach (var p in d.Pieces)
            {
                var (a, b) = (At(p.From, p.UpFrom), At(p.To, p.UpTo));
                for (int i = 0; i < roads.Segments.Count; i++)
                {
                    var s = roads.Segments[i];
                    if (s.PointCount < 2 || (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0 || !On(End(s, 0), a) || !On(End(s, s.PointCount - 1), b)) continue;
                    var deck = roads.Segments[i] = Deck(s, s.Points, s.Width, s.Attributes with { Layer = Math.Max((sbyte)1, s.Attributes.Layer) }, d.Slab);
                    Rails(roads, deck);
                    // what goes on from its first end belongs to the leaf that has that
                    if (On(a, first) || On(b, first)) from = deck;
                    break;
                }
            }
            // nobody turns off it any more: neither the ways over the junction to the lane below nor its stop lines
            bool Mouth(float x, float y, float z) => new[] { first, last }.Any(e => new Vector2(e.X - x, e.Z - z).Length() < d.Half + 1 && Math.Abs(e.Y - y) < Same);
            roads.JunctionPaths.RemoveAll(p => Mouth(p.From.X, p.From.Y, p.From.Z) || Mouth(p.To.X, p.To.Y, p.To.Z));
            roads.Approaches.RemoveAll(p => Mouth(p.X, p.Y, p.Z));
            if (from == null) continue;
            var way = d.Line.Zip(d.Up).Select(q => At(q.First, q.Second)).ToList();
            // (drawn on from the piece it comes from, whose own way of drawing may be the other one)
            if (On(End(from, 0), first)) way.Reverse();
            var across = Deck(from, [.. way.SelectMany(q => new[] { q.X, q.Y, q.Z })], (float)d.Half * 2, from.Attributes, d.Slab);
            roads.Segments.Add(across);
            Rails(roads, across);
        }
    }

    private static Vector3 End(RoadSegment s, int i) => new(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]);

    private static bool On(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length() < Near && Math.Abs(a.Y - b.Y) < Same;

    private static RoadSegment Deck(RoadSegment s, float[] points, float width, RoadAttributes attributes, double slab) => new()
    {
        Class = s.Class, Surface = s.Surface, Flags = s.Flags | RoadFlags.Bridge, Width = width, Points = points, Attributes = attributes, Rail = s.Rail, Slab = (float)slab,
    };

    /// <summary>A rail in both parapets.</summary>
    private static void Rails(RoadTile roads, RoadSegment s)
    {
        int n = s.PointCount;
        for (int sign = -1; sign <= 1; sign += 2)
        {
            var rail = new float[n * 4];
            for (int i = 0; i < n; i++)
            {
                var along = End(s, Math.Min(n - 1, i + 1)) - End(s, Math.Max(0, i - 1));
                var side = new Vector2(-along.Z, along.X).Normalized() * (sign * (s.Width / 2 + Beam - Inside));
                (rail[i * 4], rail[i * 4 + 1], rail[i * 4 + 2], rail[i * 4 + 3]) = (s.Points[i * 3] + side.X, s.Points[i * 3 + 1] + RoadMeshBuilder.BridgeLift, s.Points[i * 3 + 2] + side.Y, RailTop);
            }
            roads.LinearProps.Add(new RoadLinearProp { Type = LinearPropType.Fence, Flags = PropFlags.Solid, Thickness = 0.05f, Points = rail });
        }
    }
}

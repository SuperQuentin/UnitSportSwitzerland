using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>What a tall thing on the sidewalk is.</summary>
public enum PostKind : byte { Lamp, Sign, Signal, Tree, Column }

/// <summary>A tall thing standing on the sidewalk in a tile's frame: its foot and the half width kept clear at an awning's height.</summary>
public readonly record struct StreetPost(PostKind Kind, float X, float Z, float R);

/// <summary>
/// What stands taller than an awning on a tile's streets (#3372), from the tile's own plans: lamp posts, sign, stop and signal posts, trees and
/// poster columns. A pure function of the tile, read by the client's awnings only. A neighbour leaf's posts are not seen.
/// </summary>
public static class StreetPosts
{
    public static List<StreetPost> Of(RoadTile? roads, IReadOnlyList<StreetLight>? lights, IReadOnlyList<StreetTree>? streetTrees,
        IReadOnlyList<TreeInstance>? trees, IReadOnlyList<ClutterItem>? clutter)
    {
        var posts = new List<StreetPost>();
        foreach (var l in lights ?? [])
            if (l.Piece is not (StreetLightPiece.OldTownBracket or StreetLightPiece.OldTownCable or StreetLightPiece.CityWall))   // on the walls
                posts.Add(new(PostKind.Lamp, l.Foot.X, l.Foot.Z, 0.12f));
        if (roads != null)
        {
            foreach (var p in roads.PointProps)
                if (RoadSignBuilder.IsSign(p) || p.Type is PointPropType.ParkingSign or PointPropType.TramStop or PointPropType.BusStop)
                    posts.Add(new(PostKind.Sign, p.X, p.Z, 0.3f));   // its plate hangs at an awning's height
            foreach (var s in roads.Signals)
                foreach (var pole in s.Poles) posts.Add(new(PostKind.Signal, pole.X, pole.Z, 0.25f));
        }
        foreach (var t in streetTrees ?? []) posts.Add(new(PostKind.Tree, t.X, t.Z, 0.25f));
        foreach (var t in trees ?? []) posts.Add(new(PostKind.Tree, t.X, t.Z, 0.25f));
        foreach (var c in clutter ?? [])
            if (c.Kind is ClutterKind.PosterColumn or ClutterKind.AdPillar) posts.Add(new(PostKind.Column, c.Foot.X, c.Foot.Z, 0.7f));
        return posts;
    }
}

/// <summary>
/// An awning gives way to the posts before its front (#3372): shorter where a post stands near its edge, else in two round the post, else none.
/// </summary>
public static class AwningRoom
{
    /// <summary>Air between the cloth and a post, the least an awning reaches out, and the narrowest one worth hanging, m.</summary>
    public const float Gap = 0.15f, MinOut = 0.8f, MinWidth = 1.2f;

    /// <summary>One whole awning is kept, shorter, while it has at least this share of the cloth of two full ones round the post.</summary>
    public const float WholeShare = 0.75f;

    /// <summary>A stretch of awning: its middle along the wall from the front's middle, its width, and how far it reaches from the wall, m.</summary>
    public readonly record struct Piece(float Along, float Span, float Out);

    /// <summary>
    /// The awnings that fit in a front's width <paramref name="span"/> round <paramref name="at"/>, reaching <paramref name="reach"/> m from the
    /// wall where nothing stands: one as planned when no post is in it.
    /// </summary>
    public static List<Piece> Around(Vector3 at, Vector3 outward, float span, float reach, IReadOnlyList<StreetPost>? posts)
    {
        var whole = new Piece(0, span, reach);
        outward = (outward with { Y = 0 }).Normalized();
        var hits = new List<(float Lo, float Hi, float Free)>();
        foreach (var p in posts ?? [])
        {
            float dx = p.X - at.X, dz = p.Z - at.Z, keep = p.R + Gap;
            float o = dx * outward.X + dz * outward.Z, along = dx * outward.Z - dz * outward.X;
            if (o <= 0 || o - keep >= reach || Math.Abs(along) - keep >= span / 2) continue;
            hits.Add((along - keep, along + keep, o - keep));
        }
        if (hits.Count == 0) return [whole];

        float shorter = hits.Min(h => h.Free);
        // round the posts: those near the edge only shorten it, the others part it
        var split = new List<Piece>();
        for (int far = 0; far < 2; far++)
        {
            float edge = far == 0 ? reach : MinOut;   // every post parted, or only those too near the wall to end before
            var parting = hits.Where(h => h.Free < edge).OrderBy(h => h.Lo).ToList();
            float reachNow = hits.Where(h => h.Free >= edge).Select(h => h.Free).Append(reach).Min(), from = -span / 2;
            var pieces = new List<Piece>();
            foreach (var (lo, hi, _) in parting.Append((span / 2, span / 2, 0f)))
            {
                if (lo - from >= MinWidth) pieces.Add(new((from + lo) / 2, lo - from, reachNow));
                from = Math.Max(from, hi);
            }
            if (Cloth(pieces) > Cloth(split)) split = pieces;
        }
        if (shorter >= MinOut && span * shorter >= WholeShare * Cloth(split)) return [whole with { Out = shorter }];
        return split;
    }

    private static float Cloth(List<Piece> pieces) => pieces.Sum(p => p.Span * p.Out);
}

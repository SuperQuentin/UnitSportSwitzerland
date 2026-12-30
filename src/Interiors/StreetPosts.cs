using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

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

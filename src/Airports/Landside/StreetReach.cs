using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>
/// Which places the public streets lead to (#3134): those whose own street goes on to a kerb or a car park of the airport. Nothing in the
/// tiles says that a road lies behind the fence, an airside service road is one like any other; but those roads are a network of their own.
/// </summary>
public sealed class StreetReach
{
    /// <summary>A road's end meets another road this near (a junction's middle has no line), a kerb or car park is by a road, and a bus or a taxi stands by its street. Metres.</summary>
    private const double Join = 14, Fronts = 25, Beside = 40;

    private readonly List<AccessRoad> _roads;
    private readonly int[] _net;
    private readonly HashSet<int> _public = [];

    public StreetReach(AirportSite site, IReadOnlyList<AccessRoad> roads)
    {
        _roads = roads.Where(r => r.Class is <= RoadClass.Square and not RoadClass.Railway && r.Line.Count > 1).ToList();
        _net = Enumerable.Range(0, _roads.Count).ToArray();
        var box = _roads.ConvertAll(r => (X0: r.Line.Min(p => p.X), Y0: r.Line.Min(p => p.Y), X1: r.Line.Max(p => p.X), Y1: r.Line.Max(p => p.Y)));
        bool Far(int k, SitePoint p, double by) => p.X < box[k].X0 - by || p.X > box[k].X1 + by || p.Y < box[k].Y0 - by || p.Y > box[k].Y1 + by;
        for (int i = 0; i < _roads.Count; i++)
            foreach (var end in new[] { _roads[i].Line[0], _roads[i].Line[^1] })
                for (int k = 0; k < _roads.Count; k++)
                {
                    if (k == i || Far(k, end, Join)) continue;
                    var (on, off) = SiteGeometry.NearestOnLine(_roads[k].Line, end);
                    // (over or under it is not into it; a bridge begins at a road's end)
                    if (off < Join && (_roads[k].Layer == _roads[i].Layer || Math.Min(on.DistanceTo(_roads[k].Line[0]), on.DistanceTo(_roads[k].Line[^1])) < 4)) _net[Net(i)] = Net(k);
                }
        var fronts = site.Landside.Kerbs.Select(k => (IReadOnlyList<SitePoint>)k.Line)
            .Concat(LandsidePlan.PublicParks(site).Select(p => (IReadOnlyList<SitePoint>)[.. p.Area.Outer, p.Area.Outer[0]])).Where(l => l.Count > 1);
        foreach (var front in fronts)
            foreach (var p in SiteGeometry.Length(front) is var length ? Enumerable.Range(0, (int)(length / 10) + 1).Select(i => AccessWalks.Along(front, i * 10).At) : [])
                for (int k = 0; k < _roads.Count; k++)
                    // (a tunnel under the front is not at it)
                    if (!_roads[k].Tunnel && !Far(k, p, Fronts) && !_public.Contains(Net(k)) && SiteGeometry.NearestOnLine(_roads[k].Line, p).Distance < Fronts) _public.Add(Net(k));
    }

    private int Net(int k)
    {
        while (_net[k] != k) k = _net[k] = _net[_net[k]];
        return k;
    }

    /// <summary>Whether a street is of the net the public drives on; true for all where nothing is known.</summary>
    public bool Public(AccessRoad road) => _public.Count == 0 || _roads.IndexOf(road) is >= 0 and var k && _public.Contains(Net(k));

    /// <summary>Whether the street nearest to a place is one that leads to the airport's front: however far for a station or a tram, that have their own track;
    /// a bus without a street stands inside, between the piers. True everywhere where no kerb or car park has a street: then nothing is known.</summary>
    public bool Leads(AccessPlaceKind kind, SitePoint p)
    {
        if (_public.Count == 0) return true;
        var off = _roads.ConvertAll(r => SiteGeometry.NearestOnLine(r.Line, p).Distance);
        double least = off.Min();
        if (least > Beside && (kind is AccessPlaceKind.Bus or AccessPlaceKind.TaxiRank)) return false;
        return Enumerable.Range(0, off.Count).Any(k => off[k] < least + 4 && _public.Contains(Net(k)));
    }
}

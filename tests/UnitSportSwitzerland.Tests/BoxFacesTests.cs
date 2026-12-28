using UnitSport.Terrain;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The furniture boxes' six faces look out (#3180: four of them looked in, and the furniture was drawn inside-out).</summary>
public class BoxFacesTests
{
    [Fact]
    public void EveryFaceLooksOut()
    {
        foreach (var (n, u, v) in BoxFaces.All) Assert.Equal(n, u.Cross(v));
        Assert.Equal(6, BoxFaces.All.Select(f => f.N).Distinct().Count());
    }
}

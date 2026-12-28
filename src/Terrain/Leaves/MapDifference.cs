using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>How a leaf this copy reads from its own disk stands to the server's (#3187).</summary>
public enum MapDifference
{
    /// <summary>The same leaf, or one this copy takes from the server, or none on either side.</summary>
    None,

    /// <summary>This copy has it, the server does not: it stands on its generated ground there.</summary>
    OnlyHere,

    /// <summary>Both have it, from different builds.</summary>
    OtherBuild,
}

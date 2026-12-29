using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;

namespace UnitSport.Avatar.Fleet;

/// <summary>The airports' aircraft in the model viewer (#2637): each type near and far, one in each airline's colours, all of them side by side.</summary>
public static class FleetShowcase
{
    /// <summary>The colours each type is shown in: an airline that flies it to the three airports.</summary>
    private static readonly Dictionary<string, string> Worn = new()
    {
        ["SF34"] = "", ["DH8D"] = "", ["CRJ2"] = "ACA", ["CRJ9"] = "SAS", ["E75S"] = "WJA", ["E195"] = "KLM", ["E295"] = "KLM", ["BCS3"] = "SWR", ["A319"] = "EZY",
        ["A320"] = "SWR", ["A321"] = "BAW", ["B738"] = "WJA", ["B763"] = "UAL", ["A333"] = "SWR", ["A343"] = "EDW", ["A359"] = "DLH", ["B77W"] = "AFR", ["A388"] = "UAE",
    };

    private static AirlineScheme Scheme(AircraftType t) => AirlineSchemes.For(Worn.GetValueOrDefault(t.Code, ""));

    [Core.Showcase("Airport fleet")]
    private static IEnumerable<(string, Func<Node3D>)> Types()
    {
        yield return ("All types to scale", LineUp);
        foreach (var t in AircraftTypes.All)
        {
            yield return ($"{t.Code} {t.Name}", () => AirlinerRig.CreateFleet(t, Scheme(t)));
            if (t.Walkable || t.OwnStairs) yield return ($"{t.Code} {t.Name}, doors open", () => Open(AirlinerRig.CreateFleet(t, Scheme(t))));
            if (!t.Walkable && !t.OwnStairs) yield return ($"{t.Code} {t.Name}, at its stairs", () => AtStairs(t));
            yield return ($"{t.Code} {t.Name}, far", () => FarModel(t, Scheme(t)));
        }
    }

    /// <summary>Every airline's colours, a dozen on an apron: one entry each would be ninety of the same model.</summary>
    [Core.Showcase("Airline colours")]
    private static IEnumerable<(string, Func<Node3D>)> Airlines()
    {
        var a319 = AircraftTypes.For("A319")!;
        foreach (var some in AirlineSchemes.All.DistinctBy(s => s.Title).Append(AirlineSchemes.Plain).Chunk(12))
            yield return (string.Join(", ", some.Select(s => s.Code.Length > 0 ? s.Code : "none")), () => Apron(some.Select(s => (a319, s)).ToArray(), 4));
    }

    private static Node3D AtStairs(AircraftType t)
    {
        var rig = AirlinerRig.CreateFleet(t, Scheme(t));
        rig.Snap(new AirlinerLook { Gear = 1f });
        rig.AddChild(FleetMeshBuilder.Boarding(t, Scheme(t)));
        return rig;
    }

    private static AirlinerRig Open(AirlinerRig rig)
    {
        rig.Snap(new AirlinerLook { Gear = 1f, Doors = 15 });
        return rig;
    }

    private static Node3D FarModel(AircraftType t, AirlineScheme s)
    {
        var root = new Node3D { Name = t.Code + "Far" };
        foreach (var mesh in new[] { FleetMeshBuilder.Far(t, s), FleetMeshBuilder.FarGear(t) })
            root.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = FleetMeshBuilder.Tier > 0 ? FleetMeshBuilder.FarMaterial(t, s) : HumanMeshBuilder.FigureMaterial() });
        return root;
    }

    /// <summary>Every type on one apron, wing tip to wing tip, noses on one line, the small ones in front.</summary>
    public static Node3D LineUp() => Rows(AircraftTypes.All.Select(t => (t, Scheme(t))).GroupBy(a => a.t.Size > StandSize.C ? 2 : a.t.Span > 30f ? 1 : 0).OrderBy(g => g.Key).Select(g => g.ToArray()));

    private static Node3D Apron((AircraftType, AirlineScheme)[] all, int across) => Rows(all.Chunk(across));

    private static Node3D Rows(IEnumerable<(AircraftType T, AirlineScheme S)[]> rows)
    {
        var root = new Node3D { Name = "Apron" };
        float back = 0f;
        foreach (var row in rows)
        {
            float x = -row.Sum(a => a.T.Span + 4f) / 2;
            foreach (var (t, s) in row)
            {
                var rig = AirlinerRig.CreateFleet(t, s);
                rig.Position = new Vector3(x + t.Span / 2 + 2f, 0f, back + t.Nose);
                x += t.Span + 4f;
                root.AddChild(rig);
            }
            back += row.Max(a => a.T.Length) + 8f;
        }
        return root;
    }
}

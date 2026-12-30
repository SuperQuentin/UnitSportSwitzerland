using System.Collections.Concurrent;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Terminal;

namespace UnitSport.Avatar.Fleet;

/// <summary>
/// The models of the aircraft that are about, made before they are asked for (#2645): each type in its airline's colours is meshed off the
/// main thread once one of them comes near, with a copy of its nodes always made ahead there for the next one who asks. What no aircraft
/// wears any more is let go. Main thread only, but for the making itself.
/// </summary>
public static class FleetModels
{
    private static readonly Dictionary<(string Type, string Scheme), Task<AirlinerRig>> Next = new();
    private static readonly Dictionary<(string Type, string Scheme), Task> Fars = new();
    private static readonly ConcurrentDictionary<string, (Aabb Lower, Aabb Upper)> Hulls = new(StringComparer.Ordinal);

    /// <summary>What a shot hits of a type, measured where it was meshed: reading a mesh back from the renderer takes tens of ms.</summary>
    public static (Aabb Lower, Aabb Upper)? Bounds(AircraftType type) => Hulls.TryGetValue(type.Code, out var b) ? b : null;

    private static int _tier;

    /// <summary>Whether another style wants other models since the last call: what was made ahead is let go, and what is drawn is to be drawn anew.</summary>
    public static bool Restyled()
    {
        if (_tier == FleetMeshBuilder.Tier) return false;
        _tier = FleetMeshBuilder.Tier;
        Clear();
        return true;
    }

    /// <summary>Whether a whole model can be had at once; if not, it is on its way.</summary>
    public static bool Ready(AircraftType type, AirlineScheme scheme)
    {
        if (Next.TryGetValue((type.Code, scheme.Code), out var next)) return next.IsCompleted;
        FleetMeshBuilder.Prepare();
        Next[(type.Code, scheme.Code)] = TerminalBuilding.Aside(() => Make(type, scheme));
        return false;
    }

    /// <summary>One made ahead, the caller's own; null when there is none now.</summary>
    public static AirlinerRig? Take(AircraftType type, AirlineScheme scheme)
    {
        if (!Next.TryGetValue((type.Code, scheme.Code), out var next) || !next.IsCompletedSuccessfully) return null;
        Next[(type.Code, scheme.Code)] = TerminalBuilding.Aside(() => Make(type, scheme));
        return next.Result;
    }

    /// <summary>Whether the one seen from afar is meshed; if not, it is on its way.</summary>
    public static bool FarReady(AircraftType type, AirlineScheme scheme)
    {
        if (Fars.TryGetValue((type.Code, scheme.Code), out var far)) return far.IsCompleted;
        FleetMeshBuilder.Prepare();
        Fars[(type.Code, scheme.Code)] = TerminalBuilding.Aside(() =>
        {
            using var gate = Core.RenderGate.Hold();
            FleetMeshBuilder.FarGear(type);
            return FleetMeshBuilder.Far(type, scheme);
        });
        return false;
    }

    private static readonly Dictionary<(string Type, string Scheme), Task> Stairs = new();

    /// <summary>Whether the stairs that stand at a type are meshed (#3154); if not, they are on their way.</summary>
    public static bool StairsReady(AircraftType type, AirlineScheme scheme)
    {
        if (Stairs.TryGetValue((type.Code, scheme.Code), out var made)) return made.IsCompleted;
        FleetMeshBuilder.Prepare();
        Stairs[(type.Code, scheme.Code)] = TerminalBuilding.Aside(() =>
        {
            using var gate = Core.RenderGate.Hold();
            return FleetMeshBuilder.BoardingMeshes(type, scheme);
        });
        return false;
    }

    private static AirlinerRig Make(AircraftType type, AirlineScheme scheme)
    {
        using var gate = Core.RenderGate.Hold();
        if (!Hulls.ContainsKey(type.Code))
        {
            // a type's first is measured, and posed once: what is only slow the first time is over before one is seen
            using var kept = MeshBounds.Keep();
            var first = AirlinerRig.ForFleet(type, scheme, plain: true);
            Hulls[type.Code] = MeshBounds.Split(first, Player.Hurtbox.Cut);
            first.Show(new AirlinerLook { Gear = 1f, Doors = 1, Spool = 0.2f, Lights = AirlinerLights.Nav }, 0f);
            first.Free();
        }
        return AirlinerRig.ForFleet(type, scheme);
    }

    /// <summary>No aircraft of these colours is left: its meshes go with the last node that shows them.</summary>
    public static void Forget(AircraftType type, AirlineScheme scheme)
    {
        Fars.Remove((type.Code, scheme.Code));
        Stairs.Remove((type.Code, scheme.Code));
        if (!Next.Remove((type.Code, scheme.Code), out var next)) { FleetMeshBuilder.Forget(type, scheme); return; }
        next.ContinueWith(made =>
        {
            if (made.IsCompletedSuccessfully) made.Result.Free();
            FleetMeshBuilder.Forget(type, scheme);
        }, TaskScheduler.Default);
    }

    /// <summary>What the models made ahead hold in the renderer now: how many, and MB.</summary>
    public static (int Count, double Mb) Held() => (Next.Count, FleetMeshBuilder.Bytes(Next.Keys) / 1048576.0);

    public static void Clear()
    {
        foreach (var (type, scheme) in Next.Keys.Concat(Fars.Keys).Concat(Stairs.Keys).Distinct().ToList()) Forget(AircraftTypes.For(type)!, AirlineSchemes.For(scheme));
    }
}

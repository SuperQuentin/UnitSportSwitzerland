using System;
using System.Linq;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// The vehicles of an airport that anybody may drive (#3163): real ones of the game's, in the places the rows left them (<see cref="RampPool.Spare"/>).
/// The server puts them there, offline this copy; one taken away comes back after a while, once nobody is near, as the parked airliners do.
/// </summary>
public partial class AirRamp
{
    public const string SparePrefix = "veh_airfield_";
    /// <summary>How long a place stays empty, s; a check shortens it.</summary>
    private static readonly double SpareAgain = CmdArgs.Value("--standrespawn") is { } s && double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out double t) ? t : 300;
    /// <summary>One comes back with nobody so near, m; nearer in a check that shortens the wait.</summary>
    private static readonly float SpareUnseen = CmdArgs.Has("--standrespawn") ? 40 : 300;

    /// <summary>What stands in a place that has the room of a kind.</summary>
    internal static RideKind SpareOf(RampVehicle room) => room switch
    {
        RampVehicle.FireEngine => HeavyCatalog.FireEngine,
        RampVehicle.Plough => HeavyCatalog.PloughLorry,
        RampVehicle.FollowMe => HeavyCatalog.FollowMeCar,
        _ => HeavyCatalog.BaggageTractor,
    };

    /// <summary>
    /// A spare that was driven away and left: parked, it has another name than its place's. The object containers do not keep it (they never let a
    /// vehicle go, and its place fills again), so the usual clean-up takes it once nobody has been near for a while.
    /// </summary>
    internal static bool LeftSpare(RideKind kind, string name) => !name.StartsWith(SparePrefix, StringComparison.Ordinal)
        && (kind == HeavyCatalog.FireEngine || kind == HeavyCatalog.PloughLorry || kind == HeavyCatalog.FollowMeCar || kind == HeavyCatalog.BaggageTractor);

    private static string SpareName(Place p, int i) => FormattableString.Invariant($"{SparePrefix}{p.Site.Code}_{i}");

    /// <summary>Four times a second at most, for each airport: whether one is missing.</summary>
    private void Spares(Place p, WorldOrigin origin)
    {
        if (p.Pool is not { Spare: { Count: > 0 } spare } || VehicleManager.Instance is not { } vehicles) return;
        if (!Net.NetworkManager.DedicatedServer && Multiplayer.MultiplayerPeer is not (null or OfflineMultiplayerPeer)) return;
        double now = GameClock.Now;
        if (now < p.SparesAt) return;
        p.SparesAt = now + 3;
        if (p.SpareEmpty.Length != spare.Count) { p.SpareEmpty = new double[spare.Count]; Array.Fill(p.SpareEmpty, double.NegativeInfinity); }
        for (int i = 0; i < spare.Count; i++)
        {
            string name = SpareName(p, i);
            ref double empty = ref p.SpareEmpty[i];
            if (vehicles.GetNodeOrNull(name) != null) { empty = double.NaN; continue; }
            if (double.IsNaN(empty)) empty = now;
            if (now - empty < SpareAgain) continue;
            var spec = HeavyCatalog.For(SpareOf(spare[i].Vehicle))!;
            // its room's front is its bumper's place; a truck stands at the middle of its mass
            var at = spare[i].Pose.Move(RampModels.Bumper(spec.Kind) - HeavyMesh.Cg(spec.Sections[0], 0.5f));
            if (High(p, at.At) is not { } high) continue;
            var there = p.At * new Vector3(at.At.X, high, -at.At.Y);
            if (!double.IsNegativeInfinity(empty) && (_at.Any(e => e.DistanceTo(there) < SpareUnseen)
                || GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().Any(r => r.Ride == spec.Kind && r.GlobalPosition.DistanceTo(there) < VehicleManager.LonelyDistance)
                || vehicles.GetChildren().OfType<VehicleBody>().Any(v => !v.IsQueuedForDeletion() && v.GlobalPosition.DistanceTo(there) is var far
                    // the one that was taken is still about, driven (above) or left where players near it keep the clean-up away: no second one
                    && (far < 7 || far < VehicleManager.LonelyDistance && LeftSpare(v.Kind, v.Name) && v.Kind == spec.Kind)))) continue;
            var ahead = p.At.Basis * new Vector3(at.Ahead.X, 0, -at.Ahead.Y);
            var ride = new Truck(spec);
            var state = new VehicleState(spec.Kind, origin.ToGlobal(there), origin.Frame.GridYawOf(there, MathF.Atan2(-ahead.X, -ahead.Z)), Vector3.Zero, ride.MaxHealth,
                EngineOn: false, Wrecked: false, Throttle: 0f, SpawnedAt: VehicleState.Now, Flags: ride.ParkedFlags, Load: 0.5f);
            if (vehicles.Place(state, name) != null) { empty = double.NaN; GD.Print($"[airramp] {p.Site.Code}: a {spec.Label} for whoever wants to drive it"); }
        }
    }
}

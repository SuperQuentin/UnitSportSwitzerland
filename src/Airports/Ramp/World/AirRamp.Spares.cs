using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Traffic;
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

    private static string SpareName(string code, int i) => FormattableString.Invariant($"{SparePrefix}{code}_{i}");

    /// <summary>An airport with players near it, for its spare vehicles alone.</summary>
    private sealed class SpareField
    {
        public required AirTraffic.Field Field;
        public required Task<RampPool> Planning;
        /// <summary>Since when each place is empty; NaN: it is not, -infinity: never filled.</summary>
        public double[] Empty = [];
    }
    /// <summary>By their codes, and kept: a place that was emptied stays so for its time, whoever comes and goes.</summary>
    private readonly Dictionary<string, SpareField> _spares = [];
    /// <summary>For the checks: an airport's plan, once read.</summary>
    internal Terrain.Format.Airports.AirportSite? SiteOf(string code) => Sites()?.FirstOrDefault(s => s.Code == code);
    /// <summary>Where the security car of an airport waits (#3264), on whoever decides; null: not planned yet, or there is no room for one.</summary>
    internal RampPose? SecurityPost(string code) => _spares.TryGetValue(code, out var p) && p.Planning.IsCompletedSuccessfully ? p.Planning.Result.Security : null;
    private readonly List<Vector3> _people = [];
    private double _sparesAt;

    /// <summary>
    /// Every three seconds: whether one is missing at an airport with a player near. Of the players, not of whom this copy plans the ramp for: a server
    /// plans that only round its bots. The places need no flights (<see cref="RampPool.Spare"/>), so they are planned without any.
    /// </summary>
    private void Spares(AirTraffic air, WorldOrigin origin)
    {
        double now = GameClock.Now;
        if (now < _sparesAt) return;
        _sparesAt = now + 3;
        if (VehicleManager.Instance is not { } vehicles) return;
        if (!Net.NetworkManager.DedicatedServer && Multiplayer.MultiplayerPeer is not (null or OfflineMultiplayerPeer)) return;
        _people.Clear();
        foreach (var r in _players()) _people.Add(r.GlobalPosition);
        if (_people.Count == 0 || Sites() is not { } sites) return;
        foreach (var f in air.Fields)
        {
            var here = origin.ToWorld(f.At);
            // (with no aircraft there too: at night, or before its flights have begun)
            if (!_people.Exists(e => new Vector2(e.X - here.X, e.Z - here.Z).Length() < Wake)) continue;
            if (!_spares.TryGetValue(f.Code, out var p) || p.Field != f)
            {
                if (sites.FirstOrDefault(s => s.Code == f.Code) is not { } site) continue;
                _spares[f.Code] = p = new SpareField { Field = f, Empty = p?.Empty ?? [], Planning = Aside(() =>
                {
                    var bridges = SiteBridges.Of(site);
                    return RampPool.Of(new ServiceRoads(site), [], 0, s => Gives(bridges, s), bridges.Standing(), new ApronBuses(new ServiceRoads(site), bridges.BusDoors));
                }) };
                p.Planning.ContinueWith(t => GD.PushError($"[airramp] {site.Code}: no places for the vehicles anybody may drive: {t.Exception?.GetBaseException()}"), TaskContinuationOptions.OnlyOnFaulted);
            }
            if (p.Planning.IsCompletedSuccessfully) Fill(p, new Transform3D(new Basis(origin.WorldTurn(here, Quaternion.Identity)), here), vehicles, origin, now);
        }
    }

    private void Fill(SpareField p, Transform3D plane, VehicleManager vehicles, WorldOrigin origin, double now)
    {
        var spare = p.Planning.Result.Spare;
        if (p.Empty.Length != spare.Count) { p.Empty = new double[spare.Count]; Array.Fill(p.Empty, double.NegativeInfinity); }
        for (int i = 0; i < spare.Count; i++)
        {
            string name = SpareName(p.Field.Code, i);
            ref double empty = ref p.Empty[i];
            if (vehicles.GetNodeOrNull(name) != null) { empty = double.NaN; continue; }
            if (double.IsNaN(empty)) empty = now;
            if (now - empty < SpareAgain) continue;
            var spec = HeavyCatalog.For(SpareOf(spare[i].Vehicle))!;
            // its room's front is its bumper's place; a truck stands at the middle of its mass
            var at = spare[i].Pose.Move(RampModels.Bumper(spec.Kind) - HeavyMesh.Cg(spec.Sections[0], 0.5f));
            var there = plane * new Vector3(at.At.X, 0, -at.At.Y);
            if (!_ground.TryGetHeight(there, out float high)) continue;
            there.Y = high;
            // the first time there is nothing to hide
            if (!double.IsNegativeInfinity(empty) && _people.Exists(e => e.DistanceTo(there) < SpareUnseen)) continue;
            // the one that was taken is still about, driven or left where players near it keep the clean-up away: no second one
            if (_players().Any(r => r.Ride == spec.Kind && r.GlobalPosition.DistanceTo(there) < VehicleManager.LonelyDistance)) continue;
            // (those beside it in the row are in nobody's way)
            if (vehicles.GetChildren().OfType<VehicleBody>().Any(v => !v.IsQueuedForDeletion() && !v.Name.ToString().StartsWith(SparePrefix, StringComparison.Ordinal)
                && v.GlobalPosition.DistanceTo(there) is var far && (far < 7 || far < VehicleManager.LonelyDistance && v.Kind == spec.Kind))) continue;
            var ahead = plane.Basis * new Vector3(at.Ahead.X, 0, -at.Ahead.Y);
            var ride = new Truck(spec);
            var state = new VehicleState(spec.Kind, origin.ToGlobal(there), origin.Frame.GridYawOf(there, MathF.Atan2(-ahead.X, -ahead.Z)), Vector3.Zero, ride.MaxHealth,
                EngineOn: false, Wrecked: false, Throttle: 0f, SpawnedAt: VehicleState.Now, Flags: ride.ParkedFlags, Load: 0.5f);
            if (vehicles.Place(state, name) != null) { empty = double.NaN; GD.Print($"[airramp] {p.Field.Code}: a {spec.Label} for whoever wants to drive it"); }
        }
    }
}

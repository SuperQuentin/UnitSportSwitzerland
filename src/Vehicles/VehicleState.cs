using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Vehicles;

/// <summary>
/// Everything a vehicle is, at the moment it changes hands: from the player who was driving it to
/// the world (getting out, crashing), or back (getting in). Travels over the network as a
/// Godot Dictionary, which is what a MultiplayerSpawner's spawn data and an RPC can carry. Its
/// position is a <see cref="GlobalPos"/> (#185): it crosses the network, and the server keeps it for as
/// long as the vehicle stands there. Its <see cref="Yaw"/>, <see cref="Velocity"/> and a boat's or an
/// airliner's attitude (<see cref="Angles"/>) are in the LV95 grid's axes at that place (grid north
/// until G2 A1, a flat world's axes): <see cref="ToDict"/> sends them in ECEF, local ENU and true north
/// (#1503, protocol 93), the object containers save that form too (G2 A2b).
/// </summary>
public readonly record struct VehicleState(
    RideKind Kind,
    GlobalPos Position,
    float Yaw,
    Vector3 Velocity,
    float Health,
    bool EngineOn,
    bool Wrecked,
    float Throttle,
    double SpawnedAt,
    long Owner = 0,
    string Name = "",
    bool Headlights = false,
    bool RoofOpen = false,
    // a car's garage parts (CarTuning bits) and which of its doors stand open (CarRig bits):
    // they belong to this car, so they go wherever it goes — parked, claimed, a late joiner's spawn
    long Tuning = 0,
    byte DoorsOpen = 0,
    // a car's preset (CarSetups id, #40): it belongs to this car too
    int Setup = 0,
    // a truck's coupled trailer (TrailerCatalog code, with its load), or a lone trailer's own (#70)
    int Train = 0,
    // the articulation of every joint, rad: a parked train stands as it was left
    Vector3 Angles = default,
    // a truck's or a bus's lamps, doors, kneel and destination (Truck.PackFlags), and its own load 0..1
    int Flags = 0,
    float Load = 0.5f,
    // the live station its radio was left on (Audio.Live.Stations id, 0 = off; #179)
    int Radio = 0,
    // the CD in its stereo (Items.RadioPlay, empty = none; #211)
    string Cd = "",
    // parked in a hold (#418): the vehicle carrying it (a FootPlayer's name, or "v:" and a parked
    // vehicle's), the section, and where it stands in that section's frame; it goes where that goes
    string Carrier = "",
    int CarrierSection = 0,
    Vector3 CarrierPos = default,
    float CarrierYaw = 0f,
    // which vehicle this is to the object containers (#689): given by the server when it first
    // enters the world and kept through every sleep, wake and restart; 0 = not persisted
    long Oid = 0,
    // a train's place on its track (#2135): the legs' ids rearmost first (TrackPath.WriteIds) and the head's metres along
    // them (TrackPath.Along); every peer poses its cars from them in its own rail network. Its consist is in Flags.
    long[]? Track = null,
    float TrackArc = 0f)
{
    /// <summary>The ride this state is: a car with its preset and parts, a truck with its trailer, a lone trailer.</summary>
    public Rideable? CreateRide()
    {
        if (Kind == RideKind.Trailer) return new ParkedTrailer(Train, Angles);
        // a train with its consist, the end it leads from, its reverser and doors (#2135)
        if (Kind == RideKind.Train) return Player.Train.Parked(Flags);
        if (HeavyCatalog.For(Kind) is { } heavy)
        {
            var truck = new Truck(heavy, Train, Load);
            truck.SetAngles(Angles);
            truck.UnpackFlags(Flags);
            return truck;
        }
        if (Airliner.For(Kind) is { } airliner)
        {
            airliner.UnpackFlags(Flags);
            if (Angles != default) airliner.Aloft(Angles, Velocity);
            return airliner;
        }
        // airstairs at the height they were left (#417)
        if (Kind == RideKind.Airstairs) { var stairs = new Airstairs(); stairs.UnpackFlags(Flags); return stairs; }
        // a forklift with its forks where they were left, and whatever is on them (#583)
        if (Kind == RideKind.Forklift) { var lift = new Forklift(); lift.UnpackFlags(Flags); return lift; }
        if (Kind is RideKind.Excavator or RideKind.MiniExcavator) { var arm = new Excavator(Kind == RideKind.MiniExcavator); arm.UnpackFlags(Flags); return arm; }
        if (Kind is RideKind.WheelLoader or RideKind.WheelLoaderForks) { var loader = new WheelLoader(Kind == RideKind.WheelLoaderForks); loader.UnpackFlags(Flags); return loader; }
        if (Kind == RideKind.CompactRoller) { var roller = new CompactRoller(); roller.UnpackFlags(Flags); return roller; }
        if (Kind == RideKind.MiniDumper) { var dumper = new MiniDumper(); dumper.UnpackFlags(Flags); return dumper; }
        if (Kind == RideKind.Telehandler) { var boom = new Telehandler(); boom.UnpackFlags(Flags); return boom; }
        // an e-bike with its battery and its mode as they were left (#1167)
        if (BicycleCatalog.For(Kind) is { Assist: not null } ebike) { var bike = new Bicycle(ebike); bike.UnpackFlags(Flags, Load); return bike; }
        // a saucer with its ramp and lamps as they were left (#861)
        if (Kind == RideKind.Ufo) { var ufo = new Ufo(); ufo.UnpackFlags(Flags); return ufo; }
        return CarSetups.Ride(Kind, Setup, Tuning);
    }

    /// <summary>
    /// How many vehicles this state is to the server's count: a train is a truck and a trailer. A
    /// boat on its trailer is a boat of its own, parked on it (#463), and counts as itself.
    /// </summary>
    public int Units => Kind != RideKind.Trailer && Train != 0 ? 2 : 1;

    /// <summary>A boat's or an airliner's <see cref="Angles"/> are its attitude (the axes' business); a truck's its joints'.</summary>
    private bool AnglesAreAttitude => Boat.IsBoat(Kind) || Airliner.IsAirliner(Kind);

    /// <summary>The state on the wire (a spawn, an RPC): ECEF, the local ENU and true north (#1503).</summary>
    public Godot.Collections.Dictionary ToDict()
    {
        var enu = Lv95Grid.Axes(Position);
        var d = new Godot.Collections.Dictionary
        {
        ["kind"] = (int)Kind,
        ["yaw"] = enu.TrueYaw(Yaw),
        ["vel"] = enu.ToEnu(Velocity),
        ["hp"] = Health,
        ["engine"] = EngineOn,
        ["wrecked"] = Wrecked,
        ["throttle"] = Throttle,
        ["at"] = SpawnedAt,
        ["owner"] = Owner,
        ["name"] = Name,
        ["lights"] = Headlights,
        ["roof"] = RoofOpen,
        ["tune"] = Tuning,
        ["doors"] = DoorsOpen,
        ["setup"] = Setup,
        ["train"] = Train,
        ["angles"] = !AnglesAreAttitude || Angles == default ? Angles : enu.ToEnu(Quaternion.FromEuler(Angles)).GetEuler(),
        ["flags"] = Flags,
        ["load"] = Load,
        ["radio"] = Radio,
        ["cd"] = Cd,
        };
        if (Oid != 0) d["oid"] = Oid;
        if (Track is { Length: > 0 })
        {
            d["track"] = Track;
            d["tarc"] = TrackArc;
        }
        if (Carrier != "")
        {
            d["carrier"] = Carrier;
            d["csec"] = CarrierSection;
            d["cpos"] = CarrierPos;
            d["cyaw"] = CarrierYaw;
        }
        Position.Write(d);
        return d;
    }

    /// <summary>A state from <see cref="ToDict"/> (the wire, and the object containers since G2 A2b) or a container record saved before it (LV95 and grid north: its migration), told apart by their keys.</summary>
    public static VehicleState FromDict(Godot.Collections.Dictionary d)
    {
        var s = Read(d);
        if (!GlobalPos.IsWire(d)) return s;
        // from the wire: the local ENU and true north at its place, in GlobalPos's axes there
        var enu = Lv95Grid.Axes(s.Position);
        return s with
        {
            Yaw = enu.Yaw(s.Yaw),
            Velocity = enu.FromEnu(s.Velocity),
            Angles = !s.AnglesAreAttitude || s.Angles == default ? s.Angles : enu.FromEnu(Quaternion.FromEuler(s.Angles)).GetEuler(),
        };
    }

    private static VehicleState Read(Godot.Collections.Dictionary d) => new(
        (RideKind)d["kind"].AsInt32(),
        GlobalPos.Read(d),
        d["yaw"].AsSingle(),
        d["vel"].AsVector3(),
        d["hp"].AsSingle(),
        d["engine"].AsBool(),
        d["wrecked"].AsBool(),
        d["throttle"].AsSingle(),
        d["at"].AsDouble(),
        d["owner"].AsInt64(),
        d["name"].AsString(),
        d.TryGetValue("lights", out var lights) && lights.AsBool(),
        d.TryGetValue("roof", out var roof) && roof.AsBool(),
        // from another peer: parts past their options read as Stock
        CarTuning.Unpack(d.TryGetValue("tune", out var tune) ? tune.AsInt64() : 0).Pack(),
        (byte)((d.TryGetValue("doors", out var doors) ? doors.AsInt32() : 0) & (15 | DriverDoorShuts)),
        // from another peer: out of range reads as Stock
        d.TryGetValue("setup", out var setup) ? CarSetups.Clamp(setup.AsInt32()) : 0,
        // from another peer: an unknown trailer reads as none
        d.TryGetValue("train", out var train) ? TrailerCatalog.Clean(train.AsInt32()) : 0,
        d.TryGetValue("angles", out var angles) ? angles.AsVector3() : default,
        d.TryGetValue("flags", out var flags) ? flags.AsInt32() : 0,
        d.TryGetValue("load", out var load) ? Mathf.Clamp(load.AsSingle(), 0f, 1f) : 0.5f,
        // from another peer: an unknown station reads as off
        d.TryGetValue("radio", out var radio) && Audio.Live.Stations.For(radio.AsInt32()) != null ? radio.AsInt32() : 0,
        // from another peer: anything but a well-formed play reads as no CD
        d.TryGetValue("cd", out var cd) && Items.RadioPlay.Decode(cd.AsString()) is { } play ? play.Encode() : "",
        d.TryGetValue("carrier", out var carrier) ? carrier.AsString() : "",
        d.TryGetValue("csec", out var csec) ? Mathf.Clamp(csec.AsInt32(), 0, 15) : 0,
        d.TryGetValue("cpos", out var cpos) ? cpos.AsVector3().LimitLength(100f) : default,
        d.TryGetValue("cyaw", out var cyaw) ? cyaw.AsSingle() : 0f,
        d.TryGetValue("oid", out var oid) ? oid.AsInt64() : 0,
        // from another peer: at most MaxTrackLegs legs, the head on them
        d.TryGetValue("track", out var track) && track.AsInt64Array() is { Length: > 0 and <= MaxTrackLegs } legs ? legs : null,
        d.TryGetValue("tarc", out var tarc) ? Mathf.Clamp(tarc.AsSingle(), 0f, 100_000f) : 0f);

    /// <summary>The most legs a parked train's <see cref="Track"/> may name (#2135): a train and a little either side, on short pieces.</summary>
    public const int MaxTrackLegs = 64;

    /// <summary>Parked in a hold (#418): carried by <see cref="Carrier"/>.</summary>
    public bool InHold => Carrier != "";

    /// <summary>
    /// In <see cref="DoorsOpen"/> of a car just got out of: the driver's door is only open because
    /// they got out, and shuts behind them (<see cref="VehicleBody"/>). Not a door.
    /// </summary>
    public const byte DriverDoorShuts = 16;

    /// <summary>The server's wall clock, which <c>SpawnedAt</c> is stamped by and read against on every peer (#452).</summary>
    public static double Now => Net.ClockSync.ServerUnixNow;

    /// <summary>
    /// A fresh <see cref="Oid"/>: random 63 bits, so nothing has to be counted across restarts; a
    /// film's shot draws them from its pinned seed (<see cref="Core.RunSeeds.NewId"/>, #924).
    /// </summary>
    public static long NewOid() => Core.RunSeeds.NewId();
}

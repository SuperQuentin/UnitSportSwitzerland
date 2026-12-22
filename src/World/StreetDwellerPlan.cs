using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;

namespace UnitSport.World;

/// <summary>What a street dweller (#2318) does: sits on a bench, waits at a stop (seated or standing), looks in a window, chats.</summary>
public enum DwellerKind : byte
{
    Bench, StopSeat, StopStand, Window, Chat,
    /// <summary>A village's (S32, #2571): someone out at their own door, looking down the lane.</summary>
    Doorstep,
    /// <summary>A farmer standing in the farmyard by a barn's door (S32).</summary>
    Farm,
    /// <summary>A village square's (S32): people stopped by the fountain or under the linden, chatting.</summary>
    Square,
    /// <summary>Someone in the garden (S32): bent over the vegetable patch, at the laundry line.</summary>
    Garden,
}

/// <summary>
/// One place a street dweller can be, in the tile node's frame: <see cref="At"/> the hip (seated) or the feet (standing),
/// facing <see cref="Yaw"/> (a figure looks down its node's −Z: <c>atan2(−f.x, −f.z)</c>), standing on <see cref="Floor"/>.
/// Places of one <see cref="Group"/> (a bench, a stop's shelter, a chatting pair) come and go together, numbered by
/// <see cref="Place"/> of <see cref="Places"/>. <see cref="Scale"/>: how busy the place is (its settlement class), 0..1.
/// </summary>
public readonly record struct DwellerSpot(DwellerKind Kind, uint Group, int Place, int Places, Vector3 At, float Yaw, float Floor, float Scale)
{
    public bool Seated => Kind is DwellerKind.Bench or DwellerKind.StopSeat;
}

/// <summary>A building's door the dwellers read (#2318): where, the way out, its width, and whether a shop window flanks it.</summary>
public readonly record struct FrontDoor(Vector3 Position, Vector3 Outward, float Width, bool Shop,
    BuildingKind Kind = BuildingKind.House, bool Vehicle = false);

/// <summary>
/// Where the street's stationary people go (#2318, street life of #2250): pure, from what the tile already planned, so every
/// client places the same people. On S6's benches (<see cref="ClutterKind.Bench"/>), on a stop's shelter bench and by its totem
/// (the road tile's <see cref="PointPropType.StopFurniture"/> and stop props), before a shop's windows either side of its door,
/// and a pair stopped for a chat beside a door where the sidewalk is wide. Each spot carries its place's busy-ness
/// (<see cref="Scale"/>): a city centre's or an old town's 1, a mountain village's a bench and a stop's few, open country's none
/// but a stop's. A village (S32, #2571) has its own: someone out at a house's door, a farmer by a barn, a chat by the square's
/// fountain or linden, the village's benches (#2267's dressing). When they are there is <c>PatronSchedule</c>'s, by the hour.
/// </summary>
public static class StreetDwellerPlan
{
    /// <summary>A bench's hip above its foot: the slats' top at 0.46 m and the thighs on them.</summary>
    public const float BenchHip = 0.49f;
    /// <summary>A stop bench's seat (<c>StopFurniture.Bench</c>, 45 cm) and the hip above it.</summary>
    public const float StopHip = 0.48f;
    /// <summary>A window shopper's distance from the wall, and how far past the door's edge the window's middle is (m).</summary>
    public const float WindowOut = 0.65f, WindowPast = 1.3f;
    /// <summary>A chat: how far out from the wall, how far past the door's edge, half the pair's gap (m), and the carriageway at least that far.</summary>
    public const float ChatOut = 1.4f, ChatPast = 3.0f, ChatHalf = 0.45f, ChatRoom = 2.6f;
    /// <summary>The share of doors that have a chatting pair's spot beside them.</summary>
    public const double ChatShare = 0.3;
    /// <summary>A village's chat needs only this much room from the carriageway (m): its lanes have no sidewalk, the pair stands on the verge.</summary>
    public const float VillageChatRoom = 1.2f;
    /// <summary>The share of a village's house doors with someone out at them (S32), and how far out and past the door's edge (m).</summary>
    public const double DoorstepShare = 0.65;
    public const float DoorstepOut = 0.9f, DoorstepPast = 0.35f;
    /// <summary>The share of barn doors with a farmer by them (S32), and where: out in the yard and past the door's edge (m).</summary>
    public const double FarmShare = 0.6;
    public const float FarmOut = 2.2f, FarmPast = 0.8f;
    /// <summary>The square's people stand this far from a fountain's or a linden's middle (m).</summary>
    public const float FountainOut = 1.3f, LindenOut = 2.4f;

    /// <summary>How busy a kind of dweller is in a class of place, 0 (never) .. 1 (a centre at its busiest hour).</summary>
    public static float ClassScale(DwellerKind k, SettlementClass c) => k switch
    {
        DwellerKind.Bench => c switch
        {
            SettlementClass.OldTown or SettlementClass.CityCentre => 1f, SettlementClass.CityResidential => 0.55f,
            SettlementClass.Suburb => 0.35f, SettlementClass.Village => 0.5f, SettlementClass.MountainVillage => 0.4f,
            SettlementClass.Hamlet => 0.3f, _ => 0f,
        },
        DwellerKind.StopSeat or DwellerKind.StopStand => c switch
        {
            SettlementClass.OldTown or SettlementClass.CityCentre => 1f, SettlementClass.CityResidential => 0.7f,
            SettlementClass.Suburb => 0.45f, SettlementClass.Village => 0.45f, SettlementClass.MountainVillage => 0.35f, _ => 0.15f,
        },
        DwellerKind.Window => c switch
        {
            SettlementClass.OldTown or SettlementClass.CityCentre => 1f, SettlementClass.CityResidential => 0.45f,
            SettlementClass.Suburb or SettlementClass.Village => 0.2f, _ => 0f,
        },
        DwellerKind.Chat => c switch
        {
            SettlementClass.OldTown or SettlementClass.CityCentre => 1f, SettlementClass.CityResidential => 0.35f,
            SettlementClass.Village => 0.35f, SettlementClass.MountainVillage => 0.3f, SettlementClass.Hamlet => 0.25f, _ => 0f,
        },
        // a village's (S32): fewer than a town's crowd, but someone in most views of a lane by day
        DwellerKind.Doorstep => c switch
        {
            SettlementClass.Village => 0.75f, SettlementClass.MountainVillage => 0.7f, SettlementClass.Hamlet => 0.55f,
            SettlementClass.Suburb => 0.15f, _ => 0f,
        },
        DwellerKind.Garden => c switch
        {
            SettlementClass.Village or SettlementClass.MountainVillage or SettlementClass.Hamlet => 0.55f,
            SettlementClass.Suburb => 0.3f, _ => 0f,
        },
        DwellerKind.Farm => c switch
        {
            SettlementClass.OldTown or SettlementClass.CityCentre or SettlementClass.CityResidential => 0f,
            SettlementClass.Suburb => 0.3f, _ => 0.6f,
        },
        DwellerKind.Square => c switch
        {
            SettlementClass.Village => 0.8f, SettlementClass.MountainVillage => 0.7f, SettlementClass.Hamlet => 0.5f,
            SettlementClass.Suburb => 0.4f, _ => 0f,
        },
        _ => 0f,
    };

    /// <summary>
    /// The tile's dwellers' spots. <paramref name="ground"/>: the ground's height at a point of the node's frame (null: not
    /// known there, the spot is left out); <paramref name="carriageway"/>: how far the nearest carriageway is from a point (m).
    /// </summary>
    public static List<DwellerSpot> Plan(StreetLife life, IReadOnlyList<FrontDoor> doors, Func<Vector3, float?> ground,
        Func<Vector3, float> carriageway)
    {
        var spots = new List<DwellerSpot>();
        var taken = new Grid();
        if (life.Clutter is { } clutter)
            foreach (var it in clutter) taken.Add(it.Foot.X, it.Foot.Z, it.Kind == ClutterKind.Bench ? 1.0f : 0.4f);
        if (life.Clutter is { } benches)
            foreach (var it in benches)
                if (it.Kind == ClutterKind.Bench) Bench(it, life.Map, spots);
        if (life.Roads is { } roads) Stops(roads, life.Map, spots, taken);
        if (life.Village is { } dress)
        {
            // the dressing's pieces people would stand in: its benches (a fountain, a linden, a woodpile and bales once their own
            // people stand by them)
            foreach (var it in dress)
                if (it.Kind == DressKind.Bench) Taken(it, taken);
            foreach (var it in dress)
                switch (it.Kind)
                {
                    case DressKind.Bench: VillageBench(it, life.Map, spots); break;
                    case DressKind.Fountain or DressKind.Linden:
                        Square(it, life.Map, ground, spots, taken);
                        taken.Add(it.At.X, it.At.Y, it.Kind == DressKind.Fountain ? 1.7f : 1.0f);
                        break;
                    case DressKind.VegetablePatch or DressKind.LaundryLine or DressKind.Woodpile or DressKind.HayBales:
                        Yard(it, life.Map, ground, spots, taken);
                        if (it.Kind is DressKind.Woodpile or DressKind.HayBales) Taken(it, taken);
                        break;
                }
        }
        foreach (var d in doors) Door(d, life.Map, ground, carriageway, spots, taken);
        return spots;
    }

    private static void Taken(in DressItem it, Grid taken) => taken.Add(it.At.X, it.At.Y, Math.Clamp(it.Length * 0.5f + 0.3f, 1f, 1.8f));

    /// <summary>A dress piece's front (its +Z turned by its yaw) on the plan.</summary>
    private static Vector3 FrontOf(in DressItem it) => new(Mathf.Sin(it.Yaw), 0f, Mathf.Cos(it.Yaw));

    // a village's bench (#2267's dressing, S32): two seats on it, as a street bench's
    private static void VillageBench(in DressItem it, SettlementMap map, List<DwellerSpot> spots)
    {
        float scale = ClassScale(DwellerKind.Bench, map.At(it.At.X, it.At.Y));
        if (scale <= 0) return;
        var f = FrontOf(it);
        var along = new Vector3(f.Z, 0, -f.X);
        var foot = new Vector3(it.At.X, it.Y, it.At.Y);
        uint group = Key(foot.X, foot.Z, 0xB3C4u);
        float half = Math.Min(0.45f, it.Length * 0.5f - 0.3f);
        if (half <= 0.1f) return;
        for (int p = 0; p < 2; p++)
        {
            var at = foot + along * (p == 0 ? -half : half) + f * 0.1f + Vector3.Up * BenchHip;
            spots.Add(new DwellerSpot(DwellerKind.Bench, group, p, 2, at, YawOf(f), it.Y, scale));
        }
    }

    // a village's garden and farmyard (S32): someone bent over the vegetable patch, at the laundry line, by the woodpile or the
    // bales (the dressing's pieces, #2267), on the piece's open side
    private static void Yard(in DressItem it, SettlementMap map, Func<Vector3, float?> ground, List<DwellerSpot> spots, Grid taken)
    {
        var kind = it.Kind is DressKind.Woodpile or DressKind.HayBales ? DwellerKind.Farm : DwellerKind.Garden;
        float scale = ClassScale(kind, map.At(it.At.X, it.At.Y));
        if (scale <= 0) return;
        var f = FrontOf(it);
        var along = new Vector3(f.Z, 0, -f.X);
        var mid = new Vector3(it.At.X, it.Y, it.At.Y);
        uint key = Key(mid.X, mid.Z, 0x9A2Du);
        float side = Unit(key, 1) < 0.5 ? -1f : 1f;
        // where they stand, and the way they look: at the patch's front, the line's middle, beside the pile or the bales
        (Vector3 at, Vector3 look) = it.Kind switch
        {
            DressKind.VegetablePatch => (mid + f * 2.65f + along * side * 0.6f, -f),
            DressKind.LaundryLine => (mid + f * 0.55f + along * side * Math.Min(0.8f, it.Length * 0.3f), -f),
            DressKind.Woodpile => (mid + along * side * (it.Length * 0.5f + 0.6f) + f * 0.6f, (f - along * side * 0.6f).Normalized()),
            _ => (mid + along * side * (it.Length * 0.65f + 0.7f) + f * 0.9f, (f - along * side * 0.6f).Normalized()),
        };
        if (!taken.IsClear(at.X, at.Z, 0.4f) || ground(at) is not { } y || MathF.Abs(y - it.Y) > 0.8f) return;
        at.Y = y;
        spots.Add(new DwellerSpot(kind, Hash(key, (uint)it.Kind, 0x9A2Eu), 0, 1, at, YawOf(look), y, scale));
        taken.Add(at.X, at.Z, 0.4f);
    }

    // a village square (S32): a pair chatting by the fountain's long side or under the linden, and one more across from them
    private static void Square(in DressItem it, SettlementMap map, Func<Vector3, float?> ground, List<DwellerSpot> spots, Grid taken)
    {
        float scale = ClassScale(DwellerKind.Square, map.At(it.At.X, it.At.Y));
        if (scale <= 0) return;
        var f = FrontOf(it);
        var along = new Vector3(f.Z, 0, -f.X);
        var mid = new Vector3(it.At.X, it.Y, it.At.Y);
        float out_ = it.Kind == DressKind.Fountain ? FountainOut : LindenOut;
        uint key = Key(mid.X, mid.Z, 0x5C0Au);
        // the pair on the front side, facing each other along it; a third on the back side, looking at the water or the tree
        var c = mid + f * out_;
        var a = c - along * ChatHalf;
        var b = c + along * ChatHalf;
        if (taken.IsClear(a.X, a.Z, 0.4f) && taken.IsClear(b.X, b.Z, 0.4f) && ground(a) is { } ya && ground(b) is { } yb
            && MathF.Abs(ya - yb) < 0.3f && MathF.Abs(ya - it.Y) < 0.8f)
        {
            uint group = Hash(key, 1u, 0x5C1u);
            spots.Add(new DwellerSpot(DwellerKind.Square, group, 0, 2, a with { Y = ya }, YawOf((along + f * 0.3f).Normalized()), ya, scale));
            spots.Add(new DwellerSpot(DwellerKind.Square, group, 1, 2, b with { Y = yb }, YawOf((-along + f * 0.3f).Normalized()), yb, scale));
            taken.Add(a.X, a.Z, 0.4f);
            taken.Add(b.X, b.Z, 0.4f);
        }
        var o = mid - f * out_ + along * (Unit(key, 3) < 0.5 ? -0.6f : 0.6f);
        if (taken.IsClear(o.X, o.Z, 0.4f) && ground(o) is { } yo && MathF.Abs(yo - it.Y) < 0.8f)
        {
            spots.Add(new DwellerSpot(DwellerKind.Doorstep, Hash(key, 2u, 0x5C2u), 0, 1, o with { Y = yo }, YawOf(f), yo, scale));
            taken.Add(o.X, o.Z, 0.4f);
        }
    }

    private static float YawOf(Vector3 f) => Mathf.Atan2(-f.X, -f.Z);

    private static uint Key(float x, float z, uint salt) => Hash((uint)(int)MathF.Round(x * 100), (uint)(int)MathF.Round(z * 100), salt);

    private static void Bench(in ClutterItem it, SettlementMap map, List<DwellerSpot> spots)
    {
        float scale = ClassScale(DwellerKind.Bench, map.At(it.Foot.X, it.Foot.Z));
        if (scale <= 0) return;
        var f = it.Front with { Y = 0 };
        if (f.LengthSquared() < 1e-6f) return;
        f = f.Normalized();
        var along = new Vector3(f.Z, 0, -f.X);
        uint group = Key(it.Foot.X, it.Foot.Z, 0xBE7Cu);
        for (int p = 0; p < 2; p++)
        {
            var at = it.Foot + along * (p == 0 ? -0.45f : 0.45f) - f * 0.05f + Vector3.Up * BenchHip;
            spots.Add(new DwellerSpot(DwellerKind.Bench, group, p, 2, at, YawOf(f), it.Foot.Y, scale));
        }
    }

    private static void Stops(RoadTile roads, SettlementMap map, List<DwellerSpot> spots, Grid taken)
    {
        foreach (var p in roads.PointProps)
        {
            var front = new Vector3(-Mathf.Sin(p.Heading), 0f, -Mathf.Cos(p.Heading));
            var right = new Vector3(front.Z, 0f, -front.X);
            var foot = new Vector3(p.X, p.Y, p.Z);
            if (p.Type == PointPropType.StopFurniture)
            {
                // the bench along the shelter's back wall (StopFurniture's GlassShelter, WoodShelter) or alone, facing the road
                (float x, float y, float z, float length) bench = (StopPiece)p.Variant switch
                {
                    StopPiece.ShelterGlass => (0.2f, 0f, -0.4f, 1.8f),
                    StopPiece.ShelterGlassLong => (0f, 0f, -0.4f, 3.6f),
                    StopPiece.ShelterWood => (0f, 0.08f, WoodBench, 2.4f),
                    StopPiece.Bench => (0f, 0f, 0f, 1.8f),
                    _ => (0f, 0f, 0f, 0f),
                };
                if (bench.length <= 0) continue;
                float scale = ClassScale(DwellerKind.StopSeat, map.At(foot.X, foot.Z));
                if (scale <= 0) continue;
                int n = Math.Max(1, (int)(bench.length / 0.62f));
                uint group = Key(foot.X, foot.Z, 0x5EA7u);
                for (int k = 0; k < n; k++)
                {
                    float x = bench.x + (k + 0.5f - n * 0.5f) * (bench.length / n);
                    var at = foot + right * x + front * (bench.z - 0.05f) + Vector3.Up * (bench.y + StopHip);
                    spots.Add(new DwellerSpot(DwellerKind.StopSeat, group, k, n, at, YawOf(front), foot.Y + bench.y, scale));
                }
                taken.Add(foot.X, foot.Z, 1.5f);
            }
            else if (p.Type is PointPropType.BusStop or PointPropType.TramStop)
            {
                float scale = ClassScale(DwellerKind.StopStand, map.At(foot.X, foot.Z));
                if (scale <= 0) continue;
                // two standing by the totem, a step either side of it along the kerb, looking out for the bus
                uint group = Key(foot.X, foot.Z, 0x707Eu);
                int place = 0;
                var placed = new List<Vector3>(2);
                foreach (float s in (ReadOnlySpan<float>)[-1.1f, 1.1f])
                {
                    var at = foot + right * s + front * 0.3f;
                    if (!taken.IsClear(at.X, at.Z, 0.4f)) continue;
                    placed.Add(at);
                }
                foreach (var at in placed)
                {
                    spots.Add(new DwellerSpot(DwellerKind.StopStand, group, place++, placed.Count, at, YawOf(front), foot.Y, scale));
                    taken.Add(at.X, at.Z, 0.4f);
                }
            }
        }
    }

    /// <summary>A wood shelter's bench's distance from its middle (<c>StopFurniture.WoodShelter</c>: the back at half its depth, the bench 0.35 m in).</summary>
    private const float WoodBench = -0.9f + 0.35f;

    private static void Door(in FrontDoor d, SettlementMap map, Func<Vector3, float?> ground, Func<Vector3, float> carriageway,
        List<DwellerSpot> spots, Grid taken)
    {
        var o = d.Outward with { Y = 0 };
        if (o.LengthSquared() < 1e-6f) return;
        o = o.Normalized();
        var right = new Vector3(o.Z, 0, -o.X);
        var cls = map.At(d.Position.X, d.Position.Z);
        uint key = Key(d.Position.X, d.Position.Z, 0xD0E5u);
        // a barn's door (S32): a farmer out in the yard befside it, at its fside, looking over the yard
        if (d.Kind == BuildingKind.Agricultural)
        {
            if (ClassScale(DwellerKind.Farm, cls) is var fs and > 0 && Unit(key, 11) < FarmShare)
            {
                float fside = Unit(key, 12) < 0.5 ? -1f : 1f;
                var at = d.Position + right * fside * (d.Width * 0.5f + FarmPast) + o * FarmOut;
                if (taken.IsClear(at.X, at.Z, 0.5f) && ground(at) is { } y && MathF.Abs(y - d.Position.Y) < 1.2f)
                {
                    at.Y = y;
                    var look = (o - right * fside * 0.6f).Normalized();
                    spots.Add(new DwellerSpot(DwellerKind.Farm, Hash(key, 0xFA4Bu, 5u), 0, 1, at, YawOf(look), y, fs));
                    taken.Add(at.X, at.Z, 0.5f);
                }
            }
            return;
        }
        if (d.Vehicle) return;
        // a village house's door (S32): someone out at it, bedside the step, looking down the lane
        if (!d.Shop && d.Kind is BuildingKind.House or BuildingKind.Apartment && ClassScale(DwellerKind.Doorstep, cls) is var ds and > 0
            && Unit(key, 9) < DoorstepShare)
        {
            float dside = Unit(key, 10) < 0.5 ? -1f : 1f;
            var at = d.Position + right * dside * (d.Width * 0.5f + DoorstepPast) + o * DoorstepOut;
            if (taken.IsClear(at.X, at.Z, 0.4f) && ground(at) is { } y && MathF.Abs(y - d.Position.Y) < 0.8f)
            {
                at.Y = y;
                var look = (o + right * dside * 0.5f).Normalized();
                spots.Add(new DwellerSpot(DwellerKind.Doorstep, Hash(key, 0xD005u, 4u), 0, 1, at, YawOf(look), y, ds));
                taken.Add(at.X, at.Z, 0.4f);
            }
        }
        if (d.Shop && ClassScale(DwellerKind.Window, cls) is var ws and > 0)
            foreach (float s in (ReadOnlySpan<float>)[-1f, 1f])
            {
                var at = d.Position + right * s * (d.Width * 0.5f + WindowPast) + o * WindowOut;
                if (!taken.IsClear(at.X, at.Z, 0.35f) || ground(at) is not { } y || MathF.Abs(y - d.Position.Y) > 0.8f) continue;
                at.Y = y;
                spots.Add(new DwellerSpot(DwellerKind.Window, Hash(key, s > 0 ? 1u : 2u, 0x3A1u), 0, 1, at, YawOf(-o), y, ws));
                taken.Add(at.X, at.Z, 0.35f);
            }
        float cs = ClassScale(DwellerKind.Chat, cls);
        if (cs <= 0 || Unit(key, 7) >= ChatShare) return;
        float side = Unit(key, 8) < 0.5 ? -1f : 1f;
        var mid = d.Position + right * side * (d.Width * 0.5f + ChatPast) + o * ChatOut;
        bool village = cls is SettlementClass.Village or SettlementClass.MountainVillage or SettlementClass.Hamlet;
        if (carriageway(mid) < (village ? VillageChatRoom : ChatRoom)) return;
        var a = mid - right * ChatHalf;
        var b = mid + right * ChatHalf;
        if (!taken.IsClear(a.X, a.Z, 0.4f) || !taken.IsClear(b.X, b.Z, 0.4f)) return;
        if (ground(a) is not { } ya || ground(b) is not { } yb || MathF.Abs(ya - yb) > 0.25f || MathF.Abs(ya - d.Position.Y) > 0.8f) return;
        uint group = Hash(key, 0xC4A7u, 3u);
        // facing each other along the wall, a little turned to the street
        var fa = (right + o * 0.35f).Normalized();
        var fb = (-right + o * 0.35f).Normalized();
        spots.Add(new DwellerSpot(DwellerKind.Chat, group, 0, 2, a with { Y = ya }, YawOf(fa), ya, cs));
        spots.Add(new DwellerSpot(DwellerKind.Chat, group, 1, 2, b with { Y = yb }, YawOf(fb), yb, cs));
        taken.Add(a.X, a.Z, 0.4f);
        taken.Add(b.X, b.Z, 0.4f);
    }

    /// <summary>A number in [0, 1) from a key and a salt.</summary>
    private static double Unit(uint k, uint salt) => Hash(k, salt, 0xA511E9B3u) / 4294967296.0;

    private static uint Hash(uint a, uint b, uint c)
    {
        uint h = 2166136261u;
        h = (h ^ a) * 16777619u;
        h = (h ^ b) * 16777619u;
        h = (h ^ c) * 16777619u;
        h ^= h >> 15;
        h *= 0x2C1B3C6Du;
        h ^= h >> 12;
        h *= 0x297A2D39u;
        h ^= h >> 15;
        return h;
    }

    /// <summary>Circles already taken (clutter, shelters, the spots placed), in 2 m cells: a new spot keeps its circle off them.</summary>
    private sealed class Grid
    {
        private const float Cell = 2f;
        private readonly Dictionary<long, List<(float X, float Z, float R)>> _cells = new();

        private static long KeyOf(int r, int c) => ((long)r << 32) ^ (uint)c;

        public void Add(float x, float z, float r)
        {
            long k = KeyOf((int)MathF.Floor(z / Cell), (int)MathF.Floor(x / Cell));
            if (!_cells.TryGetValue(k, out var list)) _cells[k] = list = new List<(float, float, float)>(2);
            list.Add((x, z, r));
        }

        public bool IsClear(float x, float z, float r)
        {
            int r0 = (int)MathF.Floor(z / Cell), c0 = (int)MathF.Floor(x / Cell);
            for (int dr = -1; dr <= 1; dr++)
                for (int dc = -1; dc <= 1; dc++)
                {
                    if (!_cells.TryGetValue(KeyOf(r0 + dr, c0 + dc), out var list)) continue;
                    foreach (var (bx, bz, br) in list)
                    {
                        float dx = bx - x, dz = bz - z, d = br + r;
                        if (dx * dx + dz * dz < d * d) return false;
                    }
                }
            return true;
        }
    }
}

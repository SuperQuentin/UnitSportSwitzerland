using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Interiors;

/// <summary>
/// What E would act on (#1286): one rule picks the floating prompt's words and the outline together, in
/// <see cref="FootPlayer.TryInteract"/>'s order, so the prompt, the border and what E does never disagree.
/// A world item and a vehicle's door are outlined by their own pointers (<see cref="Highlight"/>,
/// <see cref="Vehicles.VehicleReach"/>): where E takes one of them first, this names nothing; where
/// something comes before them (a crate at the feet, a crane's ladder), <see cref="InteractOutline.Outranks"/>
/// turns their border off.
/// </summary>
public partial class InteriorManager
{
    /// <summary>What E would do for <paramref name="p"/> on foot, and to what; null for nothing (or an item or a vehicle's door).</summary>
    public Interaction? Interacting(FootPlayer p, out Outranking outranks)
    {
        outranks = Outranking.ItemAndVehicle;
        // a ski lift's bottom station (#912), then a Battle Royale crate at your feet (#194), as E takes them first
        if (p.LiftStationInteraction() is { } lift) return lift;
        if (p.CoasterInteraction() is { } coaster) return coaster;   // its platform (#2585), as E takes it
        if (BattleRoyale.BrCrates.Instance?.InteractionFor(p) is { } crate) return crate;
        outranks = Outranking.None;
        // a world item pointed at (outdoors a radio too: indoors E leaves a radio alone)
        if (Highlight.Pointed is DroppedItem || !p.Indoors && Highlight.Pointed != null) return null;
        // a bus's door button in reach, inside or out (#162)
        if (!p.Indoors && p.DoorButtonInteraction() is { } button)
        {
            outranks = Outranking.Vehicle;
            return button;
        }
        if (p.Indoors)
        {
            if (Vehicles.VehicleReach.Current != null || _current == null) return null;
            // what E would act on in here, the one looked at first (#2342 note 6), else Inside's order
            int i = Pick(p, Inside, InsideHits, InsideHidden, out _);
            return i >= 0 ? InsideHits[i] : null;
        }
        // a building site crane's ladder or its remote's box (#618); a farm stand or a buyer (#494); a
        // chest, a seal's stack, a burrow (#1227); a summit cross, a board (#1224): all before a vehicle
        outranks = Outranking.Vehicle;
        if (p.CraneInteraction() is { } crane) return crane;
        if (World.Moon.ColonyAirlocks.InteractionFor(p) is { } airlock) return airlock;
        if (World.Moon.ColonyTerminals.InteractionFor(p) is { } terminal) return terminal;
        if (Pick(p, Outside, OutsideHits, OutsideHidden, out _) is >= 0 and var o) return OutsideHits[o];
        outranks = Outranking.None;
        if (Vehicles.VehicleReach.Current != null) return null;
        // a building site's skip or materials faced (#627), a building's door; then another player looked
        // at (#495), a concert's light desk, a stand's seat (#885)
        return Loot.LootService.Instance?.YardInteractionFor(p) ?? OutsideDoorInteraction(p)
            ?? p.FighterInteraction() ?? p.LightDeskInteraction() ?? p.SeatInteraction();
    }

    /// <summary>Whether the prompt names something E would act on, as of its last look: a dance is offered only where nothing else is.</summary>
    public bool Offers { get; private set; }

    /// <summary>Whether <paramref name="p"/>, in the local player's building, is in a room with a dance floor: the convention's ballroom (#2342), a club.</summary>
    public bool OnDanceFloor(FootPlayer p)
    {
        if (!p.Indoors || _current is not { } l || CurrentNode is not { } node) return false;
        var at = node.ToLocal(p.GlobalPosition);
        int f = FloorAt(l, at.Y);
        if (f < 0 || f >= l.Floors.Count) return false;
        int r = InteriorNav.RoomAt(l.Floors[f], new Vector2(at.X, at.Z));
        if (r < 0) return false;
        var room = l.Floors[f].Rooms[r];
        foreach (var piece in l.Furniture)
            if (piece.Type == FurnitureType.DanceFloor && piece.Floor == f && room.Holds(piece.X, piece.Z)) return true;
        return false;
    }

    // ---- what E acts on, one list for the prompt and for E (#2342 notes 5, 6) -------------------------------

    /// <summary>A thing E acts on: its prompt (null when there is none in reach) and E on it (false when it did nothing).</summary>
    private readonly record struct Reachable(Func<FootPlayer, Interaction?> Prompt, Func<FootPlayer, bool> Act);

    /// <summary>The way out in <see cref="Inside"/>; its E is <see cref="TryDoor"/>'s.</summary>
    private static readonly Reachable WayOut = new(p => Instance?.ExitAt(p) is { } exit ? Instance.ExitInteraction(exit) : null, _ => false);

    /// <summary>
    /// Indoors, in <see cref="FootPlayer.TryInteract"/>'s order: an elevator's button or cabin, a flat's door (#557); the church radio; a
    /// cinema's booth panel (#1238); a bowling centre's shoe counter, ball rack, hood and approach (#1323); the convention's bar, stage and
    /// stalls (#2342); a pinball machine (#1325); a table game, the arcade's counters (#1324, #1326); a birthday cake (#1423); then the
    /// way out (<see cref="ExitSlot"/>), and only away from it a bank or shop counter or a PAUSA machine, a seat (#1279, #1385) and a
    /// cupboard. The way out's E is <see cref="TryDoor"/>, which <see cref="FootPlayer.TryInteract"/> runs after the dance.
    /// </summary>
    private static readonly Reachable[] Inside =
    [
        new(p => Instance?.InsideInteraction(p), p => p.Ride == RideKind.OnFoot && Instance?.TryInside(p) == true),
        new(p => ChurchRadios.InteractionFor(p), p => ChurchRadios.TryOpen(p)),
        new(p => CinemaBooths.InteractionFor(p), p => CinemaBooths.TryUse(p)),
        new(p => BowlingLanes.InteractionFor(p), p => BowlingLanes.TryUse(p)),
        new(p => Occasions.Festivals.Furcon.FurconInside.InteractionFor(p), p => Occasions.Festivals.Furcon.FurconInside.TryUse(p)),
        new(p => Occasions.Festivals.Furcon.FurconDj.InteractionFor(p), p => Occasions.Festivals.Furcon.FurconDj.TryUse(p)),
        new(p => Occasions.Festivals.Furcon.FurconStage.InteractionFor(p), p => Occasions.Festivals.Furcon.FurconStage.TryUse(p)),
        new(p => Occasions.Festivals.Furcon.FurconDen.InteractionFor(p), p => Occasions.Festivals.Furcon.FurconDen.TryUse(p)),
        new(p => Pinball.PinballTables.InteractionFor(p), p => Pinball.PinballTables.TryUse(p)),
        new(p => Games.TableGames.InteractionFor(p), p => Games.TableGames.TryUse(p)),
        new(p => Games.ArcadeCounters.InteractionFor(p), p => Games.ArcadeCounters.TryUse(p)),
        new(p => Occasions.Birthdays.BirthdayService.InteractionFor(p), p => Occasions.Birthdays.BirthdayService.TryInteract(p)),
        WayOut,
        new(p => Loot.LootService.Instance?.ServiceInteractionFor(p), p => Loot.LootService.Instance?.TryService(p) == true),
        new(p => p.SeatInteraction(), p => p.TrySit()),
        new(p => Loot.LootService.Instance?.InteractionFor(p), p => Loot.LootService.Instance?.TrySearch(p) == true),
    ];

    /// <summary><see cref="Inside"/>'s way out: before it in the old order, what comes after it is only for away from the door, unless looked at.</summary>
    private static readonly int ExitSlot = Array.IndexOf(Inside, WayOut);

    /// <summary>
    /// Outdoors, before a vehicle, in E's order: a birthday cake (#1423), a farm stand or a buyer (#494), a telescope (#1440), a chest or a
    /// seal's stack (#1227), a summit cross or a board (#1224), an errand's giver or a lost hiker (#1267, #1339), the festivals' grounds and
    /// stalls (#1269, #1348, #1351, #1373, #1394, #1357, #1358, #2342, #1356, #1355), the Steinstossen's stone, a shooting range's lane (#2407).
    /// </summary>
    private static readonly Reachable[] Outside =
    [
        new(p => Occasions.Birthdays.BirthdayService.InteractionFor(p), p => Occasions.Birthdays.BirthdayService.TryInteract(p)),
        new(p => Farming.FarmSales.InteractionFor(p), p => Farming.FarmSales.TryInteract(p)),
        new(p => Items.Telescopes.InteractionFor(p), p => Items.Telescopes.TryInteract(p)),
        new(p => Adventure.Rewards.RewardWorld.InteractionFor(p), p => Adventure.Rewards.RewardWorld.TryInteract(p)),
        new(p => Adventure.Places.PoiMarkers.InteractionFor(p), p => Adventure.Places.PoiMarkers.TryInteract(p)),
        new(p => Adventure.Errands.ErrandGivers.InteractionFor(p), p => Adventure.Errands.ErrandGivers.TryInteract(p)),
        new(p => Adventure.Errands.WorldEvents.InteractionFor(p), p => Adventure.Errands.WorldEvents.TryInteract(p)),
        new(p => Occasions.Festivals.Fahnen.FahnenGame.InteractionFor(p), p => Occasions.Festivals.Fahnen.FahnenGame.TryInteract(p)),
        new(p => Occasions.Festivals.Desalpe.DesalpeGame.InteractionFor(p), p => Occasions.Festivals.Desalpe.DesalpeGame.TryInteract(p)),
        new(p => Occasions.Festivals.Christmas.ChristmasGame.InteractionFor(p), p => Occasions.Festivals.Christmas.ChristmasGame.TryInteract(p)),
        new(p => Occasions.Festivals.Escalade.EscaladeGame.InteractionFor(p), p => Occasions.Festivals.Escalade.EscaladeGame.TryInteract(p)),
        new(p => Occasions.Festivals.Zibelemaerit.ZibeleGame.InteractionFor(p), p => Occasions.Festivals.Zibelemaerit.ZibeleGame.TryInteract(p)),
        new(p => Occasions.Festivals.MontreuxJazz.JazzGame.InteractionFor(p), p => Occasions.Festivals.MontreuxJazz.JazzGame.TryInteract(p)),
        new(p => Occasions.Festivals.Fasnacht.FasnachtGame.InteractionFor(p), p => Occasions.Festivals.Fasnacht.FasnachtGame.TryInteract(p)),
        new(p => Occasions.Festivals.Sechselaeuten.SechseGame.InteractionFor(p), p => Occasions.Festivals.Sechselaeuten.SechseGame.TryInteract(p)),
        new(p => Occasions.Festivals.Furcon.FurconWalkLead.InteractionFor(p), p => Occasions.Festivals.Furcon.FurconWalkLead.TryInteract(p)),
        new(p => Occasions.Festivals.Chalanda.ChalandaGame.InteractionFor(p), p => Occasions.Festivals.Chalanda.ChalandaGame.TryInteract(p)),
        new(p => Occasions.Festivals.August1.August1Game.InteractionFor(p), p => Occasions.Festivals.August1.August1Game.TryInteract(p)),
        new(p => Occasions.Festivals.Horn.HornGround.InteractionFor(p), p => Occasions.Festivals.Horn.HornGround.TryInteract(p)),
        new(p => Occasions.Festivals.SteinGame.InteractionFor(p), p => Occasions.Festivals.SteinGame.TryInteract(p)),
        new(p => ShootingRange.RangeSession.InteractionFor(p), p => ShootingRange.RangeSession.TryInteract(p)),
    ];

    // the local player's, refilled at each pick: no allocation at the prompt's cadence
    private static readonly Interaction?[] InsideHits = new Interaction?[Inside.Length], OutsideHits = new Interaction?[Outside.Length];
    private static readonly bool[] InsideHidden = new bool[Inside.Length], OutsideHidden = new bool[Outside.Length];

    /// <summary>
    /// Every source's prompt (<paramref name="hits"/>), a thing out of sight dropped (<paramref name="hidden"/>, <see cref="InteractAim.Sees(FootPlayer, Outline)"/>),
    /// and the one E takes: the one looked at (<paramref name="aimed"/>), else the first in the list's order. -1 for none.
    /// </summary>
    private static int Pick(FootPlayer p, Reachable[] sources, Interaction?[] hits, bool[] hidden, out bool aimed)
    {
        for (int i = 0; i < sources.Length; i++)
        {
            var hit = sources[i].Prompt(p);
            hidden[i] = hit is { } h && !InteractAim.Sees(p, h.Target);
            hits[i] = hidden[i] ? null : hit;
        }
        return InteractAim.Pick(p, hits, out aimed);
    }

    /// <summary>
    /// E with <paramref name="sources"/> (the list's own order otherwise, #2342 note 6): what <see cref="Interacting"/> names acts first;
    /// when that was looked at, nothing else in sight that has a prompt does (E is for what the player looks at); sources with no prompt
    /// still run in order (a panel of theirs to close). <paramref name="stopAt"/>: the slot E leaves to the caller (the way out) and from
    /// which on the rest is only for away from it.
    /// </summary>
    private static bool TryPicked(FootPlayer p, Reachable[] sources, Interaction?[] hits, bool[] hidden, int stopAt, bool atStop)
    {
        int pick = Pick(p, sources, hits, hidden, out bool aimed);
        if (pick >= 0 && pick != stopAt && sources[pick].Act(p)) return true;
        bool skipSeen = aimed || pick == stopAt;
        for (int i = 0; i < sources.Length; i++)
        {
            if (i == pick || i == stopAt || hidden[i] || skipSeen && hits[i] != null) continue;
            if (stopAt >= 0 && i > stopAt && atStop) break;
            if (sources[i].Act(p)) return true;
        }
        return false;
    }

    /// <summary>
    /// E indoors (#2342 note 6), in <see cref="Interacting"/>'s choice: the thing looked at, else <see cref="Inside"/>'s order. False when
    /// nothing took it: the caller then dances (away from the way out) or works the door (<see cref="TryDoor"/>).
    /// </summary>
    public bool TryIndoors(FootPlayer p) =>
        p.Indoors && _current != null && TryPicked(p, Inside, InsideHits, InsideHidden, ExitSlot, ExitAt(p) != null);

    /// <summary>E outdoors at the festivals', farms' and adventure's things (<see cref="Outside"/>): the one looked at, else the list's order.</summary>
    public static bool TryOutdoors(FootPlayer p) => TryPicked(p, Outside, OutsideHits, OutsideHidden, -1, false);

    /// <summary>The way out the player stands at: its leaf (or a barn pair's shutter) to outline.</summary>
    private Interaction ExitInteraction(EntrancePlan exit)
    {
        var node = CurrentNode;
        var leaf = node?.Leaf(exit.Door) ?? node?.Shutter(exit.Door);
        return new(InputHints.Prompt(PlayerInput.InteractMount, _doors.ContainsKey(exit.Door) ? "Close the door" : "Open the door"),
            Outline.Of(leaf));
    }

    /// <summary>
    /// A building's door faced from outside: its leaf when it stands on the facade (a barn's pair, a roll-up
    /// door), else the shut leaf the facade draws, as a box over it (6 to 11 cm in front of the wall).
    /// </summary>
    private Interaction? OutsideDoorInteraction(FootPlayer p)
    {
        if (OutsideEntry(p) is not { } e) return null;
        string door = e.Key.ToString();
        string text = InputHints.Prompt(PlayerInput.InteractMount, _doors.ContainsKey(door) ? "Close the door" : "Open the door");
        if (_links.TryGetValue(door, out var link) && link.Leaf != null) return new(text, Outline.Of(link.Leaf));
        var outward = new Vector3(e.Outward.X, 0, e.Outward.Z).Normalized();
        var basis = new Basis(Vector3.Up.Cross(outward), Vector3.Up, outward);
        var at = e.World + outward * 0.055f + Vector3.Up * (e.Height / 2);
        return new(text, Outline.Box(null, new Transform3D(basis, at), new Vector3(e.Width, e.Height, 0.05f)));
    }

    /// <summary>Points the outline at what E would act on: where the prompt is picked, a few times a second.</summary>
    private static void PointOutline(Interaction? hit, Outranking outranks)
    {
        InteractOutline.Outranks = hit != null ? outranks : Outranking.None;
        InteractOutline.Point(hit?.Target ?? default);
    }
}

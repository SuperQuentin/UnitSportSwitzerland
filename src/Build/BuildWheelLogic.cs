using UnitSport.Items;

namespace UnitSport.Build;

// Plain C#, no Godot: linked into the unit tests (docs/notes/general/testing.md). What the build
// wheel (#2414) decides: how many of a piece the pack can pay for, why one is dimmed, what letting
// go picks, and whether a pad press was a tap (turn) or a hold (open the wheel).

/// <summary>Whether a piece can be picked in the shown material, and if not, why.</summary>
public enum PieceStatus : byte
{
    /// <summary>Allowed in this material and the pack pays for at least one.</summary>
    Ok,
    /// <summary>Allowed, but the pack cannot pay for one: it may still be picked (the ghost says what is missing).</summary>
    Short,
    /// <summary>This material does not make this piece: it cannot be picked.</summary>
    NotAllowed,
}

/// <summary>One cost line of a piece: what the pack has against what the piece needs.</summary>
public readonly record struct CostLine(ItemId Id, int Have, int Need)
{
    public bool Enough => Have >= Need;
}

/// <summary>
/// One sector of the wheel. <see cref="Count"/>: how many the pack can pay for. <see cref="Short"/>: the few
/// words under the name when it is dimmed; <see cref="Why"/>: the full sentence for the middle.
/// </summary>
public readonly record struct PieceRow(PieceKind Kind, BuildMaterial Material, PieceStatus Status, int Count, string Short, string Why)
{
    public bool Dimmed => Status != PieceStatus.Ok;
    /// <summary>A piece the material does not allow cannot be picked; an unaffordable one can.</summary>
    public bool Pickable => Status != PieceStatus.NotAllowed;
}

/// <summary>What closing the wheel leaves selected; <see cref="TakeBack"/>: the hammer takes pieces back instead of building (#2434).</summary>
public readonly record struct WheelPick(PieceKind Kind, BuildMaterial Material, bool TakeBack = false);

public static class BuildWheelLogic
{
    /// <summary>
    /// The ring clockwise from the top (#3092): roof up, floor at the bottom, walls to the right. The wheel's sectors and
    /// Aim + wheel go by this; <see cref="BuildGrid.Kinds"/> keeps the saved and sent order.
    /// </summary>
    public static readonly PieceKind[] Order =
    {
        PieceKind.Roof, PieceKind.WindowWall, PieceKind.Wall, PieceKind.DoorWall, PieceKind.HalfWall,
        PieceKind.Floor, PieceKind.Stairs, PieceKind.CornerLeft, PieceKind.CornerRight, PieceKind.Pillar,
    };

    /// <summary>The piece <paramref name="by"/> places on round the ring from <paramref name="kind"/>.</summary>
    public static PieceKind StepKind(PieceKind kind, int by)
    {
        int n = Order.Length;
        return Order[(Array.IndexOf(Order, kind) + by % n + n) % n];
    }

    /// <summary>The pad's tap and hold are told apart by this long (the project's <c>ItemController.PadHolsterHold</c>).</summary>
    public const double HoldSeconds = 0.45;

    /// <summary>The cost of a piece in a material against what the pack has, one line per item.</summary>
    public static List<CostLine> Costs(PieceKind kind, BuildMaterial material, Func<ItemId, int> have)
    {
        var lines = new List<CostLine>(2);
        foreach (var (id, need) in BuildGrid.Cost(kind, material)) lines.Add(new CostLine(id, have(id), need));
        return lines;
    }

    /// <summary>How many of the piece the pack pays for in the material: 0 when the material does not make it.</summary>
    public static int CanPay(PieceKind kind, BuildMaterial material, Func<ItemId, int> have)
    {
        if (!BuildGrid.Allowed(kind, material)) return 0;
        int most = int.MaxValue;
        foreach (var (id, need) in BuildGrid.Cost(kind, material))
            most = Math.Min(most, need <= 0 ? int.MaxValue : have(id) / need);
        return most == int.MaxValue ? 0 : most;
    }

    /// <summary>The sector of <paramref name="kind"/> in <paramref name="material"/>: count, status and the words for it.</summary>
    public static PieceRow Row(PieceKind kind, BuildMaterial material, Func<ItemId, int> have, Func<ItemId, string> name)
    {
        if (!BuildGrid.Allowed(kind, material))
            return new PieceRow(kind, material, PieceStatus.NotAllowed, 0, "Walls only",
                $"{BuildGrid.Spec(material).Name} only make walls.");
        int count = CanPay(kind, material, have);
        if (count > 0) return new PieceRow(kind, material, PieceStatus.Ok, count, "", "");
        foreach (var line in Costs(kind, material, have))
            if (!line.Enough)
            {
                int more = line.Need - line.Have;
                return new PieceRow(kind, material, PieceStatus.Short, 0, $"Need {more} {name(line.Id)}",
                    $"Needs {more} more {name(line.Id)}.");
            }
        return new PieceRow(kind, material, PieceStatus.Short, 0, "Need materials", "Needs more materials.");
    }

    /// <summary>The next (<paramref name="by"/> 1) or previous (−1) material, round the row of four.</summary>
    public static BuildMaterial StepMaterial(BuildMaterial m, int by)
    {
        int n = BuildGrid.Materials.Length;
        return (BuildMaterial)(((int)m + by % n + n) % n);
    }

    /// <summary>
    /// What letting go picks. A piece aimed in the sector ring and made of the shown material: that piece, that
    /// material. Nothing aimed (or a piece the material does not make): the current piece, with the shown
    /// material if it makes that piece, else the material it had.
    /// </summary>
    public static WheelPick Resolve(int aimed, PieceKind current, BuildMaterial currentMaterial, BuildMaterial shown)
    {
        if (aimed >= 0 && aimed < Order.Length && BuildGrid.Allowed(Order[aimed], shown))
            return new WheelPick(Order[aimed], shown);
        return new WheelPick(current, BuildGrid.Allowed(current, shown) ? shown : currentMaterial);
    }

    /// <summary>What closing applies: a cancel leaves the selection as it was, letting go picks (<see cref="Resolve"/>).</summary>
    public static WheelPick Close(bool choose, int aimed, PieceKind current, BuildMaterial currentMaterial, BuildMaterial shown) =>
        choose ? Resolve(aimed, current, currentMaterial, shown) : new WheelPick(current, currentMaterial);

    /// <summary>The choices of the row under the ring: the four materials, then take back (#2434).</summary>
    public const int Choices = 5, TakeBackChoice = 4;

    /// <summary>The next (<paramref name="by"/> 1) or previous (−1) choice, round the row of five.</summary>
    public static int StepChoice(int choice, int by) => (choice + by % Choices + Choices) % Choices;

    /// <summary>The choice the row shows: take back, or the index of the material.</summary>
    public static int Choice(BuildMaterial shown, bool takeBack) => takeBack ? TakeBackChoice : (int)shown;

    /// <summary>
    /// What closing applies. A cancel leaves everything as it was, take-back mode too; letting go on "Take back" turns the mode
    /// on whatever is aimed (piece and material kept); on a material it picks as <see cref="Resolve"/> does and turns the mode off.
    /// </summary>
    public static WheelPick Decide(bool choose, bool takeBackShown, bool takeBackNow, int aimed, PieceKind current, BuildMaterial currentMaterial, BuildMaterial shown)
    {
        if (!choose) return new WheelPick(current, currentMaterial, takeBackNow);
        return takeBackShown ? new WheelPick(current, currentMaterial, true) : Resolve(aimed, current, currentMaterial, shown);
    }

    /// <summary>The wheel stays open only while the hammer is in hand and the body can use it.</summary>
    public static bool StaysOpen(bool hammerInHand, bool bodyUsable) => hammerInHand && bodyUsable;
}

/// <summary>What a held pad button turned out to be.</summary>
public enum PressGesture : byte { None, Tap, Hold }

/// <summary>
/// A pad press told apart: let go early it is a <see cref="PressGesture.Tap"/> (the piece turns), held for
/// <see cref="BuildWheelLogic.HoldSeconds"/> it is a <see cref="PressGesture.Hold"/> (the wheel opens, once), and the
/// release after a hold is nothing. As the pad's D-pad right does for the hotbar (<c>StepHolster</c>).
/// </summary>
public struct TapHold
{
    private double _at;
    private bool _active, _done;

    public bool Active => _active;

    public void Press(double now)
    {
        _at = now;
        _active = true;
        _done = false;
    }

    public void Cancel() => _active = false;

    /// <summary>Call every frame with whether the button is down: the gesture, once, when it is decided.</summary>
    public PressGesture Update(double now, bool down, double hold = BuildWheelLogic.HoldSeconds)
    {
        if (!_active) return PressGesture.None;
        if (!down)
        {
            _active = false;
            return _done ? PressGesture.None : PressGesture.Tap;
        }
        if (_done || now - _at < hold) return PressGesture.None;
        _done = true;
        return PressGesture.Hold;
    }
}

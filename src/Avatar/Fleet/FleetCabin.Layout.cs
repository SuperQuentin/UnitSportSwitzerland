using Godot;
using UnitSport.Airports.Fleet;

namespace UnitSport.Avatar.Fleet;

// Linked into the unit tests: nothing of the engine but its maths.

/// <summary>
/// The cabin of a type one can walk into (#2637), laid out from its row: the flight deck's wall ahead of the first door, a galley and a
/// lavatory by it, the seat rows, the same at the back. The model and the deck one walks on both take it from here.
/// AUTHORED frame (<see cref="FleetShape"/>). The flight deck is shut: these are the airport's aircraft, nobody flies them.
/// </summary>
public sealed partial class FleetCabin
{
    public readonly FleetShape K;
    public readonly float Floor, Ceiling, Front, Rear, Inner;
    public readonly float FirstRow, AisleHalf = 0.25f;
    /// <summary>The middle of the aisle, authored x: beside the middle where a row has more seats on one side (2 and 3), so that both windows are as near.</summary>
    public readonly float AisleX;
    public readonly int Rows;
    public const float Pitch = 0.787f, SeatWidth = 0.44f, SeatStep = 0.46f, SeatHeight = 0.45f, BackHeight = 1.15f;
    /// <summary>Seats across, authored x, from the left window to the right one.</summary>
    public readonly float[] SeatX;
    /// <summary>The blocks beside the doors, forward and aft: from, to (stations), what of the aisle side they leave free.</summary>
    public readonly (float From, float To, int Side)[] Blocks;
    public const float BlockIn = 0.5f;
    public const float BinHeight = 0.45f;

    private FleetCabin(FleetShape k)
    {
        K = k;
        var t = k.T;
        Floor = t.Sill;
        (Ceiling, Front, Rear) = k.Cabin;
        float half = t.DoorWidth / 2, firstEnd = 0f, last = 0f, lastFront = float.MaxValue;
        foreach (var d in t.Doors)
        {
            bool aft = d.FromNose > t.Length / 2;
            if (!aft) firstEnd = Mathf.Max(firstEnd, d.FromNose + half);
            else (lastFront, last) = (Mathf.Min(lastFront, d.FromNose - half), Mathf.Max(last, d.FromNose + half));
        }
        Inner = k.InnerX(0f, Floor + 1f) - 0.02f;
        FirstRow = k.Z(firstEnd + 1.25f);
        float end = k.Z(lastFront - 1.0f);
        Rows = Mathf.FloorToInt((FirstRow - end) / Pitch);
        var (l, r) = t.Abreast;
        SeatX = new float[l + r];
        AisleX = (r - l) * SeatStep / 2;
        for (int i = 0; i < l; i++) SeatX[i] = AisleX + AisleHalf + SeatStep / 2 + (l - 1 - i) * SeatStep;
        for (int i = 0; i < r; i++) SeatX[l + i] = AisleX - (AisleHalf + SeatStep / 2 + i * SeatStep);
        float f0 = k.Z(firstEnd + 0.95f), f1 = k.Z(firstEnd + 0.1f), a0 = k.Z(lastFront - 0.1f), a1 = k.Z(lastFront - 0.75f);
        Blocks = [(f0, f1, 1), (f0, f1, -1), (a0, a1, 1), (a0, a1, -1), (Rear + 0.05f, k.Z(last + 0.15f), 1), (Rear + 0.05f, k.Z(last + 0.15f), -1)];
    }

    /// <summary>Front of a row's cushions.</summary>
    public float RowZ(int row) => FirstRow - row * Pitch;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, FleetCabin> Made = new();
    /// <summary>Main thread only.</summary>
    public static FleetCabin Of(AircraftType t) => Made.TryGetValue(t.Code, out var c) ? c : Made[t.Code] = new FleetCabin(FleetShape.Of(t));

    /// <summary>Where the bins begin, from the middle: over the seats, clear of a standing head in the aisle.</summary>
    public float BinIn => Mathf.Max(0.62f, Inner - 0.9f);
}

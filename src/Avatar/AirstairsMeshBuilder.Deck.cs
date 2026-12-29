using System.Linq;
using Godot;

namespace UnitSport.Avatar;

public static partial class AirstairsMeshBuilder
{
    /// <summary>
    /// The walkable deck at platform height <paramref name="h"/>, the drawn truck's node frame (one
    /// section, 0). <paramref name="atDoor"/>: docked, the platform's front is open onto the plate;
    /// otherwise a gate closes it. Always the same boxes in the same order for a given
    /// <paramref name="atDoor"/>, so a deck built round a walker is moved box by box as it rises.
    /// </summary>
    public static VehicleDeck Deck(float h, bool atDoor)
    {
        h = AirstairsLayout.Clamp(h);
        // stations behind the origin: a DeckBuilder's z = cg − station, cg 0
        static float At(float z) => -z;
        var dk = new DeckBuilder(0f);
        float pr = AirstairsLayout.PlatformRear, pf = AirstairsLayout.PlatformFront, pw = AirstairsLayout.PlatformHalfWidth;
        const float W = AirstairsLayout.HalfWidth;
        // the flight: one ramp from a little under the ground at its foot to the platform's back edge,
        // flush with the platform's floor (the walk has no step-up: every change of height is a ramp)
        dk.RampAlong(At(AirstairsLayout.FootZ), -0.04f, At(pr), h, AirstairsLayout.FlightHalfWidth * 2f + 0.12f);
        // the platform and the bridge plate down onto a sill
        dk.Along(At(pf), At(pr), h - AirstairsLayout.PlatformThick, h, pw * 2f);
        dk.RampAlong(At(AirstairsLayout.LipZ), h - AirstairsLayout.PlateDrop, At(pf), h, 1.2f);
        // the platform's side rails, solid to the rail's height
        foreach (int side in new[] { 1, -1 })
            dk.Along(At(pf), At(pr), h, h + AirstairsLayout.RailHeight, 0.06f, side * (pw + 0.03f));
        // not at a door: a gate across the platform's front
        if (!atDoor) dk.Along(At(pf), At(pf - 0.06f), h, h + AirstairsLayout.RailHeight, pw * 2f);
        // the truck itself, solid to a walker (its hull is not: a deck's vehicle ignores its walkers):
        // the cab under the platform, the bed under the flight where the ramp is above it, and the bed
        // either side of the flight's low end
        dk.Along(At(AirstairsLayout.Bumper + 0.1f), At(AirstairsLayout.CabRear), 0.4f, AirstairsLayout.CabTop, W * 2f);
        float bed = AirstairsLayout.FrameTop + 0.1f;
        float clear = AirstairsLayout.FootZ + (bed + RampUnder + 0.04f) / (h + 0.04f) * (pr - AirstairsLayout.FootZ);
        dk.Along(At(AirstairsLayout.CabRear), At(clear), 0.4f, bed, W * 2f);
        foreach (int side in new[] { 1, -1 })
            dk.Along(At(clear), At(AirstairsLayout.ChassisRear), 0.4f, bed, W - AirstairsLayout.RailX - 0.06f,
                side * (W + AirstairsLayout.RailX + 0.06f) * 0.5f);
        // holds: the rails' tops, on the plan, as a bus's poles
        foreach (int side in new[] { 1, -1 })
            for (float z = AirstairsLayout.FootZ + 0.5f; z <= pf; z += 1f)
                dk.Hold(side * (z < pr ? AirstairsLayout.RailX : pw), At(z));
        // aboard: between the rails from where the ramp is off the ground to the lip: standing there,
        // a walker is carried with the truck (driven, docking, rising) and only the decks hold them
        float from = AirstairsLayout.FootZ + 0.3f;
        dk.PlanAt(AirstairsLayout.RailX - 0.03f, At(from));
        dk.PlanAt(AirstairsLayout.RailX - 0.03f, At(pr));
        dk.PlanAt(pw, At(pr));
        dk.PlanAt(pw, At(AirstairsLayout.LipZ));
        dk.PlanAt(-pw, At(AirstairsLayout.LipZ));
        dk.PlanAt(-pw, At(pr));
        dk.PlanAt(-(AirstairsLayout.RailX - 0.03f), At(pr));
        dk.PlanAt(-(AirstairsLayout.RailX - 0.03f), At(from));
        var deck = dk.Build(0, new Aabb(new Vector3(-pw, -0.3f, from), new Vector3(pw * 2f, h + 2.5f, AirstairsLayout.LipZ - from)));
        // the flight's rails, tilted with it: panels from the treads to the handrail
        var foot = Node(new Vector3(0, -0.04f, AirstairsLayout.FootZ));
        var topN = Node(new Vector3(0, h, pr));
        var run = topN - foot;
        float length = run.Length();
        var along = run / length;
        var up = along.Cross(Vector3.Right).Normalized();
        if (up.Y < 0f) up = -up;
        // right-handed: x across (to the node's left), y out of the slope, z up it
        var basis = new Basis(Vector3.Left, up, along).Orthonormalized();
        var rails = new DeckBox[2];
        for (int i = 0; i < 2; i++)
        {
            float x = (i == 0 ? 1 : -1) * (AirstairsLayout.RailX + 0.03f);
            var centre = (foot + topN) * 0.5f + up * (AirstairsLayout.RailHeight * 0.5f) + new Vector3(x, 0, 0);
            rails[i] = new DeckBox(centre, new Vector3(0.06f, AirstairsLayout.RailHeight, length), basis);
        }
        return deck with { Boxes = deck.Boxes.Concat(rails).ToArray() };
    }

    /// <summary>The ramp's underside below its face, vertically, at the steepest the flight goes (a margin over the slab).</summary>
    private const float RampUnder = 0.15f;

    private static Vector3 Node(Vector3 authored) => new(-authored.X, authored.Y, -authored.Z);
}

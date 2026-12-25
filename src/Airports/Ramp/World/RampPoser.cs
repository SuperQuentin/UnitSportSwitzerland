using System;
using Godot;
using UnitSport.Avatar;
using UnitSport.Interiors.Patrons;
using J = UnitSport.Avatar.HumanMeshBuilder.Joint;

namespace UnitSport.Airports.Ramp;

/// <summary>What somebody has in his hands: the things' places in the figure's own space, when they are there; and how far he is turned from where he faces.</summary>
public readonly record struct RampHands(bool Wands, Transform3D Item, Transform3D Other, bool Trolley, bool Bag, float Turned);

/// <summary>How the ramp's crews hold themselves (#2818). The figure's origin is the floor under it, a driver's the ground under his vehicle.</summary>
public static class RampPoser
{
    public static int Joints => PatronPoser.Standing.Length;

    /// <summary>The fists an act needs.</summary>
    public static GripId GripOf(RampAct act, bool aboard) => act switch
    {
        RampAct.Beckon or RampAct.Cross => GripId.Wand,
        RampAct.Walk when aboard => GripId.Cart,
        _ => GripId.None,
    };

    /// <summary>The metres of one turn of the gait (two steps).</summary>
    public static float Stride(float speed) => 2 * speed / HumanMeshBuilder.Cadence(speed);

    /// <summary>One bag from the cart to the belt and back for the next, s.</summary>
    private const double Lift = 7;

    /// <param name="seat">What he sits at, <see cref="RampAct.Seat"/>.</param>
    /// <param name="aboard">He walks on a galley truck's plate, with a trolley.</param>
    /// <param name="cart">Loading: on which side of him the cart is, +1 his left; <paramref name="out_"/>: from the belt to the cart.</param>
    public static RampHands Pose(SkinnedFigure f, in RampManPose p, int who, double t, Vector3[] j, DriverSeat? seat = null, bool wheel = false, float bend = 0, bool aboard = false, float cart = 1, bool out_ = false)
    {
        float s = who * 37 % 997 / 997f, now = (float)(t % 3600);
        switch (p.Act)
        {
            case RampAct.Walk:
            {
                float turns = p.Gone / Stride(p.Speed), phase = turns - MathF.Floor(turns);
                if (aboard) return new(false, HumanMeshBuilder.PoseLuggage(f, p.Speed, phase, cart: true), default, true, false, 0);
                HumanMeshBuilder.PoseStride(f, p.Speed, phase);
                return default;
            }
            case RampAct.Seat when seat != null:
                if (wheel) HumanMeshBuilder.PoseDriver(f, seat, bend, 0.3f, 0);
                else HumanMeshBuilder.PosePilot(f, seat, seat.Hip + new Vector3(0.13f, 0.12f, 0.3f), seat.Hip + new Vector3(-0.13f, 0.12f, 0.3f), seat.Rest, seat.Rest with { X = -seat.Rest.X });
                return default;
            case RampAct.Beckon:
            {
                var (a, b) = HumanMeshBuilder.PoseWands(f, 0, 0.5f - 0.5f * MathF.Cos(now * 3.4f));
                return new(true, a, b, false, false, 0);
            }
            case RampAct.Cross:
            {
                var (a, b) = HumanMeshBuilder.PoseWands(f, 1, 0);
                return new(true, a, b, false, false, 0);
            }
            case RampAct.Low:
            {
                float a = 0.03f * MathF.Sin(now * 3.1f + s * 9), b = 0.03f * MathF.Sin(now * 2.3f + s * 5);
                HumanMeshBuilder.PoseBent(f, 0.42f, 0.8f, new Vector3(-0.14f + a, 0.24f, 0.52f), new Vector3(0.14f + b, 0.25f, 0.5f));
                return default;
            }
            case RampAct.Load:
            {
                float k = (float)((t / Lift + s) % 1);
                if (out_) k = 1 - k;
                // nought at the cart, one at the belt; the bag goes there with him, he comes back without
                float at = k < 0.5f ? Mathf.SmoothStep(0.12f, 0.4f, k) : 1 - Mathf.SmoothStep(0.58f, 0.88f, k);
                bool bag = k is > 0.06f and < 0.46f;
                float down = MathF.Max(1 - MathF.Abs(k < 0.5f ? k : k - 1) / 0.12f, 1 - MathF.Abs(k - 0.48f) / 0.1f);
                down = Mathf.SmoothStep(0f, 1f, Mathf.Clamp(down, 0, 1));
                float high = Mathf.Lerp(1.02f, 0.9f, down), ahead = Mathf.Lerp(0.36f, 0.46f, down);
                // the palms against the bag's sides
                Vector3? right = null, left = null;
                if (bag || down > 0.01f) (right, left) = (new Vector3(-0.255f, high, ahead - 0.1f), new Vector3(0.255f, high, ahead - 0.1f));
                HumanMeshBuilder.PoseBent(f, 0.03f + 0.09f * down, 0.14f + 0.4f * down, right, left);
                return new(false, new Transform3D(Basis.Identity, new Vector3(0, high - 0.13f, -ahead)), default, false, bag, (1 - at) * cart * 1.35f);
            }
        }
        PatronPoser.Standing.CopyTo(j, 0);
        switch (p.Act)
        {
            case RampAct.Operate or RampAct.Work:
            {
                float a = now * 1.9f + s * 20, b = now * 1.3f + s * 11, high = p.Act == RampAct.Operate ? 1.02f : 1.2f;
                PatronPoser.Arm(j, true, new Vector3(-0.12f + 0.03f * MathF.Sin(b), high + 0.03f * MathF.Max(0, MathF.Sin(a)), 0.36f));
                PatronPoser.Arm(j, false, new Vector3(0.13f + 0.03f * MathF.Sin(a * 0.7f), high + 0.02f * MathF.Max(0, MathF.Sin(b * 1.3f)), 0.33f));
                PatronPoser.Head(j, 0.22f + 0.12f * MathF.Sin(now * 0.4f + s * 7), 0);
                break;
            }
            case RampAct.Reach:
                PatronPoser.Arm(j, true, j[(int)J.ShoulderL] + new Vector3(0.08f, 0.4f, 0.22f + 0.02f * MathF.Sin(now * 2.2f)));
                PatronPoser.Arm(j, false, j[(int)J.ShoulderR] + new Vector3(-0.08f, 0.36f + 0.02f * MathF.Sin(now * 3f), 0.24f));
                PatronPoser.Head(j, -0.35f, 0);
                break;
            case RampAct.Headset:
                // a hand on the ear, to hear the pilots
                PatronPoser.Arm(j, true, j[(int)J.HeadBase] + new Vector3(-0.15f, 0.03f, 0.05f));
                PatronPoser.Head(j, -0.08f, 0.06f * MathF.Sin(now * 0.5f));
                break;
            default:
                // the arms at his sides; he looks about
                PatronPoser.Head(j, 0.04f * MathF.Sin(now * 0.37f + s * 5), 0.25f * MathF.Sin(now * 0.5f + s * 11));
                break;
        }
        HumanMeshBuilder.PoseJoints(f, j);
        return default;
    }
}

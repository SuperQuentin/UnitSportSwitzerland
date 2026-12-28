using Godot;
using UnitSport.Avatar;
using UnitSport.Interiors.Patrons;
using J = UnitSport.Avatar.HumanMeshBuilder.Joint;

namespace UnitSport.Airports.People;

/// <summary>
/// How the people of a terminal hold themselves (#2609): their act and what they carry, over the gait, the patrons' idle moves
/// (<see cref="PatronPoser"/>) and the luggage's own arms (<see cref="HumanMeshBuilder.PoseLuggage"/>). The figure's origin is
/// always the floor under it, sitting too.
/// </summary>
public static class TerminalPoser
{
    /// <summary>The hip over the floor in the terminal's seats and on a clerk's stool, m.</summary>
    public const float SeatHip = 0.52f, StoolHip = 0.74f;

    /// <summary>The fists somebody's look needs now.</summary>
    public static GripId GripOf(in CrowdPose p) => p.Act is CrowdAct.Sit or CrowdAct.ClerkSits or CrowdAct.ClerkStands ? GripId.None : p.Carry switch
    {
        CrowdCarry.Case or CrowdCarry.Cabin => GripId.Case,
        // (a name board is held by its two uprights as the trolley is)
        CrowdCarry.Cart or CrowdCarry.LoadedCart or CrowdCarry.Board => GripId.Cart,
        _ => GripId.None,
    };

    /// <summary>Beside the feet of who sits, clear of the next seat, in the figure's own space.</summary>
    public static readonly Transform3D Parked = new(Basis.Identity, new Vector3(0.34f, 0, -0.68f));

    /// <param name="who">A number of the person's: no two fidget together.</param>
    /// <param name="sit">How far they have sat down, 0 to 1.</param>
    /// <param name="joints">Room for the joints, <see cref="Joints"/> of them.</param>
    /// <returns>Where what they carry stands, in the figure's space.</returns>
    public static Transform3D Pose(SkinnedFigure f, in CrowdPose p, float phase, int who, double t, float sit, Vector3[] joints)
    {
        bool moves = p.Act == CrowdAct.Walk && p.Speed > 0.05f;
        var grip = GripOf(p);
        if (grip == GripId.Case && p.Act == CrowdAct.Busy)
            return HumanMeshBuilder.PoseLuggageBusy(f, new Vector3(0.13f + 0.03f * MathF.Sin((float)t * 2.1f + who), 1.12f + 0.03f * MathF.Sin((float)t * 3.3f + who), 0.36f));
        if (grip != GripId.None) return HumanMeshBuilder.PoseLuggage(f, moves ? p.Speed : 0, moves ? phase : 0, grip == GripId.Cart);
        if (moves) { HumanMeshBuilder.PoseStride(f, p.Speed, phase); return Parked; }
        float s = who / 997f;
        var j = joints;
        PatronPoser.Standing.CopyTo(j, 0);
        switch (p.Act)
        {
            case CrowdAct.Sit or CrowdAct.ClerkSits:
            {
                float hip = p.Act == CrowdAct.Sit ? SeatHip : StoolHip;
                var seated = PatronPoser.SeatedJoints(hip);
                for (int i = 0; i < j.Length; i++) j[i] = j[i].Lerp(seated[i] + new Vector3(0, hip, 0), sit);
                if (p.Act == CrowdAct.Sit) { if (sit >= 1) PatronPoser.Move(j, PatronActivity.Rest, default, 0, s, t, 0); }
                else Desk(j, s, t, 1.13f, 0.44f);
                break;
            }
            case CrowdAct.Busy: Desk(j, s, t, 1.08f, 0.36f); break;
            case CrowdAct.ClerkStands:
                // the hands before the belt, the eyes on who comes
                PatronPoser.Arm(j, true, j[(int)J.Hip] + new Vector3(-0.035f, 0.10f, 0.20f));
                PatronPoser.Arm(j, false, j[(int)J.Hip] + new Vector3(0.045f, 0.09f, 0.23f));
                PatronPoser.Head(j, 0.05f, 0.09f * MathF.Sin((float)t * 0.4f + s * 9));
                break;
            default: PatronPoser.Move(j, PatronActivity.Queue, default, 0, s, t, 0); break;
        }
        HumanMeshBuilder.PoseJoints(f, j);
        return Parked;
    }

    public static int Joints => PatronPoser.Standing.Length;

    /// <summary>Both hands at work on something in front.</summary>
    private static void Desk(Vector3[] j, float s, double t, float high, float ahead)
    {
        float a = (float)t * 3.7f + s * 20, b = (float)t * 2.9f + s * 11;
        PatronPoser.Arm(j, true, new Vector3(-0.12f + 0.03f * MathF.Sin(b), high + 0.02f * MathF.Max(0, MathF.Sin(a)), ahead));
        PatronPoser.Arm(j, false, new Vector3(0.13f + 0.03f * MathF.Sin(a * 0.7f), high + 0.02f * MathF.Max(0, MathF.Sin(b * 1.3f)), ahead - 0.03f));
        PatronPoser.Head(j, 0.25f, 0.05f * MathF.Sin((float)t * 0.6f + s * 5));
    }
}

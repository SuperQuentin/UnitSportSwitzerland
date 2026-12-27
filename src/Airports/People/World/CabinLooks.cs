using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors.Patrons;
using J = UnitSport.Avatar.HumanMeshBuilder.Joint;

namespace UnitSport.Airports.People;

/// <summary>The same people as they sit in an aircraft (#3049), and its crew: baked one at a time, when a cabin first needs them.</summary>
public static partial class CrowdLooks
{
    /// <summary>The cabin's poses: every <see cref="CabinHold"/>, then the crew's.</summary>
    public const int CrewSits = 4, CrewStands = 5, CabinPoses = 6;
    /// <summary>The hip over the cabin's floor, m: on the cushions of <see cref="Avatar.Fleet.FleetCabin"/>.</summary>
    public const float CabinHip = 0.5f;

    private static readonly ArrayMesh?[] CabinStills = new ArrayMesh?[Count * CabinPoses];
    private static SkinnedFigure? _seated;
    private static Vector3[]? _seatedJoints;

    /// <summary>The look of one of the crew: the desks' navy uniform.</summary>
    public static int Crew(int who) => Travellers + who % UniformBuilds;

    /// <summary>A still pose in a cabin, null until it is made.</summary>
    public static ArrayMesh? CabinStill(int look, int pose) => CabinStills[look * CabinPoses + pose];

    /// <summary>Makes one: a few milliseconds, so one a frame.</summary>
    public static void BakeCabin(int look, int pose)
    {
        _seated ??= new SkinnedFigure();
        _seatedJoints ??= new Vector3[TerminalPoser.Joints];
        var who = Person(look).Look;
        _seated.Show(who.Real != HumanMeshBuilder.RealNone ? HumanMeshBuilder.Skin(who with { Grip = GripId.None, Real = HumanMeshBuilder.RealFar }) : Skin(look, GripId.None));
        PoseCabin(_seated, pose, look * 53, 3, _seatedJoints);
        CabinStills[look * CabinPoses + pose] = _seated.Baked();
    }

    /// <summary>The floor under them is the figure's origin, as in the terminal.</summary>
    public static void PoseCabin(SkinnedFigure f, int pose, int who, double t, Vector3[] j)
    {
        if (pose == CrewStands)
        {
            TerminalPoser.Pose(f, new CrowdPose { Act = CrowdAct.ClerkStands }, 0, who, t, 0, j);
            return;
        }
        float s = who / 997f, breath = 0.004f * MathF.Sin((float)t * 1.5f + s * 40);
        var seated = PatronPoser.SeatedJoints(CabinHip);
        for (int i = 0; i < j.Length; i++) j[i] = seated[i] + new Vector3(0, CabinHip, 0);
        var hip = j[(int)J.Hip];
        void Hands(float apart, float high, float ahead)
        {
            PatronPoser.Arm(j, true, hip + new Vector3(-apart, high + breath, ahead));
            PatronPoser.Arm(j, false, hip + new Vector3(apart, high + breath + 0.02f, ahead + 0.02f));
        }
        float look = MathF.Sin((float)t * 0.3f + s * 30) * MathF.Sin((float)t * 0.11f + s * 50);
        switch (pose)
        {
            case (int)CabinHold.Rest: PatronPoser.Move(j, PatronActivity.Rest, default, 0, s, t, 0); break;
            case (int)CabinHold.Sleep: Hands(0.05f, 0.12f, 0.20f); PatronPoser.Head(j, 0.34f + breath * 2, who % 2 == 0 ? 0.24f : -0.24f); break;
            case (int)CabinHold.Folded: Hands(0.03f, 0.17f, 0.19f); PatronPoser.Head(j, 0.06f, 0.10f * look); break;
            case (int)CabinHold.Lap: Hands(0.11f, 0.13f, 0.30f); PatronPoser.Head(j, 0.10f + 0.05f * look, 0.12f * look); break;
            default: Hands(0.03f, 0.12f, 0.24f); PatronPoser.Head(j, 0, 0.06f * look); break;
        }
        HumanMeshBuilder.PoseJoints(f, j);
    }

    [Showcase("Airport")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseCabin()
    {
        static Node3D Row(int n, Func<int, (int Look, int Pose)> who)
        {
            var root = new Node3D();
            var joints = new Vector3[TerminalPoser.Joints];
            for (int i = 0; i < n; i++)
            {
                var (look, pose) = who(i);
                var f = new SkinnedFigure();
                f.Show(Skin(look, GripId.None));
                PoseCabin(f, pose, look * 53, 3, joints);
                var one = ModelViewer.Shaded(f.Baked(), figure: true);
                f.Free();
                one.Position = new Vector3((i - (n - 1) / 2f) * (pose == CrewStands ? 0.8f : 0.46f) + (i >= n / 2 ? 0.25f : -0.25f), 0, 0);
                root.AddChild(one);
            }
            return root;
        }
        yield return ("Cabin passengers in their seats", () => Row(6, i => (i * 3, i % 4)));
        yield return ("Cabin crew", () => Row(4, i => (Crew(i), i < 2 ? CrewSits : CrewStands)));
    }
}

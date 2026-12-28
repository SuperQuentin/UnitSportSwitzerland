using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Airports.People;

/// <summary>
/// What the people of a terminal look like (#2609): <see cref="Travellers"/> of the street's grown-ups (<see cref="StreetPeople"/>)
/// and the staff's uniforms, each look's skins built once and kept, and still meshes of its poses for who is far off. Both are
/// made a piece at a time (<see cref="Bake"/>), so nobody's coming costs a frame.
/// </summary>
public static partial class CrowdLooks
{
    public const int Travellers = CrowdPlan.Looks, Uniforms = 4, UniformBuilds = 2, Count = Travellers + Uniforms * UniformBuilds;
    /// <summary>The still poses of a look.</summary>
    public const int Walk = 0, Stand = 4, Sit = 5, CaseWalk = 6, CaseStand = 10, CartWalk = 11, CartStand = 15, Busy = 16, ClerkSits = 17, ClerkStands = 18, Poses = 19;
    private const float FarSpeed = 1.3f;

    private static readonly StreetPerson?[] People = new StreetPerson?[Count];
    private static readonly FigureSkin?[] Skins = new FigureSkin?[Count * 3];
    private static readonly ArrayMesh?[] Stills = new ArrayMesh?[Count * Poses];
    private static readonly Transform3D[] LuggageAt = new Transform3D[Poses];
    private static SkinnedFigure? _model;
    private static Vector3[]? _joints;
    private static int _next;

    private static int _detail = -1;

    /// <summary>Forgets every look when the style draws figures differently now; true when it did, and what was drawn from them is stale.</summary>
    public static bool Restyled(ref int seen)
    {
        if (_detail != HumanMeshBuilder.FigureDetail)
        {
            _detail = HumanMeshBuilder.FigureDetail;
            Array.Clear(People);
            Array.Clear(Skins);
            Array.Clear(Stills);
            Array.Clear(CabinStills);
            _next = 0;
        }
        if (seen == _detail) return false;
        seen = _detail;
        return true;
    }

    /// <summary>All the still poses are made.</summary>
    public static bool Ready => _next >= Stills.Length;

    /// <summary>Which look somebody has.</summary>
    public static int Of(CrowdPerson p) => p.Role != CrowdRole.Staff ? p.Look
        : Travellers + UniformBuilds * (p.Post switch { ServerKind.Lane => 1, ServerKind.Booth or ServerKind.EGate => 2, null => 3, _ => 0 }) + (int)(p.Track.Id % UniformBuilds);

    public static StreetPerson Person(int look) => People[look] ??= look < Travellers ? StreetPeople.Unbagged(StreetPeople.Adult(look * 3 + 1)) : Uniform((look - Travellers) / UniformBuilds, (look - Travellers) % UniformBuilds);

    /// <summary>
    /// A uniform of no company's, one a trade: navy with a light scarf at the desks and gates, a dark vest with light bands over a grey
    /// shirt at security, dark green at the border, teal in the shops, at tickets, rentals and information. Nobody wears a hat: they work indoors.
    /// </summary>
    private static StreetPerson Uniform(int kind, int build)
    {
        // hair as one wears it at work, dark: a crew cut or a bun in a light colour looks like a woolly hat from in front (#3097)
        var a = Appearance.ForSeed(kind * 31 + build * 7 + 5) with
        {
            Build = build == 0 ? BodyBuild.Slim : BodyBuild.Broad, HairColour = (kind + build) % 3,
            Hair = build == 0 ? (kind % 2 == 0 ? HairStyle.Ponytail : HairStyle.Bob) : kind % 2 == 0 ? HairStyle.Quiff : HairStyle.SideSwept,
        };
        var (top, bottom, items) = kind switch
        {
            0 => (new Color("22355f"), new Color("1a2440"), new[] { ItemId.NavyPolo, ItemId.Jeans, ItemId.GletscherScarf }),
            1 => (new Color("1b2233"), new Color("15181f"), new[] { ItemId.HiVisVest, ItemId.Jeans }),
            2 => (new Color("3c5140"), new Color("222a24"), new[] { ItemId.NavyPolo, ItemId.Jeans }),
            _ => (new Color("1f7d78"), new Color("d9d2c0"), new[] { ItemId.NavyPolo, ItemId.Jeans }),
        };
        var palette = (HumanPalette.Default with
        {
            Jersey = top, Shorts = bottom, Shoes = new Color("1a1a1a"), TopTint = top, BottomTint = bottom, Outfit = Outfit.Of(items),
        }).With(a);
        return new StreetPerson(new FigureLook(palette) { Finest = HumanMeshBuilder.RealLight }.InStyle(), build == 0 ? 0.97f : 1.02f, 1, false);
    }

    /// <summary>The skin of a look with those fists; a few milliseconds the first time.</summary>
    public static FigureSkin Skin(int look, GripId grip) => Skins[look * 3 + Slot(grip)] ??= HumanMeshBuilder.Skin(Person(look).Look with { Grip = grip });
    public static bool HasSkin(int look, GripId grip) => Skins[look * 3 + Slot(grip)] != null;
    private static int Slot(GripId grip) => grip switch { GripId.Case => 1, GripId.Cart => 2, _ => 0 };

    /// <summary>A still pose, null until it is made.</summary>
    public static ArrayMesh? Still(int look, int pose) => Stills[look * Poses + pose];

    /// <summary>Where what is carried stands beside a still pose.</summary>
    public static Transform3D Luggage(int pose) => LuggageAt[pose];

    /// <summary>The still pose for a moment of somebody's day.</summary>
    public static int PoseOf(in CrowdPose p)
    {
        var grip = TerminalPoser.GripOf(p);
        if (p.Act == CrowdAct.Walk && p.Speed > 0.05f)
        {
            float turns = p.Gone / StrideM;
            int frame = (int)((turns - MathF.Floor(turns)) * 4) & 3;
            return (grip switch { GripId.Case => CaseWalk, GripId.Cart => CartWalk, _ => Walk }) + frame;
        }
        return p.Act switch
        {
            CrowdAct.Sit => Sit, CrowdAct.ClerkSits => ClerkSits, CrowdAct.ClerkStands => ClerkStands,
            _ => grip switch { GripId.Case => CaseStand, GripId.Cart => CartStand, _ => p.Act == CrowdAct.Busy ? Busy : Stand },
        };
    }

    /// <summary>The metres of one turn of the gait (two steps).</summary>
    public static readonly float StrideM = 2 * FarSpeed / HumanMeshBuilder.Cadence(FarSpeed);

    /// <summary>Makes the next few still poses; call it a frame until <see cref="Ready"/>.</summary>
    public static void Bake(double budgetMs)
    {
        if (Ready) return;
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        _model ??= new SkinnedFigure();
        _joints ??= new Vector3[TerminalPoser.Joints];
        do
        {
            // pose by pose over all the looks: the first ones needed first
            int pose = _next / Count, look = _next % Count;
            _next++;
            if (Needed(look, pose)) Stills[look * Poses + pose] = Make(look, pose);
        }
        while (!Ready && System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds < budgetMs);
        if (!Ready) return;
        _model.Free();
        _model = null;
    }

    private static bool Needed(int look, int pose) => look < Travellers ? pose < ClerkSits : pose is Stand or ClerkSits or ClerkStands;

    private static ArrayMesh Make(int look, int pose)
    {
        var p = new CrowdPose { Act = CrowdAct.Stand };
        float phase = 0;
        switch (pose)
        {
            case < Stand: (p.Act, p.Speed, phase) = (CrowdAct.Walk, FarSpeed, (pose - Walk + 0.5f) / 4); break;
            case Sit: p.Act = CrowdAct.Sit; break;
            case >= CaseWalk and < CaseStand: (p.Act, p.Carry, p.Speed, phase) = (CrowdAct.Walk, CrowdCarry.Case, FarSpeed, (pose - CaseWalk + 0.5f) / 4); break;
            case CaseStand: p.Carry = CrowdCarry.Case; break;
            case >= CartWalk and < CartStand: (p.Act, p.Carry, p.Speed, phase) = (CrowdAct.Walk, CrowdCarry.Cart, FarSpeed, (pose - CartWalk + 0.5f) / 4); break;
            case CartStand: p.Carry = CrowdCarry.Cart; break;
            case Busy: p.Act = CrowdAct.Busy; break;
            case ClerkSits: p.Act = CrowdAct.ClerkSits; break;
            case ClerkStands: p.Act = CrowdAct.ClerkStands; break;
        }
        // (a still copy has one mesh: a realistic figure's coarsest)
        var grip = TerminalPoser.GripOf(p);
        var who = Person(look).Look;
        _model!.Show(who.Real != HumanMeshBuilder.RealNone ? HumanMeshBuilder.Skin(who with { Grip = grip, Real = HumanMeshBuilder.RealFar }) : Skin(look, grip));
        LuggageAt[pose] = TerminalPoser.Pose(_model, p, phase, look * 53, 3, 1, _joints!);
        return _model.Baked();
    }

    /// <summary>The travellers and the staff in the model viewer.</summary>
    [Showcase("Airport")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseCrowd()
    {
        static Node3D Row(int first, int n, Func<int, CrowdPose> pose)
        {
            var root = new Node3D();
            var joints = new Vector3[TerminalPoser.Joints];
            for (int i = 0; i < n; i++)
            {
                var p = pose(i);
                var f = new SkinnedFigure();
                f.Show(Skin(first + i, TerminalPoser.GripOf(p)));
                var at = TerminalPoser.Pose(f, p, 0.2f, i * 53, 3, 1, joints);
                var one = ModelViewer.Shaded(f.Baked(), figure: true);
                f.Free();
                one.Position = new Vector3((i - (n - 1) / 2f) * 1.1f, 0, 0);
                if (p.Carry != CrowdCarry.None)
                {
                    var thing = ModelViewer.Shaded(LuggageModel.Mesh(p.Carry switch { CrowdCarry.Case => LuggageKind.Case, CrowdCarry.Cabin => LuggageKind.Cabin, CrowdCarry.Board => LuggageKind.BoardA + i % LuggageModel.Names.Length, _ => LuggageKind.Cart }));
                    thing.Transform = at;
                    one.AddChild(thing);
                }
                root.AddChild(one);
            }
            return root;
        }
        yield return ("Airport staff at their posts", () => Row(Travellers, Uniforms * UniformBuilds, i => new CrowdPose { Act = i % 2 == 0 ? CrowdAct.ClerkSits : CrowdAct.ClerkStands }));
        yield return ("Travellers walking", () => Row(0, 6, i => new CrowdPose { Act = CrowdAct.Walk, Speed = 1.3f, Carry = (CrowdCarry)(i % 4) }));
        yield return ("Travellers waiting", () => Row(6, 6, i => new CrowdPose { Act = i % 2 == 0 ? CrowdAct.Sit : CrowdAct.Queue, Carry = (CrowdCarry)(i % 3) }));
        yield return ("Waiting with a name board", () => Row(3, 4, _ => new CrowdPose { Act = CrowdAct.Stand, Carry = CrowdCarry.Board }));
    }
}

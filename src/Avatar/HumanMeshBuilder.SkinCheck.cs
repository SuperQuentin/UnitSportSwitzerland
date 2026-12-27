using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// <c>--skincheck</c> (#1202): a skinned figure looks as the rebuilt one did. For looks and poses
/// across everything a figure does, the pose is built the old way (<see cref="AppendRig"/> at the
/// pose's rig) and the look's skinned mesh is deformed on the CPU by the pose's bones; every
/// skinned vertex is measured to the rebuilt surface. Headless, no scene.
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>
    /// The surface gap, metres, most of a figure stays within (p99) and nothing passes: what is left
    /// is a round part's facets turned about its own axis, a hat's fixed-size parts on a head the
    /// old builder shrank with its length, a skirt's strap between its rings.
    /// </summary>
    private const float SkinP99 = 0.008f, SkinMax = 0.015f;

    public static int SkinCheck()
    {
        var poses = SkinPoses();
        var looks = SkinLooks();
        // --skincheck <look> <pose>: only those, with the worst vertices printed
        var args = OS.GetCmdlineUserArgs();
        int at0 = Array.IndexOf(args, "--skincheck");
        string? onlyLook = at0 + 1 < args.Length && !args[at0 + 1].StartsWith("--") ? args[at0 + 1] : null;
        string? onlyPose = at0 + 2 < args.Length && !args[at0 + 2].StartsWith("--") ? args[at0 + 2] : null;
        _dump = onlyLook != null && onlyLook != "paws";
        int failed = 0, compared = 0;
        float worstMax = 0f, worstP99 = 0f;
        string worst = "";
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var (lookName, look, everyPose) in looks)
            foreach (var (poseName, rig) in poses)
            {
                if (onlyLook != null && !lookName.Contains(onlyLook, StringComparison.OrdinalIgnoreCase)) continue;
                if (onlyPose != null && !poseName.Contains(onlyPose, StringComparison.OrdinalIgnoreCase)) continue;
                if (onlyLook == null && !everyPose && !poseName.StartsWith("key", StringComparison.Ordinal)) continue;
                var (p99, max, at, count) = SkinGap(look, rig, $"{lookName} {poseName}");
                compared++;
                if (count < 0) count = -count;   // measured to the surface only
                if (max > worstMax) { worstMax = max; worst = $"{lookName} {poseName} (bone {at})"; }
                worstP99 = Mathf.Max(worstP99, p99);
                bool ok = p99 <= SkinP99 && max <= SkinMax;
                if (!ok) failed++;
                if (!ok || _dump || args.Contains("--verbose"))
                    GD.Print($"[skincheck] {(ok ? "ok  " : "FAIL")} {lookName,-18} {poseName,-22} p99 {p99 * 1000f,5:F1} mm  max {max * 1000f,5:F1} mm (bone {at}), {count} vertices");
            }
        if (onlyLook is null or "paws") failed += GloveCheck();
        if (onlyLook is null or "bags") failed += BagCheck();
        for (int i = 0; i < MaxBones; i++)
            if (_boneWorst[i].Gap > 0.002f) GD.Print($"[skincheck] bone {i,2}: worst {_boneWorst[i].Gap * 1000f,5:F1} mm in {_boneWorst[i].Where}");
        GD.Print($"[skincheck] {compared} poses compared in {sw.ElapsedMilliseconds} ms; worst p99 {worstP99 * 1000f:F1} mm, worst gap {worstMax * 1000f:F1} mm: {worst}");
        GD.Print(failed == 0 ? "[skincheck] RESULT: ok" : $"[skincheck] RESULT: FAILED — {failed} poses off");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// The paws of every suit (#2178): closed, no finger of the hand drawn under a paw pokes out of it; off (<see cref="GloveFrame"/>), the paw hangs
    /// below its wrist, within reach of its strap, and the hand stays where it was. Returns how many suits fail.
    /// </summary>
    private static int GloveCheck()
    {
        int failed = 0, looks = 0;
        var rig = ApplyArms(RigFor(HumanPose.Standing), ItemArmPose.PhoneOpen, 1f);
        var p = HumanPalette.ForRider(3);
        foreach (var (name, suit) in Fursuits.Presets)
        {
            var skin = BuildSkin(new FigureLook(p with { Fursuit = suit.ShapeKey() }));
            if (!skin.Body.Gloves) continue;
            looks++;
            var a = skin.Mesh.SurfaceGetArrays(0);
            var rest = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            // the mesh faces -Z, the rig +Z: back to author space
            for (int i = 0; i < rest.Length; i++) rest[i] = new Vector3(-rest[i].X, rest[i].Y, -rest[i].Z);
            var bi = a[(int)Mesh.ArrayType.Bones].AsInt32Array();
            var bw = a[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            var tri = a[(int)Mesh.ArrayType.Index].AsInt32Array();
            var on = new Transform3D[skin.BoneCount];
            var off = new Transform3D[skin.BoneCount];
            Frames(rig, skin.Body, Vector3.Zero, on);
            Frames(rig, skin.Body, Vector3.Zero, off, default, 1f, 1f);
            string bad = "";
            for (int hand = 0; hand < 2 && bad == ""; hand++)
            {
                int handBone = (hand == 0 ? BoneArmL : BoneArmR) + 3, glove = skin.Body.GloveAt + hand;
                var (elbow, wrist) = hand == 0 ? (RestRig.ElbowL, RestRig.WristL) : (RestRig.ElbowR, RestRig.WristR);
                var dir = (wrist - elbow).Normalized();
                // the paw's own triangles, and the hand's vertices that lie under it
                var paw = new List<(Vector3, Vector3, Vector3)>();
                for (int i = 0; i < tri.Length; i += 3)
                    if (bi[tri[i] * 4] == glove && bw[tri[i] * 4] > 0.999f && bi[tri[i + 1] * 4] == glove && bw[tri[i + 1] * 4] > 0.999f
                        && bi[tri[i + 2] * 4] == glove && bw[tri[i + 2] * 4] > 0.999f)
                        paw.Add((rest[tri[i]], rest[tri[i + 1]], rest[tri[i + 2]]));
                int worst = 0;
                Vector3 worstAt = default;
                var sum = Vector3.Zero;
                int gloveVerts = 0;
                float far = 0f;
                for (int v = 0; v < rest.Length; v++)
                {
                    if (bi[v * 4] == handBone && bw[v * 4] > 0.999f && (rest[v] - wrist).Dot(dir) > 0.02f && !Enclosed(rest[v], paw))
                    {
                        worst++;
                        worstAt = rest[v];
                    }
                    if (bi[v * 4] == glove && bw[v * 4] > 0.999f)
                    {
                        var q = off[glove] * skin.BindInverse[glove] * rest[v];
                        sum += q;
                        gloveVerts++;
                        far = Mathf.Max(far, q.DistanceTo(off[handBone].Origin));
                    }
                }
                var centre = gloveVerts > 0 ? sum / gloveVerts : default;
                var wristNow = off[handBone].Origin;
                // the same bone moved back by on == off at 0 is the main check's; here: it hangs, and is not lost
                if (worst > 0) bad = $"{worst} hand vertices outside the closed paw, e.g. at {worstAt}";
                else if (gloveVerts == 0) bad = "no paw vertices";
                else if (centre.Y > wristNow.Y - 0.05f) bad = $"the paw's middle {centre.Y - wristNow.Y:F3} m from the wrist height: not hanging";
                else if (far > 0.45f) bad = $"the paw reaches {far:F2} m from its wrist";
                else if (!on[glove].IsEqualApprox(on[handBone])) bad = "closed, the paw's bone is not the hand's";
            }
            if (bad != "") { failed++; GD.Print($"[skincheck] FAIL gloves {name}: {bad}"); }
        }
        GD.Print($"[skincheck] gloves: {looks} suits, {(failed == 0 ? "closed paws hold the hands, open ones hang" : failed + " failed")}");
        return failed;
    }

    /// <summary>
    /// Every bag on every human build, standing and through a stride (#2693): a pack is behind the chest (it was worn on the
    /// front), a carried bag's handle is in the fist's grip, the bag hangs below it upright, nothing under the ground or inside
    /// the trunk. The bag's vertices are those past the same figure built without it. Returns how many combinations fail.
    /// </summary>
    private static int BagCheck()
    {
        int failed = 0, combos = 0, most = 0;
        var sizes = new System.Text.StringBuilder();
        var palette = HumanPalette.ForRider(3);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var kind in Enum.GetValues<StreetBag>())
        {
            if (kind == StreetBag.None) continue;
            bool carried = CarriedBag(kind);
            for (int b = 0; b < Appearance.HumanBuilds; b++)
            {
                var bare = new FigureLook(palette.With(palette.Appearance with { Build = (BodyBuild)b }), Grip: carried ? GripId.Case : GripId.None);
                var skin = BuildSkin(bare with { Grip = GripId.None, Bag = StreetPeople.BagOf(kind, 1) });
                var plain = BuildSkin(bare).Mesh.SurfaceGetArrays(0);
                var a = skin.Mesh.SurfaceGetArrays(0);
                var rest = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var bi = a[(int)Mesh.ArrayType.Bones].AsInt32Array();
                var bw = a[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                int from = plain[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
                if (b == 0)
                {
                    int tris = (a[(int)Mesh.ArrayType.Index].AsInt32Array().Length - plain[(int)Mesh.ArrayType.Index].AsInt32Array().Length) / 3;
                    most = Math.Max(most, tris);
                    sizes.Append($" {kind} {tris}");
                }
                var frames = new Transform3D[skin.BoneCount];
                var posed = new Vector3[rest.Length];
                foreach (float phase in stackalloc[] { -1f, 0f, 0.2f, 0.45f, 0.7f })
                {
                    var rig = ApplyCarry(phase < 0f ? GaitRig(0f, 0f) : GaitRig(1.35f, phase), skin.Body);
                    Frames(rig, skin.Body, Vector3.Zero, frames);
                    var torso = new Torso(rig, skin.Body.Shape);
                    var hand = frames[BoneArmL + 3];
                    var grip = hand * new Vector3(HandGrip.Case.Centre.X, HandGrip.Case.Centre.Y, HandGrip.Case.Centre.Z);
                    Vector3 body = default, bar = default;
                    int nBody = 0, nBar = 0, loose = 0;
                    float low = float.MaxValue, bottom = float.MaxValue, inside = 0f;
                    for (int v = from; v < rest.Length; v++)
                    {
                        // in the rig's space (the mesh faces -Z, the rig +Z)
                        var at = new Vector3(-rest[v].X, rest[v].Y, -rest[v].Z);
                        var p = Vector3.Zero;
                        for (int k = 0; k < 4; k++)
                            if (bw[v * 4 + k] > 0f) p += frames[bi[v * 4 + k]] * skin.BindInverse[bi[v * 4 + k]] * at * bw[v * 4 + k];
                        low = Mathf.Min(low, p.Y);
                        if (bi[v * 4] == 0) loose++;
                        bool one = bw[v * 4] > 0.999f;
                        if (one && bi[v * 4] == (carried ? skin.Body.BagAt : BoneTrunk + skin.Body.BagStation)) { body += p; nBody++; }
                        if (carried && one && bi[v * 4] == skin.Body.BagAt) bottom = Mathf.Min(bottom, p.Y);
                        if (carried && one && bi[v * 4] == BoneArmL + 3) { bar += p; nBar++; }
                        inside = Mathf.Max(inside, InTrunk(torso, p));
                    }
                    body /= Math.Max(nBody, 1);
                    bar /= Math.Max(nBar, 1);
                    string bad = "";
                    if (nBody == 0) bad = "no bag";
                    else if (loose > 0) bad = $"{loose} vertices on no bone: left behind by the stride";
                    else if (IsPack(kind) && body.Z > torso.At(3f).Z - 0.08f) bad = $"the pack's middle {body.Z - torso.At(3f).Z:F3} m ahead of the chest, not behind it";
                    else if (carried && (nBar == 0 || bar.DistanceTo(grip) > 0.005f)) bad = $"the handle {bar.DistanceTo(grip) * 1000f:F0} mm from the fist's grip";
                    else if (carried && bottom > grip.Y - 0.25f) bad = "the bag does not hang below the hand";
                    else if (carried && frames[skin.Body.BagAt].Basis.Y.AngleTo(Vector3.Up) > Mathf.DegToRad(15f)) bad = "the bag is not upright";
                    else if (low < 0f) bad = $"{-low:F3} m under the ground";
                    else if (inside > 0.006f) bad = $"{inside * 1000f:F0} mm inside the trunk";
                    combos++;
                    if (bad != "") { failed++; GD.Print($"[skincheck] FAIL bag {kind} {(BodyBuild)b} phase {phase}: {bad}"); }
                }
            }
        }
        GD.Print($"[skincheck] bags: triangles{sizes} (most {most})");
        GD.Print($"[skincheck] bags: {combos} poses in {sw.ElapsedMilliseconds} ms, {(failed == 0 ? "worn on the back, held in the fist" : failed + " failed")}");
        return failed;
    }

    /// <summary>How far <paramref name="p"/> is under the trunk's surface between its hips and its shoulders, level with it.</summary>
    private static float InTrunk(in Torso t, Vector3 p)
    {
        float lo = 1f, hi = 3.55f;
        if (p.Y < t.At(lo).Y || p.Y > t.At(hi).Y) return 0f;
        for (int i = 0; i < 12; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (t.At(mid).Y < p.Y) lo = mid; else hi = mid;
        }
        var (side, _, fwd) = t.Frame(lo);
        var centre = t.At(lo) + fwd * t.Profile(lo).W;
        var off = p - centre;
        float x = off.Dot(side), z = off.Dot(fwd), r = Mathf.Sqrt(x * x + z * z);
        // on the spine itself: the middle of a belt's end cap, inside the figure where nothing shows
        if (r > 0.3f || r < 0.03f) return 0f;
        // where the ray out to it leaves the trunk's ten-sided ring
        for (int k = 0; k < 10; k++)
        {
            Vector3 a = t.Surface(lo, Mathf.Tau * k / 10f) - centre, c = t.Surface(lo, Mathf.Tau * (k + 1) / 10f) - centre;
            float ax = a.Dot(side), az = a.Dot(fwd), ex = c.Dot(side) - ax, ez = c.Dot(fwd) - az;
            float det = z * ex - x * ez;
            if (Mathf.Abs(det) < 1e-9f) continue;
            float along = (x * az - z * ax) / det, reach = (az * ex - ax * ez) / det;   // on the edge, and how many times the point's own distance
            if (along >= -0.001f && along <= 1.001f && reach > 0f) return Mathf.Max(0f, (reach - 1f) * r);
        }
        return 0f;
    }

    /// <summary>Whether a ray from <paramref name="p"/> meets <paramref name="tris"/> in each of 14 directions: a point of a closed shell is enclosed by it.</summary>
    private static bool Enclosed(Vector3 p, List<(Vector3 A, Vector3 B, Vector3 C)> tris)
    {
        foreach (var d in EnclosureDirs)
        {
            bool hit = false;
            foreach (var (a, b, c) in tris)
            {
                // Moller-Trumbore
                var e1 = b - a;
                var e2 = c - a;
                var h = d.Cross(e2);
                float det = e1.Dot(h);
                if (Mathf.Abs(det) < 1e-9f) continue;
                float f = 1f / det;
                var s = p - a;
                float u = f * s.Dot(h);
                if (u < 0f || u > 1f) continue;
                var q = s.Cross(e1);
                float w = f * d.Dot(q);
                if (w < 0f || u + w > 1f) continue;
                if (f * e2.Dot(q) > 1e-6f) { hit = true; break; }
            }
            if (!hit) return false;
        }
        return true;
    }

    private static readonly Vector3[] EnclosureDirs =
    [
        Vector3.Right, Vector3.Left, Vector3.Up, Vector3.Down, Vector3.Forward, Vector3.Back,
        new Vector3(1, 1, 1).Normalized(), new Vector3(-1, 1, 1).Normalized(), new Vector3(1, -1, 1).Normalized(), new Vector3(1, 1, -1).Normalized(),
        new Vector3(-1, -1, 1).Normalized(), new Vector3(-1, 1, -1).Normalized(), new Vector3(1, -1, -1).Normalized(), new Vector3(-1, -1, -1).Normalized(),
    ];

    /// <summary>Looks: a few in every pose, then every garment in the key poses.</summary>
    private static List<(string Name, FigureLook Look, bool EveryPose)> SkinLooks()
    {
        var looks = new List<(string, FigureLook, bool)>();
        var p = HumanPalette.ForRider(3);
        foreach (bool smooth in new[] { false, true })
        {
            string st = smooth ? "smooth" : "flat";
            looks.Add(($"plain {st}", new FigureLook(p) { Smooth = smooth }, true));
            looks.Add(($"hat {st}", new FigureLook(p, Hat: Headwear.WitchHat) { Smooth = smooth }, true));
            looks.Add(($"helmet {st}", new FigureLook(p, Helmet: true) { Smooth = smooth }, true));
        }
        foreach (var build in Enum.GetValues<BodyBuild>())
            foreach (var hair in new[] { HairStyle.Long, HairStyle.Ponytail, HairStyle.Twintails })
                looks.Add(($"{build} {hair}", new FigureLook(p.With(new Appearance(build, 1, 0, 2, hair, 2))), false));
        // #2178: every head type and the legs, the builds, a hat on the bigger head, a dressed suit
        foreach (var (name, suit) in Fursuits.Presets)
            looks.Add(($"preset {name}", new FigureLook(p with { Fursuit = suit }), name is "Kemono fox" or "Tiger"));
        foreach (var tail in Enum.GetValues<FursuitTail>())
            if (tail != FursuitTail.None) looks.Add(($"tail {tail}", new FigureLook(p with { Fursuit = Fursuits.Presets[0].Suit.With(FursuitEars.Fox, FursuitMuzzle.Fox, tail, FursuitTufts.None, FursuitPaws.Round) }), false));
        foreach (var ears in Enum.GetValues<FursuitEars>())
            looks.Add(($"ears {ears}", new FigureLook(p with { Fursuit = Fursuits.Presets[0].Suit.With(ears, FursuitMuzzle.Short, FursuitTail.None, FursuitTufts.None, FursuitPaws.Round) }), false));
        foreach (var tufts in Enum.GetValues<FursuitTufts>())
            looks.Add(($"tufts {tufts}", new FigureLook(p with { Fursuit = Fursuits.Presets[0].Suit.With(FursuitEars.Cat, FursuitMuzzle.Short, FursuitTail.None, tufts, FursuitPaws.Round) }), false));
        foreach (var (name, suit) in Fursuits.All())
            looks.Add(($"suit {name}", new FigureLook(p with { Fursuit = suit }), name is "Kemono, Digitigrade" or "SemiReal, Plantigrade"));
        var kemono = Fursuits.Make(FursuitHead.Kemono, FursuitLegs.Digitigrade, FursuitBuild.Padded);
        looks.Add(("suit hat", new FigureLook(p with { Fursuit = kemono }, Hat: Headwear.WitchHat), false));
        looks.Add(("suit helmet", new FigureLook(p with { Fursuit = kemono }, Helmet: true), false));
        looks.Add(("Murmel dressed", new FigureLook(p with { Fursuit = Fursuits.Murmel, Outfit = Fursuits.MurmelOutfit }), true));
        foreach (var g in Garments.All)
            looks.Add(($"{g.Item}", new FigureLook(p with { Outfit = Outfit.Empty.With(g.Slot, g.Code) }), false));
        return looks;
    }

    /// <summary>Poses: "key" ones run for every look.</summary>
    private static List<(string Name, Rig Rig)> SkinPoses()
    {
        var poses = new List<(string, Rig)>
        {
            ("key stand", RigFor(HumanPose.Standing)),
            ("key run", GaitRig(4.6f, 0.3f)),
            ("key dance", GaitWithDance(0f, 0f, new DanceParams(Audio.Cd.MusicStyle.Pop, 2, 0.3f, 0.6f, 3, 1f))),
            ("key aim", ApplyArms(GaitRig(1.6f, 0.7f), ItemArmPose.ShoulderAim, 1f)),
            ("key driver", DriverRig(KartMeshBuilder.SeatFor(1.05f), 0.8f, 0.5f, 0f)),
        };
        foreach (float speed in new[] { 0.5f, 1.6f, 3f, 7f })
            foreach (float phase in new[] { 0f, 0.13f, 0.25f, 0.4f, 0.6f, 0.85f })
                poses.Add(($"gait {speed}/{phase}", GaitRig(speed, phase)));
        foreach (var pose in Enum.GetValues<HumanPose>())
            poses.Add(($"pose {pose}", RigFor(pose)));
        foreach (var arm in Enum.GetValues<ItemArmPose>())
            if (arm != ItemArmPose.None)
            {
                poses.Add(($"arm {arm}", ApplyArms(RigFor(HumanPose.Standing), arm, arm is ItemArmPose.PhoneRaised or ItemArmPose.PhoneSelfie or ItemArmPose.PhoneSelfieFar ? 2f : 1f)));
                poses.Add(($"arm {arm} half", ApplyArms(GaitRig(1.6f, 0.4f), arm, 0.5f)));
            }
        poses.Add(("vr reach", ApplyVr(RigFor(HumanPose.Standing), new VrArms(new Vector3(0.3f, -0.1f, -0.5f), new Vector3(-0.2f, 0.2f, -0.4f)))));
        poses.Add(("vr up", ApplyVr(RigFor(HumanPose.Standing), new VrArms(new Vector3(0.2f, 0.5f, -0.1f), new Vector3(-0.4f, -0.5f, 0.1f)))));
        foreach (float t in new[] { 0.1f, 0.4f, 0.9f })
            poses.Add(($"fall {t}", FallRig(t)));
        poses.Add(("prone", ProneRig()));
        foreach (float lean in new[] { 0f, 0.5f, 1f })
            poses.Add(($"fly {lean}", FlyRig(lean, 0.7f)));
        foreach (var style in Enum.GetValues<SwimStyle>())
            foreach (float phase in new[] { 0f, 0.3f, 0.7f })
                poses.Add(($"swim {style} {phase}", SwimRig(style, phase)));
        foreach (var (phase, jump) in new[] { (0f, 0f), (0.25f, 0f), (0.5f, 0f), (0.8f, 0f), (0.3f, 1f) })
            poses.Add(($"wallclimb {phase}/{jump}", WallClimbRig(phase, jump)));
        foreach (var style in Enum.GetValues<Audio.Cd.MusicStyle>())
            for (int move = 0; move < MoveCount(style); move += 2)
                foreach (float beat in new[] { 0.1f, 0.55f })
                    poses.Add(($"dance {style} {move} {beat}", GaitWithDance(move % 4 == 0 ? 1.4f : 0f, beat,
                        new DanceParams(style, move, beat, beat * 0.5f, 1, 1f))));
        foreach (int emote in new[] { 0, 3, 6, 9 })
            poses.Add(($"emote {emote}", GaitWithDance(0f, 0f, new DanceParams(Audio.Cd.MusicStyle.Pop, EmoteMoves + emote, 0.4f, 0.2f, 0, 1f))));
        var kart = KartMeshBuilder.SeatFor(1.05f);
        foreach (float wheel in new[] { 0f, -1.2f, 1.7f })
            poses.Add(($"driver {wheel}", DriverRig(kart, wheel, 0.3f, wheel > 1f ? 0.8f : 0f)));
        poses.Add(("rider", RiderRig(new Vector3(0, 0.8f, -0.1f), new Vector3(0.32f, 1.0f, 0.5f), new Vector3(0.16f, 0.35f, 0.05f))));
        foreach (var position in Enum.GetValues<Player.RidingPosition>())
            poses.Add(($"cycling {position}", CyclingRigFor(position)));
        // a ragdoll's free joints: the running ones shaken
        var j = JointsOf(RigFor(HumanPose.Running));
        var rng = new RandomNumberGenerator { Seed = 1202 };
        for (int i = 0; i < j.Length; i++) j[i] += new Vector3(rng.Randfn(0, 0.015f), rng.Randfn(0, 0.015f), rng.Randfn(0, 0.015f));
        // a ragdoll's bones keep their lengths (Player/Ragdoll's sticks): each joint back along its bone
        var rest = JointsOf(RigFor(HumanPose.Running));
        ReadOnlySpan<(Joint From, Joint To)> sticks =
        [
            (Joint.HeadBase, Joint.HeadTop), (Joint.ShoulderL, Joint.ElbowL), (Joint.ElbowL, Joint.WristL),
            (Joint.ShoulderR, Joint.ElbowR), (Joint.ElbowR, Joint.WristR), (Joint.HipL, Joint.KneeL), (Joint.KneeL, Joint.AnkleL),
            (Joint.AnkleL, Joint.ToeL), (Joint.HipR, Joint.KneeR), (Joint.KneeR, Joint.AnkleR), (Joint.AnkleR, Joint.ToeR),
        ];
        foreach (var (from, to) in sticks)
            j[(int)to] = j[(int)from] + (j[(int)to] - j[(int)from]).Normalized() * rest[(int)to].DistanceTo(rest[(int)from]);
        poses.Add(("ragdoll", new Rig(j[0], j[1], j[2], j[3], j[4], j[5], j[6], j[7], j[8], j[9], j[10], j[11],
            j[12], j[13], j[14], j[15], j[16], j[17], j[18], j[19], TorsoLean: 0f)));
        return poses;
    }

    /// <summary>
    /// How far <paramref name="look"/>'s skin posed to <paramref name="rig"/> lies from the figure
    /// rebuilt at it: p99 and max over the skinned vertices, the bone of the worst, the vertex count
    /// (−1 when the two meshes differ in it).
    /// </summary>
    private static (float P99, float Max, int Bone, int Count) SkinGap(in FigureLook look, in Rig rig, string where = "")
    {
        if (!_checkSkins.TryGetValue(look, out var skin)) _checkSkins[look] = skin = BuildSkin(look);
        var palette = look.Palette;
        // the rebuilt figure, as every builder drew it before (the look's style, no wind)
        var frames = new Transform3D[skin.BoneCount];
        Frames(rig, skin.Body, Vector3.Zero, frames);
        // a round part's facets turned with the head, the neck, a foot, as the skinned figure's are:
        // otherwise a hat's brim turning its facets round its own axis reads as a gap, and is none
        Basis Turned(int bone) => (frames[bone] * skin.BindInverse[bone]).Basis.Orthonormalized();
        var scratch = new MeshScratch
        {
            FacetTurn = part => part switch
            {
                PartHead => Turned(BoneHead), PartNeck => Turned(BoneNeck), PartCollar => Turned(BoneCollar),
                PartFootL => Turned(BoneLegL + 3), PartFootR => Turned(BoneLegR + 3),
                _ => Basis.Identity,
            },
        };
        _smoothOverride = look.Smooth;
        try { AppendRig(scratch, palette, rig, look.Legs, look.Helmet, look.Hat, look.Body, look.Head, look.FullFace); }
        finally { _smoothOverride = null; }
        var rebuilt = scratch.Build();

        var flip = new Transform3D(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero);
        var bones = new Transform3D[skin.BoneCount];
        for (int i = 0; i < bones.Length; i++) bones[i] = flip * (frames[i] * skin.BindInverse[i]) * flip;

        var a = skin.Mesh.SurfaceGetArrays(0);
        var rest = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var bi = a[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var bw = a[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        // the shader's skirt floor: its custom channel marks a skirt's vertices
        var custom = a[(int)Mesh.ArrayType.Custom1].VariantType == Variant.Type.Nil ? null : a[(int)Mesh.ArrayType.Custom1].AsFloat32Array();
        float floor = SkirtFloor(rig);
        var b = rebuilt.SurfaceGetArrays(0);
        var target = b[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var tris = b[(int)Mesh.ArrayType.Index].AsInt32Array();
        // a drape's slit leaves out the faces it faces (pose by pose): measure to the surface only
        bool sameCount = target.Length == rest.Length;

        TriangleGrid? grid = null;
        var gaps = new float[rest.Length];
        var skinned = _dump ? new Vector3[rest.Length] : Array.Empty<Vector3>();
        float max = 0f;
        int at = 0;
        for (int v = 0; v < rest.Length; v++)
        {
            var p = Vector3.Zero;
            for (int k = 0; k < 4; k++)
                if (bw[v * 4 + k] > 0f) p += bones[bi[v * 4 + k]] * rest[v] * bw[v * 4 + k];
            if (custom != null && custom[v * 4 + 3] is > 0f or -1f) p.Y = Mathf.Max(p.Y, floor);   // (a realistic figure marks its other vertices -10 and below)
            // the same vertex where it was rebuilt, or (a facet turned round its limb) the surface near it
            float gap = sameCount ? p.DistanceTo(target[v]) : float.MaxValue;
            if (gap > 0.001f) gap = Mathf.Min(gap, (grid ??= new TriangleGrid(target, tris, 0.02f)).Distance(p, 0.03f));
            if (_dump) skinned[v] = p;
            gaps[v] = gap;
            if (gap > max) { max = gap; at = bi[v * 4]; }
            int bone = bw[v * 4 + 1] > bw[v * 4] ? bi[v * 4 + 1] : bi[v * 4];
            if (gap > _boneWorst[bone].Gap) _boneWorst[bone] = (gap, where);
        }
        if (_dump)
        {
            var order = Enumerable.Range(0, rest.Length).OrderByDescending(v => gaps[v]).Take(12);
            foreach (int v in order)
                GD.Print($"[skincheck]   v{v} gap {gaps[v] * 1000f:F1} mm bones {bi[v * 4]}:{bw[v * 4]:F2} {bi[v * 4 + 1]}:{bw[v * 4 + 1]:F2} rest {rest[v]} skinned {skinned[v]}"
                    + (sameCount ? $" rebuilt {target[v]}" : ""));
        }
        Array.Sort(gaps);
        // a slit is cut where the pose turns it on the rebuilt skirt, in the cloth on the skinned one:
        // the faces either side of it are each other's gap, so such a pose is judged on the rest
        if (!sameCount) return (gaps[(int)(gaps.Length * 0.9f)], gaps[(int)(gaps.Length * 0.9f)], at, -rest.Length);
        return (gaps[(int)(gaps.Length * 0.99f)], max, at, rest.Length);
    }

    private static readonly Dictionary<FigureLook, FigureSkin> _checkSkins = new();
    private static bool _dump;
    private static readonly (float Gap, string Where)[] _boneWorst = new (float, string)[MaxBones];

    /// <summary>Triangles bucketed in a grid, for the distance from a point to the nearest one.</summary>
    internal sealed class TriangleGrid
    {
        private readonly Vector3[] _v;
        private readonly int[] _t;
        private readonly float _cell;
        private readonly Dictionary<(int, int, int), List<int>> _cells = new();

        /// <summary>Cells (of <c>reach</c>) within reach of some triangle's box: a point outside them has nothing nearer than <c>reach</c> (see <see cref="Nearest"/>).</summary>
        private readonly HashSet<(int, int, int)>? _within;
        private readonly float _reach;

        /// <param name="reach">When over 0, <see cref="Nearest"/> answers false at once for a point farther than it from every triangle's box.</param>
        public TriangleGrid(Vector3[] v, int[] t, float cell, float reach = 0f)
        {
            _v = v; _t = t; _cell = cell; _reach = reach;
            if (reach > 0f)
            {
                _within = new HashSet<(int, int, int)>();
                for (int i = 0; i < t.Length; i += 3)
                {
                    var lo = v[t[i]].Min(v[t[i + 1]]).Min(v[t[i + 2]]) - Vector3.One * reach;
                    var hi = v[t[i]].Max(v[t[i + 1]]).Max(v[t[i + 2]]) + Vector3.One * reach;
                    int x0 = (int)Mathf.Floor(lo.X / reach), x1 = (int)Mathf.Floor(hi.X / reach);
                    int y0 = (int)Mathf.Floor(lo.Y / reach), y1 = (int)Mathf.Floor(hi.Y / reach);
                    int z0 = (int)Mathf.Floor(lo.Z / reach), z1 = (int)Mathf.Floor(hi.Z / reach);
                    for (int x = x0; x <= x1; x++)
                        for (int y = y0; y <= y1; y++)
                            for (int z = z0; z <= z1; z++)
                                _within.Add((x, y, z));
                }
            }
            for (int i = 0; i < t.Length; i += 3)
            {
                var lo = v[t[i]].Min(v[t[i + 1]]).Min(v[t[i + 2]]);
                var hi = v[t[i]].Max(v[t[i + 1]]).Max(v[t[i + 2]]);
                var (a, b) = (Key(lo), Key(hi));
                for (int x = a.Item1; x <= b.Item1; x++)
                    for (int y = a.Item2; y <= b.Item2; y++)
                        for (int z = a.Item3; z <= b.Item3; z++)
                        {
                            if (!_cells.TryGetValue((x, y, z), out var list)) _cells[(x, y, z)] = list = new List<int>();
                            list.Add(i);
                        }
            }
        }

        private (int, int, int) Key(Vector3 p) => ((int)Mathf.Floor(p.X / _cell), (int)Mathf.Floor(p.Y / _cell), (int)Mathf.Floor(p.Z / _cell));

        /// <summary>The distance to the nearest triangle, at most <paramref name="limit"/>.</summary>
        public float Distance(Vector3 p, float limit)
        {
            float best = limit;
            var (lo, hi) = (Key(p - Vector3.One * limit), Key(p + Vector3.One * limit));
            for (int x = lo.Item1; x <= hi.Item1; x++)
                for (int y = lo.Item2; y <= hi.Item2; y++)
                    for (int z = lo.Item3; z <= hi.Item3; z++)
                        if (_cells.TryGetValue((x, y, z), out var list))
                            foreach (int i in list)
                                best = Mathf.Min(best, p.DistanceTo(Closest(p, _v[_t[i]], _v[_t[i + 1]], _v[_t[i + 2]])));
            return best;
        }

        /// <summary>A realistic person's surface: hems turned in, hair in sheets, an open collar. The nearest triangle's side then says little, so
        /// <see cref="Encloses"/> has the last word on what is inside.</summary>
        public bool Layered { get; init; }

        /// <summary>Whether the surface goes round <paramref name="p"/>: the solid angle all its triangles take up from there, half a turn or more.</summary>
        public bool Encloses(Vector3 p)
        {
            double sum = 0;
            for (int i = 0; i < _t.Length; i += 3)
            {
                Vector3 a = _v[_t[i]] - p, b = _v[_t[i + 1]] - p, c = _v[_t[i + 2]] - p;
                float la = a.Length(), lb = b.Length(), lc = c.Length();
                sum += 2.0 * Math.Atan2(a.Dot(b.Cross(c)), la * lb * lc + a.Dot(b) * lc + b.Dot(c) * la + c.Dot(a) * lb);
            }
            return Math.Abs(sum) > 2.0 * Math.PI;
        }

        /// <summary>The geometric normal of the triangle starting at index <paramref name="tri"/>, turned by <paramref name="orient"/> (-1 for a surface wound the other way).</summary>
        public Vector3 Normal(int tri, float orient) => (_v[_t[tri + 1]] - _v[_t[tri]]).Cross(_v[_t[tri + 2]] - _v[_t[tri]]).Normalized() * orient;

        /// <summary>The nearest triangle (its first index) and the point of it nearest to <paramref name="p"/>, within <paramref name="limit"/>; false when none is.</summary>
        public bool Nearest(Vector3 p, float limit, out int tri, out Vector3 at)
        {
            float best = limit;
            tri = -1;
            at = p;
            if (_within != null && limit <= _reach && !_within.Contains(((int)Mathf.Floor(p.X / _reach), (int)Mathf.Floor(p.Y / _reach), (int)Mathf.Floor(p.Z / _reach)))) return false;
            var c = Key(p);
            int rings = (int)Mathf.Ceil(limit / _cell);
            var inCell = new Vector3(p.X / _cell - c.Item1, p.Y / _cell - c.Item2, p.Z / _cell - c.Item3);
            for (int r = 0; r <= rings; r++)
            {
                // the cells r rings out lie beyond the block of the rings before them: at least as far as p is from that block's faces
                if (r > 0)
                {
                    float room = r - 1 + Mathf.Min(Mathf.Min(inCell.X, 1f - inCell.X), Mathf.Min(Mathf.Min(inCell.Y, 1f - inCell.Y), Mathf.Min(inCell.Z, 1f - inCell.Z)));
                    if (best <= room * _cell) break;
                }
                for (int x = -r; x <= r; x++)
                    for (int y = -r; y <= r; y++)
                    {
                        bool edge = Mathf.Abs(x) == r || Mathf.Abs(y) == r;
                        for (int z = -r; z <= r; z += edge || r == 0 ? 1 : 2 * r)
                        {
                            if (!_cells.TryGetValue((c.Item1 + x, c.Item2 + y, c.Item3 + z), out var list)) continue;
                            foreach (int i in list)
                            {
                                var q = Closest(p, _v[_t[i]], _v[_t[i + 1]], _v[_t[i + 2]]);
                                float d = p.DistanceTo(q);
                                if (d < best) { best = d; tri = i; at = q; }
                            }
                        }
                    }
            }
            return tri >= 0;
        }

        // the closest point of triangle abc to p (Ericson, Real-Time Collision Detection 5.1.5)
        private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = ab.Dot(ap), d2 = ac.Dot(ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            var bp = p - b;
            float d3 = ab.Dot(bp), d4 = ac.Dot(bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
            var cp = p - c;
            float d5 = ab.Dot(cp), d6 = ac.Dot(cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
            float denom = 1f / (va + vb + vc);
            return a + ab * (vb * denom) + ac * (vc * denom);
        }
    }
}

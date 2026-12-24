using Godot;

namespace UnitSport.Avatar;

/// <summary>A bag a figure carries, part of its look (#2693): kind, colour, the darker or contrasting accent, and a small variant (a baguette or a leek in a paper bag).</summary>
public readonly record struct BagLook(StreetBag Kind, Color Colour, Color Accent, byte Extra = 0);

// Bags are built INTO the figure's skin, like a garment (#2693): placed on its own trunk (Torso.Surface, so they fit every build),
// or hung from the closed fist on a bone of their own. All of it is authored facing +Z, +X the figure's LEFT (MeshScratch.Build
// turns the mesh half a turn; the item hand, the rig's L at -X, is its right).
public static partial class HumanMeshBuilder
{
    /// <summary>The kinds held in the right fist by their handles; the rest are worn.</summary>
    internal static bool CarriedBag(StreetBag kind) => kind is StreetBag.Handbag or StreetBag.PaperBag or StreetBag.ClothBag;

    private static bool IsPack(StreetBag kind) => kind is StreetBag.Daypack or StreetBag.RollTop or StreetBag.HikingPack or StreetBag.SchoolThek;

    /// <summary>A carried bag: width fore and aft, height, thickness, and how far its top hangs under the grip.</summary>
    private static (float W, float H, float D, float Drop) CarriedSize(StreetBag kind) => kind switch
    {
        StreetBag.Handbag => (0.28f, 0.19f, 0.10f, 0.09f),
        StreetBag.PaperBag => (0.24f, 0.31f, 0.11f, 0.08f),
        _ => (0.29f, 0.33f, 0.06f, 0.12f),   // the cloth tote
    };

    /// <summary>The handle's radius in the fist: inside <see cref="HandGrip.Case"/>'s ring.</summary>
    private const float BagBar = 0.011f;

    /// <summary>How far straps stand off the trunk: over the clothes (their details reach 14 mm), and no z-fight.</summary>
    private const float StrapProud = 0.016f;

    /// <summary>
    /// The arm that carries: out far enough that the bag clears the thigh and a skirt, nearly straight, swinging much less than
    /// the free one. A tote's arm only hangs back a little less and out over the bag.
    /// </summary>
    private static Rig ApplyCarry(Rig rig, SkinBody body)
    {
        var kind = body.Bag.Kind;
        float reach = (UpperArmLength + ForearmLength) * 0.985f;
        if (CarriedBag(kind))
        {
            var (_, _, d, _) = CarriedSize(kind);
            float clear = Mathf.Max(body.Shape.Hip, 0.090f + body.Shape.ThighMid);
            if (body.Cut is { } cut) clear = Mathf.Max(clear, cut.Radius * 0.85f);
            var s = rig.ShoulderL;
            float x = Mathf.Max(-(clear + d * 0.5f + 0.015f + HandGrip.Case.Centre.Z), -0.38f);
            float z = s.Z + (rig.WristL.Z - s.Z) * 0.35f;
            float dx = x - s.X, dz = z - s.Z;
            var wrist = new Vector3(x, s.Y - Mathf.Sqrt(Mathf.Max(0.01f, reach * reach - dx * dx - dz * dz)), z);
            var elbow = Limb.Solve(s, wrist, UpperArmLength, ForearmLength, new Vector3(-0.5f, -0.2f, -1f));
            return rig with { ElbowL = elbow, WristL = wrist };
        }
        if (kind == StreetBag.ShoulderTote)
        {
            var s = rig.ShoulderR;
            var wrist = new Vector3(rig.WristR.X + 0.07f, rig.WristR.Y + 0.01f, s.Z + (rig.WristR.Z - s.Z) * 0.3f + 0.03f);
            wrist = Reach(s, wrist, reach);
            var elbow = Limb.Solve(s, wrist, UpperArmLength, ForearmLength, new Vector3(0.8f, -0.25f, -0.6f));
            return rig with { ElbowR = elbow, WristR = wrist };
        }
        return rig;
    }

    /// <summary>
    /// The carried bag's bone: its origin the grip's centre in the posed item hand, upright (it hangs by its weight), facing the
    /// way the figure faces, swung a little fore and aft with the arm.
    /// </summary>
    private static Transform3D BagFrame(in Rig r, in Transform3D hand)
    {
        var c = HandGrip.Case.Centre;
        var side = ShoulderLine(r);
        side = new Vector3(side.X, 0f, side.Z);
        side = side.LengthSquared() > 1e-6f ? side.Normalized() : Vector3.Right;
        var arm = r.WristL - r.ShoulderL;
        float swing = Mathf.Clamp(Mathf.Atan2(arm.Z, -arm.Y) * 0.4f, -0.17f, 0.17f);
        return new Transform3D(new Basis(side, -swing) * new Basis(side, Vector3.Up, side.Cross(Vector3.Up)), hand * new Vector3(c.X, c.Y, c.Z));
    }

    /// <summary>Draws the look's bag after the figure (<see cref="BuildSkin"/>), and tells the weigher which bone it rides.</summary>
    private static void AppendBag(MeshScratch s, in Fit fit, SkinBody body)
    {
        var bag = body.Bag;
        using var smoothing = s.Smoothing(SmoothFigures);
        using var onTrunk = s.Resting(TrunkRest(fit.Rig));   // the straps and belts, on the trunk as the clothes are
        if (CarriedBag(bag.Kind)) AppendCarried(s, fit, body);
        else if (IsPack(bag.Kind)) AppendPack(s, fit, body);
        else AppendSlung(s, fit, body);
    }

    /// <summary>Everything drawn until disposed rides on the one trunk bone at spine <paramref name="sp"/>: a bag's body moves as one piece.</summary>
    private static MeshScratch.RestScope OnTrunk(MeshScratch s, in Fit fit, SkinBody body, float sp)
    {
        body.BagStation = Mathf.RoundToInt(sp * 4f);
        return s.Resting(TrunkRest(fit.Rig) with { Part = PartBag });
    }

    // ---- packs, on the back --------------------------------------------------------------------------------------

    private static void AppendPack(MeshScratch s, in Fit fit, SkinBody body)
    {
        var bag = body.Bag;
        var t = fit.Torso;
        var (col, accent) = (bag.Colour, bag.Accent);
        var dark = Shade(col, 0.6f);
        // under the hood at the nape and the long hair's ends
        var (w, h, d, top) = bag.Kind switch
        {
            StreetBag.HikingPack => (0.29f, 0.48f, 0.18f, 3.40f),
            StreetBag.SchoolThek => (0.34f, 0.31f, 0.14f, 3.40f),
            StreetBag.RollTop => (0.27f, 0.37f, 0.13f, 3.25f),
            _ => (0.28f, 0.37f, 0.14f, 3.35f),
        };
        float yTop = t.At(top).Y, yMid = yTop - h * 0.5f;
        float inner = float.MaxValue;
        for (float sp = 1.8f; sp <= top; sp += 0.2f)
            if (t.At(sp).Y >= yTop - h - 0.02f) inner = Mathf.Min(inner, t.Surface(sp, -Mathf.Pi / 2f, 0.003f).Z);
        // local: x across, y up, z out of the back
        var f = new Transform3D(new Basis(Vector3.Up, Mathf.Pi), new Vector3(0f, yMid, inner));
        float sMid = bag.Kind == StreetBag.HikingPack ? 2.25f : top - 0.8f;

        // the straps first: over the shoulders, down the chest, under the arms and back into the pack's bottom
        float sLow = bag.Kind == StreetBag.HikingPack ? 2.1f : top - 1.05f;
        Span<Vector3> p = stackalloc Vector3[10], n = stackalloc Vector3[10];
        foreach (float sign in stackalloc[] { -1f, 1f })
        {
            float x = sign * 0.082f;
            float ridge = RidgeAt(t, Mathf.Abs(x));
            OnBody(t, top - 0.15f, x, false, out p[0], out n[0]);
            OnBody(t, 3.55f, x, false, out p[1], out n[1]);
            OnBody(t, ridge, x, false, out p[2], out n[2]);
            (p[3], n[3]) = (t.At(ridge) + new Vector3(x, 0.022f, 0f), Vector3.Up);
            OnBody(t, ridge, x, true, out p[4], out n[4]);
            OnBody(t, 3.55f, x, true, out p[5], out n[5]);
            OnBody(t, 3.05f, x * 1.1f, true, out p[6], out n[6]);
            OnBody(t, 2.65f, sign * 0.105f, true, out p[7], out n[7]);
            OnBody(t, sLow + 0.1f, sign * 1f, true, out p[8], out n[8]);
            OnBody(t, sLow, x * 1.3f, false, out p[9], out n[9]);
            Strap(s, p, n, 0.038f, dark);
        }

        if (bag.Kind == StreetBag.HikingPack)
        {
            // the hip belt and its buckle
            t.Band(s, 1.72f, 1.88f, dark, 0.025f);
            using var belt = OnTrunk(s, fit, body, 1.8f);
            s.Box(t.Front(1.8f, 0.033f), new Vector3(0.06f, 0.038f, 0.016f), Shade(col, 0.35f));
        }

        using var rigid = OnTrunk(s, fit, body, sMid);
        switch (bag.Kind)
        {
            case StreetBag.Daypack:
                Soft(s, f, new Vector3(0f, 0f, d * 0.5f), new Vector3(w, h, d), col, 0.82f, 0.055f);
                Part(s, f, new Vector3(0f, -h * 0.20f, d + 0.006f), new Vector3(w * 0.64f, h * 0.38f, 0.026f), accent);
                Part(s, f, new Vector3(0f, -h * 0.07f, d + 0.025f), new Vector3(w * 0.5f, 0.012f, 0.020f), Shade(col, 0.35f));   // the zip
                Arch(s, f, new Vector3(0f, h * 0.5f - 0.01f, d * 0.4f), 0.045f, 0.04f, dark);
                break;
            case StreetBag.RollTop:
                Soft(s, f, new Vector3(0f, -0.02f, d * 0.5f), new Vector3(w, h - 0.04f, d), col, 0.95f, 0.035f);
                // the rolled top and its strap with a buckle down the front
                Rod(s, f * new Vector3(-w * 0.53f, h * 0.5f - 0.025f, d * 0.5f), f * new Vector3(w * 0.53f, h * 0.5f - 0.025f, d * 0.5f), 0.036f, 0.036f, accent, 7);
                Part(s, f, new Vector3(0f, h * 0.22f, d + 0.006f), new Vector3(0.036f, h * 0.45f, 0.012f), dark);
                Part(s, f, new Vector3(0f, h * 0.02f, d + 0.016f), new Vector3(0.052f, 0.04f, 0.014f), new Color("c8ccd0"));
                Part(s, f, new Vector3(0f, -h * 0.27f, d + 0.004f), new Vector3(w * 0.6f, 0.01f, 0.018f), dark);
                break;
            case StreetBag.HikingPack:
                Soft(s, f, new Vector3(0f, -0.02f, d * 0.5f), new Vector3(w, h - 0.06f, d), col, 0.85f, 0.05f);
                Soft(s, f, new Vector3(0f, h * 0.5f - 0.04f, d * 0.55f), new Vector3(w * 0.96f, 0.10f, d * 0.92f), accent, 0.75f, 0.035f);   // the lid
                Soft(s, f, new Vector3(0f, -h * 0.17f, d + 0.015f), new Vector3(w * 0.68f, h * 0.34f, 0.06f), accent, 0.9f, 0.02f);
                foreach (float x in stackalloc[] { -0.07f, 0.07f })
                    Part(s, f, new Vector3(x, h * 0.19f, d + 0.006f), new Vector3(0.022f, h * 0.32f, 0.012f), dark);
                // the rolled mat under it, its two straps
                var mat = new Vector3(0f, -h * 0.5f - 0.015f, d * 0.55f);
                var matColour = new Color(bag.Extra == 0 ? "3f6a78" : "5c6650");
                Rod(s, f * (mat + Vector3.Left * 0.19f), f * (mat + Vector3.Right * 0.19f), 0.058f, 0.058f, matColour, 7);
                foreach (float x in stackalloc[] { -0.10f, 0.10f })
                    Rod(s, f * (mat + Vector3.Right * (x - 0.012f)), f * (mat + Vector3.Right * (x + 0.012f)), 0.072f, 0.072f, dark, 7);
                break;
            default:   // the school satchel: boxy and stiff, its flap over the front, two buckles, the reflective strip
                Soft(s, f, new Vector3(0f, 0f, d * 0.5f), new Vector3(w, h, d), col, 1f, 0.018f);
                // the flap, over the top and down the front: one piece, inset from the sides
                float back = d * 0.22f, front = d + 0.027f, hem = -h * 0.18f, crown = h * 0.5f + 0.016f;
                Soft(s, f, new Vector3(0f, (hem + crown) * 0.5f, (back + front) * 0.5f), new Vector3(w * 0.9f, crown - hem, front - back), accent, 1f, 0.01f);
                Part(s, f, new Vector3(0f, -h * 0.05f, d + 0.034f), new Vector3(w * 0.76f, 0.032f, 0.022f), new Color("e8ecd0"));
                foreach (float x in stackalloc[] { -0.085f, 0.085f })
                    Part(s, f, new Vector3(x, hem - 0.008f, d + 0.030f), new Vector3(0.048f, 0.05f, 0.03f), new Color("d8dce0"));
                Arch(s, f, new Vector3(0f, h * 0.53f, d * 0.3f), 0.045f, 0.035f, dark);
                break;
        }
    }

    // ---- slung and belted ------------------------------------------------------------------------------------------

    private static void AppendSlung(MeshScratch s, in Fit fit, SkinBody body)
    {
        var bag = body.Bag;
        var t = fit.Torso;
        var (col, accent) = (bag.Colour, bag.Accent);
        var dark = Shade(col, 0.6f);
        var metal = new Color("c8b060");
        // on a skirt the hip bags ride up at the waistband, clear of the flare
        float hip = body.Cut != null ? 2.05f : 1.45f;

        if (bag.Kind == StreetBag.BeltBag)
        {
            const float at = 1.82f;
            t.Band(s, at - 0.07f, at + 0.07f, dark, 0.025f);
            using var on = OnTrunk(s, fit, body, at);
            var front = t.Surface(at, Mathf.Pi * 0.56f, 0.018f);
            var f = new Transform3D(new Basis(Vector3.Up, -0.15f), front);
            Soft(s, f, new Vector3(0f, -0.01f, 0.033f), new Vector3(0.21f, 0.115f, 0.068f), col, 0.8f, 0.028f);
            Part(s, f, new Vector3(0f, 0.012f, 0.070f), new Vector3(0.15f, 0.012f, 0.018f), accent);
            return;
        }

        if (bag.Kind == StreetBag.ShoulderTote)
        {
            const float w = 0.25f, h = 0.27f, d = 0.07f;
            float yTop = t.At(2.55f).Y;
            float x = Mathf.Max(t.Width(1.4f), t.Width(2.5f)) + 0.018f + d * 0.5f;
            // behind the arm, against the back of the ribs
            var f = new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2f), new Vector3(x, yTop - h * 0.5f, -0.115f));
            Span<Vector3> p = stackalloc Vector3[7], n = stackalloc Vector3[7];
            float ridge = RidgeAt(t, 0.108f);
            (p[0], n[0]) = (f * new Vector3(-0.085f, h * 0.5f - 0.01f, 0f), Vector3.Right);
            OnBody(t, 3.1f, 1f, true, out p[1], out n[1]);
            OnBody(t, 3.6f, 0.11f, true, out p[2], out n[2]);
            (p[3], n[3]) = (t.At(ridge) + new Vector3(0.108f, 0.025f, -0.005f), Vector3.Up);
            OnBody(t, 3.6f, 0.11f, false, out p[4], out n[4]);
            OnBody(t, 3.1f, 1f, false, out p[5], out n[5]);
            (p[6], n[6]) = (f * new Vector3(0.085f, h * 0.5f - 0.01f, 0f), Vector3.Right);
            Strap(s, p, n, 0.022f, dark);
            using var on = OnTrunk(s, fit, body, 2.1f);
            Soft(s, f, Vector3.Zero, new Vector3(w, h, d), col, 0.86f, 0.028f);
            Part(s, f, new Vector3(0f, h * 0.36f, d * 0.5f + 0.004f), new Vector3(w * 0.84f, 0.026f, 0.016f), accent);
            Part(s, f, new Vector3(0f, h * 0.20f, d * 0.5f + 0.006f), new Vector3(0.03f, 0.03f, 0.01f), metal);
            return;
        }

        // crossbody on the right hip, a messenger on the left, each on a strap from the other shoulder
        bool messenger = bag.Kind == StreetBag.Messenger;
        float sign = messenger ? -1f : 1f;   // the strap's shoulder (+: the left)
        float bw = messenger ? 0.33f : 0.20f, bh = messenger ? 0.25f : 0.15f, bd = messenger ? 0.095f : 0.072f;
        float angle = messenger ? -Mathf.Pi * 0.30f : Mathf.Pi * 1.27f;
        var surface = t.Surface(hip, angle, 0f);
        var outward = t.Surface(hip, angle, 1f) - surface;
        outward = new Vector3(outward.X, 0f, outward.Z).Normalized();
        // flat against the widest of the trunk behind it
        float reach = 0f;
        var across = outward.Cross(Vector3.Up);
        for (float sp = 1f; sp <= hip + 0.6f; sp += 0.15f)
            for (float turn = -1.2f; turn <= 1.2f; turn += 0.2f)
            {
                var off = t.Surface(sp, angle + turn, 0f) - surface;
                if (Mathf.Abs(off.Y) <= bh * 0.5f + 0.02f && Mathf.Abs(off.Dot(across)) <= bw * 0.5f) reach = Mathf.Max(reach, off.Dot(outward));
            }
        var at0 = surface + outward * (reach + 0.018f + bd * 0.5f);
        var frame = new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(outward.X, outward.Z)), at0);
        // the bag's local +x end lies toward the figure's front on the left hip, the back on the right
        float frontEnd = frame.Basis.X.Z > 0f ? 1f : -1f;

        Span<Vector3> q = stackalloc Vector3[13], m = stackalloc Vector3[13];
        float top = RidgeAt(t, 0.085f);
        (q[0], m[0]) = (frame * new Vector3(frontEnd * bw * 0.36f, bh * 0.5f - 0.015f, 0f), outward);
        OnBody(t, hip + 0.45f, -sign * 0.10f, true, out q[1], out m[1]);
        OnBody(t, 2.45f, -sign * 0.055f, true, out q[2], out m[2]);
        OnBody(t, 2.95f, 0f, true, out q[3], out m[3]);
        OnBody(t, 3.35f, sign * 0.045f, true, out q[4], out m[4]);
        OnBody(t, 3.65f, sign * 0.078f, true, out q[5], out m[5]);
        (q[6], m[6]) = (t.At(top) + new Vector3(sign * 0.085f, 0.022f, 0f), Vector3.Up);
        OnBody(t, 3.65f, sign * 0.078f, false, out q[7], out m[7]);
        OnBody(t, 3.35f, sign * 0.045f, false, out q[8], out m[8]);
        OnBody(t, 2.95f, 0f, false, out q[9], out m[9]);
        OnBody(t, 2.45f, -sign * 0.055f, false, out q[10], out m[10]);
        OnBody(t, hip + 0.45f, -sign * 0.10f, false, out q[11], out m[11]);
        (q[12], m[12]) = (frame * new Vector3(-frontEnd * bw * 0.36f, bh * 0.5f - 0.015f, 0f), outward);
        Strap(s, q, m, messenger ? 0.042f : 0.026f, messenger ? dark : Shade(col, 0.45f));

        using var rigid = OnTrunk(s, fit, body, hip);
        Soft(s, frame, Vector3.Zero, new Vector3(bw, bh, bd), col, 0.95f, messenger ? 0.025f : 0.035f);
        if (messenger)
        {
            Soft(s, frame, new Vector3(0f, bh * 0.14f, bd * 0.5f + 0.008f), new Vector3(bw * 1.02f, bh * 0.74f, 0.022f), accent, 1f, 0.008f);
            foreach (float x in stackalloc[] { -0.08f, 0.08f })
                Part(s, frame, new Vector3(x, -bh * 0.20f, bd * 0.5f + 0.022f), new Vector3(0.032f, 0.045f, 0.012f), metal);
        }
        else
        {
            Soft(s, frame, new Vector3(0f, bh * 0.22f, bd * 0.5f + 0.006f), new Vector3(bw * 0.98f, bh * 0.56f, 0.018f), accent, 1f, 0.006f);
            Part(s, frame, new Vector3(0f, -bh * 0.02f, bd * 0.5f + 0.019f), new Vector3(0.03f, 0.022f, 0.016f), metal);
        }
    }

    // ---- carried in the hand ---------------------------------------------------------------------------------------

    private static void AppendCarried(MeshScratch s, in Fit fit, SkinBody body)
    {
        var bag = body.Bag;
        var (col, accent) = (bag.Colour, bag.Accent);
        var (w, h, d, drop) = CarriedSize(bag.Kind);
        var r = fit.Rig;
        var hand = HandBone(r.ElbowL, r.WristL, -1f);
        var frame = BagFrame(r, hand);
        var grip = frame.Origin;
        (body.BagGripY, body.BagDrop) = (grip.Y, drop);
        // local: x fore and aft, y up, z out from the body; the grip is the origin
        var f = frame * new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2f), Vector3.Zero);
        float yTop = -drop, yMid = -drop - h * 0.5f;

        // the handles: a bar along the closed fist's axis (rigid with the hand), a cord from each of its ends down to each face
        var axis = hand.Basis.X.Normalized();
        if (axis.Dot(f.Basis.X) < 0f) axis = -axis;
        var cord = bag.Kind switch { StreetBag.PaperBag => Shade(col, 0.55f), StreetBag.ClothBag => col, _ => Shade(col, 0.6f) };
        float thick = bag.Kind == StreetBag.PaperBag ? 0.006f : 0.009f;
        using (s.Resting(TrunkRest(r) with { Part = PartBagHandle }))
        {
            const float half = 0.044f;
            Rod(s, grip - axis * half, grip + axis * half, BagBar, BagBar, cord, 8);
            foreach (float side in stackalloc[] { -1f, 1f })
                foreach (float end in stackalloc[] { -1f, 1f })
                    Rod(s, grip + axis * (end * half), f * new Vector3(end * 0.062f, yTop - 0.012f, side * d * 0.38f), thick, thick, cord, 4);
        }

        using var rigid = s.Resting(TrunkRest(r) with { Part = PartBagCarried });
        switch (bag.Kind)
        {
            case StreetBag.Handbag:
                Soft(s, f, new Vector3(0f, yMid, 0f), new Vector3(w, h, d), col, 0.72f, 0.03f);
                Part(s, f, new Vector3(0f, yTop + 0.002f, 0f), new Vector3(w * 0.70f, 0.020f, d * 0.55f), accent);
                foreach (float side in stackalloc[] { -1f, 1f })
                {
                    Part(s, f, new Vector3(0f, yTop - h * 0.24f, side * (d * 0.5f + 0.002f)), new Vector3(w * 0.74f, h * 0.36f, 0.016f), accent);   // the flap
                    Part(s, f, new Vector3(0f, yTop - h * 0.42f, side * (d * 0.5f + 0.014f)), new Vector3(0.034f, 0.028f, 0.016f), new Color("d8b858"));   // the clasp
                }
                break;
            case StreetBag.PaperBag:
                Soft(s, f, new Vector3(0f, yMid, 0f), new Vector3(w, h, d), col, 1.02f, 0.006f);
                Part(s, f, new Vector3(0f, yTop + 0.002f, 0f), new Vector3(w * 0.88f, 0.020f, d * 0.74f), Shade(col, 0.5f));   // the open mouth
                if (bag.Extra == 1)
                {
                    // a baguette leaning out at the front
                    var a = f * new Vector3(0.03f, yTop - 0.12f, 0.01f);
                    var b = f * new Vector3(0.14f, yTop + 0.17f, 0.012f);
                    var crust = new Color("c8883c");
                    // end to end, so the scores never lie over the crust
                    float from = 0f;
                    foreach (float u in stackalloc[] { 0.62f, 0.78f, 0.94f })
                    {
                        Rod(s, a.Lerp(b, from), a.Lerp(b, u), 0.028f, 0.028f, crust);
                        from = u + 0.04f;
                        Rod(s, a.Lerp(b, u), a.Lerp(b, from), 0.030f, 0.030f, new Color("e8bc74"));
                    }
                    Rod(s, a.Lerp(b, from), b, 0.028f, 0.028f, crust);
                    Rod(s, b, b + (b - a).Normalized() * 0.035f, 0.028f, 0.008f, crust);
                }
                else if (bag.Extra == 2)
                {
                    // a leek: the white stalk, then its leaves fanning
                    var a = f * new Vector3(-0.02f, yTop - 0.10f, 0f);
                    var b = f * new Vector3(-0.09f, yTop + 0.09f, 0f);
                    Rod(s, a, b, 0.024f, 0.022f, new Color("e8ecd8"));
                    foreach (var tip in stackalloc Vector3[] { new(-0.17f, 0.17f, 0.02f), new(-0.11f, 0.21f, -0.02f), new(-0.19f, 0.10f, -0.015f) })
                        Rod(s, b, f * (tip + Vector3.Up * yTop), 0.022f, 0.006f, new Color("4a7a38"), 3);
                }
                break;
            default:   // the cotton tote, a block of colour on both faces
                Soft(s, f, new Vector3(0f, yMid, 0f), new Vector3(w, h, d), col, 0.9f, 0.02f);
                foreach (float side in stackalloc[] { -1f, 1f })
                    Part(s, f, new Vector3(0f, yMid - h * 0.04f, side * (d * 0.5f + 0.004f)), new Vector3(bag.Extra == 0 ? w * 0.9f : w * 0.48f, bag.Extra == 0 ? 0.05f : h * 0.34f, 0.016f), accent);
                break;
        }
    }

    // ---- shapes ------------------------------------------------------------------------------------------------------

    /// <summary>A few-sided rod from <paramref name="a"/> to <paramref name="b"/>: <see cref="MeshScratch.Tube(Vector3, Vector3, float, Color, int)"/> takes twelve sides in a lit style, too many for a bag.</summary>
    private static void Rod(MeshScratch s, Vector3 a, Vector3 b, float radiusA, float radiusB, Color colour, int sides = 5)
    {
        var axis = (b - a).Normalized();
        var u = axis.Cross(Mathf.Abs(axis.Y) > 0.95f ? Vector3.Right : Vector3.Up).Normalized();
        var v = axis.Cross(u);
        var rings = new[] { new Vector3[sides], new Vector3[sides] };
        for (int i = 0; i < sides; i++)
        {
            var off = u * Mathf.Cos(Mathf.Tau * i / sides) + v * Mathf.Sin(Mathf.Tau * i / sides);
            (rings[0][i], rings[1][i]) = (a + off * radiusA, b + off * radiusB);
        }
        var edges = new Color[sides];
        Array.Fill(edges, colour);
        s.Loft(rings, edges, colour);
    }

    private static void Part(MeshScratch s, in Transform3D f, Vector3 at, Vector3 size, Color colour) => s.Box(f * at, size, colour, f.Basis);

    /// <summary>
    /// A soft bag's body: eight-sided rings up its height with rounded edges, its upper part <paramref name="taper"/> as wide and
    /// deep as its bottom (64 triangles, round in the flat style too).
    /// </summary>
    private static void Soft(MeshScratch s, in Transform3D f, Vector3 at, Vector3 size, Color colour, float taper, float round)
    {
        float w = size.X * 0.5f, h = size.Y * 0.5f, d = size.Z * 0.5f;
        float c = Mathf.Min(round, Mathf.Min(w, Mathf.Min(h, d)) * 0.9f);
        ReadOnlySpan<Vector2> levels =   // height, how much narrower
        [
            new(-h, -c), new(-h + c, 0f), new(h - c, 0f), new(h, -c),
        ];
        var rings = new Vector3[levels.Length][];
        for (int i = 0; i < levels.Length; i++)
        {
            float k = Mathf.Lerp(1f, taper, (levels[i].X + h) / size.Y);
            float x = w * k + levels[i].Y * 0.6f, z = d * (0.5f + 0.5f * k) + levels[i].Y * 0.6f;
            var o = at + Vector3.Up * levels[i].X;
            rings[i] =
            [
                f * (o + new Vector3(x - c, 0f, z)), f * (o + new Vector3(x, 0f, z - c)), f * (o + new Vector3(x, 0f, -z + c)), f * (o + new Vector3(x - c, 0f, -z)),
                f * (o + new Vector3(-x + c, 0f, -z)), f * (o + new Vector3(-x, 0f, -z + c)), f * (o + new Vector3(-x, 0f, z - c)), f * (o + new Vector3(-x + c, 0f, z)),
            ];
        }
        Span<Color> edges = stackalloc Color[8];
        edges.Fill(colour);
        s.Loft(rings, edges.ToArray(), colour);
    }

    /// <summary>A top handle: a small flat arch.</summary>
    private static void Arch(MeshScratch s, in Transform3D f, Vector3 at, float half, float rise, Color colour)
    {
        var up = f.Basis.Y * rise;
        var a = f * (at + new Vector3(-half, 0f, 0f));
        var b = f * (at + new Vector3(half, 0f, 0f));
        Vector3[] path = [a, a + up, b + up, b];
        var z = f.Basis.Z;
        Strap(s, path, [z, z, z, z], 0.018f, colour);
    }

    /// <summary>
    /// A flat strap along <paramref name="path"/>, standing out along <paramref name="normals"/>. One loft, so it is weighed vertex
    /// by vertex on the trunk and bends with the shirt under it.
    /// </summary>
    private static void Strap(MeshScratch s, ReadOnlySpan<Vector3> path, ReadOnlySpan<Vector3> normals, float width, Color colour)
    {
        var rings = new Vector3[path.Length][];
        for (int i = 0; i < path.Length; i++)
        {
            var along = path[Math.Min(i + 1, path.Length - 1)] - path[Math.Max(i - 1, 0)];
            var side = along.Cross(normals[i]).Normalized() * (width * 0.5f);
            rings[i] = [path[i] - side, path[i] + side, path[i] + normals[i] * 0.008f];
        }
        s.Loft(rings, [colour, colour, colour], colour);
    }

    /// <summary>The point of the trunk <paramref name="x"/> m to the figure's left at spine <paramref name="sp"/> (past its half width: its side), and the way out there.</summary>
    private static void OnBody(in Torso t, float sp, float x, bool front, out Vector3 at, out Vector3 normal)
    {
        float a = Mathf.Acos(Mathf.Clamp(x / t.Width(sp), -0.96f, 0.96f));
        if (!front) a = -a;
        at = t.Surface(sp, a, StrapProud);
        normal = (at - t.Surface(sp, a)).Normalized();
    }

    /// <summary>The spine height at which the shoulder slopes in to <paramref name="x"/> from the middle: where a strap goes over.</summary>
    private static float RidgeAt(in Torso t, float x)
    {
        float sp = 4f;
        while (sp > 3.6f && t.Width(sp) < x + 0.012f) sp -= 0.05f;
        return sp;
    }
}

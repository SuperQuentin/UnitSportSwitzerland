using Godot;
using FaceGenome = UnitSport.Avatar.Face.FaceGenome;

namespace UnitSport.Avatar;

/// <summary>
/// The figure and its clothes (#251, #394; docs/notes/avatar/clothing.md). The body
/// (<c>HumanMeshBuilder.Body.cs</c>) is coloured where the clothes are, so a sleeve, trousers or
/// tights are the body's own surface in the garment's colour (<see cref="Dress"/>); what does not
/// follow the skin (collars, prints, skirts, buckles, hoods, headwear, glasses) is then laid over it
/// on the body's real surfaces, 4-10 mm proud (closer and it z-fights at distance). Everything
/// hangs off the rig's joints, so clothes follow every pose, the dances and the ragdoll without
/// knowing about them. A garment's finish rides in its colours' alpha (<see cref="Garments.Fx"/>),
/// so it costs nothing here: <c>shaders/body/avatar.gdshaderinc</c> does the rest.
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>A frame on a bone: Y along it, Z the figure's forward made square to it, X = Y × Z (the figure's left).</summary>
    private readonly record struct Frame(Vector3 Side, Vector3 Up, Vector3 Fwd)
    {
        public Basis Basis => new(Side, Up, Fwd);

        public static Frame Along(Vector3 axis)
        {
            var up = axis.LengthSquared() > 1e-8f ? axis.Normalized() : Vector3.Up;
            var fwd = Vector3.Back - up * up.Dot(Vector3.Back);
            fwd = fwd.LengthSquared() > 1e-6f ? fwd.Normalized() : Vector3.Forward.Cross(up).Normalized();
            return new Frame(up.Cross(fwd), up, fwd);
        }

        /// <summary>A frame whose forward is <paramref name="fwd"/> (a foot), up as near world up as it can be.</summary>
        public static Frame Facing(Vector3 fwd)
        {
            fwd = fwd.LengthSquared() > 1e-8f ? fwd.Normalized() : Vector3.Back;
            var up = Vector3.Up - fwd * fwd.Dot(Vector3.Up);
            up = up.LengthSquared() > 1e-6f ? up.Normalized() : Vector3.Forward;
            return new Frame(up.Cross(fwd), up, fwd);
        }
    }

    /// <summary>A garment's three colours with its finish on: the main one always, the trims only on a special.</summary>
    private readonly record struct Cols(Color A, Color B, Color C)
    {
        public static Cols Of(Garment g) => TintOf(g) is { } tint
            // a crowd's colour (#2253): the trim a shade of it (stripes, bands, strings), no finish (no camo, no glitter)
            ? new(Garments.Fx(tint, Finish.None), Garments.Fx(Shade(tint, 0.72f), Finish.None), Garments.Fx(g.C, Finish.None))
            : new(
                Garments.Fx(g.A, g.Finish),
                g.IsSpecial ? Garments.Fx(g.B, g.Finish) : g.B,
                g.IsSpecial ? Garments.Fx(g.C, g.Finish) : g.C);
    }

    /// <summary>
    /// The palette of the figure being built (#2253, street walkers): its garment tints (<see cref="HumanPalette.TopTint"/> and
    /// the others) recolour a garment's main colour, so a crowd wears the catalogue's shapes in its own colours. Set only around
    /// a skin's build (<see cref="Skin"/>); the player's own figure has no tints, so its clothes are the catalogue's.
    /// </summary>
    [ThreadStatic] private static HumanPalette? _tinting;

    private static Color? TintOf(Garment g) => _tinting is not { } p ? null : g.Slot switch
    {
        WearSlot.Top => p.TopTint,
        WearSlot.Bottom => p.BottomTint,
        WearSlot.Head => p.HatTint,
        WearSlot.Hands => p.GloveTint,
        _ => null,
    };

    /// <summary>A colour darker or lighter by <paramref name="k"/>, its finish (alpha) kept.</summary>
    private static Color Shade(Color c, float k) => new(Mathf.Clamp(c.R * k, 0, 1), Mathf.Clamp(c.G * k, 0, 1), Mathf.Clamp(c.B * k, 0, 1), c.A);

    private static readonly Color Leather = new("5a3a22");

    private static bool IsSkirt(Garment? g) => g?.Shape is GarmentShape.HighLowSkirt or GarmentShape.SlitMaxi
        or GarmentShape.RuffleMini or GarmentShape.PleatedSkirt or GarmentShape.LongPleated;

    private static bool IsTrousers(Garment? g) => g?.Shape is GarmentShape.Pants or GarmentShape.Cargo;

    /// <summary>A finish that cuts holes (fishnet, lace): drawn over the skin, never as it.</summary>
    private static bool Holed(Garment g) => g.Finish is Finish.Fishnet or Finish.Lace;

    /// <summary>
    /// The figure: its body in its appearance and clothes, then what lies over them. Every figure
    /// is drawn here, walker, rider, driver, passenger, swimmer and ragdoll alike.
    /// <paramref name="fullFace"/>: a full-face motorbike helmet round the head, its visor in front.
    /// </summary>
    private static void AppendRig(MeshScratch scratch, HumanPalette palette, Rig rig,
        bool includeLegs, bool helmet, Headwear hat = Headwear.None, bool body = true, bool head = true, bool fullFace = false)
    {
        if (_real == null && scratch.Weigher == null && RealTier(palette, RealFigures) != RealNone)
        {
            AppendRealStill(scratch, new FigureLook(palette, includeLegs, helmet, hat, body, head, fullFace, rig.PointDirR != Vector3.Zero, Grip: rig.Grip)
                // alone in its mesh (a portrait, a preview, a sleeper) as fine as anyone, with its levels; in another's (a bike, a bus) light
                { Smooth = true, Real = scratch.TriangleCount == 0 ? RealTier(palette, RealFigures) : RealLight }, rig, palette.Wind);
            return;
        }
        // the figure only: a vehicle drawn into the same scratch keeps its own look
        using var smoothing = scratch.Smoothing(SmoothFigures);
        var s = scratch;
        var o = palette.Outfit;
        var top = o[WearSlot.Top];
        // a one-piece takes the bottom slot: the inventory never lets both on, and a packed
        // outfit from elsewhere draws the dress
        var bottom = top is { CoversBottom: true } ? null : o[WearSlot.Bottom];
        var headwear = o[WearSlot.Head];
        // head clothes replace an occasion hat; a helmet replaces both
        if (helmet || fullFace || headwear != null) hat = Headwear.None;
        var cover = CoverOf(o, helmet, fullFace, hat, palette);

        var look = Dress(palette, o, top, bottom);
        var fit = _real is { } real ? AppendReal(s, look, rig, real, body, head, cover) : AppendBody(s, look, rig, includeLegs, body, head, cover);
        var r = rig;
        // a digitigrade suit's leg garments follow the fur leg's own curve (#2178)
        _legFur = LegFurOf(palette.Fursuit, fit.Side);
        // what lies over the body rests with the part it lies on (#724): the trunk unless said otherwise
        using var trunkRest = s.Resting(TrunkRest(r));

        if (body)
        {
            if (top != null) TopDetail(s, fit, top);
            // (an oversized sweatshirt hangs over the belt)
            if (bottom != null && top?.Shape != GarmentShape.Sweatshirt) BottomDetail(s, fit, bottom);
            foreach (float side in stackalloc[] { -1f, 1f })
            {
                bool left = side < 0;
                var (shoulder, elbow, wrist) = left ? (r.ShoulderL, r.ElbowL, r.WristL) : (r.ShoulderR, r.ElbowR, r.WristR);
                using (s.Resting(ArmRest(r, left)))
                    ArmDetail(s, fit.Shape, fit.Side * side, shoulder, elbow, wrist, side, top, o[WearSlot.Hands], HandGrip.Closes(r.Grip, left) ? r.Grip : GripId.None);
                if (includeLegs)
                {
                    var (hip, knee, ankle, toe) = left ? (r.HipL, r.KneeL, r.AnkleL, r.ToeL) : (r.HipR, r.KneeR, r.AnkleR, r.ToeR);
                    using var legRest = s.Resting(LegRest(hip, knee, ankle, fit.Side, left));
                    LegDetail(s, fit.Shape, fit.Side * side, hip, knee, ankle, toe, bottom, o[WearSlot.Legs], o[WearSlot.Feet]);
                }
            }
            _legFur = null;
            // a fursuit's tail (#2178), on the pelvis
            if (palette.Fursuit is { Tail: not FursuitTail.None } tailSuit && MakeTail(tailSuit, fit.Shape, fit.Torso) is { } tailRig)
                AppendTail(s, tailSuit, tailRig, fit.Torso, r);
            // with the legs or without (a cyclist's are their own mesh, driven by the cranks)
            using (s.Resting(TrunkRest(r) with { Part = PartSkirt }))
            {
                // a skinned one's shader keeps it over the floor, as the drape does (#1202)
                s.OverFloor = s.Weigher != null;
                AppendSkirt(s, fit, top, bottom, palette.Wind);
                s.OverFloor = false;
            }
        }
        _legFur = null;
        if (!head) return;

        var h = fit.Head;
        bool hair = look.HairStyle != HairStyle.None && cover != HairCover.Head;
        var f = new Frame(h.Side, h.UpAxis, h.Fwd);
        if (o[WearSlot.Neck] is { } neck)
            // (on a suit it hugs the big head's underside, so it rides the head)
            using (s.Resting(fit.Shape.Fur > 0 ? HeadRest(r) : TrunkRest(r) with { Part = PartCollar }))
                AppendNeckwear(s, fit, neck);
        using var headRest = s.Resting(HeadRest(r));
        if ((fullFace || helmet) && h.IsReal)
        {
            // the realistic figure comes with its helmet on (RealBody.Helmet)
        }
        else if (fullFace)
        {
            // a full-face helmet round the whole head, dark visor at the front
            var centre = h.Centre(0.108f);
            float hw = h.HalfWidth(false);
            // chin (−0.035) to crown (0.25) is the head's height; a shell a couple of centimetres round it
            s.Box(centre, new Vector3(2f * hw + 0.035f, (Head.Crown + 0.035f) * h.K + 0.035f, 0.185f * h.K + 0.04f), palette.Helmet, f.Basis);
            s.Box(h.Point(0.10f, Mathf.Pi / 2f, 0f) + f.Fwd * (0.02f + 0.012f), new Vector3(0.17f, 0.07f, 0.03f), new Color(0.08f, 0.09f, 0.12f), f.Basis);
        }
        else if (helmet)
        {
            // a cycling helmet: a shell from the hat seat over the crown, a short peak at the front
            var seat = h.Seat(hair);
            float k = h.HatScale(hair);
            var mid = seat + f.Up * 0.05f * k;
            s.Tube(seat - f.Up * 0.012f * k, mid, 0.118f * k, 0.113f * k, palette.Helmet, 8);
            s.Tube(mid, h.Top(hair) + f.Up * 0.02f * k, 0.113f * k, 0.055f * k, palette.Helmet, 8);
            s.Box(seat + (f.Fwd * 0.112f + f.Up * 0.004f) * k, new Vector3(0.12f, 0.012f, 0.03f) * k, palette.Helmet, f.Basis);
        }
        else if (palette.SkiHelmet is { } shell) AppendSkiHelmet(s, shell, look.Hair, look.HairStyle != palette.Appearance.Hair ? palette.Appearance.Hair : HairStyle.None, h);
        else if (palette.Cap is { } cloth) AppendCap(s, cloth, h, hair);
        else if (palette.SunHat is { } straw) AppendSunHat(s, straw, h, hair);
        else if (headwear != null)
            AppendHeadwear(s, headwear, h, hair);
        else if (hat != Headwear.None)
            AppendHat(s, hat, h.Seat(hair), h.Centre(0.11f), f.Side, f.Up, f.Fwd, h.HatScale(hair));

        if (cover == HairCover.Head) return;
        if (o[WearSlot.Face] is { } mask) AppendMask(s, mask, h);
        if (o[WearSlot.Eyes] is { } eyes) AppendGlasses(s, eyes, h, look.Suit != null ? look.Genome : null);
        if (palette.Goggles is { } glass) AppendGoggles(s, glass, h, palette.SkiHelmet != null);
        if (o[WearSlot.Ears] is { } ears) AppendPiercings(s, ears, h);
    }

    /// <summary>What sits on the head in these clothes, so the hair goes under it.</summary>
    private static HairCover CoverOf(Outfit o, bool helmet, bool fullFace, Headwear hat, HumanPalette p)
    {
        var headwear = o[WearSlot.Head];
        if (helmet || fullFace || headwear != null) hat = Headwear.None;
        return fullFace || hat is Headwear.PumpkinHead or Headwear.SpaceHelmet || hat is >= Headwear.LarveWaggis and <= Headwear.LarveUeli ? HairCover.Head
            : helmet || p.SkiHelmet != null || p.Cap != null || p.SunHat != null || hat is Headwear.WitchHat or Headwear.SantaHat or Headwear.PropellerCap or Headwear.CandleHat || headwear?.Shape is GarmentShape.Beanie or GarmentShape.HardHat or GarmentShape.FeltHat ? HairCover.Hat
            : HairCover.None;
    }

    /// <summary>
    /// The body's look in these clothes: the appearance, the default jersey, shorts and shoes, and
    /// over them each garment as the colours and lengths of the body's own surface.
    /// </summary>
    private static BodyLook Dress(HumanPalette p, Outfit o, Garment? top, Garment? bottom)
    {
        var a = p.Appearance;
        var look = new BodyLook(a.Build, p.Skin)
        {
            Face = a.Face, Eyes = a.EyeColour, HairStyle = p.SkiHelmet != null && a.Hair != HairStyle.None ? HairStyle.Short : a.Hair, Hair = a.HairTint,
            Top = p.Jersey, Bottom = p.Shorts, Shoes = p.Shoes, Genome = p.Genome,
        };
        if (p.Fursuit is { } suit)
        {
            // a fursuit (#2178) is worn over the figure: fur everywhere skin shows, nothing else of the default
            // clothes, no hair; the face band stays (the suit's eye shape and colour), clothes go on top below
            var fur = suit.Main.ToColor();
            look = look with
            {
                Skin = fur, Top = fur, Bottom = fur, Shoes = fur, Sole = suit.Pads.ToColor(), BootFrom = 2.5f,
                Face = FursuitColours.FaceOf(suit), Eyes = Appearance.EyeColours[suit.EyeColour % Appearance.EyeColours.Length], HairStyle = HairStyle.None,
                // the eye-size tune picks the genome's size step (neutral 1, the largest at the top)
                Genome = FaceGenome.Preset(FursuitColours.FaceOf(suit)) with { EyeSize = Mathf.Clamp(suit.EyeSize / 85, 0, 2), MouthHeight = 3 },
                Suit = suit, FurHands = o[WearSlot.Hands] == null, FurFeet = o[WearSlot.Feet] == null, HandSkin = p.Skin,
            };
        }
        if (o.IsEmpty) return look;

        if (top != null)
        {
            var c = Cols.Of(top);
            bool goth = top.Style == GarmentStyle.Gothic;
            look = top.Shape switch
            {
                GarmentShape.TShirt or GarmentShape.PrintTee or GarmentShape.Polo => look with { Top = c.A, SleeveTo = 0.5f },
                GarmentShape.Marcel => look with { Top = c.A, SleeveTo = 0f, TopTo = 3.45f },
                GarmentShape.Corset => look with { Top = c.A, SleeveTo = 0f, TopFrom = 1.65f, TopTo = 3.15f },
                GarmentShape.CropTop => look with { Top = c.A, TopFrom = 2.5f, SleeveTo = goth ? 0f : 0.38f },
                GarmentShape.Longsleeve => look with { Top = c.A, SleeveTo = 2f },
                GarmentShape.Hoodie => look with { Top = c.A, SleeveTo = 2f, TopFrom = 1.55f },
                // #2555: oversized: long to the hips and past, sleeves to the wrists (its looseness is laid over, TopDetail and ArmDetail)
                GarmentShape.Sweatshirt => look with { Top = c.A, SleeveTo = 2f, TopFrom = 1.20f, TopTo = 3.55f },
                GarmentShape.FieldJacket => look with { Top = c.A, SleeveTo = 2f, TopFrom = 1.55f },
                // the work T-shirt under the vest (#822): the vest is laid over it (TopDetail)
                GarmentShape.HiVisVest => look with { Top = c.C, SleeveTo = 0.5f },
                // the blouse under a short jacket: the jacket is laid over it (TopDetail)
                GarmentShape.CroppedJacket => look with { Top = c.B, SleeveTo = 2f },
                GarmentShape.Robe => look with { Top = c.A, SleeveTo = 1f, TopFrom = 1.5f },
                GarmentShape.Dress => look with { Top = c.A, SleeveTo = 0.38f, TopFrom = 1.5f },
                // #880: one piece from the neck to the wrists and the ankles
                // moon boots in its trim colour unless shoes are worn (the feet slot is dressed after)
                GarmentShape.SpaceSuit => look with { Top = c.A, SleeveTo = 2f, TopFrom = 1.5f, Shoes = c.B, Sole = Shade(c.B, 0.6f), BootFrom = 1.62f, Platform = 1.5f },
                _ => look with { Top = c.A },
            };
            if (top.CoversBottom) look = look with { Bottom = c.A, LegTo = top.Shape == GarmentShape.SpaceSuit ? 2f : 0.08f };
        }
        if (bottom != null)
        {
            var c = Cols.Of(bottom);
            look = look with
            {
                Bottom = c.A,
                LegTo = bottom.Shape == GarmentShape.Shorts ? 0.55f : IsTrousers(bottom) ? 2f : 0.08f,
            };
        }

        if (o[WearSlot.Legs] is { } legs && !IsTrousers(bottom) && top?.Shape != GarmentShape.SpaceSuit)
        {
            var c = Cols.Of(legs);
            look = look with
            {
                Legwear = c.A,
                LegwearOver = Holed(legs),
                LegwearFrom = legs.Shape switch
                {
                    GarmentShape.ThighHigh or GarmentShape.StripedThighHigh => 0.45f,
                    GarmentShape.KneeSock => 1.1f,
                    _ => 0.04f,
                },
            };
        }

        if (o[WearSlot.Feet] is { } feet)
        {
            var c = Cols.Of(feet);
            look = feet.Shape switch
            {
                GarmentShape.Sneakers => look with { Shoes = c.A, Sole = c.B, BootFrom = 1.92f, Platform = 1.2f },
                GarmentShape.PlatformBoots => look with { Shoes = c.A, Sole = Shade(c.A, 0.7f), BootFrom = 1.18f, Platform = 2.6f },
                GarmentShape.CombatBoots => look with { Shoes = c.A, Sole = c.B, BootFrom = 1.66f, Platform = 1.4f },
                GarmentShape.MaryJanes => look with
                {
                    Shoes = c.A, Sole = Shade(c.A, 0.8f), BootFrom = 1.97f,
                    // frilly white ankle socks, unless there are stockings on or trousers over them
                    Legwear = look.Legwear == null && !IsTrousers(bottom) ? c.B : look.Legwear,
                    LegwearFrom = look.Legwear == null && !IsTrousers(bottom) ? 1.84f : look.LegwearFrom,
                },
                _ => look with { Shoes = c.A, BootFrom = look.Suit != null ? 1.9f : look.BootFrom },
            };
        }

        if (o[WearSlot.Hands] is { } hands)
        {
            var c = Cols.Of(hands);
            look = hands.Shape switch
            {
                GarmentShape.Gloves => look with { Gloves = c.A, GloveFrom = 1.7f, Fingerless = false },
                GarmentShape.Fingerless => look with { Gloves = c.A, GloveFrom = 1.76f, Fingerless = true },
                GarmentShape.ArmWarmers or GarmentShape.StripedWarmers => look with { Gloves = c.A, GloveFrom = 1.05f, Fingerless = true },
                GarmentShape.Paws => look with { Gloves = c.A, GloveFrom = 1.8f, Fingerless = false, PawGarment = true },
                _ => look,
            };
        }
        return look;
    }

    /// <summary>A hand drawn apart from its figure (the VR hands, #648): its colours and its build's size.</summary>
    public readonly record struct HandLook(Color Palm, Color Fingers, Color Cuff, float Scale);

    /// <summary>The figure's hands in its clothes: skin or gloves, and the glove or sleeve just above the wrist.</summary>
    public static HandLook HandsOf(HumanPalette p)
    {
        var o = p.Outfit;
        var top = o[WearSlot.Top];
        var look = Dress(p, o, top, top is { CoversBottom: true } ? null : o[WearSlot.Bottom]);
        var palm = look.Gloves ?? look.Skin;
        var fingers = look.Gloves is { } gloves && !look.Fingerless ? gloves : look.Skin;
        // the forearm by the wrist (limb parameter ~1.85: elbow 1, wrist 2)
        var cuff = look.Gloves is { } g && look.GloveFrom < 1.85f ? g : look.SleeveTo > 1.85f ? look.Top : look.Skin;
        return new HandLook(palm, fingers, cuff, Physique.Of(look).Hand);
    }

    // ------------------------------------------------------------------------------------
    // trunk
    // ------------------------------------------------------------------------------------

    /// <summary>The trunk's frame at spine <paramref name="sp"/> as a basis (X its side, Y up it, Z out of its front).</summary>
    private static Basis TrunkBasis(in Fit fit, float sp)
    {
        var (side, up, fwd) = fit.Torso.Frame(sp);
        return new Basis(side, up, fwd);
    }

    /// <summary>The trunk's flat front at <paramref name="sp"/>: how wide what is laid on it may be.</summary>
    private static float FrontWidth(in Fit fit, float sp) => 2f * fit.Torso.Width(sp) * 0.62f;

    private const float Deg = Mathf.Pi / 180f;

    /// <summary>What a top has besides its colours: prints, collars, straps, a hood, a jacket over a blouse.</summary>
    private static void TopDetail(MeshScratch s, in Fit fit, Garment top)
    {
        var c = Cols.Of(top);
        var t = fit.Torso;
        // the realistic figure has its collar or its hood already (RealBody.Collar)
        bool drawn = fit.Shape.Form == null;
        switch (top.Shape)
        {
            case GarmentShape.PrintTee:
            {
                // the print on the chest: a block and a smaller one inside it (a band logo, a heart)
                float w = Mathf.Min(0.13f, FrontWidth(fit, 2.62f) * 0.95f);
                // the inner one's face 1 cm in front of the block's (#947: 6 mm z-fought)
                s.Box(t.Front(2.62f, 0.004f), new Vector3(w, 0.11f, 0.012f), c.B, TrunkBasis(fit, 2.62f));
                s.Box(t.Front(2.62f, 0.014f), new Vector3(w * 0.46f, 0.05f, 0.012f), c.C, TrunkBasis(fit, 2.62f));
                break;
            }

            case GarmentShape.Polo:
                // collar round the neck, the button placket, the small emblem on the chest
                if (drawn) t.Band(s, 3.8f, 4f, c.C, 0.008f);
                if (!drawn)
                {
                    // a real one is two layers of the shirt's own cloth and two small buttons: nothing on it stands out
                    s.Box(t.Front(3.38f, 0.001f), new Vector3(0.026f, 0.10f, 0.005f), Shade(c.A, 0.93f), TrunkBasis(fit, 3.38f));
                    foreach (float sp in stackalloc[] { 3.30f, 3.50f })
                        s.Box(t.Front(sp, 0.003f), new Vector3(0.008f, 0.008f, 0.004f), Shade(c.A, 0.7f), TrunkBasis(fit, sp));
                    break;
                }
                s.Box(t.Front(3.38f, 0.006f), new Vector3(0.028f, 0.10f, 0.012f), c.C, TrunkBasis(fit, 3.38f));
                foreach (float sp in stackalloc[] { 3.30f, 3.50f })
                    s.Box(t.Front(sp, 0.012f), new Vector3(0.012f, 0.012f, 0.008f), c.B, TrunkBasis(fit, sp));
                s.Box(t.Surface(2.88f, 68f * Deg, 0.006f), new Vector3(0.030f, 0.018f, 0.012f), c.B, TrunkBasis(fit, 2.88f));
                break;

            case GarmentShape.Marcel:
                // a strap over each shoulder from the scoop neck, front to back
                foreach (float sgn in stackalloc[] { -1f, 1f })
                {
                    float Mirror(float a) => sgn > 0 ? a : 180f - a;
                    var front = t.Surface(3.45f, Mirror(62f) * Deg, 0.004f);
                    var over = t.Surface(3.93f, Mirror(22f) * Deg, 0.008f);
                    var back = t.Surface(3.45f, Mirror(298f) * Deg, 0.004f);
                    s.Tube(front, over, 0.013f, c.A, 5);
                    s.Tube(over, back, 0.013f, c.A, 5);
                }
                break;

            case GarmentShape.Corset:
            {
                // strapless: buckled straps round the waist, a zip down the middle
                var strap = Shade(c.A, 1.6f);
                foreach (float sp in stackalloc[] { 2.12f, 2.38f, 2.64f, 2.90f })
                {
                    t.Band(s, sp - 0.035f, sp + 0.035f, strap, 0.005f);
                    s.Box(t.Surface(sp, 62f * Deg, 0.011f), new Vector3(0.026f, 0.024f, 0.010f), c.B, TrunkBasis(fit, sp));
                }
                s.Box(t.Front(2.55f, 0.008f), new Vector3(0.008f, 0.27f, 0.008f), c.B, TrunkBasis(fit, 2.55f));
                break;
            }

            case GarmentShape.CropTop when top.Style == GarmentStyle.Gothic:
                // two chains slung across the bare belly from the hem
                for (int row = 0; row < 2; row++)
                    for (int i = 0; i <= 8; i++)
                    {
                        float u = i / 8f * 2f - 1f;
                        float sag = (1f - u * u) * (0.045f + row * 0.03f) / 0.255f;
                        float sp = 2.48f - sag;
                        s.Box(t.Surface(sp, (90f - u * 55f) * Deg, 0.006f), new Vector3(0.013f, 0.013f, 0.013f), c.B, TrunkBasis(fit, sp));
                    }
                break;

            case GarmentShape.CropTop:
                AppendBow(s, t.Front(3.15f, 0.012f), FrameAt(fit, 3.15f), 0.55f, c.C, c.C);
                break;

            case GarmentShape.Longsleeve:
                // (round a real neck the last stripe would come out over the shoulders)
                if (drawn) t.Stripes(s, 1.75f, 3.8f, 8, c.B);
                else t.Stripes(s, 1.75f, 3.54f, 7, c.B);
                break;

            case GarmentShape.Hoodie:
            {
                // the hood lying behind the neck, the pocket, the drawstrings
                var (side, up, fwd) = t.Frame(3.9f);
                var basis = new Basis(side, up, fwd);
                if (drawn) s.Box(t.At(4f) - fwd * (fit.Shape.Neck + 0.05f) + up * 0.005f, new Vector3(0.20f, 0.12f, 0.09f), Shade(c.A, 0.9f), basis);
                s.Box(t.Front(2.22f, drawn ? 0.004f : 0.001f), new Vector3(Mathf.Min(0.18f, FrontWidth(fit, 2.22f) * 1.1f), 0.08f, drawn ? 0.014f : 0.006f), Shade(c.A, drawn ? 0.85f : 0.95f), TrunkBasis(fit, 2.22f));
                if (drawn) foreach (float x in stackalloc[] { -0.03f, 0.03f })
                    s.Box(t.Front(3.55f, 0.010f) + side * x - up * 0.045f, new Vector3(0.008f, 0.08f, 0.008f), c.B, basis);
                break;
            }

            case GarmentShape.Sweatshirt:
            {
                // #2555: slouchy and oversized: the body stands 4 cm off the trunk down past the waistband, a wide boat neck
                // (the body's own colour stops at 3.55: bare collarbones and shoulder tops) with a ribbed edge, a ribbed hem; then
                // the rose on the wearer's left chest, flat shapes laid on it
                var rib = Shade(c.A, 1.6f);
                float off = 0f;   // (the realistic one's cloth is that loose itself)
                if (fit.Shape.Form == null)
                {
                    t.Band(s, 1.20f, 3.50f, c.A, 0.032f);
                    t.Band(s, 1.20f, 1.36f, rib, 0.044f);
                    t.Band(s, 3.50f, 3.58f, rib, 0.038f);
                }
                else off = 0.044f;
                var f = FrameAt(fit, 2.95f);
                float k = Mathf.Min(1f, FrontWidth(fit, 2.95f) / 0.22f);
                Vector3 At(float x, float y, float lift) => t.Front(2.95f, lift - off) + f.Side * x * k + f.Up * y * k;
                void Disc(float x, float y, float r, float lift, Color col) =>
                    s.Tube(At(x, y, lift), At(x, y, lift + 0.006f), r * k, col, 12);
                const float X = -0.05f, Y = 0.03f;
                // stem and two leaves under the bloom
                s.Tube(At(X, Y - 0.06f, 0.050f), At(X, Y - 0.15f, 0.050f), 0.0065f * k, c.C, 5);
                s.Box(At(X - 0.036f, Y - 0.100f, 0.050f), new Vector3(0.062f * k, 0.026f * k, 0.008f), c.C, new Basis(f.Fwd, 0.50f) * f.Basis);
                s.Box(At(X + 0.036f, Y - 0.132f, 0.050f), new Vector3(0.062f * k, 0.026f * k, 0.008f), c.C, new Basis(f.Fwd, -0.50f) * f.Basis);
                // the bloom: overlapping discs, each 1 cm in front of the one under it, crimson and wine in a spiral
                // four outer petals (one colour, one level), then the spiral wound into the middle
                Disc(X - 0.034f, Y + 0.012f, 0.042f, 0.050f, c.B);
                Disc(X + 0.034f, Y + 0.016f, 0.042f, 0.050f, c.B);
                Disc(X - 0.020f, Y - 0.026f, 0.040f, 0.050f, c.B);
                Disc(X + 0.022f, Y - 0.024f, 0.040f, 0.050f, c.B);
                Disc(X, Y + 0.030f, 0.040f, 0.050f, c.B);
                Disc(X - 0.010f, Y + 0.006f, 0.046f, 0.060f, c.C);
                Disc(X + 0.008f, Y + 0.002f, 0.036f, 0.070f, c.B);
                Disc(X - 0.006f, Y - 0.004f, 0.022f, 0.080f, c.C);
                Disc(X + 0.003f, Y + 0.001f, 0.011f, 0.090f, c.B);
                break;
            }

            case GarmentShape.FieldJacket:
            {
                // the army's field jacket (#716): a stand collar, the zip down the front, a flapped pocket
                // on each breast, a band at the hem
                var (side, _, _) = t.Frame(3.15f);
                if (drawn) t.Band(s, 3.80f, 4f, c.B, 0.008f);
                t.Band(s, 1.55f, 1.66f, c.B, 0.006f);
                s.Box(t.Front(2.75f, 0.006f), new Vector3(0.012f, 0.42f, 0.008f), c.C, TrunkBasis(fit, 2.75f));
                foreach (float x in stackalloc[] { -0.068f, 0.068f })
                {
                    s.Box(t.Front(3.12f, 0.006f) + side * x, new Vector3(0.062f, 0.058f, drawn ? 0.012f : 0.008f), c.A, TrunkBasis(fit, 3.12f));
                    s.Box(t.Front(3.25f, 0.007f) + side * x, new Vector3(0.066f, 0.022f, 0.014f), c.B, TrunkBasis(fit, 3.25f));
                }
                break;
            }

            case GarmentShape.HiVisVest:
            {
                // #822: the vest over the work T-shirt, from the hem to the chest, two silver
                // reflective bands round it and one up over each shoulder
                t.Band(s, 1.60f, 3.55f, c.A, 0.010f);
                t.Band(s, 1.95f, 2.07f, c.B, 0.014f);
                t.Band(s, 2.40f, 2.52f, c.B, 0.014f);
                foreach (float sgn in stackalloc[] { -1f, 1f })
                {
                    float Mirror(float a) => sgn > 0 ? a : 180f - a;
                    var front = t.Surface(3.50f, Mirror(64f) * Deg, 0.012f);
                    var over = t.Surface(3.93f, Mirror(24f) * Deg, 0.014f);
                    var back = t.Surface(3.50f, Mirror(296f) * Deg, 0.012f);
                    s.Tube(front, over, 0.026f, c.A, 5);
                    s.Tube(over, back, 0.026f, c.A, 5);
                    s.Tube(front + (over - front) * 0.1f, over, 0.012f, c.B, 4);
                }
                break;
            }

            case GarmentShape.CroppedJacket:
            {
                // a short blue jacket over the white blouse; jabot and brooch at the throat, a strap across
                t.Band(s, 2.42f, 4f, c.A, 0.006f);
                s.Box(t.Front(3.62f, 0.016f), new Vector3(0.055f, 0.075f, 0.022f), c.B, TrunkBasis(fit, 3.62f));
                s.Box(t.Front(3.72f, 0.030f), new Vector3(0.024f, 0.024f, 0.012f), c.C, TrunkBasis(fit, 3.72f));
                s.Tube(t.Surface(2.98f, 120f * Deg, 0.022f), t.Surface(2.45f, 48f * Deg, 0.022f), 0.008f, Leather, 4);
                s.Tube(t.Front(2.7f, 0.022f), t.Front(2.7f, 0.032f), 0.020f, new Color("e0b848"), 8);
                break;
            }

            case GarmentShape.Robe:
            {
                // a high collar standing behind the neck, a belt at the waist
                var (side, up, fwd) = t.Frame(3.95f);
                s.Box(t.At(4f) - fwd * (fit.Shape.Neck + 0.03f) + up * 0.045f, new Vector3(0.21f, 0.10f, 0.02f), c.B, new Basis(side, up, fwd));
                t.Band(s, 1.92f, 2.06f, c.C, 0.008f);
                break;
            }

            case GarmentShape.Dress:
                // a white collar, a bow at the chest
                if (drawn) t.Band(s, 3.8f, 4f, c.B, 0.008f);
                AppendBow(s, t.Front(3.25f, 0.012f), FrameAt(fit, 3.25f), 0.7f, c.C, c.C);
                break;

            case GarmentShape.SpaceSuit:
            {
                // #880: a ringed collar, a belt with a glowing buckle, a round glowing badge on the chest
                var glow = Garments.Fx(top.C, Finish.Neon);
                // #947: the collar and belt stand 1.8 / 1.2 cm proud, the badge's glow 1 cm in front of its disc:
                // closer, the bands' flat facets come within the 8 mm of the suit's that z-fight (general/zfight)
                if (drawn) t.Band(s, 3.78f, 4f, c.B, 0.018f);
                t.Band(s, 1.90f, 2.06f, c.B, 0.012f);
                var basis = TrunkBasis(fit, 1.98f);
                s.Box(t.Front(1.98f, 0.018f), new Vector3(0.040f, 0.030f, 0.010f), glow, basis);
                var at = t.Front(3.10f, 0.010f);
                var (_, _, fwd) = t.Frame(3.10f);
                s.Ring(at, fwd, 0f, 0.030f, 0.008f, c.B, 12);
                s.Ring(at + fwd * 0.010f, fwd, 0f, 0.020f, 0.008f, glow, 12);
                break;
            }
        }
    }

    private static Frame FrameAt(in Fit fit, float sp)
    {
        var (side, up, fwd) = fit.Torso.Frame(sp);
        return new Frame(side, up, fwd);
    }

    /// <summary>What sits on the hips with a bottom on: drawstrings, a belt, rings, pockets are on the legs.</summary>
    private static void BottomDetail(MeshScratch s, in Fit fit, Garment b)
    {
        var c = Cols.Of(b);
        var t = fit.Torso;
        switch (b.Shape)
        {
            case GarmentShape.Shorts:
            {
                var (side, _, _) = t.Frame(1.65f);
                foreach (float x in stackalloc[] { -0.02f, 0.02f })
                    s.Box(t.Front(1.65f, 0.008f) + side * x, new Vector3(0.008f, 0.07f, 0.008f), c.B, TrunkBasis(fit, 1.65f));
                break;
            }
            case GarmentShape.Pants:
            case GarmentShape.Cargo:
                // a belt with its buckle, 1.2 cm proud (#947: at 7 mm the belt's facets z-fought the trousers')
                t.Band(s, 1.86f, 1.98f, Shade(c.A, 0.55f), 0.012f);
                s.Box(t.Front(1.92f, 0.018f), new Vector3(0.035f, 0.026f, 0.010f), c.B, TrunkBasis(fit, 1.92f));
                break;
            case GarmentShape.SlitMaxi:
            case GarmentShape.HighLowSkirt:
            {
                // a belt slung low, rings at the hips
                t.Band(s, 1.82f, 1.94f, Shade(c.C, 1.4f), 0.022f);
                s.Box(t.Front(1.88f, 0.030f), new Vector3(0.034f, 0.028f, 0.010f), c.B, TrunkBasis(fit, 1.88f));
                var (side, _, _) = t.Frame(1.5f);
                foreach (float a in stackalloc[] { 0f, Mathf.Pi })
                    s.Ring(t.Surface(1.5f, a, 0.030f), side, 0.010f, 0.017f, 0.006f, c.B, 8);
                break;
            }
        }
    }

    // ------------------------------------------------------------------------------------
    // limbs
    // ------------------------------------------------------------------------------------

    /// <summary>What an arm has besides its colours: puffed or bell sleeves, a jacket's sleeve, cuffs, stripes, paw pads.</summary>
    private static void ArmDetail(MeshScratch s, Physique p, Vector3 outward, Vector3 shoulder, Vector3 elbow, Vector3 wrist,
        float side, Garment? top, Garment? hands, GripId grip = GripId.None)
    {
        var down = (elbow - shoulder).Normalized();
        if (top != null)
        {
            var c = Cols.Of(top);
            switch (top.Shape)
            {
                case GarmentShape.CropTop when top.Style != GarmentStyle.Gothic:
                case GarmentShape.Dress:
                    // a short puffed sleeve with a band round its hem
                    s.Tube(shoulder - down * 0.03f - outward * 0.005f, shoulder.Lerp(elbow, 0.42f), p.Deltoid + 0.014f, p.UpperArm + 0.016f, c.A, 8);
                    LimbBand(s, shoulder, elbow, wrist, 0.38f, 0.46f, p, arm: true, 0.020f, c.B, 8);
                    break;
                case GarmentShape.Longsleeve:
                    for (int i = 1; i < 6; i += 2) LimbBand(s, shoulder, elbow, wrist, i / 3f, (i + 1) / 3f, p, arm: true, 0.004f, c.B);
                    break;
                case GarmentShape.Hoodie:
                    LimbBand(s, shoulder, elbow, wrist, 1.86f, 2f, p, arm: true, 0.006f, c.B);
                    break;
                case GarmentShape.Sweatshirt when p.Form != null:
                    break;   // the realistic one's sleeve is wide itself, gathered at the wrist
                case GarmentShape.Sweatshirt:
                    // #2555: wide sleeves (4 cm off the arm at the shoulder, 3 below the elbow) narrowing to a ribbed cuff at the
                    // wrist, in one colour: no seams, no bands
                    LimbBand(s, shoulder, elbow, wrist, 0f, 0.9f, p, arm: true, 0.038f, c.A);
                    LimbBand(s, shoulder, elbow, wrist, 0.9f, 1.4f, p, arm: true, 0.033f, c.A);
                    LimbBand(s, shoulder, elbow, wrist, 1.4f, 1.78f, p, arm: true, 0.026f, c.A);
                    LimbBand(s, shoulder, elbow, wrist, 1.78f, 2f, p, arm: true, 0.014f, Shade(c.A, 1.6f));
                    break;
                case GarmentShape.FieldJacket:
                    // the cuff
                    LimbBand(s, shoulder, elbow, wrist, 1.84f, 2f, p, arm: true, 0.006f, c.B);
                    break;
                case GarmentShape.SpaceSuit:
                    // the cuff, 1.6 cm proud and short of the wrist (#947: at 6 mm its facets z-fight the sleeve's,
                    // and its end lay in the sleeve's)
                    LimbBand(s, shoulder, elbow, wrist, 1.74f, 1.90f, p, arm: true, 0.016f, c.B);
                    break;
                case GarmentShape.CroppedJacket:
                    // puffed at the shoulder, the jacket's sleeve over the blouse's, a white cuff
                    s.Tube(shoulder - down * 0.03f - outward * 0.005f, shoulder + down * 0.12f, p.Deltoid + 0.016f, p.UpperArm + 0.012f, c.A, 8);
                    LimbBand(s, shoulder, elbow, wrist, 0.3f, 1.85f, p, arm: true, 0.007f, c.A);
                    LimbBand(s, shoulder, elbow, wrist, 1.85f, 2f, p, arm: true, 0.010f, c.B);
                    break;
                case GarmentShape.Robe:
                {
                    // a bell sleeve flaring past the wrist, its lining showing
                    var past = wrist + (wrist - elbow).Normalized() * 0.03f;
                    s.Skirt(elbow, past, p.Elbow + 0.012f, p.Elbow + 0.055f, c.A, 8);
                    s.Skirt(elbow.Lerp(past, 0.92f), past, p.Elbow + 0.046f, p.Elbow + 0.052f, c.B, 8);
                    break;
                }
            }
        }
        if (hands == null) return;
        var h = Cols.Of(hands);
        switch (hands.Shape)
        {
            case GarmentShape.StripedWarmers:
                for (int i = 1; i < 5; i += 2) LimbBand(s, shoulder, elbow, wrist, 1.05f + i * 0.19f, 1.05f + (i + 1) * 0.19f, p, arm: true, 0.006f, h.B);
                break;
            case GarmentShape.Fingerless:
                LimbBand(s, shoulder, elbow, wrist, 1.70f, 1.78f, p, arm: true, 0.008f, h.B);
                break;
            case GarmentShape.Paws when grip != GripId.None:
                // closed on a handle (#2546): the paw is a fist round it, as a suit's is, not a box that swallows the handle
                HandPartLog?.Add((side < 0f ? "hand-L" : "hand-R", s.BodyTriangleCount, s.BodyTriangleCount));   // (its parts are this hand's, over the fist under it)
                PawFist(s, elbow, wrist, side, h.A, HandGrip.Of(grip));
                break;
            case GarmentShape.Paws:
            {
                // a fat paw over the hand, pads on the palm
                var f = HandFrameOf(elbow, wrist, side, p.Hand);
                var basis = new Basis(f.Thumb, f.Along, f.Thumb.Cross(f.Along));
                s.Box(f.Palm + f.Along * 0.02f * f.Scale, new Vector3(0.086f, 0.11f, 0.05f) * f.Scale, h.A, basis);
                ReadOnlySpan<Vector2> pads = [new(-0.022f, 0.030f), new(0f, 0.036f), new(0.022f, 0.030f), new(0f, 0.004f)];
                foreach (var pad in pads)
                    s.Box(f.Palm + (f.Thumb * pad.X + f.Along * (pad.Y + 0.02f) + f.Inward * 0.027f) * f.Scale,
                        new Vector3(0.016f, 0.016f, 0.008f) * f.Scale, h.B, basis);
                break;
            }
        }
    }

    /// <summary>What a leg has besides its colours: a cargo pocket, the tops of stockings and socks, boots' buckles and collars.</summary>
    private static void LegDetail(MeshScratch s, Physique p, Vector3 outward, Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 toe,
        Garment? bottom, Garment? legs, Garment? feet)
    {
        if (bottom?.Shape == GarmentShape.Cargo)
        {
            // a pocket on the outside of each thigh
            var fl = Frame.Along(knee - hip);
            var o = (outward - fl.Up * outward.Dot(fl.Up)).Normalized();
            var at = hip.Lerp(knee, 0.5f);
            float rad = LegRadius(p, 0.5f);
            if (_legFur is { } fur)
            {
                // on a digitigrade thigh: its fatter, forward-shifted station
                Span<Vector3> keys = stackalloc Vector3[DigiKeyCount];
                DigiKeys(keys, p, fur.Pad, Mathf.Max(hip.DistanceTo(knee), 0.05f));
                Span<Vector3> smooth = stackalloc Vector3[(DigiKeyCount - 1) * 3 + 1];
                var st = DigiAt(smooth[..Smoothed(keys, smooth, 3)], 0.5f);
                var side = (fur.Side - fl.Up * fur.Side.Dot(fl.Up)).Normalized();
                at += fl.Up.Cross(side) * st.Z;
                rad = st.Y + 0.006f;
            }
            s.Box(at + o * (rad + 0.006f), new Vector3(0.012f, 0.10f, 0.08f), Cols.Of(bottom).B,
                new Basis(fl.Up.Cross(o), fl.Up, o).Orthonormalized());
        }
        if (legs != null && !IsTrousers(bottom))
        {
            var c = Cols.Of(legs);
            switch (legs.Shape)
            {
                case GarmentShape.ThighHigh:
                    LimbBand(s, hip, knee, ankle, 0.43f, 0.52f, p, arm: false, 0.004f, c.C);
                    break;
                case GarmentShape.StripedThighHigh:
                    for (int i = 1; i < 9; i += 2) LimbBand(s, hip, knee, ankle, 0.45f + i * 0.17f, 0.45f + (i + 1) * 0.17f, p, arm: false, 0.003f, c.B);
                    break;
                case GarmentShape.KneeSock:
                    LimbBand(s, hip, knee, ankle, 1.08f, 1.2f, p, arm: false, 0.005f, c.B);
                    break;
            }
        }
        // (a realistic shoe has its own collar, cuff and strap; only the platform boot's buckles are laid on it)
        if (feet == null || p.Form != null && feet.Shape != GarmentShape.PlatformBoots) return;
        var b = Cols.Of(feet);
        switch (feet.Shape)
        {
            case GarmentShape.Sneakers:
                // the collar, 1 cm over the shoe (which stands 1.2 cm proud of the leg; #947: 4 mm z-fought)
                LimbBand(s, hip, knee, ankle, 1.9f, 1.99f, p, arm: false, 0.022f, b.B);
                break;
            case GarmentShape.PlatformBoots:
                // knee-high, buckled three times up the shaft
                foreach (float u in stackalloc[] { 0.22f, 0.48f, 0.74f })
                {
                    float t = 2f - 0.82f * u;
                    LimbBand(s, hip, knee, ankle, t - 0.02f, t + 0.02f, p, arm: false, 0.018f, b.B);
                }
                break;
            case GarmentShape.CombatBoots:
                LimbBand(s, hip, knee, ankle, 1.66f, 1.70f, p, arm: false, 0.018f, b.B);
                break;
            case GarmentShape.MaryJanes:
            {
                // the strap over the instep
                var dir = toe - ankle;
                if (dir.LengthSquared() < 1e-6f) break;
                var at = ankle.Lerp(toe, 0.30f);
                var along = dir.Normalized() * 0.008f;
                // on the foot: a skinned figure's (#1202) bends with it at the ankle
                using (s.Resting(FootRest(ankle, toe, outward, hip.X < 0)))
                    s.Tube(at - along, at + along, 0.054f, b.A, 6);
                break;
            }
        }
    }

    /// <summary>
    /// One leg in the clothes of <paramref name="p"/>, from free joints: a cyclist's, driven by the
    /// cranks. The bare leg with the cycling shorts and shoes when nothing is worn.
    /// </summary>
    public static void AppendLeg(MeshScratch s, HumanPalette p, Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 toe)
    {
        using var smoothing = s.Smoothing(SmoothFigures);
        var o = p.Outfit;
        var top = o[WearSlot.Top];
        var bottom = top is { CoversBottom: true } ? null : o[WearSlot.Bottom];
        var look = Patterned(Dress(p, o, top, bottom));
        var shape = Physique.Of(look);
        var outward = hip.X < 0 ? Vector3.Left : Vector3.Right;
        DrawLeg(s, look, shape, hip, knee, ankle, toe, Vector3.Right, hip.X < 0);
        _legFur = LegFurOf(p.Fursuit, Vector3.Right);
        using var legRest = s.Resting(LegRest(hip, knee, ankle, Vector3.Right, hip.X < 0));
        LegDetail(s, shape, outward, hip, knee, ankle, toe, bottom, o[WearSlot.Legs], o[WearSlot.Feet]);
        _legFur = null;
    }

    // a skirt's rings (#671): fractions of the way from the waistband to the hem, close at the top
    // where it fits the hips, the last band a trim's
    private static readonly float[] DrapeAt = { 0f, 0.07f, 0.15f, 0.24f, 0.35f, 0.47f, 0.59f, 0.71f, 0.83f, 0.94f, 1f };
    private const int DrapeSides = 24;
    [ThreadStatic] private static Vector3[][]? _drape, _tier;

    private static Vector3[][] DrapeRings(ref Vector3[][]? rings)
    {
        if (rings != null) return rings;
        rings = new Vector3[DrapeAt.Length][];
        for (int i = 0; i < rings.Length; i++) rings[i] = new Vector3[DrapeSides];
        return rings;
    }

    private static Vector3 RingCentre(Vector3[] ring)
    {
        var c = Vector3.Zero;
        foreach (var p in ring) c += p;
        return c / ring.Length;
    }

    /// <summary>
    /// The rings of a skirt hung from the waistband (spine <paramref name="band"/>) to a hem round
    /// <paramref name="hem"/> of radius <paramref name="hemRadius"/> (#671). The top ring is the trunk's
    /// own section there, a few mm proud, so the waist fits whatever the build. Each ring below flares
    /// toward the hem, but is pushed out round whatever of the hips and legs crosses it (a knee
    /// thrown forward in a run), and never comes in again on the way down, so the cloth hangs over
    /// the knee instead of the knee going through it. No point drops below <paramref name="floor"/>.
    /// </summary>
    /// <remarks>
    /// <paramref name="flutter"/>, when given (a skinned figure's, #1202): each hem point's offset it
    /// ripples along and its index, for <see cref="MeshScratch.Drape"/>; the shader ripples it then.
    /// </remarks>
    private static void HangSkirt(Vector3[][] rings, in Fit fit, float band, Vector3 hem, float hemRadius,
        float ripple, float phase, float floor, Span<Vector4> flutter = default)
    {
        var t = fit.Torso;
        var r = fit.Rig;
        var top = rings[0];
        for (int k = 0; k < DrapeSides; k++) top[k] = t.Surface(band, Mathf.Tau * k / DrapeSides, 0.006f);
        var c0 = RingCentre(top);
        var axis = hem - c0;
        float length = Mathf.Max(axis.Length(), 0.05f);
        axis /= length;
        var frame = t.Frame(band);
        var side = (frame.Side - axis * frame.Side.Dot(axis)).Normalized();
        var fwd = axis.Cross(side);
        if (fwd.Dot(frame.Fwd) < 0f) fwd = -fwd;

        // what the skirt must clear: the trunk below the band, then each leg, as points with a radius
        Span<Vector4> body = stackalloc Vector4[128];
        int n = 0;
        for (float sp = 0f; sp < band - 0.05f; sp += 0.25f)
            for (int k = 0; k < 10; k++)
            {
                var q = t.Surface(sp, Mathf.Tau * k / 10f, TrunkClear(fit.Shape));
                body[n++] = new Vector4(q.X, q.Y, q.Z, 0f);
            }
        for (int leg = 0; leg < 2; leg++)
        {
            var (hip, knee, ankle) = leg == 0 ? (r.HipL, r.KneeL, r.AnkleL) : (r.HipR, r.KneeR, r.AnkleR);
            for (int j = 0; j <= 14 && n < body.Length; j++)
            {
                float lt = j / 7f;
                var q = Along(hip, knee, ankle, lt);
                body[n++] = new Vector4(q.X, q.Y, q.Z, LegClear(fit.Shape, lt));
            }
        }
        body = body[..n];

        Span<float> radius = stackalloc float[DrapeSides];
        float topRadius = 0f;
        for (int k = 0; k < DrapeSides; k++)
        {
            var off = top[k] - c0;
            radius[k] = (off - axis * off.Dot(axis)).Length();
            topRadius += radius[k] / DrapeSides;
        }
        Span<float> start = stackalloc float[DrapeSides];
        radius.CopyTo(start);
        for (int i = 1; i < rings.Length; i++)
        {
            float f = DrapeAt[i];
            var c = c0 + axis * length * f;
            float flare = Mathf.Max(hemRadius - topRadius, 0f) * Mathf.Pow(f, 1.5f);
            float reach = (DrapeAt[i] - DrapeAt[i - 1]) * length * 0.6f + 0.02f;
            for (int k = 0; k < DrapeSides; k++)
            {
                float a = Mathf.Tau * k / DrapeSides;
                var d = side * Mathf.Cos(a) + fwd * Mathf.Sin(a);
                // the waist's own shape, flared in proportion toward the hem
                float need = Mathf.Max(radius[k], start[k] * (1f + flare / topRadius));
                foreach (var b in body)
                {
                    var q = new Vector3(b.X, b.Y, b.Z) - c;
                    float round = Clearance(fit.Shape, b.W, Mathf.Abs(q.Dot(axis)) - reach);
                    if (round >= 0f) need = Mathf.Max(need, q.Dot(d) + round);
                }
                radius[k] = need;   // never in again below
                var p = c + d * need;
                if (i == rings.Length - 1 && flutter.Length == DrapeSides) flutter[k] = new Vector4(d.X * need, d.Y * need, d.Z * need, k + 1);
                if (i == rings.Length - 1 && ripple > 0f)
                {
                    float wave = Mathf.Sin(phase + k * 2.4f) * 0.7f + Mathf.Sin(phase * 1.7f + k * 1.1f) * 0.3f;
                    p += d * need * ripple * wave + axis * (need * ripple * 0.6f * Mathf.Cos(phase * 1.3f + k * 1.9f));
                }
                p.Y = Mathf.Max(p.Y, floor);
                rings[i][k] = p;
            }
        }
    }

    /// <summary>
    /// A skirt, or the lower half of a robe or dress, draped from the waist (<see cref="HangSkirt"/>),
    /// its hem following the knees or the ankles so it swings with the stride, blown back by
    /// <paramref name="wind"/> (<see cref="HumanPalette.Wind"/>) and fluttering faster the harder it blows.
    /// </summary>
    private static void AppendSkirt(MeshScratch s, in Fit fit, Garment? top, Garment? bottom, Vector3 wind)
    {
        var r = fit.Rig;
        var figure = fit;   // the local functions cannot read an in parameter
        var knees = (r.KneeL + r.KneeR) * 0.5f;
        var ankles = (r.AnkleL + r.AnkleR) * 0.5f;
        // hips wider than the old figure's (a curvy build) widen every hem with them
        float extra = Mathf.Max(0f, fit.Torso.Width(1f) - 0.135f);

        // full streaming by ~50 km/h; a walk barely stirs it
        float speed = wind.Length();
        float gust = Mathf.Clamp(speed / 14f, 0f, 1f);
        var downwind = speed > 0.05f ? wind / speed : Vector3.Zero;
        float ripple = speed > 0.05f ? 0.03f + 0.13f * gust : 0f;
        float phase = Time.GetTicksMsec() / 1000f * (5f + 1.1f * Mathf.Min(speed, 30f));
        var waist = r.Waist;
        // the hem never comes within 9 cm of the ground under the lower foot, however the wind tilts it
        // or the ripple drops it (#671)
        float floor = Mathf.Min(r.AnkleL.Y, r.AnkleR.Y) - AnkleHeight + 0.09f;
        const float band = 2f;
        var rings = DrapeRings(ref _drape);
        int count = DrapeAt.Length;
        Span<Color> bands = stackalloc Color[count - 1];
        // a skinned figure's hem flutters in its shader (#1202), so it is told how
        Span<Vector4> hemFlutter = s.Weigher != null ? stackalloc Vector4[DrapeSides] : default;

        if (top is { Draped: true })
        {
            var c = Cols.Of(top);
            if (top.Shape == GarmentShape.Robe)
            {
                HangSkirt(rings, fit, band, Blown(ankles + Vector3.Up * 0.06f), 0.30f + extra, ripple, phase, floor, hemFlutter);
                bands.Fill(c.A);
                bands[^1] = c.B;   // the trim
                s.Drape(rings, 0, count, bands, hem: hemFlutter);
            }
            else
            {
                // the dress, the petticoat frothing out under it
                var hem = r.Hip.Lerp(knees, 0.85f);
                Hang(hem, 0.29f + extra, c.A, bands);
                using (s.Resting(TrunkRest(r) with { Part = PartTier }))
                    Tier(s, fit, rings, 0.78f, Blown(hem - Vector3.Up * 0.035f), 0.32f + extra, c.B, ripple, phase, floor);
            }
            return;
        }
        if (!IsSkirt(bottom)) return;

        var b = Cols.Of(bottom!);
        switch (bottom!.Shape)
        {
            case GarmentShape.PleatedSkirt:
                Hang(r.Hip.Lerp(knees, 0.55f), 0.25f + extra, b.A, bands);
                break;
            case GarmentShape.RuffleMini:
            {
                var hem = r.Hip.Lerp(knees, 0.40f);
                Hang(hem, 0.22f + extra, b.A, bands);
                // a second tier of ruffle under the first
                using (s.Resting(TrunkRest(r) with { Part = PartTier }))
                    Tier(s, fit, rings, 0.55f, Blown(hem - Vector3.Up * 0.045f), 0.255f + extra, b.B, ripple, phase, floor);
                break;
            }
            case GarmentShape.HighLowSkirt:
                // the axis leans back, so the hem rides high in front and trails low behind
                Hang(r.Hip.Lerp(knees, 0.85f) + new Vector3(0, -0.04f, -0.14f), 0.27f + extra, b.A, bands);
                break;
            case GarmentShape.SlitMaxi:
                // to the ankles, with a slit up the front of the right leg (−X)
                HangSkirt(rings, fit, band, Blown(ankles + Vector3.Up * 0.07f), 0.29f + extra, ripple, phase, floor, hemFlutter);
                bands.Fill(b.A);
                s.Drape(rings, 0, count, bands, new Vector3(-0.55f, 0, 1f), 0.42f, hemFlutter);
                break;
            case GarmentShape.LongPleated:
            {
                // to mid-calf, brown straps running down it front and back, following the drape
                Hang(r.Hip.Lerp(ankles, 0.80f), 0.29f + extra, b.A, bands);
                foreach (int k in stackalloc[] { 5, 7, 17, 19 })
                    for (int i = 0; i + 1 < count; i++)
                    {
                        Vector3 p0 = rings[i][k], p1 = rings[i + 1][k];
                        s.Tube(p0 + (p0 - RingCentre(rings[i])).Normalized() * 0.006f,
                            p1 + (p1 - RingCentre(rings[i + 1])).Normalized() * 0.006f, 0.007f, b.B, 4);
                    }
                break;
            }
        }

        // the hem carried downwind, never further than the skirt is long, nor up past the waist
        Vector3 Blown(Vector3 hem)
        {
            if (gust <= 0f) return hem;
            float length = (hem - waist).Length();
            var shifted = hem + downwind * length * 0.65f * gust;
            return waist + (shifted - waist).Normalized() * length;
        }

        // the skirt in one colour
        void Hang(Vector3 hem, float rh, Color colour, Span<Color> bands)
        {
            Span<Vector4> flutter = s.Weigher != null ? stackalloc Vector4[DrapeSides] : default;
            HangSkirt(rings, figure, band, Blown(hem), rh, ripple, phase, floor, flutter);
            bands.Fill(colour);
            s.Drape(rings, 0, bands.Length + 1, bands, hem: flutter);
        }
    }

    /// <summary>
    /// A tier under the skirt in <paramref name="over"/>: from just inside it at fraction
    /// <paramref name="from"/> out to its own longer, wider hem (#671).
    /// </summary>
    private static void Tier(MeshScratch s, in Fit fit, Vector3[][] over, float from, Vector3 hem, float rh, Color colour,
        float ripple, float phase, float floor)
    {
        var tier = DrapeRings(ref _tier);
        Span<Vector4> flutter = s.Weigher != null ? stackalloc Vector4[DrapeSides] : default;
        HangSkirt(tier, fit, 2f, hem, rh, ripple, phase, floor, flutter);
        int count = DrapeAt.Length;
        int i0 = 1;
        while (i0 < count - 2 && DrapeAt[i0] < from) i0++;
        for (int i = i0; i < count; i++)
        {
            float w = (DrapeAt[i] - DrapeAt[i0]) / (1f - DrapeAt[i0]);
            var centre = RingCentre(over[i]);
            for (int k = 0; k < DrapeSides; k++)
                tier[i][k] = centre.Lerp(over[i][k], 0.97f).Lerp(tier[i][k], w);
        }
        Span<Color> one = [colour];
        s.Drape(tier, i0, count - i0, one, hem: flutter);
    }

    /// <summary>Whether the outfit has something that blows in the wind: a skirt, a robe, a dress.</summary>
    public static bool Flutters(Outfit o) =>
        o[WearSlot.Top] is { Draped: true } || IsSkirt(o[WearSlot.Bottom]);

    // ------------------------------------------------------------------------------------
    // head and neck
    // ------------------------------------------------------------------------------------

    private static void AppendNeckwear(MeshScratch s, in Fit fit, Garment g)
    {
        var c = Cols.Of(g);
        var r = fit.Rig;
        var axis = fit.Head.NeckTop - r.Neck;
        var f = Frame.Along(axis);
        var lo = r.Neck.Lerp(fit.Head.NeckTop, 0.30f);
        var hi = r.Neck.Lerp(fit.Head.NeckTop, 0.62f);
        var mid = (lo + hi) * 0.5f;
        float neck = fit.Shape.Neck;
        if (fit.Shape.Fur > 0 && g.Shape is GarmentShape.Bandana or GarmentShape.SpikedChoker or GarmentShape.HeartChoker or GarmentShape.BellCollar)
        {
            AppendSuitCollar(s, fit, g);
            return;
        }
        switch (g.Shape)
        {
            case GarmentShape.SpikedChoker:
                s.Tube(lo, hi, neck + 0.008f, c.A, 8);
                for (int i = -3; i <= 3; i++)
                {
                    float a = i * 0.42f;
                    var dir = f.Fwd * Mathf.Cos(a) + f.Side * Mathf.Sin(a);
                    s.Tube(mid + dir * (neck + 0.004f), mid + dir * (neck + 0.034f), 0.008f, 0.0005f, c.B, 4);
                }
                break;
            case GarmentShape.HeartChoker:
                s.Tube(lo, hi, neck + 0.006f, c.A, 8);
                AppendHeart(s, mid + f.Fwd * (neck + 0.014f) - f.Up * 0.025f, f, 0.030f, c.B);
                break;
            case GarmentShape.Bandana:
            {
                // #1227: a red bandana knotted round the neck, its point on the chest, a white cross on it
                s.Tube(lo, hi, neck + 0.01f, c.A, 8);
                var point = mid + f.Fwd * (neck + 0.02f) - f.Up * 0.05f;
                s.Box(point, new Vector3(0.07f, 0.06f, 0.012f), c.C, f.Basis);
                s.Box(point + f.Fwd * 0.007f, new Vector3(0.03f, 0.008f, 0.004f), c.B, f.Basis);
                s.Box(point + f.Fwd * 0.007f, new Vector3(0.008f, 0.03f, 0.004f), c.B, f.Basis);
                break;
            }
            case GarmentShape.BellCollar:
            {
                s.Tube(lo, hi, neck + 0.008f, c.A, 8);
                var bell = mid + f.Fwd * (neck + 0.018f) - f.Up * 0.03f;
                s.Tube(bell - f.Up * 0.02f, bell + f.Up * 0.01f, 0.022f, 0.012f, c.B, 8);
                s.Box(bell - f.Up * 0.012f + f.Fwd * 0.02f, new Vector3(0.014f, 0.004f, 0.006f), new Color("3a2a10"), f.Basis);
                break;
            }
            case GarmentShape.Chain:
            {
                // hangs from the base of the neck onto the chest, a small cross at the bottom: on the trunk
                using var onChest = s.Resting(TrunkRest(r));
                var t = fit.Torso;
                for (int i = 0; i <= 10; i++)
                {
                    float u = i / 10f * 2f - 1f;
                    float sp = 3.95f - 0.45f * (1f - u * u);
                    s.Box(t.Surface(sp, (90f - u * 72f) * Deg, 0.007f), new Vector3(0.011f, 0.011f, 0.011f), c.A, TrunkBasis(fit, sp));
                }
                var cross = t.Front(3.42f, 0.010f);
                var basis = TrunkBasis(fit, 3.42f);
                s.Box(cross, new Vector3(0.010f, 0.045f, 0.008f), c.A, basis);
                s.Box(cross + basis.Y * 0.008f, new Vector3(0.030f, 0.010f, 0.008f), c.A, basis);
                break;
            }
        }
    }

    /// <summary>Clothes on the head (in place of a hat), on the head's real surface, over the hair when there is some.</summary>
    private static void AppendHeadwear(MeshScratch s, Garment g, in Head head, bool hair)
    {
        var c = Cols.Of(g);
        var (side, up, fwd) = (head.Side, head.UpAxis, head.Fwd);
        var f = new Frame(side, up, fwd);
        var top = head.Top(hair);
        float hw = head.HalfWidth(hair);
        // a real head is a good deal deeper than wide: what goes all round it is as wide as its forehead asks
        if (g.Shape is GarmentShape.FeltHat or GarmentShape.Beanie or GarmentShape.HardHat) hw = Mathf.Max(hw, head.Reach);
        float rx = hw / 0.075f;   // the old box head was 0.150 wide: offsets authored on it scale with this
        var centre = head.Centre(0.11f);
        var ears = head.Centre(0.095f);   // the cups' height (a local: the local functions cannot capture an in parameter)
        float half = (top - centre).Dot(up);

        void Ears(Color outer, Color inner, float height)
        {
            foreach (float sgn in stackalloc[] { -1f, 1f })
            {
                var root = top - up * 0.014f + side * sgn * hw * 0.62f + fwd * 0.005f;
                var tip = root + up * height + side * sgn * 0.016f;
                s.Tube(root, tip, 0.036f, 0.003f, outer, 3);
                s.Tube(root + fwd * 0.012f + up * 0.006f, tip + fwd * 0.006f - up * 0.016f, 0.020f, 0.002f, inner, 3);
            }
        }

        // a band over the crown from ear to ear
        Vector3 BandPoint(int i, float forward)
        {
            ReadOnlySpan<Vector2> path = [new(-1.0f, -0.10f), new(-1.0f, 0.70f), new(-0.62f, 1.02f), new(0f, 1.06f), new(0.62f, 1.02f), new(1.0f, 0.70f), new(1.0f, -0.10f)];
            var p = path[i];
            return centre + fwd * forward + side * p.X * (hw + 0.010f) + up * p.Y * half;
        }
        void Band(Color colour, float forward)
        {
            for (int i = 0; i + 1 < 7; i++) s.Tube(BandPoint(i, forward), BandPoint(i + 1, forward), 0.010f, colour, 5);
        }

        void Cups(Color shell, Color cushion)
        {
            foreach (float sgn in stackalloc[] { -1f, 1f })
            {
                var at = ears + side * sgn * (hw + 0.004f);
                s.Tube(at, at + side * sgn * 0.030f, 0.044f, 0.040f, shell, 8);
                s.Tube(at - side * sgn * 0.004f, at + side * sgn * 0.006f, 0.046f, cushion, 8);
            }
        }

        switch (g.Shape)
        {
            case GarmentShape.CatEars:
                Band(c.A, 0.01f);
                Ears(c.A, c.B, 0.075f);
                break;
            case GarmentShape.CatHeadset:
                Band(c.A, 0f);
                Cups(c.A, c.B);
                Ears(c.A, c.C, 0.065f);
                // the lit rim round each cup
                foreach (float sgn in stackalloc[] { -1f, 1f })
                    s.Ring(head.Centre(0.095f) + side * sgn * (hw + 0.036f), side, 0.026f, 0.034f, 0.006f, Garments.Fx(g.C, Finish.Neon), 10);
                break;
            case GarmentShape.Headset:
            {
                Band(c.A, 0f);
                Cups(c.A, c.B);
                // the boom mic round to the mouth
                var root = head.Centre(0.075f) + side * (hw + 0.03f);
                var mic = head.Point(0.04f, 62f * Deg, 0.028f);
                var bend = root.Lerp(mic, 0.5f) + side * 0.02f + fwd * 0.01f;
                s.Tube(root, bend, 0.005f, c.A, 4);
                s.Tube(bend, mic, 0.005f, c.A, 4);
                s.Box(mic, new Vector3(0.018f, 0.014f, 0.016f), c.C, f.Basis);
                break;
            }
            case GarmentShape.BunnyEars:
                Band(c.A, 0.01f);
                foreach (float sgn in stackalloc[] { -1f, 1f })
                {
                    var root = top - up * 0.01f + side * sgn * 0.035f * rx;
                    var knee = root + up * 0.13f + side * sgn * 0.025f;
                    // the left one flops forward
                    var tip = sgn > 0 ? knee + fwd * 0.07f + up * 0.02f + side * 0.02f : knee + up * 0.10f + side * sgn * 0.01f;
                    s.Tube(root, knee, 0.022f, 0.026f, c.A, 6);
                    s.Tube(knee, tip, 0.026f, 0.012f, c.A, 6);
                    s.Tube(root + fwd * 0.016f + up * 0.02f, knee + fwd * 0.018f, 0.010f, 0.013f, c.B, 5);
                }
                break;
            case GarmentShape.Horns:
                foreach (float sgn in stackalloc[] { -1f, 1f })
                {
                    var root = top - up * 0.012f + side * sgn * 0.048f * rx + fwd * 0.035f;
                    var a = root + up * 0.05f + side * sgn * 0.022f;
                    var b = a + up * 0.035f + side * sgn * 0.005f - fwd * 0.03f;
                    var tip = b + up * 0.012f - fwd * 0.045f - side * sgn * 0.008f;
                    s.Tube(root - up * 0.004f, root + up * 0.006f, 0.026f, c.B, 6);
                    s.Tube(root, a, 0.022f, 0.016f, c.A, 6);
                    s.Tube(a, b, 0.016f, 0.010f, c.A, 6);
                    s.Tube(b, tip, 0.010f, 0.001f, c.A, 5);
                }
                break;
            case GarmentShape.Bow:
                AppendBow(s, top + fwd * 0.03f + side * 0.045f * rx + up * 0.005f, f, 1.5f, c.A, c.B);
                break;
            case GarmentShape.Antennae:
            case GarmentShape.LongAntennae:
            {
                // #880: two stalks off a thin band, bending out and forward, a glowing bobble on each
                bool tall = g.Shape == GarmentShape.LongAntennae;
                var glow = Garments.Fx(g.C, Finish.Neon);
                foreach (float sgn in stackalloc[] { -1f, 1f })
                {
                    var root = top - up * 0.012f + side * sgn * hw * 0.42f + fwd * 0.012f;
                    var a = root + up * (tall ? 0.10f : 0.065f) + side * sgn * 0.016f - fwd * 0.004f;
                    var b = a + up * (tall ? 0.09f : 0.050f) + side * sgn * (tall ? -0.012f : 0.022f) + fwd * 0.012f;
                    var tip = tall ? b + up * 0.07f + side * sgn * 0.026f + fwd * 0.02f : b + up * 0.022f + side * sgn * 0.016f + fwd * 0.018f;
                    s.Tube(root - up * 0.004f, root + up * 0.008f, 0.012f, c.B, 6);
                    s.Tube(root, a, 0.0065f, 0.0055f, c.A, 5);
                    s.Tube(a, b, 0.0055f, 0.0050f, c.A, 5);
                    if (tall) s.Tube(b, tip, 0.0050f, 0.0045f, c.A, 5);
                    var dir = (tip - (tall ? b : a)).Normalized();
                    float br = tall ? 0.030f : 0.028f;
                    var ball = tall ? tip + dir * br * 0.8f : b + dir * br * 0.8f;
                    s.Tube(ball - dir * br, ball - dir * br * 0.45f, 0.004f, br * 0.85f, glow, 8);
                    s.Tube(ball - dir * br * 0.45f, ball + dir * br * 0.45f, br * 0.85f, br * 0.85f, glow, 8);
                    s.Tube(ball + dir * br * 0.45f, ball + dir * br, br * 0.85f, 0.004f, glow, 8);
                }
                break;
            }
            case GarmentShape.LaceHeadband:
                Band(c.A, 0.035f);
                // the white lace frill standing along the band's top, in front of it
                for (int i = 1; i < 6; i++)
                {
                    var a = BandPoint(i, 0.035f);
                    foreach (var at in stackalloc[] { a, (a + BandPoint(i + 1, 0.035f)) * 0.5f })
                        if (at.DistanceTo(BandPoint(6, 0.035f)) > 0.05f)
                            s.Box(at + fwd * 0.012f + up * 0.012f, new Vector3(0.026f, 0.024f, 0.010f), c.B, f.Basis);
                }
                break;
            case GarmentShape.HardHat:
            {
                // #822: a domed shell a few centimetres clear of the head, a ridge down its crown,
                // a short peak at the front and a narrow brim round the rest
                var from = head.Centre(0.13f);
                float r = hw + 0.03f, height = (top - from).Dot(up) + 0.03f;
                // the dome: rings up a quarter circle, so it reads as a shell and not a bucket
                ReadOnlySpan<Vector2> dome = [new(0f, 1f), new(0.38f, 0.97f), new(0.66f, 0.86f), new(0.86f, 0.66f), new(1f, 0.30f)];
                for (int i = 0; i + 1 < dome.Length; i++)
                    s.Tube(from + up * dome[i].X * height, from + up * dome[i + 1].X * height, r * dome[i].Y, r * dome[i + 1].Y, c.A, 12);
                s.Tube(from - up * 0.006f, from + up * 0.004f, r + 0.018f, r + 0.018f, c.C, 12);
                s.Box(from + fwd * (r + 0.035f) + up * 0.002f, new Vector3(0.16f, 0.010f, 0.07f), c.A, f.Basis);
                s.Box(from + up * (height * 0.86f), new Vector3(0.024f, 0.022f, 2f * r * 0.62f), c.C, f.Basis);
                // the harness band inside the shell, seen under the brim
                s.Tube(from - up * 0.012f, from - up * 0.002f, hw + 0.012f, c.B, 10);
                break;
            }
            case GarmentShape.FeltHat:
            {
                // #1227: the mountain guide's felt hat: a pinched crown, a brim turned down at the front, its band and the edelweiss pin
                var from = head.Centre(0.12f);
                float r = hw + 0.02f;
                // a low crown that narrows, its top pinched in a ridge front to back
                s.Tube(from + up * 0.005f, top + up * 0.012f, r + 0.006f, (r + 0.006f) * 0.9f, c.A, 10);
                s.Box(top + up * 0.016f, new Vector3(r * 0.8f, 0.016f, r * 1.4f), c.A, f.Basis);
                // the brim: wide, a touch lower at the front and back than at the sides
                s.Tube(from - up * 0.006f, from + up * 0.004f, r + 0.085f, r + 0.08f, c.A, 14);
                s.Box(from + fwd * (r + 0.045f) - up * 0.012f, new Vector3(0.16f, 0.01f, 0.06f), c.A, f.Basis);
                s.Box(from - fwd * (r + 0.045f) - up * 0.012f, new Vector3(0.16f, 0.01f, 0.06f), c.A, f.Basis);
                s.Tube(from + up * 0.006f, from + up * 0.03f, r + 0.003f, r * 0.96f, c.B, 10);
                var pin = from + up * 0.02f + side * (r + 0.006f);
                s.Box(pin, new Vector3(0.006f, 0.022f, 0.022f), c.C, f.Basis);
                break;
            }
            case GarmentShape.Beanie:
            {
                var from = head.Centre(0.14f);
                s.Tube(from + up * 0.01f, top + up * 0.04f, hw + 0.028f, (hw + 0.028f) * 0.62f, c.A, 8);
                s.Tube(from, from + up * 0.04f, hw + 0.031f, hw + 0.030f, c.B, 8);
                break;
            }
        }
    }

    /// <summary>Ski goggles: one wide glass bent round the face in a dark frame, the strap back past the ears, or round the helmet.</summary>
    private static void AppendGoggles(MeshScratch s, Color glass, in Head head, bool helmet)
    {
        var f = new Frame(head.Side, head.UpAxis, head.Fwd);
        var frame = new Color("1d1f24");
        float k = head.K;
        var eyes = head.Point(0.104f, Mathf.Pi / 2f, 0.016f);
        s.Box(eyes, new Vector3(0.094f, 0.070f, 0.030f) * k, frame, f.Basis);
        s.Box(eyes + f.Fwd * 0.012f * k, new Vector3(0.088f, 0.054f, 0.014f) * k, glass, f.Basis);
        foreach (float sgn in stackalloc[] { -1f, 1f })
        {
            // the outer thirds turn back round the temples
            var turned = f.Basis * new Basis(Vector3.Up, sgn * 0.75f);
            var at = eyes + (f.Side * sgn * 0.060f - f.Fwd * 0.012f) * k;
            s.Box(at, new Vector3(0.042f, 0.068f, 0.030f) * k, frame, turned);
            s.Box(at + (f.Side * sgn * 0.008f + f.Fwd * 0.009f) * k, new Vector3(0.036f, 0.052f, 0.014f) * k, glass, turned);
            if (!helmet) s.Tube(at - f.Fwd * 0.004f * k, head.Ear(sgn) + f.Side * sgn * 0.008f + f.Up * 0.024f * k, 0.013f * k, frame, 4);
            else
            {
                // out to where the strap round the shell begins
                float r = SkiShell(head) + 0.003f;
                var end = SkiAxis(head, 0.112f) + (f.Fwd * Mathf.Cos(SkiFace / 2f) + f.Side * sgn * Mathf.Sin(SkiFace / 2f)) * r;
                s.Tube(at - f.Fwd * 0.004f * k, end, 0.014f * k, frame, 4);
            }
        }
        if (helmet)
            s.Skirt(SkiAxis(head, 0.126f), SkiAxis(head, 0.096f), SkiShell(head) + 0.005f, SkiShell(head) + 0.005f, frame, 20, f.Fwd, SkiFace / 2f);
    }

    /// <summary>How wide a ski helmet is open round the face, radians; and its shell's radius on a head: clear of the hair, front and back.</summary>
    private const float SkiFace = 2.3f;
    private static float SkiShell(in Head head) => Mathf.Max(0.113f * head.K, head.Reach + 0.024f);

    /// <summary>The helmet's middle at a height of the head: straight up through the brow's. A real head's own middle wanders forward and back, and rings square to it gape.</summary>
    private static Vector3 SkiAxis(in Head head, float y)
    {
        var brow = head.Centre(0.158f);
        return brow + head.UpAxis * head.UpAxis.Dot(head.Centre(y) - brow);
    }

    /// <summary>A ski helmet: a dome down to the goggles, the shell round the back of the head to its foot, dark pads over the ears; long hair comes out below.</summary>
    private static void AppendSkiHelmet(MeshScratch s, Color shell, Color hairColour, HairStyle under, in Head head)
    {
        var f = new Frame(head.Side, head.UpAxis, head.Fwd);
        float k = head.K, r = SkiShell(head);
        var pad = new Color("1b1c20");
        var brow = SkiAxis(head, 0.158f);
        var mid = SkiAxis(head, 0.212f);
        var high = SkiAxis(head, 0.250f);
        var top = brow + f.Up * (f.Up.Dot(head.Top(true) - brow) + 0.018f * k);
        s.Tube(brow, mid, r, r * 0.95f, shell, 16);
        s.Tube(mid, high, r * 0.95f, r * 0.86f, shell, 16);
        s.Tube(high, top, r * 0.86f, r * 0.46f, shell, 16);
        s.Skirt(brow + f.Up * 0.002f, SkiAxis(head, 0.052f), r, r * 0.95f, shell, 20, f.Fwd, SkiFace / 2f);
        s.Skirt(brow, SkiAxis(head, 0.046f), r - 0.011f, r * 0.95f - 0.011f, pad, 20, f.Fwd, SkiFace / 2f);
        foreach (float sgn in stackalloc[] { -1f, 1f })
        {
            var ear = SkiAxis(head, 0.078f) - f.Fwd * 0.004f * k + f.Side * sgn * (r - 0.018f);
            s.Tube(ear, ear + f.Side * sgn * 0.021f, 0.040f * k, 0.034f * k, pad, 10);
        }
        if (under is HairStyle.Long or HairStyle.Ponytail or HairStyle.BluntBangs or HairStyle.Twintails)
        {
            var root = SkiAxis(head, 0.062f) - f.Fwd * (r - 0.036f);
            s.Tube(root, root - f.Up * 0.11f - f.Fwd * 0.022f, 0.026f, 0.034f, hairColour, 7);
            s.Tube(root - f.Up * 0.11f - f.Fwd * 0.022f, root - f.Up * 0.25f - f.Fwd * 0.016f, 0.034f, 0.008f, hairColour, 7);
        }
    }

    /// <summary>A cloth cap with a peak, down to the brow.</summary>
    private static void AppendCap(MeshScratch s, Color cloth, in Head head, bool hair)
    {
        var f = new Frame(head.Side, head.UpAxis, head.Fwd);
        float k = head.K, r = Mathf.Max(head.HalfWidth(hair), head.Reach) + 0.012f * k;
        var brow = head.Centre(0.164f);
        var mid = head.Centre(0.214f);
        s.Tube(brow, mid, r, r * 0.93f, cloth, 14);
        s.Tube(mid, head.Top(hair) + f.Up * 0.010f * k, r * 0.93f, r * 0.42f, cloth, 14);
        var peak = f.Basis * new Basis(Vector3.Right, 0.16f);
        s.Box(brow + f.Fwd * (r + 0.026f * k) - f.Up * 0.001f, new Vector3(0.140f, 0.009f, 0.080f) * k, Shade(cloth, 0.8f), peak);
        s.Box(brow + f.Fwd * (r + 0.066f * k) - f.Up * 0.009f * k, new Vector3(0.096f, 0.009f, 0.030f) * k, Shade(cloth, 0.8f), peak);
    }

    /// <summary>A sun hat: a low round crown close to the head, a dark band, a wide brim that hangs a little.</summary>
    private static void AppendSunHat(MeshScratch s, Color straw, in Head head, bool hair)
    {
        float k = head.K, r = Mathf.Max(head.HalfWidth(hair), head.Reach) + 0.012f * k;
        var up = head.UpAxis;
        var brow = SkiAxis(head, 0.170f);
        var top = brow + up * (up.Dot(head.Top(hair) - brow) + 0.010f * k);
        var mid = brow.Lerp(top, 0.6f);
        s.Tube(brow - up * 0.012f * k, brow, r + 0.072f * k, r + 0.004f * k, Shade(straw, 0.92f), 18);
        s.Tube(brow, mid, r, r * 0.94f, straw, 14);
        s.Tube(mid, top, r * 0.94f, r * 0.60f, straw, 14);
        s.Tube(brow, brow + up * 0.020f * k, r + 0.003f * k, r + 0.002f * k, Shade(straw, 0.35f), 14);
    }

    /// <summary>
    /// What is worn round the neck of a fursuit: the neck is inside the big head, so a soft band follows the head's underside,
    /// where it meets the trunk, and what hangs from it lies at its front or on the chest.
    /// </summary>
    private static void AppendSuitCollar(MeshScratch s, in Fit fit, Garment g)
    {
        var c = Cols.Of(g);
        var head = fit.Head;
        var f = new Frame(head.Side, head.UpAxis, head.Fwd);
        const int n = 16;
        float thick = g.Shape == GarmentShape.Bandana ? 0.034f : 0.020f;
        Span<Vector3> ring = stackalloc Vector3[n + 2];
        Span<Vector2> radii = stackalloc Vector2[n + 2];
        for (int i = 0; i < n + 2; i++)
        {
            ring[i] = head.Point(-0.014f, i * Mathf.Tau / n, -0.004f);
            radii[i] = new Vector2(thick, thick);
        }
        FurLoft(s, ring, radii, f.Up, c.A, 8);
        var front = head.Point(-0.014f, Mathf.Pi / 2f, -0.004f) + f.Fwd * thick;
        switch (g.Shape)
        {
            case GarmentShape.SpikedChoker:
                for (int i = -3; i <= 3; i++)
                {
                    var at = head.Point(-0.014f, (90f + i * 24f) * Deg, -0.004f);
                    var dir = (at - head.Centre(-0.014f)).Normalized();
                    s.Tube(at + dir * thick * 0.8f, at + dir * (thick + 0.040f), 0.011f, 0.0005f, c.B, 4);
                }
                break;
            case GarmentShape.HeartChoker:
                AppendHeart(s, front - f.Up * 0.030f, f, 0.050f, c.B);
                break;
            case GarmentShape.BellCollar:
                s.Tube(front - f.Up * 0.070f, front - f.Up * 0.020f, 0.036f, 0.020f, c.B, 8);
                break;
            default:
            {
                // the scarf's point on the chest, with its cross
                using var onChest = s.Resting(TrunkRest(fit.Rig));
                var t = fit.Torso;
                Span<Vector3> point = stackalloc Vector3[5];
                Span<Vector2> half = stackalloc Vector2[5];
                for (int i = 0; i < 5; i++)
                {
                    point[i] = t.Front(3.96f - i * 0.16f, 0.016f);
                    half[i] = new Vector2(0.125f - i * 0.029f, 0.012f);
                }
                FurLoft(s, point, half, head.Side, c.A, 8);
                var cross = t.Front(3.70f, 0.034f);
                s.Box(cross, new Vector3(0.064f, 0.020f, 0.006f), c.B, TrunkBasis(fit, 3.70f));
                s.Box(cross, new Vector3(0.020f, 0.064f, 0.006f), c.B, TrunkBasis(fit, 3.70f));
                break;
            }
        }
    }

    /// <summary>
    /// Glasses: rims over the eyes, arms back to the ears. A fursuit's (<paramref name="suitFace"/>, its face's genome) sit over
    /// its own huge eyes, each lens turned with the round head, clear glasses as frames alone.
    /// </summary>
    private static void AppendGlasses(MeshScratch s, Garment g, in Head head, FaceGenome? suitFace = null)
    {
        var c = Cols.Of(g);
        var f = new Frame(head.Side, head.UpAxis, head.Fwd);
        Span<Vector3> lens = stackalloc Vector3[2];
        Span<Frame> face = [f, f];
        float k = 1f;
        if (suitFace is { } genome && head.IsFur)
        {
            for (int i = 0; i < 2; i++)
            {
                float sgn = i * 2f - 1f;
                var (height, angle) = head.EyeAt(genome, sgn);
                lens[i] = head.Point(height + 0.004f, angle, 0.022f);
                var radial = lens[i] - head.Centre(height);
                var normal = ((radial - f.Up * radial.Dot(f.Up)).Normalized() + f.Fwd * 2f).Normalized();
                var side = (f.Side - normal * f.Side.Dot(normal)).Normalized();
                face[i] = new Frame(side, normal.Cross(side), normal);
            }
            k = 0.34f * Mathf.Abs((lens[1] - lens[0]).Dot(f.Side)) / 0.029f;
            // the arms, round the head from each frame's outer edge to behind the ears
            for (int i = 0; i < 2; i++)
            {
                float sgn = i * 2f - 1f;
                var from = lens[i] + face[i].Side * (sgn * 0.028f * k);
                float middle = sgn > 0f ? 34f : 146f, back = sgn > 0f ? -8f : 188f;
                var bend = head.Point(0.130f, middle * Deg, 0.016f);
                s.Tube(from, bend, 0.0053f, c.A, 4);
                s.Tube(bend, head.Point(0.130f, back * Deg, 0.008f), 0.0053f, c.A, 4);
            }
        }
        else
        {
            // the eyes sit at the atlas's rows 6-8: 0.10 up the head's profile
            var eyes = head.Point(0.100f, Mathf.Pi / 2f, 0.014f);
            for (int i = 0; i < 2; i++) lens[i] = eyes + f.Side * ((i * 2f - 1f) * 0.036f * head.K);
            // the arms, from the outer edge of the frame back past the ears
            foreach (float sgn in stackalloc[] { -1f, 1f })
                s.Tube(eyes + f.Side * sgn * 0.066f, head.Ear(sgn) + f.Side * sgn * 0.006f + f.Up * 0.012f, 0.004f, c.A, 4);
        }
        bool suit = suitFace != null && head.IsFur;
        // the bridge, from one lens's inner edge to the other's
        Vector3 Inner(int i, Span<Vector3> at, Span<Frame> frames, float inset) => at[i] - frames[i].Side * ((i * 2f - 1f) * inset);
        switch (g.Shape)
        {
            case GarmentShape.RoundGlasses:
            case GarmentShape.RoundShades:
                for (int i = 0; i < 2; i++)
                {
                    var (at, lf) = (lens[i], face[i]);
                    s.Ring(at, lf.Fwd, (suit ? 0.0244f : 0.022f) * k, 0.029f * k, suit ? 0.007f : 0.006f, c.A, suit ? 16 : 10);
                    // clear glasses on a real face or a suit's: nothing but the frame
                    if ((head.IsReal || suit) && g.Shape == GarmentShape.RoundGlasses) continue;
                    s.Tube(at - lf.Fwd * 0.002f, at + lf.Fwd * 0.001f, 0.023f * k, c.B, 10);
                }
                s.Tube(Inner(1, lens, face, 0.026f * k), Inner(0, lens, face, 0.026f * k), suit ? 0.0053f : 0.004f, c.A, 4);
                break;
            case GarmentShape.HeartShades:
                for (int i = 0; i < 2; i++)
                {
                    var (at, lf) = (lens[i], face[i]);
                    AppendHeart(s, at, lf, 0.046f * k, c.A);
                    AppendHeart(s, at + lf.Fwd * 0.005f, lf, 0.034f * k, c.B);
                }
                s.Tube(Inner(1, lens, face, 0.024f * k), Inner(0, lens, face, 0.024f * k), suit ? 0.0053f : 0.004f, c.A, 4);
                break;
            case GarmentShape.Shades:
            {
                // one wraparound visor, the frame across its top (on a suit: a pane over each eye, round its head)
                int panes = suit ? 2 : 1;
                for (int i = 0; i < panes; i++)
                {
                    var lf = face[i];
                    var at = suit ? lens[i] : (lens[0] + lens[1]) * 0.5f;
                    float wide = suit ? 0.058f * k : 0.150f, tall = suit ? 0.034f * k : 0.034f;
                    s.Box(at, new Vector3(wide, tall, 0.010f), c.B, lf.Basis);
                    s.Box(at + lf.Up * (tall * 0.5f + 0.001f) + lf.Fwd * 0.002f, new Vector3(wide + 0.006f, 0.008f, 0.012f), c.A, lf.Basis);
                }
                if (suit) s.Tube(Inner(1, lens, face, 0.030f * k), Inner(0, lens, face, 0.030f * k), 0.0053f, c.A, 4);
                break;
            }
            case GarmentShape.StarGlasses:
                for (int i = 0; i < 2; i++)
                {
                    var (at, lf) = (lens[i], face[i]);
                    s.Tube(at - lf.Fwd * 0.003f, at + lf.Fwd * 0.003f, 0.032f * k, c.A, 5);
                    s.Tube(at + lf.Fwd * 0.002f, at + lf.Fwd * 0.005f, 0.022f * k, c.B, 5);
                }
                if (suit) s.Tube(Inner(1, lens, face, 0.030f * k), Inner(0, lens, face, 0.030f * k), 0.0053f, c.A, 4);
                break;
        }
    }

    /// <summary>A face mask over the mouth and nose, loops round the ears, a pixel face printed on it.</summary>
    private static void AppendMask(MeshScratch s, Garment g, in Head head)
    {
        var c = Cols.Of(g);
        var f = new Frame(head.Side, head.UpAxis, head.Fwd);
        var front = head.Point(0.045f, Mathf.Pi / 2f, 0.012f);
        s.Box(front, new Vector3(0.140f, 0.080f, 0.014f), c.A, f.Basis);
        foreach (float sgn in stackalloc[] { -1f, 1f })
        {
            // wrapping the cheeks, and the loop to the ear
            var cheek = head.Point(0.045f, (sgn > 0 ? 28f : 152f) * Deg, 0.010f);
            s.Box(cheek, new Vector3(0.012f, 0.072f, 0.064f), c.A, f.Basis);
            s.Tube(cheek + f.Up * 0.02f, head.Ear(sgn) + f.Side * sgn * 0.004f, 0.004f, c.A, 4);
        }
        if (MaskFaces.TryGetValue(g.Face, out var rows))
            Pixels(s, rows, front + f.Fwd * 0.009f, f, 0.0086f, c.B, c.C);
    }


    /// <summary>
    /// The masks' faces as pixel art, 15×7, top row up, left column the viewer's left (the figure's
    /// right): '1' the mask's second colour (white), '2' its third (blush pink). After the reference
    /// kawaii masks: ω with blush, swirl cheeks round an A or an ω, a fanged grin, a tongue out.
    /// </summary>
    private static readonly Dictionary<MaskFace, string[]> MaskFaces = new()
    {
        [MaskFace.Uwu] = new[]
        {
            ".2.2.2...2.2.2.",
            "2.2.2...2.2.2..",
            "...............",
            "...1...1...1...",
            "...1...1...1...",
            "....1.1.1.1....",
            ".....1...1.....",
        },
        [MaskFace.SwirlA] = new[]
        {
            "...............",
            "......111......",
            ".22..1...1..22.",
            "2.2..11111..2.2",
            "222..1...1..222",
            ".....1...1.....",
            "...............",
        },
        [MaskFace.SwirlW] = new[]
        {
            "...............",
            "...............",
            ".22.........22.",
            "2.2..1.1.1..2.2",
            "222..1.1.1..222",
            "......1.1......",
            "...............",
        },
        [MaskFace.Fang] = new[]
        {
            ".2.2.2...2.2.2.",
            "2.2.2...2.2.2..",
            "...............",
            "..1.........1..",
            "...111111111...",
            "....1.....1....",
            "...............",
        },
        [MaskFace.Tongue] = new[]
        {
            ".2.2.2...2.2.2.",
            "2.2.2...2.2.2..",
            "...............",
            "....1111111....",
            "........1.1....",
            "........111....",
            "...............",
        },
        [MaskFace.Skull] = new[]
        {
            "...............",
            "...111111111...",
            "...1.1.1.1.1...",
            "...111111111...",
            "...1.1.1.1.1...",
            "...111111111...",
            "...............",
        },
        [MaskFace.CatMouth] = new[]
        {
            "...............",
            ".......2.......",
            "111....1....111",
            "......1.1......",
            ".111.......111.",
            "...............",
            "...............",
        },
    };

    /// <summary>
    /// Pixel art as boxes on a plane facing <see cref="Frame.Fwd"/>, centred on <paramref name="origin"/>:
    /// one box per run of the same character along a row.
    /// </summary>
    private static void Pixels(MeshScratch s, string[] rows, Vector3 origin, Frame f, float px, Color one, Color two)
    {
        int h = rows.Length;
        for (int y = 0; y < h; y++)
        {
            var row = rows[y];
            int w = row.Length;
            for (int x = 0; x < w;)
            {
                char ch = row[x];
                int end = x;
                while (end < w && row[end] == ch) end++;
                if (ch is '1' or '2')
                {
                    float cx = (x + end - 1) * 0.5f - (w - 1) * 0.5f;
                    float cy = (h - 1) * 0.5f - y;
                    // seen from the front, the figure's left (+Side) is on the viewer's right
                    var at = origin + f.Side * cx * px + f.Up * cy * px;
                    s.Box(at, new Vector3((end - x) * px, px, 0.004f), ch == '1' ? one : two, f.Basis);
                }
                x = end;
            }
        }
    }

    /// <summary>Piercings: in both ears, and for some sets the nose or lip too.</summary>
    private static void AppendPiercings(MeshScratch s, Garment g, in Head head)
    {
        var c = Cols.Of(g);
        var f = new Frame(head.Side, head.UpAxis, head.Fwd);
        foreach (float sgn in stackalloc[] { -1f, 1f })
        {
            var ear = head.Ear(sgn) + f.Side * sgn * 0.010f;
            var lobe = ear - f.Up * 0.022f;
            var helix = ear + f.Up * 0.020f - f.Fwd * 0.006f;
            var outward = f.Side * sgn;
            switch (g.Shape)
            {
                case GarmentShape.Studs:
                    s.Box(lobe, new Vector3(0.012f, 0.012f, 0.012f), c.A, f.Basis);
                    s.Box(helix, new Vector3(0.010f, 0.010f, 0.010f), c.A, f.Basis);
                    break;
                case GarmentShape.Hoops:
                    s.Ring(lobe - f.Up * 0.016f + outward * 0.003f, f.Side, 0.013f, 0.018f, 0.004f, c.A, 10);
                    s.Ring(helix - f.Up * 0.006f + outward * 0.003f, f.Side, 0.007f, 0.011f, 0.004f, c.A, 8);
                    break;
                case GarmentShape.DoubleHoops:
                {
                    // #2555: a big hoop through the lobe, a smaller ring hanging from its bottom; the plane turned half toward the front so
                    // both read from the front as from the side
                    var n = (outward * 0.65f + f.Fwd * 0.76f).Normalized();
                    var big = lobe - f.Up * 0.034f + outward * 0.026f;
                    s.Ring(big, n, 0.0295f, 0.0345f, 0.005f, c.A, 14);
                    var small = big - f.Up * (0.0345f + 0.0105f);
                    s.Ring(small, n, 0.0105f, 0.0150f, 0.004f, c.B, 10);
                    s.Tube(small - f.Up * 0.019f, small - f.Up * 0.034f, 0.0085f, c.C, 6);
                    break;
                }
                case GarmentShape.Industrial:
                    s.Box(lobe, new Vector3(0.012f, 0.012f, 0.012f), c.A, f.Basis);
                    if (sgn > 0)
                        s.Tube(helix + f.Fwd * 0.022f + f.Up * 0.004f + outward * 0.004f, helix - f.Fwd * 0.03f + f.Up * 0.012f + outward * 0.004f, 0.004f, c.A, 4);
                    break;
                case GarmentShape.Spikes:
                    s.Box(lobe, new Vector3(0.012f, 0.012f, 0.012f), c.B, f.Basis);
                    s.Tube(lobe, lobe + outward * 0.028f, 0.007f, 0.0005f, c.A, 4);
                    s.Tube(helix, helix + outward * 0.022f + f.Up * 0.008f, 0.006f, 0.0005f, c.A, 4);
                    break;
                case GarmentShape.StarStuds:
                    s.Tube(lobe, lobe + outward * 0.006f, 0.014f, c.A, 5);
                    s.Tube(helix, helix + outward * 0.006f, 0.010f, c.B, 5);
                    break;
            }
        }
        if (g.Shape == GarmentShape.Industrial)
            s.Ring(head.Point(0.062f, Mathf.Pi / 2f, 0.010f), f.Fwd, 0.008f, 0.012f, 0.003f, c.A, 8);   // a septum ring
        else if (g.Shape == GarmentShape.Spikes)
        {
            var lip = head.Point(0.030f, Mathf.Pi / 2f, 0.004f);
            s.Tube(lip, lip + f.Fwd * 0.022f, 0.006f, 0.0005f, c.A, 4);
        }
    }

    // ------------------------------------------------------------------------------------
    // shared shapes
    // ------------------------------------------------------------------------------------


    /// <summary>A bow facing <see cref="Frame.Fwd"/>: two loops and a knot; <paramref name="scale"/> 1 is 10 cm across.</summary>
    private static void AppendBow(MeshScratch s, Vector3 at, Frame f, float scale, Color loops, Color knot)
    {
        foreach (float sgn in new[] { -1f, 1f })
        {
            var tilt = new Basis(f.Fwd, sgn * 0.35f) * f.Basis;
            s.Box(at + f.Side * sgn * 0.026f * scale, new Vector3(0.048f, 0.034f, 0.016f) * scale, loops, tilt);
            var tail = new Basis(f.Fwd, sgn * 0.25f) * f.Basis;
            s.Box(at + f.Side * sgn * 0.012f * scale - f.Up * 0.03f * scale, new Vector3(0.014f, 0.04f, 0.010f) * scale, loops, tail);
        }
        s.Box(at + f.Fwd * 0.004f * scale, new Vector3(0.018f, 0.020f, 0.020f) * scale, knot, f.Basis);
    }

    /// <summary>A heart facing <see cref="Frame.Fwd"/>, <paramref name="size"/> across: a diamond with two lobes on top.</summary>
    private static void AppendHeart(MeshScratch s, Vector3 at, Frame f, float size, Color colour)
    {
        var diamond = new Basis(f.Fwd, Mathf.Pi / 4f) * f.Basis;
        float d = size * 0.5f;
        s.Box(at - f.Up * size * 0.08f, new Vector3(d, d, 0.006f), colour, diamond);
        foreach (float sgn in new[] { -1f, 1f })
            s.Tube(at + f.Side * sgn * size * 0.2f + f.Up * size * 0.12f - f.Fwd * 0.003f,
                at + f.Side * sgn * size * 0.2f + f.Up * size * 0.12f + f.Fwd * 0.003f, size * 0.25f, colour, 8);
    }
}

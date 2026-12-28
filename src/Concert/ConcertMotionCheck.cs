using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Avatar;
using UnitSport.Terrain.Stadiums;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertmotioncheck</c>: a singer playing a made-up tracked performance (<see cref="MotionTrack.Synth"/>, nothing seen from 10 to 12 s of
/// every 20), without a world. Switched off the lead is the same as with a CD that has none; on, the free wrist, the mouth and the place follow the
/// track; in the gap the game's own are back; and nothing jumps at a gap's ends, at a switch or into a strobe. RESULT line last.
/// </summary>
public static class ConcertMotionCheck
{
    private const float Dt = 1f / 60f, Seconds = 92f;

    /// <summary>What is measured of the lead at a frame: the deck's frame for the place, the author's for the joints.</summary>
    private readonly record struct Look(float X, float Z, float Yaw, Vector3 WristL, Vector3 WristR, Vector3 Hip, Vector3 AnkleL, Vector3 AnkleR, float Off, float Jaw, float Weight);

    private sealed class Show
    {
        private readonly ConcertPerformers _artists;
        private readonly LightDesk _desk;
        private readonly CdInfo _cd;
        public MotionUse Use;
        public float Strobe;
        public ConcertPerformers Artists => _artists;

        public Show(ConcertEvent e, CdInfo cd)
        {
            var plan = new StagePlan(e);
            _desk = new LightDesk(plan) { HeldSection = ShowSection.Chorus };
            _artists = new ConcertPerformers(plan, _desk) { Waits = true };
            _artists._Ready();
            _cd = cd;
        }

        public Look At(double t)
        {
            _desk.Write(t);
            _artists.Use = Use;
            _artists.Step(Strobe, (float)t, _cd, t, Dt);
            var s = _artists.LeadState;
            var j = HumanMeshBuilder.TrackedJoints(_artists.PoseNow, _artists.LeadDanceNow, _artists.StepNow);
            return new Look(s.X, s.Z, s.Yaw, j.WristL, j.WristR, j.Hip, j.AnkleL, j.AnkleR, j.Off, _artists.FaceNow.Jaw, _artists.PoseNow?.Weight ?? 0f);
        }

        public void Free() => _artists.Free();
    }

    public static int Run()
    {
        int failures = 0;
        void Expect(bool ok, FormattableString what)
        {
            if (!ok) failures++;
            GD.Print($"[concertmotion] {(ok ? "ok" : "FAILED")}: {FormattableString.Invariant(what)}");
        }

        ConcertEvent? sung = null, decks = null;
        for (int seed = 1; seed < 400 && (sung == null || decks == null); seed++)
        {
            var e = ConcertPlanner.Plan(StadiumCatalog.Geneva, seed);
            if (e.Genre == Genre.Pop && e.Layout == StageLayout.EndSouth) sung ??= e;
            if (e.Genre == Genre.Electronic) decks ??= e;
        }
        if (sung == null || decks == null) { GD.Print("[concertmotion] RESULT: FAILED (no such show in 400 seeds)"); return 1; }

        var file = MotionTrack.Synth(Seconds);
        var track = MotionTrack.Read(file)!;
        var bare = new CdInfo(990001, "Motion check", Seconds, 120f, 0.1f, MusicStyle.Pop, 0.6f);
        var cd = ConcertMotion.Give(bare, file);

        // the headset lies on whatever head a lead has, its foam by the mouth
        float tight = 1f, near = 1f, far = 0f;
        string tightest = "", farthest = "";
        int heads = 0;
        void Head(string name, HumanPalette palette, Headwear hat = Headwear.None)
        {
            foreach (bool smooth in new[] { true, false })
            {
                var figure = new SkinnedFigure();
                figure.Show(new FigureLook(palette, Hat: hat) { Smooth = smooth });
                var (clear, lips) = HumanMeshBuilder.HeadsetFit(figure.Skin!);
                if (clear < tight) (tight, tightest) = (clear, name);
                near = MathF.Min(near, lips);
                if (hat == Headwear.None && lips > far) (far, farthest) = (lips, name);   // a mask's nose is in front of the lips
                heads++;
                figure.Free();
            }
        }
        for (int i = 0; i < 12; i++) Head($"rider {i}", HumanPalette.ForRider(i));
        foreach (var build in Enum.GetValues<BodyBuild>()) Head($"{build}", HumanPalette.ForRider(3).With(new Appearance(build, 1, 0, 2, HairStyle.Short, 2)));
        foreach (var (name, suit) in Fursuits.Presets) Head(name, HumanPalette.ForRider(3) with { Fursuit = suit });
        foreach (var hat in new[] { Headwear.LarveWaggis, Headwear.PumpkinHead, Headwear.WitchHat, Headwear.PropellerCap }) Head($"{hat}", HumanPalette.ForRider(3), hat);
        Expect(tight > 0f && near > 0.02f && far < 0.12f, $"a headset clears {heads} heads by {tight * 1000:F1} mm ({tightest}), its foam {near * 100:F1} to {far * 100:F1} cm from the lips ({farthest})");

        // off: the same to the bit as a CD with no track
        var without = new Show(sung, bare);
        var off = new Show(sung, cd);
        bool same = true;
        for (int i = 0; i < 30 * 60 && same; i++) same = without.At(i * Dt) == off.At(i * Dt) && without.Artists.Lead!.Transform == off.Artists.Lead!.Transform;
        Expect(same && !off.Artists.HeadsetOn && off.Artists.PoseNow == null && off.Artists.TrackedNow == null, $"switched off, 30 s of the lead are those of a CD with no track");
        off.Free();

        // on: from the start of the song
        var on = new Show(sung, cd) { Use = ConcertMotion.All };
        Span<float> joints = stackalloc float[MotionTrack.Joints * 3];
        float wrist = 0f, jaw = 0f, place = 0f, leap = 0f, handLeap = 0f, off2 = 0f, low = 1f, slide = 0f, gapWeight = 0f, gapWrist = 0f, gapJaw = 0f, turn = 0f;
        double leapAt = 0, handAt = 0;
        int followed = 0;
        Look last = default, first = default;
        Vector2? footWas = null;
        float item = 0f;
        int bareHead = 0;
        without.Free();
        without = new Show(sung, bare);
        without.Artists.WearHeadset = true;   // the game's own moves as in a gap: with nothing in the hand
        float handOff = 0f, fist = 0f, wide = 9f, gapHand = 0f;
        for (int i = 0; i < (int)(60 / Dt); i++)
        {
            double t = i * Dt;
            var plain = without.At(t);
            var now = on.At(t);
            if (i == 0) { first = last = now; }
            off2 = MathF.Max(off2, now.Off);
            low = MathF.Min(low, MathF.Min(now.AnkleL.Y, now.AnkleR.Y));
            float moved = new Vector2(now.X - last.X, now.Z - last.Z).Length() / Dt, hand = (now.WristR - last.WristR).Length() / Dt;
            if (i > 30 && moved > leap) (leap, leapAt) = (moved, t);
            if (i > 30 && hand > handLeap) (handLeap, handAt) = (hand, t);
            if (i > 30) turn = MathF.Max(turn, MathF.Abs(StageFeet.Wrap(now.Yaw - last.Yaw)) / Dt);
            // well inside a seen stretch, after the walk in
            double c = t % 20.0;
            if (t > 6 && (c < 9.5 || c > 12.6) && track.SampleBody(t, joints) >= 1f)
            {
                followed++;
                var want = new Vector3(joints[(int)MotionJoint.WristR * 3], joints[(int)MotionJoint.WristR * 3 + 1], joints[(int)MotionJoint.WristR * 3 + 2]);
                // from the hips: they go with the steps while the lead walks
                var hips = new Vector3(0f, joints[(int)MotionJoint.Pelvis * 3 + 1], 0f);
                wrist = MathF.Max(wrist, ((now.WristR - now.Hip) - (want - hips)).Length());
                var other = new Vector3(joints[(int)MotionJoint.WristL * 3], joints[(int)MotionJoint.WristL * 3 + 1], joints[(int)MotionJoint.WristL * 3 + 2]);
                item = MathF.Max(item, ((now.WristL - now.Hip) - (other - hips)).Length());
                var (openL, openR) = track.SampleHands(t);
                var lead = on.Artists.Lead!;
                handOff = MathF.Max(handOff, MathF.Max(MathF.Abs(lead.FingersL - openL), MathF.Abs(lead.FingersR - openR)));
                float reach = HumanMeshBuilder.FingerReachOf(lead, left: false);
                if (openR < 0.05f) fist = MathF.Max(fist, reach);
                if (openR > 0.95f) wide = MathF.Min(wide, reach);
                if (!on.Artists.HeadsetOn || on.Artists.Lead!.Skin!.Look.Grip != GripId.None) bareHead++;
                track.SampleLips(t + CdAnalysisRuntime.LipLead, out var lips);
                jaw = MathF.Max(jaw, MathF.Abs(now.Jaw - lips.Open));
            }
            if (t > 6 && on.Artists.TrackedNow is { } tb && tb.OnTrackAt(on.Artists.Beat) && track.SampleStage(t, out var spot) >= 1f)
                place = MathF.Max(place, MathF.Abs(now.X + spot.X));
            if (c is > 10.4 and < 11.6)
            {
                gapWeight = MathF.Max(gapWeight, now.Weight);
                gapWrist = MathF.Max(gapWrist, ((now.WristR - now.Hip) - (plain.WristR - plain.Hip)).Length());
                gapHand = MathF.Max(gapHand, MathF.Abs(on.Artists.Lead!.FingersR - HumanMeshBuilder.RelaxedHand));
                gapJaw = MathF.Max(gapJaw, MathF.Abs(now.Jaw - plain.Jaw));
            }
            // a foot on the ground, on the deck: how far it goes in a frame while the body is all but still
            float sin = MathF.Sin(now.Yaw), cos = MathF.Cos(now.Yaw);
            var foot = new Vector2(now.X - now.AnkleR.X * cos + now.AnkleR.Z * sin, now.Z + now.AnkleR.X * sin + now.AnkleR.Z * cos);
            if (i > 60 && now.Weight >= 1f && last.Weight >= 1f && now.AnkleR.Y < 0.088f && last.AnkleR.Y < 0.088f && moved < 0.02f && footWas is { } was)
                slide = MathF.Max(slide, (foot - was).Length() / Dt);
            footWas = foot;
            last = now;
        }
        Expect(on.Artists.TrackedNow != null, $"switched on, the lead keeps to the tracked place");
        Expect(followed > 1500 && wrist < 0.08f, $"the free wrist is on the track's (at most {wrist * 100:F1} cm off, {followed} frames)");
        Expect(item < 0.08f && bareHead == 0, $"and so is the microphone's hand, a headset on instead (at most {item * 100:F1} cm off, {bareHead} frames without)");
        Expect(handOff < 0.12f && fist < 0.09f && wide is > 0.12f and < 1f, $"the hands open and close as the track's (at most {handOff:F2} off; fingertips {fist * 100:F1} cm from the wrist in a fist, {wide * 100:F1} open)");
        Expect(gapHand < 0.01f, $"and hang as any other in the gap ({gapHand:F2} off)");
        Expect(jaw < 0.25f, $"the jaw is the track's (at most {jaw:F2} off)");
        Expect(place < 0.35f, $"the place across the stage is the track's, seen from the crowd (at most {place:F2} m off)");
        Expect(gapWeight == 0f && gapWrist < 0.08f && gapJaw < 0.02f, $"in the gap the game's own moves and lips are back (weight {gapWeight:F2}, wrist {gapWrist * 100:F1} cm, jaw {gapJaw:F2} off them)");
        Expect(leap < 3.5f && turn < 9f, $"no jump of the place: at most {leap:F1} m/s (at {leapAt:F1} s), {turn:F1} rad/s");
        Expect(handLeap < 12f, $"no jump of the hand: at most {handLeap:F1} m/s (at {handAt:F1} s)");
        Expect(off2 < 0.02f && low > 0.08f, $"the bones keep their length (within {off2 * 1000:F0} mm) and the ankles stay over the deck ({low:F3} m)");
        Expect(slide < 0.35f, $"a standing foot stands (at most {slide:F2} m/s)");

        // the switch off and on in the middle of a seen stretch, and a strobe
        float swLeap = 0f, swHand = 0f, swJaw = 0f;
        last = on.At(60);
        for (int i = 1; i < 12 * 60; i++)
        {
            double t = 60 + i * Dt;
            on.Use = i / 180 % 2 == 0 ? MotionUse.None : ConcertMotion.All;
            var now = on.At(t);
            swLeap = MathF.Max(swLeap, new Vector2(now.X - last.X, now.Z - last.Z).Length() / Dt);
            swHand = MathF.Max(swHand, MathF.Max((now.WristR - last.WristR).Length(), (now.WristL - last.WristL).Length()) / Dt);
            swJaw = MathF.Max(swJaw, MathF.Abs(now.Jaw - last.Jaw));
            last = now;
        }
        Expect(swLeap < 3.5f && swHand < 14f && swJaw < 0.6f, $"switched off and on in mid-song nothing jumps (place {swLeap:F1} m/s, hand {swHand:F1} m/s, jaw {swJaw:F2} a frame)");
        on.Strobe = 10f;
        on.Use = ConcertMotion.All;
        var frozen = new float[MotionTrack.Joints * 3];
        int flash = -1, flashes = 0, missing = 0;
        float drift = 0f, stride = 0f;
        for (int i = 0; i < 60; i++)
        {
            double t = 72.5 + i * Dt;
            on.At(t);
            int now = (int)MathF.Floor((float)t * on.Strobe);
            var was = new Vector3(frozen[(int)MotionJoint.WristR * 3], frozen[(int)MotionJoint.WristR * 3 + 1], frozen[(int)MotionJoint.WristR * 3 + 2]);
            if (now != flash)
            {
                track.SampleBody(t, frozen);
                var next = new Vector3(frozen[(int)MotionJoint.WristR * 3], frozen[(int)MotionJoint.WristR * 3 + 1], frozen[(int)MotionJoint.WristR * 3 + 2]);
                if (flash >= 0) stride = MathF.Max(stride, (next - was).Length());
                (flash, was) = (now, next);
                flashes++;
            }
            if (on.Artists.PoseNow is not { Weight: >= 1f } pose) missing++;
            else drift = MathF.Max(drift, (pose[MotionJoint.WristR] - was).Length());
        }
        Expect(flashes >= 10 && missing == 0 && drift < 0.001f && stride > 0.03f, $"under a strobe each flash freezes the tracked pose of its instant ({flashes} flashes, {missing} frames without, {drift * 1000:F1} mm off, up to {stride * 100:F0} cm between two)");
        on.At(71.1);
        Expect(on.Artists.PoseNow == null, $"and in a gap the game's own pose");
        on.Strobe = 0f;
        on.At(72.6);
        var after = on.At(72.6 + Dt);
        for (int i = 2; i < 40; i++) after = on.At(72.6 + i * Dt);
        Expect(after.Weight >= 1f, $"and when it stops the dance goes on");
        on.Strobe = 0f;
        on.Free();
        without.Free();

        // a hand microphone seen in the video: in that hand, no headset, both arms the track's, its head at the lips where the hand is near them
        var held = new Show(sung, ConcertMotion.Give(bare with { Id = 990002 }, MotionTrack.Synth(Seconds, mic: true))) { Use = ConcertMotion.All };
        float atLips = 0f, otherArm = 0f, offFist = 0f, micLeap = 0f, micWrist = 0f;
        int frames = 0, headsets = 0, wrongHand = 0;
        var micWas = Vector3.Zero;
        Look before = default;
        for (int i = 0; i < (int)(70 / Dt); i++)
        {
            double t = i * Dt;
            var now = held.At(t);
            var artists = held.Artists;
            if (artists.HeadsetOn) headsets++;
            if (artists.MicNow is not { } mic || artists.LeadDrawn is not { } drawn) continue;
            var head = mic * new Vector3(0f, MicModel.HeadAt, 0f);
            var m = HumanMeshBuilder.MountsFor(0f, 0f, ItemArmPose.None, 0f, drawn, step: artists.StepNow, tracked: artists.PoseNow);
            var hand = drawn.MicOther ? m.HandR : m.HandL;
            offFist = MathF.Max(offFist, mic.Origin.DistanceTo(hand));
            if (i > 30) micLeap = MathF.Max(micLeap, head.DistanceTo(micWas) / Dt);
            if (i > 30) micWrist = MathF.Max(micWrist, MathF.Max((now.WristR - before.WristR).Length(), (now.WristL - before.WristL).Length()) / Dt);
            micWas = head;
            before = now;
            // clear of the start, the change of hands half way and the gaps
            double c = t % 20.0;
            if (t <= 6 || Math.Abs(t - Seconds / 2) < 1 || c is >= 9.5 and <= 12.6) continue;
            frames++;
            if (drawn.MicOther != t > Seconds / 2) wrongHand++;
            if (drawn.MicLow < 0.01f) atLips = MathF.Max(atLips, head.DistanceTo(HumanMeshBuilder.MouthMount(m) + drawn.MicAt));
            // the free arm (the rig's R while the L holds it) is the track's
            if (track.SampleBody(t, joints) < 1f) continue;
            var free = drawn.MicOther ? MotionJoint.WristL : MotionJoint.WristR;
            var want = new Vector3(joints[(int)free * 3], joints[(int)free * 3 + 1], joints[(int)free * 3 + 2]) - new Vector3(0f, joints[(int)MotionJoint.Pelvis * 3 + 1], 0f);
            otherArm = MathF.Max(otherArm, ((drawn.MicOther ? now.WristL : now.WristR) - now.Hip - want).Length());
        }
        Expect(headsets == 0 && frames > 1500 && wrongHand == 0, $"a hand microphone in the video: no headset, in the hand it was seen in ({frames} frames, {wrongHand} in the other, {headsets} with a headset)");
        Expect(offFist < 0.16f && otherArm < 0.08f, $"it stays in the fist and the free arm is the track's (at most {offFist * 100:F1} cm from the wrist, {otherArm * 100:F1} cm off)");
        Expect(atLips < 0.04f, $"a hand by the chin while the song is sung has its head at the lips (at most {atLips * 100:F1} cm off)");
        Expect(micWrist < 14f && micLeap < 14f, $"through gaps and the change of hands nothing jumps (hand {micWrist:F1} m/s, microphone {micLeap:F1} m/s)");
        held.Free();

        // a DJ: the dance only, posed again as they were when it is over
        var dj = new Show(decks, cd) { Use = ConcertMotion.All };
        for (int i = 0; i < 300; i++) dj.At(i * Dt);
        bool danced = dj.Artists.PoseNow is { Weight: >= 1f } && dj.Artists.TrackedNow == null;
        var stood = dj.Artists.Lead!.Position;
        for (int i = 0; i < 60; i++) dj.At(10.5 + i * Dt);
        Expect(danced && dj.Artists.PoseNow == null && dj.Artists.Lead.Position == stood, $"a DJ dances the track at their decks and goes back to their own moves");
        dj.Free();

        GD.Print(failures == 0 ? "[concertmotion] RESULT: ok" : $"[concertmotion] RESULT: FAILED ({failures})");
        return failures == 0 ? 0 : 1;
    }
}

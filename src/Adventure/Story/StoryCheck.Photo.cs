using System;
using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure.Rewards;
using UnitSport.Core;
using UnitSport.Phone;

namespace UnitSport.Adventure.Story;

/// <summary>
/// <c>--storycheck</c>'s old photo (#2639), Night walk's last step: the ghost comes with the camera app and warms on the way to
/// the stand; the server refuses the wrong place, framing and lens; the right shot opens then and now, plays it once and only
/// then ends the step; the pair opens again from the album. Headless no frame can be shot, so there the shots are the
/// server's requests alone and the album photo is a drawn one; windowed the phone's own shutter takes them.
/// </summary>
public partial class StoryCheck
{
    private async Task TakeOldPhoto(double e0, double n0)
    {
        var old = StoryTestChain.Photo(e0, n0);
        var stand = new AreaTarget("stand", old.StandE, old.StandN, 1);
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Night, out var s) && s.Step == 2, 15), "Sepp walked to D by the server, the talk there");
        Expect(await Until(() => Story.WantedPhoto?.Id == old.Id, 5), $"the story asks for the old photo ({Story.WantedPhoto?.Id})");
        PhotoVerdict? said = null;
        Story.RephotoJudged += Hear;
        void Hear(OldPhoto p, PhotoVerdict v) => said = v;
        async Task<PhotoVerdict?> Ask(float yaw, float pitch, float fov)
        {
            said = null;
            Story.AskRephoto(old.Id, yaw, pitch, fov);
            await Until(() => said != null, 10);
            return said;
        }

        var phone = PhoneController.Instance;
        Expect(phone != null, "the phone is there");
        if (phone == null) return;
        await GoTo(stand, 60);
        phone.Open(PhoneScreens.Page.Camera);
        Expect(await Until(() => phone.CameraApp && phone.Screens.Ghost.Photo?.Id == old.Id && phone.GhostAim != null, 8), "60 m off, the camera app shows its ghost");
        await Seconds(1);
        float far = phone.GhostAim?.Warmth ?? 1, faint = phone.Screens.Ghost.State.Opacity;
        Expect(phone.GhostAim is { There: false, Match: false }, "not there yet, no match");
        Expect(await Ask(old.Heading, old.Pitch, old.Fov) == PhotoVerdict.NotThere, $"the right framing from the wrong place is refused ({said})");

        await GoTo(stand);
        await Seconds(1);
        Expect(phone.GhostAim is { There: true } near && near.Warmth > far, $"at the stand it is warmer ({far:F2} -> {phone.GhostAim?.Warmth:F2})");
        Expect(phone.Screens.Ghost.State.Opacity > faint, $"and clearer ({faint:F2} -> {phone.Screens.Ghost.State.Opacity:F2})");
        Expect(await Ask(old.Heading + 25, old.Pitch, old.Fov) == PhotoVerdict.OffTarget, $"looking 25° beside it is refused ({said})");
        Expect(await Ask(old.Heading, old.Pitch, OldPhoto.FovOf(1)) == PhotoVerdict.OffZoom, $"another lens is refused ({said})");
        Expect(Q.Active[StoryTestChain.Night].Step == 2, "and the step waits");

        // the view brought onto the ghost by its own numbers, as a player does by its marks
        phone.Screens.SetZoom(System.Array.IndexOf(OldPhoto.Lenses, old.Zoom));
        await Turn(phone, 9);
        Expect(phone.GhostAim is { Match: false, There: true, Zoomed: true } && phone.Screens.Ghost.State.Closed < 0.1f, $"9° beside it, no match ({phone.GhostAim})");
        if (Windowed) GD.Print($"{Log} shot {Shot("photo_ghost")}");
        await Turn(phone, 0);
        Expect(await Until(() => phone.GhostAim is { Match: true } && phone.Screens.Ghost.State.Closed > 0.9f, 5), $"lined up, the golden frame closes ({phone.GhostAim})");
        if (Windowed) GD.Print($"{Log} shot {Shot("photo_match")}");

        said = null;
        string? id;
        if (Windowed)
        {
            string? before = phone.LastPhoto;
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true });
            await Seconds(0.1);
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = false });
            Expect(await Until(() => said != null, 15) && said == PhotoVerdict.Taken, $"the phone's shutter: the server takes it ({said})");
            id = phone.LastPhoto;
            Expect(id != null && id != before, $"it is in the album ({id})");
            Expect(phone.Screens.Shown == PhoneScreens.Page.Pair && phone.Screens.PairFresh && phone.Screens.PairSplit > 0.9f, "then and now opens on the old picture");
        }
        else
        {
            var drawn = Image.CreateEmpty(640, 480, false, Image.Format.Rgb8);
            drawn.Fill(new Color(0.4f, 0.6f, 0.8f));
            id = Kept(drawn, old);
            Expect(await Ask(old.Heading + 2, old.Pitch - 1, old.Fov) == PhotoVerdict.Taken, $"2° beside it is close enough: taken ({said})");
            Expect(phone.Screens.ShowPair(id, reveal: true) && phone.Screens.PairSplit > 0.9f, "then and now opens on the old picture");
        }
        Expect(Q.Active[StoryTestChain.Night].Step == 2, "the story waits for it");
        Expect(await Until(() => phone.Screens.PairSplit is > 0.35f and < 0.65f, 8), "today comes in over it");
        if (Windowed) GD.Print($"{Log} shot {Shot("photo_reveal")}");
        Expect(await Until(() => phone.Screens.PairSplit < 0.02f, 8), "until it is all today's");
        Expect(await Until(() => !phone.Screens.Revealing, 8) && Mathf.Abs(phone.Screens.PairSplit - 0.5f) < 0.05f, $"then half and half ({phone.Screens.PairSplit:F2})");
        if (Windowed) GD.Print($"{Log} shot {Shot("photo_pair")}");
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Night, out var s) && s.Step == 3, 10), "and the step is done");

        // the phone taken away under the picture, as a fight, water or a vehicle does: what it hid comes back
        var toasts = GetParent().GetNodeOrNull<Ui.QuestToasts>("QuestToasts");
        Expect(PhoneController.PictureUp && toasts is { Held: true, Showing: false }, $"nothing covers then and now: the step's toast waits ({toasts?.Last})");
        Me!.FightPose = 1;
        Expect(await Until(() => !phone.IsOut, 3), "a fight takes the phone away at once");
        Me!.FightPose = 0;
        Expect(!PhoneController.PictureUp, "the picture is not up any more");
        Expect(await Until(() => toasts is { Showing: true }, 2) && toasts!.Last.StartsWith("Step done"), $"and the toast it held shows ({toasts?.Last})");
        phone.Open(PhoneScreens.Page.Home);
        Expect(await Until(() => phone.IsOut, 3), "the phone comes out again");
        await Seconds(1.5);
        Expect(Story.Fail(Local, "a check") && Q.Active[StoryTestChain.Night].Step == 3, "a failure after it does not ask for the photo again");
        Expect(await Until(() => Story.WantedPhoto == null && phone.Screens.Ghost.Photo == null, 3), "nothing more to photograph: the ghost is gone");

        // kept: from the album photo, whenever
        phone.Screens.ShowPage(PhoneScreens.Page.Home);
        Expect(id != null && Items.PhotoStore.Meta(id)?.Spot == old.SpotId, $"the album photo knows its old one ({(id == null ? "" : Items.PhotoStore.Meta(id)?.Spot)})");
        Expect(id != null && phone.Screens.ShowPair(id, reveal: false) && phone.Screens.PairShown?.Then.Id == old.Id && !phone.Screens.Revealing, "the pair opens again, still");
        phone.Screens.FlipPair();
        Expect(await Until(() => phone.Screens.PairSplit is < 0.02f or > 0.98f, 3), "and flips from one to the other");
        await DragLine(phone);
        phone.PutAway();
        Expect(await Until(() => !phone.IsOut, 5), "the phone is away");
        await GoTo(StoryTestChain.T3(e0, n0));
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Night), 10), "back at the start: Night walk is done");
        Story.RephotoJudged -= Hear;
    }

    /// <summary>The ground out to the horizon stands (three looks in a row, as the globe rests between two plans): a picture before that shows bare slopes for the glacier.</summary>
    private async Task Settled()
    {
        double from = RealClock.Now;
        int still = 0;
        while (still < 3 && RealClock.Now - from < 240)
        {
            still = _loaded() ? still + 1 : 0;
            await Seconds(0.5);
        }
        Expect(still >= 3, $"the ground out to the horizon is there after {RealClock.Now - from:F0} s ({_status()})");
    }

    private static string Kept(Image image, OldPhoto old) => Items.PhotoStore.Save(image, old.StandE, old.StandN, 500, 24, "", old.SpotId);

    /// <summary>The VR fingertip, which takes the same path as a finger and the mouse, drags the line both ways and stays on the page.</summary>
    private async Task DragLine(PhoneController phone)
    {
        foreach (var (from, to) in new[] { (0.2f, 0.8f), (0.8f, 0.3f) })
        {
            phone.VrPointer(phone.Screens.PairUv(from), cover: false, down: true);
            for (int i = 1; i <= 5; i++)
            {
                await Seconds(0.05);
                phone.VrPointer(phone.Screens.PairUv(Mathf.Lerp(from, to, i / 5f)), cover: false, down: true);
            }
            phone.VrPointer(phone.Screens.PairUv(to), cover: false, down: false);
            Expect(await Until(() => Mathf.Abs(phone.Screens.PairSplit - to) < 0.03f, 3) && phone.Screens.Shown == PhoneScreens.Page.Pair,
                $"a finger drags the line from {from} to {to} ({phone.Screens.PairSplit:F2}, {phone.Screens.Shown})");
        }
        phone.VrPointer(null, cover: false, down: false);
    }

    /// <summary>Turns the body and the view until the camera looks <paramref name="off"/>° to the right of the old photo's own way.</summary>
    private async Task Turn(PhoneController phone, float off)
    {
        for (int i = 0; i < 40; i++)
        {
            if (phone.GhostAim is not { } aim) return;
            float turn = (float)aim.Turn + off, tilt = (float)aim.Tilt;
            if (Mathf.Abs(turn) < 0.4f && Mathf.Abs(tilt) < 0.4f) return;
            var me = Me!;
            me.LookYaw -= Mathf.DegToRad(turn);
            me.LookPitch += Mathf.DegToRad(tilt);
            await Seconds(0.25);
        }
    }

    /// <summary>
    /// <c>--rephotocheck &lt;id&gt;</c>: one of the game's own old photos (<see cref="OldPhotos.All"/>) on the terrain given, for whoever
    /// adds one; null when not asked for.
    /// </summary>
    public static OldPhoto? RealPhoto => CmdArgs.Value("--rephotocheck") is { } id ? OldPhotos.Resolve(id) : null;

    /// <summary>
    /// The photo where it really is: its marker and its ghost, a walkable stand, the server's own line of sight from the whole
    /// circle, then the shot by the phone's own shutter and then and now. Windowed: the pictures to look at.
    /// </summary>
    private async Task TakeRealPhoto(OldPhoto old)
    {
        PhotoVerdict? said = null;
        void Hear(OldPhoto p, PhotoVerdict v) => said = v;
        Story.RephotoJudged += Hear;
        Expect(await Until(() => Story.WantedPhoto?.Id == old.Id, 10), $"the story asks for {old.Id} ({Story.Next?.Line})");
        var phone = PhoneController.Instance!;
        await GoTo(new AreaTarget("stand", old.StandE, old.StandN, 1));
        await Until(() => Me!.IsOnFloor(), 20);
        await Seconds(2);
        await Settled();
        Expect(Me!.IsOnFloor() && Me.Global.HorizontalDistanceTo(GlobalPos.FromLv95(old.StandE, old.StandN, Me.Global.Alt)) < old.Radius,
            $"a body stands there and does not slide off ({Me.Global})");

        // every part of the circle must see the target, or a player lined up in it is refused for no reason to be seen
        var map = RewardService.Instance!.Map;
        int blocked = 0, unknown = 0, asked = 0;
        for (int ring = 0; ring <= 2 && !Permissions.Online; ring++)
            for (int i = 0; i < (ring == 0 ? 1 : 12); i++)
            {
                double a = i * Math.PI / 6, r = old.Radius * 0.49 * ring, e = old.StandE + r * Math.Sin(a), n = old.StandN + r * Math.Cos(a);
                var from = GlobalPos.FromLv95(e, n, 0);
                var ground = await map.SightGround(from, old.TargetE, old.TargetN);
                asked++;
                if (ground(e, n) is not { } alt) { unknown++; continue; }
                var verdict = Rephoto.Judge(old, from, alt + 1.6f, old.Heading, old.Pitch, old.Fov, ground);
                if (verdict != PhotoVerdict.Taken)
                {
                    blocked++;
                    GD.Print($"{Log} {r:F1} m off towards {i * 30}°: {verdict}");
                }
            }
        Expect(unknown == 0, $"the server has the ground of the whole circle ({unknown} of {asked} unknown)");
        Expect(blocked == 0, $"and sees the target from all of it ({blocked} of {asked} blocked)");

        phone.Open(PhoneScreens.Page.Camera);
        Expect(await Until(() => phone.CameraApp && phone.Screens.Ghost.Photo?.Id == old.Id && phone.GhostAim is { There: true }, 10), $"the camera app shows its ghost ({phone.GhostAim})");
        phone.Screens.SetZoom(Array.IndexOf(OldPhoto.Lenses, old.Zoom));
        await Turn(phone, 9);
        await Settled();
        if (Windowed) GD.Print($"{Log} shot {Shot("real_ghost")}");
        await Turn(phone, 0);
        Expect(await Until(() => phone.GhostAim is { Match: true } && phone.Screens.Ghost.State.Closed > 0.9f, 8), $"lined up, the golden frame closes ({phone.GhostAim})");
        await Settled();
        if (Windowed) GD.Print($"{Log} shot {Shot("real_match")}");
        if (!Windowed) Story.AskRephoto(old.Id, old.Heading, old.Pitch, old.Fov);
        else
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true });
            await Seconds(0.1);
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = false });
        }
        Expect(await Until(() => said != null, 20) && said == PhotoVerdict.Taken, $"the server takes the shot ({said})");
        if (Windowed)
        {
            Expect(phone.Screens.Shown == PhoneScreens.Page.Pair, "then and now opens");
            await Until(() => phone.Screens.PairSplit is > 0.35f and < 0.65f, 8);
            GD.Print($"{Log} shot {Shot("real_reveal")}");
            Expect(await Until(() => phone.Screens.PairSplit < 0.02f, 8) && await Until(() => !phone.Screens.Revealing, 8), "it plays to its end");
            await Seconds(0.5);
            GD.Print($"{Log} shot {Shot("real_pair")}");
        }
        if (!Prologue) Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Arrival), 15), "and the mission is done");
        Story.RephotoJudged -= Hear;
    }
}

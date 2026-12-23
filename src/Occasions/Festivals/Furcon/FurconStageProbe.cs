using System.Globalization;
using Godot;
using UnitSport.Adventure;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconstage</c> (#2342, phase 4): the main stage on a synthetic hotel plan (the interior manager has no built interior in a probe world, so
/// <see cref="FurconInteriors.Override"/> says where the peer stands and the stage's node hangs in a holder placed so the player is at that plan point),
/// on a warped shared clock (<see cref="FurconService.SharedNow"/>): the dance contest (sign-up, the server's order, cheers once a turn, bots at half and
/// never placed, the style score from the dancer's dance state, the prizes and the rosette), the puppet show (timeline poses, curtain, voices, the stamp once
/// a day), the party rig and music, and the end party's fireworks hour. <c>--furconphoto</c> with it takes a picture instead (<c>--pscene show|contest|party</c>, <c>--ptwice</c> a second 0.6 s later).
/// </summary>
public partial class FurconStageProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--furconstage");

    private readonly Func<FootPlayer?> _me;
    private InteriorLayout _hotel = null!;
    private Node3D _holder = null!;
    private StageGeo _geo;
    private int _floor, _roomIdx;
    private double _fake = 5000;

    public FurconStageProbe(ItemController items, Func<FootPlayer?> me) : base(items, "furconstage", "", "furcon/stage_") => _me = me;
    public FurconStageProbe() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        FurconBots.Cap = 0;   // the convention's own checks run without the crowd (its bots have their own: --furconbots)
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        await Until(() => Me is { } me && me.IsOnFloor(), 120);
        if (CmdArgs.Has("--furconphoto")) await Photo();
        else await Check();
        FurconService.SharedNow = () => ClockSync.ServerNow;
        FurconInteriors.Override = null;
        await Finish(0);
    }

    private static double CmdDouble(string flag, double fallback) =>
        CmdArgs.Value(flag) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

    private int Count(ItemId id)
    {
        int n = 0;
        for (int i = 0; i < Inventory.Size; i++) if (_items.Inventory[i].Id == id) n += _items.Inventory[i].Count;
        return n;
    }

    /// <summary>The player stands at a plan point of the ballroom: the holder moves so that point is under them, and the override says so.</summary>
    private void StandAt((float X, float Z) p)
    {
        float fy = _hotel.FloorY(_floor);
        _holder.Position = Me!.GlobalPosition - new Vector3(p.X, fy, p.Z);
        var at = new InsideAt(_hotel, _floor, _roomIdx, new Vector3(p.X, fy + 0.9f, p.Z));
        FurconInteriors.Override = _ => at;
    }

    private (float X, float Z) Apron => _geo.ToPlan(0, _geo.Depth / 2 + 1.5f);

    private bool Setup(out FurconStage? stage)
    {
        stage = null;
        // --pturned: the real hotel's room, its stage at an end and facing along it
        _hotel = CmdArgs.Has("--pturned") ? InteriorGenerator.BallroomAlone(22.5f, 11.1f, 6.72f) : FurconInsideProbe.Synthetic(Landmarks.Con[0], 50, 32, 21)!;
        if (_hotel == null || ConPlaces.StageOf(_hotel) is not { } s) { Fail("the hotel's plan has no stage"); return false; }
        _geo = s.Geo;
        _floor = s.Floor;
        _roomIdx = _hotel.Floors[s.Floor].Rooms.IndexOf(s.Room);
        FurconInteriors.Planned(_hotel);
        _holder = new Node3D { Name = "StageHolder" };
        AddChild(_holder);
        stage = FurconStage.AddTo(_holder, _hotel);
        FurconService.SharedNow = () => _fake;
        return stage != null;
    }

    private void Warp(double seconds) => _fake += seconds;

    /// <summary>Steps the authority's judging once a (shared-clock) second for <paramref name="seconds"/> seconds.</summary>
    private void Run(FurconService svc, int seconds, Action? each = null)
    {
        for (int i = 0; i < seconds; i++)
        {
            Warp(1);
            each?.Invoke();
            svc.InsideStep(1);
        }
    }

    /// <summary>
    /// The puppets' window can be seen by someone standing on the floor 6 m before the stage: the booth is drawn, and nothing of the plan (the room's walls, the
    /// backdrop at the deck's back) is between their eyes and either puppet's place in it.
    /// </summary>
    private static bool ShowInSight(FurconStage stage, out string why)
    {
        why = "in sight";
        if (stage.FindChild("PuppetBooth", true, false) is not Node3D { } booth || !booth.IsVisibleInTree()) { why = "no booth drawn"; return false; }
        var g = stage.Geo;
        foreach (string slot in new[] { "MurmelSlot", "ZottelSlot" })
        {
            var at = stage.ToLocal(((Node3D)booth.FindChild(slot, true, false)).GlobalPosition);
            var (lx, lz) = g.ToLocal(at.X, at.Z);
            // on the deck, before the backdrop (its cloth stands 8 cm off the back edge)
            if (Math.Abs(lx) > g.Across / 2 || lz < -g.Depth / 2 + 0.08f || lz > g.Depth / 2) { why = FormattableString.Invariant($"{slot} is {lx:F1} across, {lz:F1} out on a stage of {g.Across:F1} x {g.Depth:F1} m"); return false; }
            if (!stage.InRoom(stage.ToGlobal(new Vector3(at.X, at.Y - 1f, at.Z)))) { why = FormattableString.Invariant($"{slot} at plan {at.X:F1}, {at.Z:F1} is behind the room's wall"); return false; }
        }
        return true;
    }

    /// <summary>
    /// What is wrong with the party's dimming film against the room as it is drawn, or null: looked at straight on every 0.4 m of every wall (and the floor and ceiling
    /// along the room's middle line), its front must be before the drawn wall, by 8 mm at least (nearer they flicker), and nowhere before a doorway or a window. Its walls
    /// stood 3 cm inside the room's lines and the drawn ones 6: they hid it and the room stayed bright (22 Dec 2026).
    /// </summary>
    private static string? FilmWrong(FurconStage stage, InteriorLayout plan, out int looks)
    {
        looks = 0;
        var (_, f, room) = ConPlaces.StageOf(plan)!.Value;
        if (stage.Veil.MaterialOverride is not StandardMaterial3D { CullMode: BaseMaterial3D.CullModeEnum.Back, RenderPriority: < -1 }) return "the film is not drawn from inside only and before the labels";
        var film = stage.Veil.Mesh.GetFaces().Select(v => stage.Veil.Transform * v).ToArray();
        var drawn = InteriorMeshBuilder.Build(plan).Vertices;
        float y0 = plan.FloorY(f), clear = plan.ClearOf(room);
        // the faces met along a ray within reach, nearest first: only their fronts (wound clockwise as seen), or both sides, as the rooms are drawn
        static List<float> Fronts(Vector3[] tris, Vector3 from, Vector3 dir, float reach, bool bothSides = false)
        {
            var hits = new List<float>();
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                Vector3 a = tris[i], b = tris[i + 1], c = tris[i + 2];
                if (!bothSides && (b - a).Cross(c - a).Dot(dir) <= 0) continue;
                var hit = Geometry3D.RayIntersectsTriangle(from, dir, a, b, c);
                if (hit.VariantType == Variant.Type.Vector3 && (hit.AsVector3() - from).Dot(dir) is var d && d <= reach && !hits.Any(x => Math.Abs(x - d) < 1e-4f)) hits.Add(d);
            }
            hits.Sort();
            return hits;
        }
        string? Look(Vector3 from, Vector3 dir, float reach, bool open)
        {
            var veil = Fronts(film, from, dir, reach);
            string at = FormattableString.Invariant($"{from.X:F1}, {from.Y - y0:F1} up, {from.Z:F1}");
            if (open) return veil.Count == 0 ? null : $"the film hides an opening at {at}";
            var wall = Fronts(drawn, from, dir, reach, bothSides: true);
            if (wall.Count == 0) return $"no wall drawn at {at}";
            if (veil.Count != 1) return $"{veil.Count} films before the wall at {at}";
            return veil[0] < wall[^1] - 0.008f ? null : FormattableString.Invariant($"the film is {(veil[0] - wall[^1]) * 1000:F0} mm behind the wall at {at}");
        }
        var corners = room.Corners();
        const float back = 0.2f;   // from this far inside the room's line out to the line itself: the wall drawn is the last front met
        for (int k = 0; k < corners.Length; k++)
        {
            Vector2 p0 = corners[k], p1 = corners[(k + 1) % corners.Length];
            var dir = (p1 - p0).Normalized();
            var outward = new Vector2(dir.Y, -dir.X);
            var cuts = room.Openings.Select(o => (O: o, room.WallFrame(o).At)).Where(x => RoomShapes.SegmentDistance(p0, p1, x.At) < 0.03f).ToList();
            for (float u = 0.25f; u < p0.DistanceTo(p1) - 0.2f; u += 0.4f)
                for (float y = 0.15f; y < clear - 0.1f; y += 0.4f)
                {
                    // how far inside an opening the look goes (negative beside it); on its very edge neither answer is asked for
                    float Within(OpeningPlan o, Vector2 at) => Math.Min(o.Width / 2 - Math.Abs((at - p0).Dot(dir) - u), Math.Min(y - o.Bottom, o.Top - y));
                    float inside = cuts.Count == 0 ? -1 : cuts.Max(x => Within(x.O, x.At));
                    if (Math.Abs(inside) < 0.03f) continue;
                    var eye = p0 + dir * u - outward * back;
                    looks++;
                    if (Look(new Vector3(eye.X, y0 + y, eye.Y), new Vector3(outward.X, 0, outward.Y), back, inside > 0) is { } wrong) return wrong;
                }
        }
        for (float t = 0.05f; t < 1; t += 0.05f)
            foreach (float up in new[] { -1f, 1f })
            {
                looks++;
                var from = new Vector3(Mathf.Lerp(room.X0, room.X1, t), up < 0 ? y0 + 0.1f : y0 + clear - 0.1f, (room.Z0 + room.Z1) / 2 + 0.013f);
                if (Fronts(film, from, new Vector3(0, up, 0), 0.1f).Count != 1) return FormattableString.Invariant($"no film on the {(up < 0 ? "floor" : "ceiling")} at {from.X:F1}, {from.Z:F1}");
            }
        return null;
    }

    /// <summary><c>--plightcost</c>: the GPU's time for a frame with the four beams' lights on and off, in turns (medians: another program may have the card too).</summary>
    private async Task LightCost(FurconStage stage)
    {
        var vp = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(vp, true);
        var lights = stage.FindChildren("Light", "SpotLight3D", true, false).OfType<SpotLight3D>().ToList();
        var ms = new[] { new List<double>(), new List<double>() };
        for (int k = 0; k < 12; k++)
        {
            foreach (var l in lights) l.Visible = k % 2 == 0;
            for (int i = 0; i < 70; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (i >= 10) ms[k % 2].Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp));
            }
        }
        foreach (var l in lights) l.Visible = true;
        double Median(List<double> v) { v.Sort(); return v[v.Count / 2]; }
        GD.Print(FormattableString.Invariant($"{Log} GPU a frame, median: {Median(ms[0]):F2} ms with the {lights.Count} beams' lights, {Median(ms[1]):F2} ms without"));
    }

    // ---- the check ------------------------------------------------------------------------------------

    private async Task Check()
    {
        const long Peer = AdventureService.LocalPeer;
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null, 60)) { Fail("the convention is not running"); return; }
        var svc = FurconService.Instance!;
        var om = OccasionManager.Instance!;
        var me = Me!;
        long bot1 = PlayerReplication.BotId(1), bot2 = PlayerReplication.BotId(2);
        var prev = svc.BodyOf;
        svc.BodyOf = p => PlayerReplication.IsBotId(p) ? me : prev?.Invoke(p);
        string suitBefore = GameSettings.Current.FursuitCode ?? "";
        GameSettings.Current.FursuitCode = Avatar.Fursuits.Presets[0].Suit.Encode();
        me.FursuitCode = GameSettings.Current.FursuitCode;
        if (!Setup(out var stage)) return;
        Expect(_geo.Across >= 4 && _geo.Depth >= 3 && _geo.Height > 0.3f, $"the plan's stage is {_geo.Across:F1} x {_geo.Depth:F1} m, {_geo.Height:F2} m high, facing turn {_geo.Turns}");
        Expect(stage!.LightsOn == false && stage.CurtainOpen == 0, "the stage starts dark with the curtain shut");
        // in the built hotel the stage goes with its room (RoomSight), the stage at the back wall as here and at an end as in the real ballroom
        foreach (var plan in new[] { _hotel, InteriorGenerator.BallroomAlone(22.5f, 11.1f, 6.72f)! })
        {
            var built = InteriorNode.Create(plan, InteriorMeshBuilder.Build(plan), Styles.StyleKit.Material(Styles.MaterialRole.Interior), Transform3D.Identity);
            AddChild(built);
            var at = ConPlaces.StageOf(plan)!.Value;
            var its = built.FindChildren("*", "Node3D", true, false).OfType<FurconStage>().SingleOrDefault();
            var dj = built.FindChildren("*", "Node3D", true, false).OfType<FurconHost>().FirstOrDefault(h => h.Piece.Type == FurnitureType.DjBooth);
            var content = built.Sight?.ContentOf(at.Floor, plan.Floors[at.Floor].Rooms.IndexOf(at.Room));
            Expect(content != null && its != null && content.IsAncestorOf(its) && (dj == null || content.IsAncestorOf(dj)), $"the stage, turned {at.Geo.Turns}, hangs under the ballroom{(dj != null ? ", the DJ too" : "")}: behind shut doors neither is drawn");
            built.Free();
        }
        FurconStage.Restore(stage);

        Expect(await Until(() => CdLibrary.Instance is { RatBeatId: >= 0 }, 90), "the rat beat is burnt: the ballroom has a song");

        // ---- Saturday 15:30: the contest -------------------------------------------------------------------
        om.OverrideDate(new DateOnly(2027, 10, 30));
        Expect(await Until(() => svc.Running?.Day == 4, 15), "day 4");
        svc.Hour = () => 15.5;
        svc.Tick();
        Expect(svc.State.Now.Any(i => i.Activity == FurconActivity.DanceContest), "15:30 on day 4: the dance contest is on");
        FurconInteriors.Override = null;
        Expect(svc.ServeContestSignUp(Peer) is { } outside && outside.Contains("ballroom"), "outside the ballroom nobody signs up");
        StandAt(Apron);
        var stand = stage.StandAt;
        StandAt((stand.X + 0.5f, stand.Z));
        await Seconds(0.3);
        Expect(await Until(() => FurconStage.InteractionFor(me) is { } i && i.Text.Contains("Sign up"), 5), $"E at the stand offers to sign up ({FurconStage.InteractionFor(me)?.Text})");
        Expect(FurconStage.TryUse(me) && svc.Contest.Phase == ContestPhase.SignUp && svc.Contest.SignedUp, "E signs the player up: the round's sign-ups are open");
        Expect(svc.ServeContestSignUp(Peer) is { }, "a second sign-up is refused");
        Expect(await Until(() => FurconStageHud.Instance?.LineText.Contains("1 entered") == true, 5), $"the HUD counts the entries ({FurconStageHud.Instance?.LineText})");
        Expect(svc.ServeContestSignUp(bot1) == null && svc.ServeContestSignUp(bot2) == null, "two bots enter too");
        Expect(svc.Contest.Peers.Length == 3, "three on the list");
        StandAt(Apron);
        me.DanceId = 0;
        Expect(svc.SongId < 0 && !stage.MusicOn, "no music while the contest waits for its dancers");
        // sign-ups close after 40 s: the server fixes the order
        int turns = 0;
        long lastDancer = 0;
        var dancers = new List<long>();
        double cheerBefore = 0;
        int step = 0;
        while (turns < 3 && step++ < 400)
        {
            Run(svc, 1);
            var c = svc.Contest;
            if (c.Phase == ContestPhase.Turn && c.DancerPeer != lastDancer)
            {
                lastDancer = c.DancerPeer;
                dancers.Add(lastDancer);
                turns++;
                cheerBefore = 0;
                // each turn has a song from its beginning (22 Dec 2026, note 6), long enough for the turn
                await Seconds(0.15);
                Expect(svc.SongId >= 0 && svc.SongStart == c.TurnStart && stage.MusicOn && stage.Speaker!.StartedAt == c.TurnStart && stage.Speaker.Length >= ContestRules.TurnSeconds,
                    FormattableString.Invariant($"turn {turns}: the song starts with it (CD {svc.SongId}, {_fake - svc.SongStart:F1} s in, {stage.Speaker?.Length:F0} s long)"));
            }
            if (c.Phase != ContestPhase.Turn || !c.Cheering(_fake)) continue;
            bool mine = c.DancerPeer == Peer;
            // the dancer dances on the stage with changing moves; the others of the room cheer
            if (mine) me.DanceId = step % 11 < 5 ? 1 : FootPlayer.EmoteDanceBase + 1 + step % 3;
            if (!mine && cheerBefore == 0)
            {
                me.DanceId = 0;
                Expect(FurconStage.InteractionFor(me)?.Text.Contains("Cheer for") == true, "a dancer is on: E offers to cheer");
                Expect(svc.ServeContestCheer(Peer) == null, "the player cheers for the dancer");
                Expect(svc.ServeContestCheer(Peer) is { }, "a second cheer for the same dancer is refused");
                FurconInteriors.Override = null;
                Expect(svc.ServeContestCheer(bot1) is { } outsideCheer && outsideCheer.Contains("ballroom"), "a cheer from outside the ballroom is refused");
                StandAt(Apron);
                cheerBefore = svc.Contest.DancerCheers;
                Expect(await Until(() => FurconStageHud.Instance?.LineText.Contains("Dancing:") == true, 5), $"the HUD names the dancer ({FurconStageHud.Instance?.LineText})");
            }
            if (mine && cheerBefore == 0)
            {
                Expect(svc.ServeContestCheer(Peer) is { } self && self.Contains("yourself"), "nobody cheers for themselves");
                Expect(svc.ServeContestCheer(bot1) == null && svc.ServeContestCheer(bot2) == null, "two bots cheer the player: a bot's cheer is half");
                cheerBefore = svc.Contest.DancerCheers;
                Expect(Math.Abs(cheerBefore - 1.0) < 0.01, $"1.0 cheers from two bots ({cheerBefore})");
                Expect(await Until(() => FurconStageHud.Instance?.LineText.Contains("Your turn") == true, 5), $"the HUD says it is the player's turn ({FurconStageHud.Instance?.LineText})");
                Expect(stage.SpotOn, "the spotlight is on the dancer");
            }
        }
        Expect(dancers.Count == 3 && dancers.Distinct().Count() == 3, $"three turns, each contestant once ({string.Join(",", dancers)})");
        // let the last turn end
        for (int i = 0; i < 60 && svc.Contest.Phase == ContestPhase.Turn; i++) Run(svc, 1);
        Expect(svc.Contest.Phase == ContestPhase.Results, $"the round ends in the results ({svc.Contest.Phase})");
        var res = svc.Contest;
        int meIdx = Array.IndexOf(res.Peers, Peer);
        Expect(meIdx >= 0 && res.Places[meIdx] == 1, $"the player, the only human, takes first place ({string.Join(",", res.Places)})");
        Expect(res.Peers.Select((p, i) => (p, i)).Where(x => PlayerReplication.IsBotId(x.p)).All(x => res.Places[x.i] == 0), "the bots are never placed");
        Expect(await Until(() => FurconStageHud.Instance?.CardText.Contains("results") == true, 5), "the results card is up");
        Expect(Count(ItemId.RosetteGold) == 1 && svc.Rosettes == 1, $"the gold rosette is in the pack ({Count(ItemId.RosetteGold)})");
        Expect(FestivalService.Instance!.BatzenOf(Peer, FurconBrand.Id) >= ContestRules.PlaceBatzen[0], $"and the Batzen came ({FestivalService.Instance.BatzenOf(Peer, FurconBrand.Id)})");
        Expect(svc.RoundsFinished == 1, "one round finished");
        Run(svc, (int)ContestRules.ResultsSeconds + 2);
        Expect(svc.Contest.Phase == ContestPhase.Closed, "the card goes away and the contest is closed again");
        me.DanceId = 0;

        // ---- Friday 20:05: the puppet show ----------------------------------------------------------------------
        om.OverrideDate(new DateOnly(2027, 10, 29));
        Expect(await Until(() => svc.Running?.Day == 3, 15), "day 3");
        svc.Hour = () => 20.1;
        svc.Tick();
        StandAt(_geo.ToPlan(0, _geo.Depth / 2 + 4));
        Run(svc, 1);
        Expect(svc.ShowStart > _fake && svc.ShowStart - _fake <= FurconService.ShowLead + 1, $"the server fixes the show's start a few seconds ahead ({svc.ShowStart - _fake:F0} s)");
        double start = svc.ShowStart;
        _fake = start - 2;
        await Seconds(0.3);
        Expect(ShowInSight(stage, out string shut), $"before the start the booth stands in sight on the deck ({shut})");
        Expect(stage.ShowSeconds < 0 && stage.CurtainOpen == 0, "before the start the curtain is shut");
        _fake = start + 11;
        await Seconds(0.3);
        Expect(stage.PoseOf(Puppet.Zottel) == PuppetTimeline.Of(Puppet.Zottel, 11).Pose && stage.PoseOf(Puppet.Zottel) == PuppetPose.Hop, $"11 s in: Zottel hops ({stage.PoseOf(Puppet.Zottel)})");
        Expect(stage.PoseOf(Puppet.Murmel) == PuppetPose.Sleep && stage.CurtainOpen > 0.99f, $"Murmel sleeps, the curtain is open ({stage.PoseOf(Puppet.Murmel)}, {stage.CurtainOpen:F2})");
        Expect(await Until(() => FurconStageHud.Instance?.SubtitleText.Contains("Zottel") == true, 5), $"the subtitle says who speaks ({FurconStageHud.Instance?.SubtitleText})");
        Expect(ShowInSight(stage, out string open), $"and the booth and both puppets' window are in sight from the floor ({open})");
        // who comes in now sees it as it stands: the room is built for them in the middle of the show, and in the real hotel's the stage faces along the room (22 Dec 2026, note 8)
        foreach (var late in new[] { _hotel, InteriorGenerator.BallroomAlone(22.5f, 11.1f, 6.72f) })
        {
            var holder = new Node3D { Position = Me!.GlobalPosition + Vector3.Up * 60 };
            AddChild(holder);
            var lateStage = FurconStage.AddTo(holder, late)!;
            await Seconds(0.8);
            Expect(ShowInSight(lateStage, out string seen) && lateStage.CurtainOpen > 0.99f, $"a player who comes in during the show sees the booth, the curtain open (stage turned {lateStage.Geo.Turns}: {seen})");
            holder.Free();
        }
        FurconStage.Restore(stage);
        int voices = stage.VoicesPlayed;
        _fake = start + 25;
        await Seconds(0.3);
        Expect(stage.PoseOf(Puppet.Murmel) == PuppetPose.Cheer && stage.VoicesPlayed > voices, $"25 s in: Murmel cheers and a line was voiced ({stage.PoseOf(Puppet.Murmel)}, {stage.VoicesPlayed} voices)");
        _fake = start + PuppetTimeline.Duration - 1;
        await Seconds(0.3);
        Expect(stage.CurtainOpen < 0.5f && stage.PoseOf(Puppet.Murmel) == PuppetPose.Hidden, "at the end the puppets are down and the curtain closing");
        // the watching: the player stayed in the ballroom the whole show
        double before = FestivalService.Instance!.BatzenOf(Peer, FurconBrand.Id);
        _fake = start;
        Run(svc, (int)PuppetTimeline.Duration + 2);
        Expect(svc.ShowsFinished >= 1 && svc.ShowStamps == 1, $"watched to the end: the show's stamp ({svc.ShowStamps})");
        Expect(FestivalService.Instance.BatzenOf(Peer, FurconBrand.Id) - before == FurconService.ShowBatzen, $"+{FurconService.ShowBatzen} Batzen ({FestivalService.Instance.BatzenOf(Peer, FurconBrand.Id) - before})");
        await Seconds(0.3);
        Expect(ShowInSight(stage, out string after), $"after the show the booth stays for the next one ({after})");
        // a second show the same day: no second stamp
        Run(svc, (int)(FurconService.ShowBreak + FurconService.ShowLead) + 2);
        Run(svc, (int)PuppetTimeline.Duration + 5);
        Expect(svc.ShowsFinished >= 2 && svc.ShowStamps == 1, $"a second show gives no second stamp on the same day ({svc.ShowsFinished} shows, {svc.ShowStamps} stamps)");
        // the item ends: no new show
        svc.Hour = () => 22;
        svc.Tick();
        Run(svc, (int)(PuppetTimeline.Duration + FurconService.ShowBreak + 20));
        Expect(svc.ShowStart == 0, "after the item no show is on the books");
        await Seconds(0.4);
        Expect(!ShowInSight(stage, out _), "and the booth is off the stage");

        // ---- the parties ----------------------------------------------------------------------------------------
        om.OverrideDate(new DateOnly(2027, 10, 28));
        Expect(await Until(() => svc.Running?.Day == 2, 15), "day 2");
        svc.Hour = () => 12;
        svc.Tick();
        await Seconds(0.3);
        Expect(!stage.LightsOn && !stage.MusicOn, "at noon the rig is dark and the speaker silent");
        svc.Hour = () => 22;
        svc.Tick();
        Expect(svc.State.Now.Any(i => i.Activity == FurconActivity.Party), "22:00 on day 2: the dance party");
        Expect(await Until(() => stage.LightsOn, 5), "the light rig comes on");
        svc.InsideStep(1);
        Expect(svc.SongId >= 0 && svc.SongStart == _fake && !svc.QueueSong(svc.SongId) && !svc.QueueSong(-5) && !svc.QueueSong(9999), "the party's song starts from its beginning; the one that is on, a personal and an unknown CD are not queued");
        // the beams sweep the floor before the stage, and visibly (playtest of 18 Dec 2026, note 1): every head's spot lands out over the floor, past the
        // stage's front edge, and moves more than 1.2 m in a sweep there and back (four beats, 1.8 s, read every 0.3 s: where in it the clock stands does not matter)
        var front = _geo.Depth / 2;
        var spots = new List<List<Vector3?>>();
        for (int k = 0; k < 7; k++)
        {
            if (k > 0) Warp(0.3);
            await Seconds(0.1);
            spots.Add(Enumerable.Range(0, 4).Select(stage.BeamOnFloor).ToList());
        }
        float Out(Vector3 w) { var l = stage.ToLocal(w); return new Vector2(l.X - _geo.X, l.Z - _geo.Z).Rotated(_geo.Turns * Mathf.Pi / 2).Y; }
        var all = spots.SelectMany(x => x).ToList();
        // the light stays in the room (22 Dec 2026, note 1: "light spot go through walls"): a minute of the sweep, here and in a room of the real one's size
        foreach (var plan in new[] { _hotel, InteriorGenerator.BallroomAlone(22.5f, 11.1f, 6.72f) })
        {
            var holder = new Node3D { Position = Me!.GlobalPosition + Vector3.Up * 60 };
            AddChild(holder);
            var rig = FurconStage.AddTo(holder, plan)!;
            string? leak = null;
            int looks = 0;
            for (double from = _fake; _fake < from + 60 && leak == null; Warp(0.27)) { rig._Process(0.02); leak = rig.Leaks(); looks++; }
            Expect(leak == null && rig.LightsOn, $"each beam, its light and its pool are one and in the ballroom, {looks} looks (stage turned {rig.Geo.Turns}): {leak ?? "none out"}");
            string? film = FilmWrong(rig, plan, out int filmLooks);
            Expect(film == null && rig.Veil.IsVisibleInTree(), $"the party's film dims every wall, the floor and the ceiling, and no doorway or window, {filmLooks} looks (stage turned {rig.Geo.Turns}): {film ?? "none missed"}");
            holder.Free();
        }
        FurconStage.Restore(stage);
        Expect(all.All(p => p is { } w && Out(w) > front + 0.5f),
            $"every beam lands on the floor before the stage ({string.Join(" ", all.Select(p => p is { } w ? Out(w).ToString("F1", CultureInfo.InvariantCulture) : "none"))} m out, the front at {front:F1})");
        var moved = Enumerable.Range(0, 4).Select(h =>
        {
            var at = spots.Select(x => x[h] ?? Vector3.Zero).ToList();
            return at.Max(a => at.Max(b => a.DistanceTo(b)));
        }).ToList();
        Expect(moved.All(m => m > 1.2f), $"the beams' spots sweep the floor ({string.Join(" ", moved.Select(m => m.ToString("F1", CultureInfo.InvariantCulture)))} m in a sweep of 1.8 s)");
        Expect(await Until(() => stage.MusicOn, 5), "and the music plays");
        // from the DJ booth beside the stage (its place on the stage node: the speaker itself is top level and moves to where it is heard from), at full volume over the whole room, and danceable in its far corner (note 2)
        var sp = stage.Speaker!;
        var booth = _hotel.Furniture.FirstOrDefault(p => p.Floor == _floor && p.Type == FurnitureType.DjBooth && _hotel.Floors[_floor].Rooms[_roomIdx].Holds(p.X, p.Z));
        var room = _hotel.Floors[_floor].Rooms[_roomIdx];
        Expect(booth != null && new Vector2(sp.SourceOffset.X - booth.X, sp.SourceOffset.Z - booth.Z).Length() < 0.1f, FormattableString.Invariant($"the music comes from the DJ booth (speaker at {sp.SourceOffset.X:F1}, {sp.SourceOffset.Z:F1} in the plan, booth {(booth == null ? "none" : $"at {booth.X:F1}, {booth.Z:F1}")})"));
        float half = new Vector2(room.X1 - room.X0, room.Z1 - room.Z0).Length() / 2;
        Expect(sp.UnitSize >= half - 0.01f && sp.MaxDistance > 2 * half, FormattableString.Invariant($"it fills the room: full volume within {sp.UnitSize:F1} m (half the room's diagonal {half:F1}), heard to {sp.MaxDistance:F0} m"));
        var corner = stage.ToGlobal(new Vector3(room.X0 + 0.6f, _hotel.FloorY(_floor) + 0.9f, room.Z0 + 0.6f));
        var far = stage.ToGlobal(new Vector3(room.X1 - 0.6f, _hotel.FloorY(_floor) + 0.9f, room.Z1 - 0.6f));
        var farther = corner.DistanceTo(sp.GlobalPosition) > far.DistanceTo(sp.GlobalPosition) ? corner : far;
        Expect(stage.Music(farther, 1f) != null, FormattableString.Invariant($"the room's far corner ({farther.DistanceTo(sp.GlobalPosition):F1} m from the speaker) dances to it"));
        svc.Hour = () => 12;
        svc.Tick();
        svc.InsideStep(1);
        Expect(await Until(() => !stage.LightsOn && !stage.MusicOn, 5) && !stage.Veil.Visible, "after the party: dark and silent again, the film gone");

        // ---- the end party's fireworks -----------------------------------------------------------------------------
        om.OverrideDate(new DateOnly(2027, 10, 31));
        Expect(await Until(() => svc.Running?.Day == 5, 15), "day 5");
        var fest = FestivalService.Instance!;
        fest.Hour = () => 1.5;
        await Seconds(6.5);   // the festival service reads the clock every 5 s: it must have seen 01:30 before 02:10
        Expect(fest.RunningOf(FurconBrand.Id)?.ShowStart == 0, "at 01:30 on the last night no show is on the books");
        fest.Hour = () => 2.1;
        Expect(await Until(() => fest.RunningOf(FurconBrand.Id)?.ShowStart > 0, 30), "crossing 02:00 the server puts the fireworks on the books");

        GameSettings.Current.FursuitCode = suitBefore;
        me.FursuitCode = suitBefore;
        svc.BodyOf = prev;
    }

    // ---- the pictures ------------------------------------------------------------------------------------------

    /// <summary>
    /// The party's other eyes (<c>--pfrom</c>), every room door open: <c>corridor</c> 2.5 m outside the ballroom's first doorway looking in, <c>doorway</c> 4 m before
    /// it inside looking out, <c>exit</c> the same from nearer and higher, <c>window</c> 4 m before the first window.
    /// </summary>
    private void LookFrom(string from, Node3D built)
    {
        RoomSight.ShowAll = true;
        foreach (var leaf in built.FindChildren("*", "Node3D", true, false).OfType<DoorLeaf>()) leaf.SetSwing(1f);
        var r = _hotel.Floors[_floor].Rooms[_roomIdx];
        var o = r.Openings.FirstOrDefault(o => from == "window" ? o.Kind == OpeningKind.Window : o.Kind is OpeningKind.Door or OpeningKind.Arch && o.Other >= 0);
        if (o == null) { Fail($"the ballroom has no {from}"); return; }
        var (w, outward, _) = r.WallFrame(o);
        float back = from == "corridor" ? 2.5f : from == "exit" ? -2.5f : -4f, look = from == "exit" ? 2.6f : 1.5f;
        var eye = (X: w.X + outward.X * back, Z: w.Y + outward.Y * back);
        var at = (X: w.X - outward.X * back, Z: w.Y - outward.Y * back);
        StandAt(eye);
        var d = new Vector3(at.X - eye.X, look - 1.7f, at.Z - eye.Z);
        Me!.LookYaw = Mathf.Atan2(-d.X, -d.Z);
        Me.LookPitch = Mathf.Atan2(d.Y, new Vector2(d.X, d.Z).Length());
    }

    private async Task Photo()
    {
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null, 60)) { Fail("no convention"); return; }
        var svc = FurconService.Instance!;
        var om = OccasionManager.Instance!;
        var me = Me!;
        string scene = CmdArgs.Value("--pscene") ?? "show";
        long bot1 = PlayerReplication.BotId(1);
        var prev = svc.BodyOf;
        svc.BodyOf = p => PlayerReplication.IsBotId(p) ? me : prev?.Invoke(p);
        GameSettings.Current.FursuitCode = Avatar.Fursuits.Presets[0].Suit.Encode();
        me.FursuitCode = GameSettings.Current.FursuitCode;
        if (!Setup(out var stage)) return;
        // the hotel's real generated interior (walls, ceiling, stage, floor) round the stage, with no collision: the player stands on the world's ground at the same height
        var room = InteriorNode.Create(_hotel, InteriorMeshBuilder.Build(_hotel), Styles.StyleKit.Material(Styles.MaterialRole.Interior), Transform3D.Identity);
        foreach (var body in room.FindChildren("*", "CollisionObject3D", true, false).OfType<CollisionObject3D>()) { body.CollisionLayer = 0; body.CollisionMask = 0; }
        _holder.AddChild(room);
        // the built room brings a stage of its own: one is enough (two films dimmed the picture twice)
        foreach (var second in room.FindChildren("*", "Node3D", true, false).OfType<FurconStage>().ToList()) second.Free();
        FurconStage.Restore(stage!);
        _holder.AddChild(new OmniLight3D { Position = new Vector3(_geo.X, _hotel.FloorY(_floor) + 3f, _geo.Z), OmniRange = 14, LightEnergy = 1.6f, ShadowEnabled = false });
        if (scene == "show")
        {
            om.OverrideDate(new DateOnly(2027, 10, 29));
            await Until(() => svc.Running?.Day == 3, 15);
            svc.Hour = () => 20.1;
            svc.Tick();
            StandAt(_geo.ToPlan(0, _geo.Depth / 2 + (float)CmdDouble("--pdist", 4.5)));
            Run(svc, 1);
            _fake = svc.ShowStart + CmdDouble("--pt", 36);
            me.Visible = false;
            var (bx, bz) = _geo.Booth;
            var eye = _geo.ToPlan(0, _geo.Depth / 2 + (float)CmdDouble("--pdist", 4.5));
            var d = new Vector3(bx - eye.X, _geo.Height + 1.4f - 1.7f, bz - eye.Z);
            me.LookYaw = Mathf.Atan2(-d.X, -d.Z);
            me.LookPitch = Mathf.Atan2(d.Y, new Vector2(d.X, d.Z).Length());
        }
        else if (scene == "party")
        {
            // a party night from the dance floor's far side, looking at the stage: the beams and their spots on the floor (two shots 0.6 s apart with --ptwice)
            om.OverrideDate(new DateOnly(2027, 10, 28));
            await Until(() => svc.Running?.Day == 2, 15);
            svc.Hour = () => 22;
            svc.Tick();
            var eye = _geo.ToPlan(0, _geo.Depth / 2 + (float)CmdDouble("--pdist", 9));
            StandAt(eye);
            me.Visible = false;
            var d = new Vector3(_geo.X - eye.X, _geo.Height + 1.0f - 1.7f, _geo.Z - eye.Z);
            me.LookYaw = Mathf.Atan2(-d.X, -d.Z);
            me.LookPitch = Mathf.Atan2(d.Y, new Vector2(d.X, d.Z).Length()) - 0.12f;
            _fake = 5000 + CmdDouble("--pt", 0);
            if (CmdArgs.Value("--pfrom") is { } from) LookFrom(from, room);
        }
        else
        {
            om.OverrideDate(new DateOnly(2027, 10, 30));
            await Until(() => svc.Running?.Day == 4, 15);
            svc.Hour = () => 15.5;
            svc.Tick();
            StandAt(Apron);
            svc.ServeContestSignUp(AdventureService.LocalPeer);
            svc.ServeContestSignUp(bot1);
            Run(svc, (int)ContestRules.SignUpSeconds + 1);
            for (int i = 0; i < 90 && svc.Contest.DancerPeer != AdventureService.LocalPeer; i++) Run(svc, 1);
            Run(svc, 8, () => me.DanceId = FootPlayer.EmoteDanceBase + FurconBotRules.DanceEmotes[0]);
            svc.ServeContestCheer(bot1);
            me.DebugThirdPerson(true);
            var toStage = _geo.ToPlan(0, 0);
            var a = Apron;
            me.LookYaw = Mathf.Atan2(-(toStage.X - a.X), -(toStage.Z - a.Z));
            me.LookPitch = -0.12f;
        }
        await Seconds(3);
        // the HUD is hidden but for the contest line with --pstagehud
        foreach (var layer in GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>())
            if (layer != FurconStageHud.Instance || !CmdArgs.Has("--pstagehud")) layer.Visible = false;
        await Seconds(0.2);
        GD.Print($"{Log} shot {Shot(CmdArgs.Value("--pname") ?? scene)}");
        if (CmdArgs.Has("--plightcost")) await LightCost(stage!);
        if (CmdArgs.Has("--ptwice"))
        {
            Warp(0.6);
            await Seconds(0.2);
            GD.Print($"{Log} shot {Shot((CmdArgs.Value("--pname") ?? scene) + "_b")}");
        }
    }

}

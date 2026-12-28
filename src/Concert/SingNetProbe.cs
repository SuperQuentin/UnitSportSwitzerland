using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--singnet A|B|C</c> with <c>--connect</c> and <c>--concert 5</c> (driven by <c>tools/singnetcheck.sh</c>, #2501): two real peers at a stage.
/// Nothing but the replicated state crosses: every peer holds the same sung song on its own rig (<see cref="ConcertMusic.Forced"/>, a made-up CD
/// whose vocal is always sung, from A's announced start on the shared clock) and works the guest out for itself.
/// <list type="bullet">
/// <item>A stands on the deck, with a held item, and holds Sing. B, in the audience, must see A's <c>SingingAlong</c>, the microphone out
/// with its grille at A's mouth, A's held item not drawn, the lips moving; and B's own rig must pick A as the guest, the attention rising to 1,
/// the follow spot lit and on A's chest, the lead turned to A. A's and B's rigs must agree (attention, A's place on the stage, the spot's aim and
/// light, the lead's body, head and eyes) within the tolerances below, which are what a rate-limited turn does in the 0.3 s a chat line takes.</item>
/// <item>A swaps to a special move (Spin jump) for a few seconds: the microphone is put away, the item stays hidden, the guest is kept; then
/// back to Sing: the microphone comes back.</item>
/// <item>A stops: the microphone goes, the item returns, and the attention and the spot let go on both.</item>
/// <item>A sings again and C joins while it does: C finds the singer, the microphone, the guest and the spot as B did.</item>
/// </list>
/// </summary>
public partial class SingNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--singnet");

    public SingNetProbe(ItemController items) : base(items, "singnet", "SN", "singnet_") { }
    public SingNetProbe() : this(null!) { }

    protected override void Fail(string why) => Expect(false, why);

    // what two rigs may differ by: the attention eases the same way on both (a smoothstep of a linear ramp), the guest's place is a replicated
    // position eased at 4/s, the lead's turn is rate-limited (body 0.7 rad/s, head 2.4 rad/s) and a chat line is up to 0.3 s late
    private const float AttentionTol = 0.06f, PlaceTol = 0.45f, AimTolDeg = 4f, EnergyTol = 0.6f, BodyTolDeg = 8f, HeadTolDeg = 12f, EyeTol = 0.3f;

    private ConcertRig? _rig;
    private CdInfo? _cd;
    private double _base = double.NaN;
    private static readonly int SpinJump = HumanMeshBuilder.EmoteIndex("Spin jump");

    public override void _Process(double delta)
    {
        // every peer holds the same moment of the same made-up song: 10 s in when A said go
        if (_rig != null && IsInstanceValid(_rig) && _cd != null && !double.IsNaN(_base))
            _rig.Music.Forced = (_cd, 10 + Net.ClockSync.ServerNow - _base);
        Sample();
    }

    /// <summary>This peer's state, frame by frame, against the song's time: what another peer's reading is set against, at its own moment.</summary>
    private readonly List<(double T, float[] State, bool Settled)> _history = new();
    private double _settledSince = double.NaN;
    /// <summary>How long after the attention is full and the lead on their plan the turn has arrived, s: the body's longest swing is 2.44 rad at 0.7 rad/s.</summary>
    private const double SettleSeconds = 4;

    private void Sample()
    {
        if (_rig == null || !IsInstanceValid(_rig) || double.IsNaN(_base) || _rig.FollowLamp == null || _rig.Cameras.Performers is not { Lead: not null } performers) return;
        double t = Net.ClockSync.ServerNow - _base;
        // a lead walking back to their plan (a late look) is on their way, not there yet
        if (_rig.Guest.Attention < 0.99f || performers.Blocking is StageCatchUp) _settledSince = double.NaN;
        else if (double.IsNaN(_settledSince)) _settledSince = t;
        _history.Add((t, Parse(State()), t - _settledSince >= SettleSeconds));
    }

    /// <summary>This peer's state at song time <paramref name="t"/>; null when it was not settled then, or has no frame by it.</summary>
    private float[]? StateAt(double t)
    {
        for (int i = _history.Count - 1; i > 0; i--)
        {
            if (_history[i - 1].T > t) continue;
            var (a, b) = (_history[i - 1], _history[i]);
            if (b.T < t || !a.Settled || !b.Settled) return null;
            float q = (float)((t - a.T) / Math.Max(1e-6, b.T - a.T));
            return a.State.Zip(b.State, (x, y) => x + (y - x) * q).ToArray();
        }
        return null;
    }

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150)) { await Finish(0); return; }
        if (!await Until(() => ConcertRig.Live.Values.FirstOrDefault() is { Plan: not null } rig && (_rig = rig) != null, 60)) { Fail("no concert rig"); await Finish(0); return; }
        _cd = Song();
        CdLibrary.Instance?.AddForCheck(_cd);
        if (_role == "A") await RunA(Me!); else if (_role == "B") await RunB(Me!); else await RunC(Me!);
        await Finish(2.0);
    }

    /// <summary>A made-up CD (id 7777) whose vocal is sung all the way through, its mouth opening and closing on a syllable every quarter second.</summary>
    private static CdInfo Song()
    {
        int n = CdAnalysis.EnvRate * 2000;
        var voc = new byte[n * VocalAnalyzer.FrameBytes];
        for (int i = 0; i < n; i++)
        {
            int o = i * VocalAnalyzer.FrameBytes;
            voc[o] = 220;
            voc[o + 1] = (byte)(i % 5 == 0 ? 255 : 0);
            voc[o + 2] = 128;
            voc[o + 3] = 60;
            voc[o + 4] = (byte)(128 + 120 * Math.Sin(i * 0.6));
        }
        var an = new CdAnalysis { Version = CdAnalysis.CurrentVersion, Vocal = Convert.ToBase64String(voc) };
        return new CdInfo(7777, "Sing along net check", 2000f, 120f, 0f, MusicStyle.Pop, 0.6f, Analysis: an);
    }

    private StagePlan Plan => _rig!.Plan!;

    /// <summary>A place on the stage, in the world: x across, up over the deck or the floor, z towards the audience.</summary>
    private Vector3 OnStage(float x, float z, bool deck) => _rig!.ToGlobal(Plan.StagePoint(x, deck ? Plan.Event.DeckHeight + 0.05f : _rig.FloorTop + 0.1f, z));

    private float LeadZ => Plan.Round ? 0f : -Plan.Event.Depth * 0.35f;

    private void Teleport(FootPlayer me, Vector3 at, float yaw)
    {
        me.GlobalPosition = at;
        me.Velocity = Vector3.Zero;
        me.LookYaw = yaw;
    }

    private static float Yaw(Vector3 v) => Mathf.Atan2(-v.X, -v.Z);

    /// <summary>A's copy here: of the other players' (B and C stand in the audience), the one on the deck.</summary>
    private FootPlayer? Copy()
    {
        FootPlayer? best = null;
        foreach (var node in GetTree().GetNodesInGroup(FootPlayer.Group))
            if (node is FootPlayer p && p != Me && !p.IsMultiplayerAuthority() && (best == null || p.GlobalPosition.Y > best.GlobalPosition.Y)) best = p;
        return best;
    }

    /// <summary>Whether any mesh of a player's held item is drawn.</summary>
    private static bool HeldShown(Node? n)
    {
        if (n == null) return false;
        foreach (var c in n.GetChildren())
            if (c is MeshInstance3D { Mesh: not null } m && m.IsVisibleInTree() || HeldShown(c)) return true;
        return false;
    }

    private static string F(float v) => v.ToString("F3", CultureInfo.InvariantCulture);

    /// <summary>This peer's rig as a line: attention, the guest's place on the stage (rig frame), the spot's aim and light, the lead's turn and place.</summary>
    private string State()
    {
        var g = _rig!.Guest;
        var gaze = _rig.Cameras.Performers!.Gaze;
        var lamp = _rig.FollowLamp!;
        var aim = (_rig.GlobalBasis.Inverse() * -lamp.GlobalBasis.Z).Normalized();
        var at = g.At ?? Vector3.Zero;
        return string.Join(' ', F(g.Attention), F(at.X), F(at.Z), F(aim.X), F(aim.Y), F(aim.Z), F(lamp.LightEnergy), F(gaze.Body), F(gaze.Head), F(gaze.Eyes),
            F(_rig.Cameras.Performers.Lead!.Position.X), F(_rig.Cameras.Performers.Lead.Position.Z));
    }

    private static float[] Parse(string state) => state.Split(' ').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();

    /// <summary>How far the other peer's numbers are from this rig's: attention, place (m), aim (deg), light, body (deg), head (deg), eyes, the lead's place (m).</summary>
    private static float[] Diffs(float[] mine, float[] theirs)
    {
        return new[]
        {
            Math.Abs(mine[0] - theirs[0]),
            new Vector2(mine[1] - theirs[1], mine[2] - theirs[2]).Length(),
            Mathf.RadToDeg(new Vector3(mine[3], mine[4], mine[5]).AngleTo(new Vector3(theirs[3], theirs[4], theirs[5]))),
            Math.Abs(mine[6] - theirs[6]),
            Mathf.RadToDeg(Math.Abs(mine[7] - theirs[7])),
            Mathf.RadToDeg(Math.Abs(mine[8] - theirs[8])),
            Math.Abs(mine[9] - theirs[9]),
            new Vector2(mine[10] - theirs[10], mine[11] - theirs[11]).Length(),
        };
    }

    private static readonly (string Name, float Tol)[] Metrics =
    {
        ("attention", AttentionTol), ("place of the guest on the stage (m)", PlaceTol), ("aim of the follow spot (deg)", AimTolDeg), ("light of the follow spot", EnergyTol),
        ("turn of the lead's body (deg)", BodyTolDeg), ("turn of the lead's head (deg)", HeadTolDeg), ("gaze of the lead's eyes", EyeTol), ("place of the lead on the stage (m)", PlaceTol),
    };

    /// <summary>
    /// A's rig streams its state (<c>state n t ...</c>, every 0.6 s while it is settled), stamped with the song's time; each line is set against what
    /// this rig showed at that same time (a walking lead moves on while a chat line is on its way, so "now" would compare two moments), and the median
    /// of the differences is held to its tolerance.
    /// </summary>
    private async Task Compare(string who)
    {
        var diffs = new List<float[]>();
        int seen = -1;
        for (int i = 0; i < 400 && diffs.Count < 8; i++)
        {
            await Seconds(0.1);
            foreach (var line in _heard.ToList())
            {
                int from = line.IndexOf("SN A state ", StringComparison.Ordinal);
                if (from < 0 || diffs.Count >= 8) continue;
                var parts = line[(from + "SN A state ".Length)..].Split(' ');
                if (!int.TryParse(parts[0], out int n) || n <= seen) continue;
                seen = n;
                var theirs = Parse(string.Join(' ', parts.Skip(1)));
                if (StateAt(theirs[0]) is { } mine) diffs.Add(Diffs(mine, theirs.Skip(1).ToArray()));
            }
        }
        Expect(diffs.Count >= 5, $"{who}: A's rig sent its state ({diffs.Count} readings)");
        for (int m = 0; m < Metrics.Length && diffs.Count > 0; m++)
        {
            var sorted = diffs.Select(d => d[m]).OrderBy(x => x).ToArray();
            float median = sorted[sorted.Length / 2];
            Expect(median <= Metrics[m].Tol, $"{who}: the {Metrics[m].Name} agrees with A's rig (median difference {median:F2} over {sorted.Length} readings, worst {sorted[^1]:F2}, tolerance {Metrics[m].Tol})");
        }
    }

    /// <summary>What a watcher must find of a singer, on this peer: sung along, the microphone at the mouth, the item hidden, the lips moving.</summary>
    private async Task SeesSinger(string who, FootPlayer a, bool itemWasShown)
    {
        Expect(await Until(() => a.SingingAlong && a.MicUp > 0.99f && a.MicNode is { Visible: true }, 8), $"{who}: the copy sings along, the microphone is out ({a.MicUp:F2}, node {a.MicNode?.Visible})");
        int n = 0, near = 0;
        float jawMin = 9f, jawMax = -9f, worst = 0f;
        for (int i = 0; i < 90; i++)
        {
            await Seconds(0.03);
            if (a.MicNode is not { Visible: true } mic) continue;
            n++;
            var tip = mic.GlobalTransform * new Vector3(0f, MicModel.HeadAt, 0f);
            float away = tip.DistanceTo(a.MouthPoint);
            worst = Math.Max(worst, away);
            if (away < 0.15f) near++;
            jawMin = Math.Min(jawMin, a.FaceJaw);
            jawMax = Math.Max(jawMax, a.FaceJaw);
        }
        Expect(n >= 80 && near >= n * 0.95f, $"{who}: the microphone's grille is at the singer's mouth ({near}/{n} frames within 15 cm, worst {worst * 100f:F0} cm)");
        Expect(jawMax - jawMin > 0.15f, $"{who}: the lips move with the voice (jaw {F(jawMin)}..{F(jawMax)})");
        Expect(a.HandsOnShow && !HeldShown(a.GetNodeOrNull("HeldItem")), $"{who}: the singer's held item is not drawn (hands on show {a.HandsOnShow}, item drawn {HeldShown(a.GetNodeOrNull("HeldItem"))})");
        _ = itemWasShown;
    }

    /// <summary>
    /// The lead's head against the way to <paramref name="a"/>, the best over 6 s of frames with the singer within their reach (a glance back to the
    /// crowd is no fault). The lead walks the stage (#2597) and never turns their back on the crowd: with the singer further round than the body
    /// and the neck go (<see cref="LeadGaze"/>), as when the lead crosses in front of them, the frame says nothing.
    /// </summary>
    private async Task LeadFaces(string who, FootPlayer a)
    {
        var lead = _rig!.Cameras.Performers!.Lead!;
        float best = 9f;
        int reachable = 0;
        for (int i = 0; i < 1000 && reachable < 200; i++)
        {
            await Seconds(0.03);
            var head = lead.GlobalTransform * lead.HeadPose;
            var fwd = -head.Basis.Z;
            var to = a.GlobalPosition + Vector3.Up * 1.4f - head.Origin;
            var f2 = new Vector2(fwd.X, fwd.Z).Normalized();
            var t2 = new Vector2(to.X, to.Z).Normalized();
            // the crowd's side: downstage, or outwards in the round
            var at = _rig.ToLocal(lead.GlobalPosition);
            var centre = Plan.StagePoint(0, 0, 0);
            var crowd = _rig.GlobalBasis * (Plan.Round ? (at - centre) with { Y = 0 } : Plan.StagePoint(0, 0, 1) - centre);
            var c2 = new Vector2(crowd.X, crowd.Z).Normalized();
            if (MathF.Acos(Math.Clamp(c2.Dot(t2), -1f, 1f)) > LeadGaze.BodyMax + LeadGaze.HeadMax) continue;
            reachable++;
            best = Math.Min(best, MathF.Acos(Math.Clamp(f2.Dot(t2), -1f, 1f)));
        }
        Expect(reachable >= 200 && Mathf.RadToDeg(best) <= 20f, $"{who}: the lead turns to the singer (best error {Mathf.RadToDeg(best):F0} deg over {reachable} frames within reach, 20 allowed)");
    }

    /// <summary>
    /// A's duet as a watcher's own rig has it (#2888): A's copy draws the lead's move at the lead's phase, the lead comes beside A, and at the
    /// glances the lead's head is on A and A's on the lead.
    /// </summary>
    private async Task SeesDuet(string who, FootPlayer a)
    {
        var artists = _rig!.Cameras.Performers!;
        var lead = artists.Lead!;
        float Flat() { var d = a.GlobalPosition - lead.GlobalPosition; return new Vector2(d.X, d.Z).Length(); }
        Expect(await Until(() => a.DancingDuet && artists.Partner == a.GetInstanceId() && Flat() < 2f && artists.LeadState.Speed < 0.05f, 40),
            $"{who}: the lead comes beside the dancer ({Flat():F2} m, partner {artists.Partner == a.GetInstanceId()})");
        int frames = 0, same = 0, glance = 0, on = 0;
        float worst = 0f;
        double held = 0;
        for (int i = 0; i < 4000 && glance < 60; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (a.DrawnDance is { } mine && artists.LeadDanceNow is { } theirs)
            {
                frames++;
                if (mine.Move == theirs.Move && StageDuetProbe.OffCanon(artists, mine, theirs) < 0.01f) same++;   // apart by their canon alone
            }
            held = artists.DuetNow.Eyes ? held + GetProcessDeltaTime() : 0;
            if (held < 0.4 || a.DrawnFigure is not { } figure) continue;
            var mineHead = figure.GlobalTransform * figure.HeadPose;
            var leadHead = lead.GlobalTransform * lead.HeadPose;
            static float Off(Vector3 facing, Vector3 to) =>
                Mathf.RadToDeg(MathF.Abs(new Vector2(facing.X, facing.Z).AngleTo(new Vector2(to.X, to.Z))));
            float error = MathF.Max(Off(-leadHead.Basis.Z, mineHead.Origin - leadHead.Origin), Off(-mineHead.Basis.Z, leadHead.Origin - mineHead.Origin));
            glance++;
            worst = MathF.Max(worst, error);
            if (error <= 15f) on++;
        }
        Expect(frames > 100 && same >= frames * 0.99f, $"{who}: the dancer draws the lead's move at the lead's phase, apart only by their canon ({same}/{frames} frames)");
        Expect(glance >= 30 && on >= glance * 0.9f, $"{who}: at the glances the two look at each other ({on}/{glance} frames within 15 deg, worst {worst:F0})");
    }

    private async Task GuestOn(string who, bool lampOn)
    {
        var g = _rig!.Guest;
        Expect(await Until(() => g.Attention >= 0.99f, 15), $"{who}: the stage picks the singer out (attention {F(g.Attention)})");
        if (lampOn) Expect(await Until(() => _rig.FollowLamp is { LightEnergy: > 3f }, 6), $"{who}: the follow spot is lit ({F(_rig.FollowLamp?.LightEnergy ?? 0f)})");
    }

    private async Task SpotOn(string who, FootPlayer a)
    {
        var lamp = _rig!.FollowLamp!;
        var chest = a.GlobalPosition + Vector3.Up * 1.25f;
        var axis = -lamp.GlobalBasis.Z.Normalized();
        float miss = (chest - lamp.GlobalPosition).Cross(axis).Length();
        Expect(miss <= 0.8f, $"{who}: the follow spot's beam is on the singer's chest ({miss:F2} m off)");
        await Task.CompletedTask;
    }

    private async Task Released(string who, FootPlayer? a)
    {
        var g = _rig!.Guest;
        Expect(await Until(() => g.Attention < 0.01f && _rig.FollowLamp is { LightEnergy: < 0.01f }, 16), $"{who}: the attention and the spot let go (attention {F(g.Attention)}, spot {F(_rig.FollowLamp?.LightEnergy ?? 0f)})");
        if (a != null) Expect(await Until(() => !a.SingingAlong && a.MicUp < 0.02f && a.MicNode is not { Visible: true }, 4), $"{who}: the microphone is away ({a.MicUp:F2})");
    }

    /// <summary>A's state, every 0.6 s while it is settled, until <paramref name="who"/> says it has seen enough.</summary>
    private async Task StreamState(string who)
    {
        for (int i = 0; i < 150 && !_heard.Any(l => l.Contains($"SN {who} seen singing")); i++)
        {
            await Seconds(0.6);
            if (_history.Count > 0 && _history[^1] is { Settled: true } now)
                Say($"state {i} {F((float)now.T)} {string.Join(' ', now.State.Select(F))}");
        }
    }

    // ---- A: the singer ------------------------------------------------------------------------------------------------------------

    private async Task RunA(FootPlayer me)
    {
        var inv = _items.Inventory;
        inv.Put(0, new ItemStack(ItemId.EnergyBar, 1));
        inv.Select(0);
        Expect(await Until(() => me.HeldItemId == (int)ItemId.EnergyBar, 5), "A holds an energy bar");
        bool ready = false;
        for (int i = 0; i < 40 && !ready; i++)
        {
            Say("hello");
            ready = await Heard("B", "ready", 3);
        }
        if (!ready) { Fail("B never got ready"); return; }
        _base = Net.ClockSync.ServerNow;
        Say($"base {_base.ToString("F3", CultureInfo.InvariantCulture)}");
        Expect(await Until(() => _rig!.Music.Song?.Id == 7777, 5), "A's rig plays the made-up song");
        Teleport(me, OnStage(3f, LeadZ + 1.2f, true), Yaw(Plan.StagePoint(0, 0, 1) - Plan.StagePoint(0, 0, 0)));
        await Seconds(2.5);
        Expect(_rig!.Guest.Attention < 0.01f, "nobody is picked out while A only stands on the deck");
        Say("standing");
        if (!await Heard("B", "seen nobody", 30)) { Fail("B never reported"); return; }

        me.DanceId = FootPlayer.SingDanceId;
        Say("singing");
        await GuestOn("A", true);
        await SpotOn("A", me);
        await StreamState("B");
        Expect(await Heard("B", "seen singing", 60), "B saw A sing along, picked out, the lead turned, the rigs agreeing");

        // a special move: the microphone is put away, the guest is kept, the microphone comes back
        me.DanceId = FootPlayer.EmoteDanceBase + SpinJump;
        Say("special");
        await Seconds(3.0);
        Expect(_rig.Guest.Attention > 0.9f, $"A's rig keeps the guest through the special move ({F(_rig.Guest.Attention)})");
        me.DanceId = FootPlayer.SingDanceId;
        Say("sing again");
        Expect(await Heard("B", "seen special", 40), "B saw the microphone put away and brought back");

        me.DanceId = 0;
        Say("stopped");
        await Released("A", null);
        Expect(await Heard("B", "seen released", 40), "B saw A's singing let go");

        // a duet (#2888): the same on a watcher's own rig
        me.DanceId = FootPlayer.DuetDanceId;
        Say("duet");
        await WalksDuet(me);
        Expect(await Heard("B", "seen duet", 90), "B saw A's duet with the lead");
        me.DanceId = 0;
        Say("duet over");
        await Released("A", null);

        // a peer who joins while A sings
        me.DanceId = FootPlayer.SingDanceId;
        await GuestOn("A", true);
        Say("late");
        Expect(await Heard("C", "hello", 150), "C joined");
        Say($"base {_base.ToString("F3", CultureInfo.InvariantCulture)}");
        await StreamState("C");
        Expect(await Heard("C", "seen singing", 30), "C, joining while A sang, found the singer, the microphone, the guest and the spot");
        me.DanceId = 0;
        Say("done");
        await Released("A", null);
    }

    // ---- the duet's walk (#3058) ------------------------------------------------------------------------------------------------

    /// <summary>The pair on this peer at the song's time: on the way or not, the lead's place, the lead's and the partner's canon lag.</summary>
    private float[] Walking(ConcertPerformers artists)
    {
        float lead = 0f, partner = 0f;
        if (artists.Pairing is { } pair)
        {
            double beat = artists.DuetBeat + pair.Offset;
            (lead, partner) = (pair.Lead.LagAt(beat), pair.Other.LagAt(beat));
        }
        var at = artists.LeadState;
        return new[] { (float)(Net.ClockSync.ServerNow - _base), artists.Following && artists.Pairing != null ? 1f : 0f, at.X, at.Z, lead, partner };
    }

    /// <summary>
    /// A in its duet: from its own eye it is not walked; from behind it is, over to its spot; a wish of its own takes it off at once and the
    /// emote goes on; back near the spot it is walked again. Then its pair, streamed for B to hold against its own.
    /// </summary>
    private async Task WalksDuet(FootPlayer me)
    {
        var artists = _rig!.Cameras.Performers!;
        me.DebugThirdPerson(false);   // the view a client starts in is its player's setting
        Expect(await Until(() => artists.Pairing != null, 40), "A: the lead is beside its partner");
        var stood = me.GlobalPosition;
        await Seconds(3.0);
        Expect(me.GlobalPosition.DistanceTo(stood) < 0.05f, $"A: from its own eye it is not walked ({me.GlobalPosition.DistanceTo(stood):F2} m)");
        // B's look at the glances first: a walking off of A's own turns its figure away from them
        Expect(await Heard("B", "seen glances", 90), "B saw the duet's glances");
        me.DebugThirdPerson(true);
        Expect(await Until(() => artists.Following && artists.Pairing != null, 40), $"A: walked over to its spot, the lead with it ({artists.WayErrors(me).Partner:F2} m off)");

        // a wish of its own: off at once, the emote goes on
        float side = Mathf.Sign(_rig.ToLocal(me.GlobalPosition).X - _rig.ToLocal(artists.Lead!.GlobalPosition).X);
        var away = _rig.GlobalBasis * (Plan.StagePoint(side == 0f ? 1f : side, 0f, 0f) - Plan.StagePoint(0f, 0f, 0f));
        var from = me.GlobalPosition;
        me.WalkControls = () => (away, false);
        await Seconds(1.5);
        var went = me.GlobalPosition - from;
        Expect(!me.DuetWalksThem && me.DancingDuet && went.Length() > 1.5f && went.Normalized().Dot(away.Normalized()) > 0.95f,
            $"A: its own wish takes it at once, the emote goes on ({went.Length():F2} m its own way, walked {me.DuetWalksThem}, dancing {me.DancingDuet})");
        me.WalkControls = () => (Vector3.Zero, false);
        from = me.GlobalPosition;
        await Seconds(1.5);
        Expect(artists.WayErrors(me).Partner < 1.5f || me.GlobalPosition.DistanceTo(from) < 0.4f, $"A: and is left where it went ({me.GlobalPosition.DistanceTo(from):F2} m)");
        // back towards the spot, then let go
        for (int i = 0; i < 40 && !me.DuetWalksThem; i++)
        {
            me.WalkControls = () =>
            {
                var to = artists.WayErrors(me).Partner > 0.8f ? ToSpot(artists, me) : Vector3.Zero;
                return (to, false);
            };
            await Seconds(1.0);
        }
        me.WalkControls = null;
        Expect(await Until(() => me.DuetWalksThem && artists.Following && artists.Pairing != null, 40), "A: back near its spot, it is walked again");
        Say("walking");
        for (int i = 0; i < 150 && !_heard.Any(l => l.Contains("SN B seen walk")); i++)
        {
            await Seconds(0.6);
            Say($"walk {i} {string.Join(' ', Walking(artists).Select(F))}");
        }
    }

    private Vector3 ToSpot(ConcertPerformers artists, FootPlayer me)
    {
        var spot = artists.WaySpot(artists.DuetBeat);
        var to = _rig!.ToGlobal(Plan.StagePoint(spot.X, Plan.Event.DeckHeight, spot.Z)) - me.GlobalPosition;
        return (to with { Y = 0f }).LimitLength(1f);
    }

    /// <summary>
    /// B's own rig through A's walk: A's copy moves, the pair is on the way here too, and at the same moment of the song the lead stands where
    /// A has it and the canon's lags are A's.
    /// </summary>
    private async Task SeesWalk(string who, FootPlayer a)
    {
        var artists = _rig!.Cameras.Performers!;
        if (!await Heard("A", "walking", 90)) { Fail("A was never walked"); return; }
        var history = new List<float[]>();
        var from = a.GlobalPosition;
        float walked = 0f;
        var diffs = new List<float>();
        int seen = -1, both = 0, apart = 0, canon = 0, unequal = 0;
        for (int i = 0; i < 2400 && (both < 40 || canon < 4 || walked < 3f); i++)
        {
            await Seconds(0.03);
            history.Add(Walking(artists));
            walked += new Vector2(a.GlobalPosition.X - from.X, a.GlobalPosition.Z - from.Z).Length();
            from = a.GlobalPosition;
            foreach (var line in _heard.ToList())
            {
                int at = line.IndexOf("SN A walk ", StringComparison.Ordinal);
                if (at < 0) continue;
                var parts = line[(at + "SN A walk ".Length)..].Split(' ');
                if (!int.TryParse(parts[0], out int n) || n <= seen) continue;
                var theirs = Parse(string.Join(' ', parts.Skip(1)));
                int k = history.FindLastIndex(h => h[0] <= theirs[0]);
                if (k < 0 || k + 1 >= history.Count) { if (k < 0) seen = n; continue; }
                seen = n;
                float[] x = history[k], y = history[k + 1];
                float q = (theirs[0] - x[0]) / Math.Max(1e-4f, y[0] - x[0]);
                if (theirs[1] < 0.5f) continue;
                if (x[1] < 0.5f || y[1] < 0.5f) { apart++; continue; }
                both++;
                diffs.Add(new Vector2(Mathf.Lerp(x[2], y[2], q) - theirs[2], Mathf.Lerp(x[3], y[3], q) - theirs[3]).Length());
                if (MathF.Abs(theirs[4]) + MathF.Abs(theirs[5]) < 0.05f) continue;
                if (y[0] - x[0] > 0.25f) continue;   // this machine stood still: a curve is not read off the line between its two ends
                canon++;
                // a canon eases at up to 0.8 beats a beat: a frame's difference of it
                if (MathF.Abs(Mathf.Lerp(x[4], y[4], q) - theirs[4]) > 0.1f || MathF.Abs(Mathf.Lerp(x[5], y[5], q) - theirs[5]) > 0.1f)
                {
                    unequal++;
                    GD.Print($"[singnet] canon: here {x[4]:F2}/{x[5]:F2} to {y[4]:F2}/{y[5]:F2} over {y[0] - x[0]:F2} s, A's {theirs[4]:F2}/{theirs[5]:F2}");
                }
            }
        }
        var sorted = diffs.OrderBy(d => d).ToArray();
        Expect(walked > 3f, $"{who}: A's copy is walked along the way ({walked:F2} m)");
        Expect(both >= 30 && apart <= both / 4, $"{who}: the pair is on the way here when it is on A's ({both} readings, {apart} only on A's)");
        Expect(sorted.Length > 0 && sorted[sorted.Length / 2] <= 0.2f && sorted[(int)(0.95f * (sorted.Length - 1))] <= PlaceTol,
            $"{who}: the walking lead stands where A has it (median {(sorted.Length == 0 ? 0 : sorted[sorted.Length / 2]):F2} m, 95 % within {(sorted.Length == 0 ? 0 : sorted[(int)(0.95f * (sorted.Length - 1))]):F2} m, worst {(sorted.Length == 0 ? 0 : sorted[^1]):F2})");
        Expect(canon >= 4 && unequal == 0, $"{who}: the canon's lag is A's ({canon} readings out of step, {unequal} different)");
        Say("seen walk");
    }

    // ---- B: a watcher in the audience --------------------------------------------------------------------------------------------

    private async Task RunB(FootPlayer me)
    {
        if (!await Heard("A", "hello", 60)) { Fail("A never said hello"); return; }
        Say("ready");
        string? line = await HeardStarting("A", "base ", 60);
        if (line == null || !TryBase(line)) { Fail("A never said when the song starts"); return; }
        Teleport(me, OnStage(2f, 7f, false), Yaw(Plan.StagePoint(0, 0, -1) - Plan.StagePoint(0, 0, 0)));
        if (!await Heard("A", "standing", 60)) { Fail("A never stood on the deck"); return; }
        var a = await Seen();
        if (a == null) { Fail("A's copy is not here"); return; }
        bool itemBefore = await Until(() => a.HeldItemId == (int)ItemId.EnergyBar && HeldShown(a.GetNodeOrNull("HeldItem")), 6);
        Expect(itemBefore, "A's held item is drawn while A stands on the deck");
        await Seconds(1.0);
        Expect(_rig!.Guest.Attention < 0.01f && !a.SingingAlong, "B sees nobody picked out while A only stands on the deck");
        Say("seen nobody");

        if (!await Heard("A", "singing", 30)) { Fail("A never sang"); return; }
        await SeesSinger("B", a, itemBefore);
        await GuestOn("B", true);
        await SpotOn("B", a);
        await LeadFaces("B", a);
        await Compare("B");
        Say("seen singing");

        if (!await Heard("A", "special", 30)) { Fail("A never played the special move"); return; }
        Expect(await Until(() => a.ShowMoveOn && a.MicUp < 0.02f && a.MicNode is not { Visible: true } && a.HandsOnShow, 5), $"B: the microphone is put away for the special move ({a.MicUp:F2}) and the hands stay the show's");
        Expect(!HeldShown(a.GetNodeOrNull("HeldItem")), "B: the held item stays hidden through the special move");
        Expect(_rig.Guest.Attention > 0.9f && _rig.FollowLamp is { LightEnergy: > 3f }, $"B: the guest and the spot are kept through the special move ({F(_rig.Guest.Attention)})");
        Expect(await Until(() => a.SingingAlong && a.MicUp > 0.99f && a.MicNode is { Visible: true }, 8), "B: the microphone is back after the special move");
        Say("seen special");

        if (!await Heard("A", "stopped", 30)) { Fail("A never stopped"); return; }
        Expect(await Until(() => HeldShown(a.GetNodeOrNull("HeldItem")) && !a.HandsOnShow, 5), "B: A's held item is drawn again once A stops");
        await Released("B", a);
        Say("seen released");

        if (!await Heard("A", "duet", 40)) { Fail("A never danced"); return; }
        await SeesDuet("B", a);
        Say("seen glances");
        await SeesWalk("B", a);
        Say("seen duet");
        if (!await Heard("A", "duet over", 40)) { Fail("A never stopped dancing"); return; }
        Expect(await Until(() => !a.DancingDuet && _rig.Cameras.Performers!.Partner == 0, 6), "B: the lead lets the dancer go");
        if (!await Heard("A", "done", 200)) { Fail("A never finished"); return; }
    }

    // ---- C: joins while A sings ------------------------------------------------------------------------------------------------

    private async Task RunC(FootPlayer me)
    {
        string? line = null;
        for (int i = 0; i < 60 && line == null; i++)
        {
            Say("hello");
            line = await HeardStarting("A", "base ", 2.0);
        }
        if (line == null || !TryBase(line)) { Fail("A never said when the song starts"); return; }
        Teleport(me, OnStage(-2f, 7f, false), Yaw(Plan.StagePoint(0, 0, -1) - Plan.StagePoint(0, 0, 0)));
        var a = await Seen();
        if (a == null) { Fail("A's copy is not here"); return; }
        await SeesSinger("C", a, true);
        await GuestOn("C", true);
        await SpotOn("C", a);
        await LeadFaces("C", a);
        await Compare("C");
        Say("seen singing");
        if (!await Heard("A", "done", 120)) { Fail("A never finished"); return; }
        await Released("C", a);
    }

    private bool TryBase(string line)
    {
        int at = line.IndexOf("base ", StringComparison.Ordinal);
        if (at < 0) return false;
        string number = line[(at + "base ".Length)..].Trim().Split(' ')[0];
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double b)) return false;
        _base = b;
        return true;
    }

    /// <summary>A's copy, once it is up on the deck: the other watcher's copy may be the only one here first.</summary>
    private async Task<FootPlayer?> Seen()
    {
        FootPlayer? a = null;
        await Until(() => (a = Copy()) != null && _rig!.ToLocal(a.GlobalPosition).Y > Plan.Event.DeckHeight - 0.5f, 20);
        return a;
    }
}

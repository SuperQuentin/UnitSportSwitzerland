using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--pogocheck --world fixture</c> (#1150), offline: the concert pogo QTE on a stand-in show
/// (<see cref="ConcertRig.ProbeMusic"/>: the bundled rat beat, around the player). Dancing, nothing shows and the
/// jump key is the QTE's; the first press on the beat shows nothing, the second shows the corner cue (#2501); nine
/// presses on the beat grade Perfect or Good, put the dancer into the Pogo emote, never lift the body, and a new best
/// of eight plays a special move through <c>DanceId</c>, then the pogo goes on with the combo whole; two beats let go by
/// drop back to the dance; a press on the off-beat is a Miss; singing along (the Sing emote) scores the same without
/// leaving it; the show over, the cue goes and the jump is the body's again. The best is never written to the
/// player's settings. Windowed, it saves <c>test_output/pogo.png</c>. Read the <c>[pogo]</c> lines.
/// </summary>
public partial class PogoProbe : Node
{
    public static bool Requested => CmdArgs.Has("--pogocheck");

    private readonly Func<FootPlayer?> _local;
    private int _failed;

    public PogoProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "PogoProbe";
    }

    public override void _Ready() => _ = Run();

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await Frame();
    }

    private static void Log(string what) => GD.Print($"[pogo] {what}");

    private void Check(bool ok, string what)
    {
        Log($"{(ok ? "ok" : "FAIL")}: {what}");
        if (!ok) _failed++;
    }

    private void Finish()
    {
        ConcertRig.ProbeMusic = null;
        PogoQte.KeepBest = true;
        Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAILED ({_failed})");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private async Task Run()
    {
        // the body on the floor and the bundled beat burnt, on the wall clock (threaded work)
        ulong until = Time.GetTicksMsec() + 420_000;
        FootPlayer? me = null;
        int cd = -1;
        while (Time.GetTicksMsec() < until)
        {
            me = _local();
            cd = Audio.Cd.CdLibrary.Instance is { RatBeatId: >= 0 } lib && lib.Find(lib.RatBeatId) != null ? lib.RatBeatId : -1;
            if (me != null && me.IsOnFloor() && cd >= 0) break;
            if (me == null)
            {
                // the run starts off foot: T steps out, as the emote wheel's probe does
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
            }
            await Frames(6);
        }
        PogoQte.KeepBest = false;   // a check never writes the player's settings (the test profile does not either)
        Core.GameSettings.Current.PogoBest = 0;
        var qte = GetTree().Root.FindChild("PogoQte", true, false) as PogoQte;
        if (me == null || cd < 0 || qte == null)
        {
            Log($"RESULT: FAIL no local player ({me != null}), no bundled beat ({cd}) or no QTE ({qte != null})");
            GetTree().Quit(1);
            return;
        }

        // settled: free to dance (a fresh spawn lands, or slides off the step, first)
        for (int i = 0; i < 600 && !me.CanEmote; i++) await Frame();
        Check(me.CanEmote, "the body is free to dance");
        double start = Net.ClockSync.ServerNow - 1.0;
        var body = me;
        ConcertRig.ProbeMusic = _ => new Items.RadioManager.Music(body, cd, start);
        await Frames(10);
        Check(!qte.Showing, "no cue before the dance");
        me.DanceId = 1;
        await Frames(10);
        Check(me.DanceId == 1 && !qte.Showing && me.JumpTaken, $"dancing at the show: nothing shows yet and the jump is the QTE's (DanceId {me.DanceId}, showing {qte.Showing})");

        // presses on the beat as heard
        float maxRise = 0f;
        int pressed = 0, lastBeat = int.MinValue, frames = 0;
        async Task<bool> PressOnBeat()
        {
            for (int guard = 0; guard < 400; guard++)
            {
                await Frame();
                maxRise = Mathf.Max(maxRise, me.Velocity.Y);
                if (!PogoQte.Heard(ConcertRig.MusicNear(me.GlobalPosition)!.Value, out double beats, out _)) continue;
                int n = (int)System.Math.Floor(beats);
                if (beats - n > 0.06 || n == lastBeat) continue;
                lastBeat = n;
                Input.ActionPress(PlayerInput.Jump);
                await Frame();
                Input.ActionRelease(PlayerInput.Jump);
                pressed++;
                return true;
            }
            return false;
        }
        var judge = qte.Judge;
        await PressOnBeat();
        await Frames(3);
        Check(judge.Combo == 1 && !judge.Cueing && !qte.Showing, $"a first hit alone shows nothing (combo {judge.Combo}, cueing {judge.Cueing})");
        await PressOnBeat();
        await Frames(4);   // not longer: the next beat is waiting
        Check(judge.Cueing && qte.Showing && qte.View.Level > 0.05f, $"the second hit on the next beat shows the cue (level {qte.View.Level:F2})");
        while (pressed < 6 && frames++ < 1200) await PressOnBeat();
        Check(pressed == 6 && judge.Combo >= 6 && judge.Last is PogoGrade.Perfect or PogoGrade.Good,
            $"six presses on the beat: combo {judge.Combo}, last {judge.Last}");
        Check(me.DanceId == PogoQte.PogoDanceId, $"and the dancer pogos (DanceId {me.DanceId}, Pogo {PogoQte.PogoDanceId})");
        Check(maxRise < 0.5f, $"the press never jumped the body (rise {maxRise:F2} m/s)");
        Check(!qte.SpecialPending && qte.SpecialId == 0, "no special move below x8");
        await Frames(20);
        Check(me.DrawnDance is { } d && d.Move == Avatar.HumanMeshBuilder.EmoteMoveAt(PogoQte.PogoDanceId - FootPlayer.EmoteDanceBase, d.Bar),
            $"the figure draws the Pogo ({me.DrawnDance?.Move})");
        if (DisplayServer.GetName() != "headless")
        {
            System.IO.Directory.CreateDirectory(ProjectSettings.GlobalizePath("res://test_output"));
            GetViewport().GetTexture().GetImage().SavePng(ProjectSettings.GlobalizePath("res://test_output/pogo.png"));
        }

        // a new best of eight: a special move on the next bar, then back to the pogo with the combo whole (#2501)
        while (judge.Combo < 8 && frames++ < 2400) await PressOnBeat();
        Check(judge.Combo >= 8 && (qte.SpecialPending || qte.SpecialId != 0), $"x{judge.Combo}: a special move is due ({(qte.SpecialPending ? "waiting for the bar" : "playing " + qte.SpecialId)})");
        int special = 0;
        for (int i = 0; i < 1200 && me.DanceId == PogoQte.PogoDanceId; i++) await PressOnBeat();
        special = me.DanceId;
        Check(special >= FootPlayer.EmoteDanceBase && special != PogoQte.PogoDanceId && special != 1,
            $"it plays on the bar through DanceId ({Avatar.HumanMeshBuilder.EmoteName(special - FootPlayer.EmoteDanceBase)})");
        Check(me.HeldExpression == Avatar.Face.FaceExpression.Starstruck && me.HeadFxShown != Avatar.Face.HeadFx.None, $"with sparkles over the head ({me.HeadFxShown})");
        int comboBefore = judge.Combo;
        for (int i = 0; i < 1200 && me.DanceId == special; i++) await PressOnBeat();
        Check(me.DanceId == PogoQte.PogoDanceId && judge.Combo >= comboBefore && judge.Stored == judge.Combo,
            $"then the pogo goes on, the combo whole (DanceId {me.DanceId}, combo {judge.Combo} from {comboBefore})");
        Check(me.HeldExpression == Avatar.Face.FaceExpression.Neutral, "the sparkles let go with the special move");
        Check(Core.GameSettings.Current.PogoBest <= judge.Stored, "the stored best was never written to the real settings");

        // let beats go by: back to the dance
        for (int i = 0; i < 600 && me.DanceId != 1; i++) await Frame();
        Check(me.DanceId == 1 && !judge.Pogoing && judge.Combo == 0, $"two beats let go by: back to the dance (DanceId {me.DanceId}, combo {judge.Combo})");

        // the off-beat
        for (int i = 0; i < 600; i++)
        {
            await Frame();
            if (PogoQte.Heard(ConcertRig.MusicNear(me.GlobalPosition)!.Value, out double beats, out _) && System.Math.Abs(beats - System.Math.Floor(beats) - 0.5) < 0.05) break;
        }
        Input.ActionPress(PlayerInput.Jump);
        await Frame();
        Input.ActionRelease(PlayerInput.Jump);
        await Frames(2);
        Check(judge.Last == PogoGrade.Miss && me.DanceId == 1, $"a press on the off-beat is a Miss ({judge.Last}) and no pogo (DanceId {me.DanceId})");

        // singing along: the same taps score, the dancer stays in the song (#2501)
        me.DanceId = FootPlayer.SingDanceId;
        await Frames(10);
        Check(me.SingingAlong && me.JumpTaken, "singing along: the jump key is the QTE's too");
        int before = judge.Combo;
        pressed = 0;
        await PressOnBeat();
        await PressOnBeat();
        await PressOnBeat();
        Check(judge.Combo >= before + 2 && me.DanceId == FootPlayer.SingDanceId && me.SingingAlong,
            $"taps on the beat score ({judge.Combo}) and the singer stays the singer (DanceId {me.DanceId})");
        Check(qte.Showing || judge.Cueing, "and the cue shows for a singer");
        me.DanceId = 1;

        // the show over
        ConcertRig.ProbeMusic = null;
        await Frames(30);
        Check(!judge.Cueing && !me.JumpTaken && me.DanceId == 0, $"the show over: the cue lets go, the jump is the body's, the dance stops (DanceId {me.DanceId})");
        await Frames(150);
        Check(!qte.Showing, "and the cue is gone two seconds on");
        Finish();
    }
}

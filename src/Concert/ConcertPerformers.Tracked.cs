using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;

namespace UnitSport.Concert;

/// <summary>
/// The lead playing the tracked performance of the song's CD (docs/notes/concert/tracked-performance.md), each part of <see cref="Use"/> as much
/// as the video showed it, at the time this listener hears the song: the joints over the dance (<see cref="TrackedPose"/>), the mouth over the face
/// (<see cref="DanceFace.Tracked"/>), the place on the stage as a blocking (<see cref="TrackedBlocking"/>). A duet's partner
/// comes first; under a strobe each flash freezes the tracked pose of its instant. The jazz quartet and the other artists have none of it.
/// </summary>
public partial class ConcertPerformers
{
    /// <summary>Seconds a switch, a duet or a seek takes to bring a part in or out; the track's own fade at a gap is no faster.</summary>
    private const float Ease = 0.25f;
    /// <summary>Seconds a hand takes at least from a fist to wide open.</summary>
    private const float HandEase = 0.12f;

    /// <summary>The parts of the tracked performance the show uses (<see cref="ConcertMotion.UseAt"/>), set before <see cref="Step"/>.</summary>
    internal MotionUse Use { get; set; }

    private readonly TrackedPose _joints = new();
    private readonly float[] _sampled = new float[MotionTrack.Joints * 3];
    /// <summary>The tracked pose to draw this frame, null when none is.</summary>
    private TrackedPose? _pose;
    private LipShape _lips;
    private float _lipWeight;
    private FootHold _footL, _footR;

    /// <summary>The tracked pose drawn now, for the checks.</summary>
    internal TrackedPose? PoseNow => _pose;
    /// <summary>The steps of the blocking under it, for the checks.</summary>
    internal HumanMeshBuilder.StageStep? StepNow { get; private set; }
    /// <summary>The lead's face as asked for this frame, for the checks.</summary>
    internal FaceState FaceNow => _singerFace.State;
    /// <summary>The song's tracked blocking while the lead keeps to it, for the checks.</summary>
    internal TrackedBlocking? TrackedNow => _source as TrackedBlocking;

    // ---- the place on the stage ------------------------------------------------------------------------

    /// <summary>The tracked blockings asked for, made on a worker (a long song's takes some tens of ms).</summary>
    private readonly Dictionary<(int Cd, CdAnalysis? Analysis, string Hash), Task<TrackedBlocking>> _tracks = new();
    private TrackedBlocking? _tracked;

    /// <summary>The plan the lead keeps to a CD's song: the tracked one when the show uses it and it is here, else the show's own.</summary>
    private IStageBlocking SourceOf(CdInfo cd)
    {
        var plan = PlanOf(cd);
        if ((Use & MotionUse.Stage) == 0 || cd.Motion is not { Stage: > 0f } motion || ConcertMotion.For(cd) is not { } track) return plan;
        var key = (cd.Id, cd.Analysis, motion.Hash);
        if (!_tracks.TryGetValue(key, out var made))
        {
            var floor = _floor!;
            float bpm = cd.Bpm;
            double first = cd.BeatOffset + (cd.Analysis?.Downbeat ?? 0) * 60.0 / cd.Bpm;
            _tracks[key] = made = Task.Run(() => new TrackedBlocking(plan, track, floor, bpm, first));
            if (Waits) made.Wait();
        }
        if (!made.IsCompletedSuccessfully || !made.Result.Any) return plan;
        return _tracked = made.Result;
    }

    /// <summary>A check has the tracked blocking at once.</summary>
    internal bool Waits { get; set; }

    /// <summary>How far a backing artist stands aside of a tracked lead who comes as far as their mark: from two bars before to when the plan has them again.</summary>
    private float TrackedAside(float x, float roam) =>
        _source is TrackedBlocking t && !(t.OnPlan(_beat) && t.OnPlan(_beat + 8)) ? TrackedBlocking.Aside(x, roam, t.Reach) : 0f;

    /// <summary>
    /// How far the head turns back to the crowd when the body is <paramref name="off"/> from it: a tracked lead may turn their back, and past a
    /// quarter turn the head goes with them (it would snap from one shoulder to the other behind them).
    /// </summary>
    private float HeadBack(float off) =>
        _source is TrackedBlocking ? off * (1f - Mathf.SmoothStep(1.3f, 2.4f, MathF.Abs(off))) : off;

    // ---- the body --------------------------------------------------------------------------------------

    /// <summary>The flash whose pose is held, null without a strobe.</summary>
    private int? _flash;

    /// <summary>
    /// The joints for this frame. A part that is over keeps the last ones while it goes. Under a strobe (<paramref name="flash"/>, its number) they
    /// are those of the moment it flashed, held to the next, all of them or none: where nothing was tracked the flash has the game's own pose.
    /// </summary>
    private void StepPose(CdInfo? cd, double heardT, int? flash, float dt)
    {
        if (flash != null && flash == _flash)
        {
            if (_pose != null) Array.Copy(_sampled, _joints.Joints, _sampled.Length);   // the feet are planted anew each frame
            return;
        }
        _flash = flash;
        float want = 0f;
        (float L, float R) hands = (-1f, -1f);
        if ((Use & MotionUse.Dance) != 0 && Partner == 0 && cd != null && ConcertMotion.For(cd) is { } track
            && (want = track.SampleBody(heardT, _sampled, (Use & MotionUse.Extend) != 0)) > 0f)
        {
            Array.Copy(_sampled, _joints.Joints, _sampled.Length);
            hands = track.SampleHands(heardT, (Use & MotionUse.Extend) != 0);
        }
        // a hand not seen hangs as any other; a flash has them as they were at once
        _joints.HandL = Hand(_joints.HandL, hands.L);
        _joints.HandR = Hand(_joints.HandR, hands.R);
        float Hand(float now, float to) => flash != null ? (to < 0f ? HumanMeshBuilder.RelaxedHand : to)
            : Mathf.MoveToward(now < 0f ? HumanMeshBuilder.RelaxedHand : now, to < 0f ? HumanMeshBuilder.RelaxedHand : to, dt / HandEase);
        _joints.Weight = flash != null ? want >= 0.5f ? 1f : 0f : Mathf.MoveToward(_joints.Weight, want, dt / Ease);
        _joints.Legs = 1f;
        if (_joints.Weight <= 0f) { _footL.Clear(); _footR.Clear(); }
        _pose = _joints.Weight <= 0f ? null : _joints;
    }

    /// <summary>
    /// The tracked feet on the deck: held where they stand (<see cref="FootHold"/>), and left to the steps of the blocking
    /// (<paramref name="step"/>) while it carries the lead somewhere.
    /// </summary>
    private void PlantTracked(in HumanMeshBuilder.StageStep step, float dt)
    {
        if (_pose == null) return;
        _pose.Legs = 1f - step.Moving;
        Plant(ref _footL, MotionJoint.AnkleL, MotionJoint.ToeL, dt);
        Plant(ref _footR, MotionJoint.AnkleR, MotionJoint.ToeR, dt);
    }

    private void Plant(ref FootHold foot, MotionJoint ankle, MotionJoint toe, float dt)
    {
        float yaw = _shown.Yaw - _turned, sin = MathF.Sin(yaw), cos = MathF.Cos(yaw);
        var a = _pose![ankle];
        // the body's frame and the deck's are each other's mirror (StageStep.From)
        var (x, z) = foot.Step(_shown.X - a.X * cos + a.Z * sin, _shown.Z + a.X * sin + a.Z * cos, HumanMeshBuilder.AnkleLift(a.Y), dt);
        float dx = x - _shown.X, dz = z - _shown.Z;
        var held = new Vector3(-dx * cos + dz * sin, a.Y, dx * sin + dz * cos);
        _pose[toe] += held - a;
        _pose[ankle] = held;
    }

    // ---- the lips --------------------------------------------------------------------------------------

    private void TrackedLips(ref FaceState face, CdInfo? song, double heardT, float dt)
    {
        float want = 0f;
        if (_band.Count == 0 && (Use & MotionUse.Lips) != 0 && song != null && heardT >= 0 && ConcertMotion.For(song) is { } track
            && (want = track.SampleLips(heardT + CdAnalysisRuntime.LipLead, out var lips)) > 0f)
            _lips = lips;
        _lipWeight = Mathf.MoveToward(_lipWeight, want, dt / Ease);
        DanceFace.Tracked(ref face, _lips, _lipWeight);
    }
}

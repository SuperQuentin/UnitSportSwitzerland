// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests).

using System;

namespace UnitSport.Concert;

/// <summary>What the lead does with their body at a moment of the show (#2597), beyond the walk itself.</summary>
public enum StageMove : byte
{
    /// <summary>The song's own dance move (<c>DancePick</c>), as before.</summary>
    Dance,
    // what performers do on a stage: walking or standing (the free hand, the microphone in the other)
    Strut, HeadNodGroove, PointOut, ReachUp, ArmSweep, HandToHeart, OverheadWave, OverheadClap, MicToCrowd, Conduct, LookToBand,
    // standing only
    StepTouch, Grapevine, LeanToCrowd, CrouchToCrowd, KneelBallad, SpinTurn, JumpOnDrop, Bow,
    // standing only, the dance's own moves
    StarJump, SpinJump, KneeSlide, Pogo, Moonwalk,
}

/// <summary>
/// Where the lead is at a moment (#2597), stage frame (x across, z towards the audience, metres). <see cref="Yaw"/> is the way the body
/// faces off the audience, radians, positive towards +x; <see cref="Vx"/>, <see cref="Vz"/> the velocity, m/s (not always the way they
/// face: they walk backwards and sideways too). <see cref="Stride"/> is the gait's phase, 0..1 over two steps, a foot landing at 0 and at 0.5,
/// which fall on the beat. <see cref="ToCamera"/> 0..1 how much they play to a Steadicam's lens there.
/// </summary>
public readonly record struct StageState(float X, float Z, float Vx, float Vz, float Yaw, float Stride, float StepsPerSecond, StageMove Move, float MoveBeats, float ToCamera)
{
    public float Speed => MathF.Sqrt(Vx * Vx + Vz * Vz);
}

/// <summary>
/// The lead's blocking (#2597): where they go and what they do through a song, planned from its sections and vocal, the show's seed and the
/// deck. Pure, a function of the beat alone, so every peer sees the same and a Steadicam operator can read it ahead of time.
/// </summary>
public interface IStageBlocking
{
    /// <summary>The lead at <paramref name="beat"/>, counted on the desk's beat (<c>LightDesk.Beat</c>); any beat, past or ahead.</summary>
    StageState At(double beat);
}

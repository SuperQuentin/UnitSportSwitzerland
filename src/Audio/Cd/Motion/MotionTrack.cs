using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace UnitSport.Audio.Cd.Motion;

/// <summary>The joints a <see cref="MotionTrack"/> keeps. L and R are the rig's (docs/notes/avatar/dance-moves.md): L is x &lt; 0, the person's own RIGHT.</summary>
public enum MotionJoint { Head, Neck, Pelvis, ShoulderL, ShoulderR, ElbowL, ElbowR, WristL, WristR, HipL, HipR, KneeL, KneeR, AnkleL, AnkleR, ToeL, ToeR }

/// <summary>
/// What a stored frame really holds; a part without its flag is zeros and must not be shown. Guess: joints made up from the performer's other moves, never with Body.
/// MicL, MicR: the performer has a hand microphone, in the rig's L or R hand, set over the whole stretch they hold it, at the mouth or not.
/// </summary>
[Flags]
public enum MotionHas : byte { None = 0, Body = 1, Lips = 2, Stage = 4, Guess = 8, MicL = 16, MicR = 32 }

/// <summary>The mouth and brows, 0..1 each except <see cref="Smile"/> and <see cref="Brow"/> (-1..1).</summary>
public readonly record struct LipShape(float Open, float Wide, float Round, float Press, float Smile, float Brow);

/// <summary>
/// Where the performer is on the stage, m, in one space for every camera: X left to right as the audience sees it,
/// Z towards the audience, (0,0) the middle of where they were. Yaw in radians: 0 faces the audience, positive turns to +X.
/// </summary>
public readonly record struct StageSpot(float X, float Z, float Yaw);

/// <summary>
/// The lead performer of a video as positions only, never a picture: joints, mouth and place on the stage, a frame every
/// 1/<see cref="Rate"/> s from the start of the CD's audio. Written by <c>tools/video-track.py</c> as <c>&lt;id&gt;.motion</c>
/// beside the CD's Ogg. Pure C#, no Godot; immutable once read, so any thread may sample it.
///
/// <para>File: gzip of, little endian: "UMOT", u8 version, u8 rate, i32 frames, i32 cameras, then per frame
/// (<see cref="FrameBytes"/>): u8 <see cref="MotionHas"/>, u8 confidence, 17 joints x 3 i16 (mm), i16 stage x (cm), i16
/// stage z (cm), i16 yaw (mrad), u16 shot (one more at each camera cut), u8 open, wide, round, press (0..255), i8 smile,
/// brow (-127..127), and from version 2 u8 hand L, hand R (0 not known, 1 a fist .. 255 open). Joints are in the rig's author space, facing +Z: +Y up from the floor, x and z from the pelvis,
/// scaled so the standing pelvis is at 0.935 m. The turn of the body is only in the yaw.</para>
/// </summary>
public sealed class MotionTrack
{
    public const int Version = 2, Joints = 17, FrameBytes = HandsAt + 2;
    private const int HandsAt = 2 + Joints * 6 + 8 + 6;   // a frame of version 1 ends here
    /// <summary>Refused above this: 15 minutes at 50 Hz.</summary>
    public const int MaxFrames = 45000;
    /// <summary>Seconds a part takes to come in after a gap, and to go before one.</summary>
    public const float Fade = 0.3f;

    public int Rate { get; }
    public int Frames { get; }
    /// <summary>Camera positions the video was put together from.</summary>
    public int Cameras { get; }
    public float Duration => Frames / (float)Rate;
    /// <summary>Share of the track each part was seen, 0..1.</summary>
    public float DanceShare { get; }
    public float LipShare { get; }
    public float StageShare { get; }
    /// <summary>Share of the track whose moves were made up, on top of <see cref="DanceShare"/>.</summary>
    public float GuessShare { get; }

    private readonly byte[] _data;
    private readonly byte[]? _mic;   // the hand the microphone is in at each frame, 0 L 1 R, kept through the frames that say nothing; null: none
    private readonly int _size;   // bytes of a frame
    private readonly float[] _body, _all, _lips, _stage;   // fade weight per frame; _all: seen or made up

    private MotionTrack(int rate, int frames, int cameras, byte[] data, int size)
    {
        _size = size;
        (Rate, Frames, Cameras, _data) = (rate, frames, cameras, data);
        (_body, DanceShare) = Weights(MotionHas.Body);
        (_all, float all) = Weights(MotionHas.Body | MotionHas.Guess);
        GuessShare = MathF.Max(0f, all - DanceShare);
        (_lips, LipShare) = Weights(MotionHas.Lips);
        (_stage, StageShare) = Weights(MotionHas.Stage);
        StaysPut = Still();
        _mic = Mic();
    }

    /// <summary>Whether the video shows a hand microphone. A file from before this was looked at has none: the show's headset.</summary>
    public bool HandMic => _mic != null;

    /// <summary>The hand the microphone is in at a time, 0 the rig's L, 1 its R: that of the last stretch that says so (the first, before it). -1 with no hand microphone.</summary>
    public int MicHandAt(double t) => _mic == null ? -1 : _mic[Math.Clamp((int)(t * Rate), 0, Frames - 1)];

    private byte[]? Mic()
    {
        const MotionHas either = MotionHas.MicL | MotionHas.MicR;
        int first = 0;
        while (first < Frames && ((MotionHas)_data[first * _size] & either) == 0) first++;
        if (first == Frames) return null;
        var hand = new byte[Frames];
        byte now = (byte)(((MotionHas)_data[first * _size] & MotionHas.MicL) != 0 ? 0 : 1);
        for (int i = 0; i < Frames; i++)
        {
            var has = (MotionHas)_data[i * _size] & either;
            if (has != 0) now = (byte)((has & MotionHas.MicL) != 0 ? 0 : 1);
            hand[i] = now;
        }
        return hand;
    }

    /// <summary>
    /// Whether the performer hardly moves about in what was seen (at least <see cref="StillSeen"/> s, nearly all of it within
    /// <see cref="StillRange"/>): then they are taken to stand where they were last seen through the gaps too.
    /// </summary>
    public bool StaysPut { get; }
    private const float StillSeen = 10f, StillRange = 1f;

    private bool Still()
    {
        var x = new List<short>();
        var z = new List<short>();
        for (int i = 0; i < Frames; i++)
        {
            if (_stage[i] <= 0f) continue;
            x.Add(BitConverter.ToInt16(_data, i * _size + 2 + Joints * 6));
            z.Add(BitConverter.ToInt16(_data, i * _size + 4 + Joints * 6));
        }
        return x.Count >= StillSeen * Rate && Range(x) <= StillRange && Range(z) <= StillRange;

        static float Range(List<short> v)
        {
            v.Sort();
            int off = v.Count / 50;   // a stray place or two is no walk
            return (v[^(1 + off)] - v[off]) * 0.01f;
        }
    }

    /// <summary>In a gap of a performer who <see cref="StaysPut"/>: where they were last seen (or will be first), facing the audience. False anywhere else.</summary>
    public bool HeldStage(double t, out StageSpot spot)
    {
        spot = default;
        if (!StaysPut || !(t >= 0) || t * Rate >= Frames) return false;
        int at = (int)(t * Rate), i = at;
        if (_stage[at] > 0f) return false;
        while (i >= 0 && _stage[i] <= 0f) i--;
        if (i < 0) for (i = at; i < Frames && _stage[i] <= 0f;) i++;
        const int off = 2 + Joints * 6;
        spot = new StageSpot(I16(i, off, i, 0f, 0.01f), I16(i, off + 2, i, 0f, 0.01f), 0f);
        return true;
    }

    private (float[], float) Weights(MotionHas part)
    {
        var w = new float[Frames];
        int seen = 0;
        float step = 1f / (Fade * Rate), v = 1f;   // a part there from the start does not fade in
        for (int i = 0; i < Frames; i++)
        {
            bool has = ((MotionHas)_data[i * _size] & part) != 0;
            if (has) seen++;
            v = has ? Math.Min(1f, v + step) : 0f;
            w[i] = v;
        }
        v = 1f;
        for (int i = Frames - 1; i >= 0; i--)
        {
            v = w[i] > 0f ? Math.Min(1f, v + step) : 0f;
            w[i] = Math.Min(w[i], v);
        }
        return (w, Frames == 0 ? 0f : seen / (float)Frames);
    }

    /// <summary>Reads a file's bytes; null when it is not one of ours or is damaged (it comes over the network).</summary>
    public static MotionTrack? Read(byte[] file)
    {
        try
        {
            using var zip = new GZipStream(new MemoryStream(file), CompressionMode.Decompress);
            var head = new byte[14];
            zip.ReadExactly(head);
            if (head[0] != 'U' || head[1] != 'M' || head[2] != 'O' || head[3] != 'T' || head[4] is < 1 or > Version) return null;
            int rate = head[5], frames = BitConverter.ToInt32(head, 6), cameras = BitConverter.ToInt32(head, 10);
            if (rate is < 5 or > 50 || frames is < 1 or > MaxFrames) return null;
            int size = head[4] == 1 ? HandsAt : FrameBytes;
            var data = new byte[frames * size];
            zip.ReadExactly(data);
            return new MotionTrack(rate, frames, Math.Clamp(cameras, 0, 999), data, size);
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { return null; }
    }

    private bool At(double t, float[] weights, out int i, out int j, out float f, out float weight)
    {
        double x = t * Rate;
        i = j = 0;
        f = weight = 0f;
        if (!(x >= 0) || x >= Frames) return false;
        i = (int)x;
        j = Math.Min(i + 1, Frames - 1);
        f = (float)(x - i);
        weight = weights[i];
        if (weight <= 0f) return false;
        if (weights[j] <= 0f || Shot(i) != Shot(j)) (j, f) = (i, 0f);   // never between two cameras
        else weight += (weights[j] - weight) * f;
        return true;
    }

    private float I16(int frame, int at, int j, float f, float scale)
    {
        float a = BitConverter.ToInt16(_data, frame * _size + at), b = BitConverter.ToInt16(_data, j * _size + at);
        return (a + (b - a) * f) * scale;
    }

    private int Shot(int frame) => BitConverter.ToUInt16(_data, frame * _size + 2 + Joints * 6 + 6);

    /// <summary>The camera shot at a time: a new number after each cut; -1 outside the track.</summary>
    public int ShotAt(double t) => t >= 0 && t * Rate < Frames ? Shot((int)(t * Rate)) : -1;

    /// <summary>Fills x, y, z of each <see cref="MotionJoint"/> (51 floats, m). Returns how much to show, 0 (nothing seen, the span is untouched) to 1.
    /// <paramref name="guess"/> also gives the moves made up for what the video did not show.</summary>
    public float SampleBody(double t, Span<float> xyz, bool guess = false)
    {
        if (!At(t, guess ? _all : _body, out int i, out int j, out float f, out float w)) return 0f;
        for (int k = 0; k < Joints * 3; k++) xyz[k] = I16(i, 2 + k * 2, j, f, 0.001f);
        return w;
    }

    /// <summary>Whether the moves at a time are made up, not seen.</summary>
    public bool GuessedAt(double t) => t >= 0 && t * Rate < Frames && ((MotionHas)_data[(int)(t * Rate) * _size] & MotionHas.Guess) != 0;

    /// <summary>How open each hand is at a time, 0 a fist .. 1 open, the rig's L then R; -1 where it is not known. <paramref name="guess"/> as for the body.</summary>
    public (float L, float R) SampleHands(double t, bool guess = false)
    {
        if (_size <= HandsAt || !At(t, guess ? _all : _body, out int i, out int j, out float f, out _)) return (-1f, -1f);
        return (Hand(0), Hand(1));

        float Hand(int k)
        {
            float a = _data[i * _size + HandsAt + k], b = _data[j * _size + HandsAt + k];
            return a == 0f ? -1f : ((b == 0f ? a : a + (b - a) * f) - 1f) / 254f;
        }
    }

    /// <summary>The mouth at a time, and how much to show of it, 0..1.</summary>
    public float SampleLips(double t, out LipShape lips)
    {
        lips = default;
        if (!At(t, _lips, out int i, out int j, out float f, out float w)) return 0f;
        const int at = 2 + Joints * 6 + 8;
        float U(int k) { float a = _data[i * _size + at + k], b = _data[j * _size + at + k]; return (a + (b - a) * f) / 255f; }
        float S(int k) { float a = (sbyte)_data[i * _size + at + k], b = (sbyte)_data[j * _size + at + k]; return (a + (b - a) * f) / 127f; }
        lips = new LipShape(U(0), U(1), U(2), U(3), S(4), S(5));
        return w;
    }

    /// <summary>The place on the stage at a time, and how much to trust it, 0..1.</summary>
    public float SampleStage(double t, out StageSpot spot)
    {
        spot = default;
        if (!At(t, _stage, out int i, out int j, out float f, out float w)) return 0f;
        const int at = 2 + Joints * 6;
        float a = I16(i, at + 4, i, 0f, 0.001f), b = I16(j, at + 4, j, 0f, 0.001f);
        spot = new StageSpot(I16(i, at, j, f, 0.01f), I16(i, at + 2, j, f, 0.01f), a + MathF.IEEERemainder(b - a, MathF.Tau) * f);
        return w;
    }

    /// <summary>
    /// A made-up track for checks and previews: a figure stepping side to side, arms swinging, the hands opening as they go up, mouth opening twice a second,
    /// a new camera every 4 s, and nothing seen from 10 to 12 s of every 20 (with <paramref name="guess"/> its moves there are marked as made up). With <paramref name="still"/> the figure keeps to one spot.
    /// With <paramref name="mic"/> it holds a hand microphone, in the L for the first half and the R after, that hand by the chin.
    /// </summary>
    public static byte[] Synth(float seconds, int rate = 25, bool guess = false, bool still = false, bool mic = false)
    {
        int n = Math.Clamp((int)(seconds * rate), 1, MaxFrames);
        using var to = new MemoryStream();
        using (var zip = new GZipStream(to, CompressionLevel.Fastest, true))
        using (var w = new BinaryWriter(zip))
        {
            w.Write("UMOT"u8);
            w.Write((byte)Version);
            w.Write((byte)rate);
            w.Write(n);
            w.Write(3);
            Span<float> p = stackalloc float[Joints * 3];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate, s = MathF.Sin(t * MathF.PI * 2f), up = 0.5f + 0.5f * s;
                bool seen = t % 20f is < 10f or >= 12f, body = seen || guess;
                int micSide = i < n / 2 ? -1 : 1;
                var holds = !mic ? MotionHas.None : micSide < 0 ? MotionHas.MicL : MotionHas.MicR;
                w.Write((byte)(holds | (seen ? MotionHas.Body | MotionHas.Lips | MotionHas.Stage : guess ? MotionHas.Guess : MotionHas.None)));
                w.Write((byte)(seen ? 230 : 0));
                void Put(Span<float> q, MotionJoint j, float x, float y, float z) => (q[(int)j * 3], q[(int)j * 3 + 1], q[(int)j * 3 + 2]) = (x, y, z);
                p.Clear();
                if (body)
                {
                    float hip = 0.915f + 0.02f * MathF.Abs(s);
                    Put(p, MotionJoint.Pelvis, 0, hip, 0);
                    Put(p, MotionJoint.Neck, 0.03f * s, hip + 0.59f, 0);
                    Put(p, MotionJoint.Head, 0.04f * s, hip + 0.75f, 0.02f);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        int r = side > 0 ? 1 : 0;
                        float lift = side > 0 ? up : 1f - up;
                        Put(p, MotionJoint.ShoulderL + r, 0.18f * side, hip + 0.51f, 0);
                        Put(p, MotionJoint.ElbowL + r, 0.4f * side, hip + 0.4f + 0.2f * lift, 0.05f);
                        Put(p, MotionJoint.WristL + r, 0.42f * side, hip + 0.4f + 0.44f * lift, 0.1f);
                        Put(p, MotionJoint.HipL + r, 0.09f * side, hip, 0);
                        Put(p, MotionJoint.KneeL + r, 0.11f * side, 0.5f, 0.06f);
                        Put(p, MotionJoint.AnkleL + r, 0.12f * side, 0.085f, 0);
                        Put(p, MotionJoint.ToeL + r, 0.13f * side, 0.03f, 0.16f);
                        if (!mic || side != micSide) continue;
                        Put(p, MotionJoint.ElbowL + r, 0.22f * side, hip + 0.27f, 0.11f);
                        Put(p, MotionJoint.WristL + r, 0.08f * side, hip + 0.48f, 0.23f);
                    }
                }
                foreach (float v in p) w.Write((short)MathF.Round(v * 1000f));
                w.Write((short)(seen ? (still ? 15f : 200f) * MathF.Sin(t * 0.4f) : 0));
                w.Write((short)(seen ? (still ? 20f : 80f) * MathF.Cos(t * 0.3f) : 0));
                w.Write((short)(seen ? 500f * MathF.Sin(t * 0.5f) : 0));
                w.Write((ushort)(t / 4f));
                float open = seen ? MathF.Abs(MathF.Sin(t * MathF.PI * 2f)) : 0f;
                w.Write((byte)(open * 200f));
                w.Write((byte)(seen ? 90 : 0));
                w.Write((byte)((1f - open) * (seen ? 120f : 0f)));
                w.Write((byte)0);
                w.Write((sbyte)(seen ? 40 : 0));
                w.Write((sbyte)0);
                w.Write((byte)(body ? 1 + (1f - up) * 254f : 0f));
                w.Write((byte)(body ? 1 + up * 254f : 0f));
            }
        }
        return to.ToArray();
    }
}

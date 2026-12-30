using System.Numerics;
using UnitSport.Avatar;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The closed fist's grip on the sword's handle (#1371, src/Avatar/HandGrip.cs, linked in): the one description the fist mesh and the sword's placement share.</summary>
public class HandGripTests
{
    private const float Tolerance = 0.003f;   // 3 mm
    private static readonly HandGrip G = HandGrip.Sword;
    public static IEnumerable<object[]> Grips => new[]
    {
        new object[] { GripId.Sword }, new object[] { GripId.Microphone },
        new object[] { GripId.Guitar }, new object[] { GripId.Stick },
        new object[] { GripId.LapBar }, new object[] { GripId.Case }, new object[] { GripId.Cart },
        new object[] { GripId.Wand },
        new object[] { GripId.StemRight },
        new object[] { GripId.StemLeft },
        new object[] { GripId.SkiPoles },
    };

    private static Vector3[] Ring(HandGrip g, int finger)
    {
        var pts = new Vector3[HandGrip.Segments + 1];
        g.RingPoints(finger, pts);
        return pts;
    }

    [Theory, MemberData(nameof(Grips))]
    public void The_handle_axis_passes_through_every_fingers_ring_centre(GripId id)
    {
        var G = HandGrip.Of(id);
        for (int i = 0; i < 4; i++)
            Assert.True(G.DistanceToAxis(G.RingCentre(i)) < 0.0005f, $"finger {i}");
        Assert.True(G.DistanceToAxis(G.Centre) < 0.0005f);
    }

    [Theory, MemberData(nameof(Grips))]
    public void Every_finger_segment_lies_against_the_handles_surface_within_3_mm(GripId id)
    {
        var G = HandGrip.Of(id);
        for (int i = 0; i < 4; i++)
        {
            var pts = Ring(G, i);
            for (int k = 0; k < HandGrip.Segments; k++)
            {
                // the middle of a segment is the finger's centreline: half a finger's thickness from the handle's surface
                var mid = (pts[k] + pts[k + 1]) * 0.5f;
                float inner = G.DistanceToAxis(mid) - HandGrip.FingerThick * 0.5f;
                Assert.True(Math.Abs(inner - G.HandleRadius) < Tolerance, $"finger {i} segment {k}: {inner * 1000:F1} mm from the axis, the handle is {G.HandleRadius * 1000:F1}");
                // and along the whole segment nothing is nearer than the surface: no finger passes through the handle
                for (float t = 0f; t <= 1f; t += 0.1f)
                    Assert.True(G.DistanceToAxis(Vector3.Lerp(pts[k], pts[k + 1], t)) - HandGrip.FingerThick * 0.5f > G.HandleRadius - 0.001f);
            }
        }
    }

    [Theory, MemberData(nameof(Grips))]
    public void The_fingers_wrap_most_of_the_way_round_and_end_on_the_far_side(GripId id)
    {
        var G = HandGrip.Of(id);
        var pts = Ring(G, 1);
        var c = G.RingCentre(1);
        var f = G.Finger;
        // from the knuckle (at the bottom, the palm's side) round over the top
        float top = Vector3.Dot(pts[HandGrip.Segments * 2 / 3] - c, new Vector3(0, 0, 1));
        Assert.True(top > G.HandleRadius, "a finger passes over the handle's far side");
        Assert.InRange(HandGrip.Wrap * 180f / MathF.PI, 200f, 280f);
        _ = f;
    }

    [Fact]
    public void The_thumb_closes_over_the_index_and_middle_fingers_without_touching_the_handle()
    {
        var th = new Vector3[3];
        G.ThumbPoints(th);
        float over = G.RingRadius + HandGrip.FingerThick * 0.5f + HandGrip.ThumbRadius;
        Assert.True(Math.Abs(G.DistanceToAxis(th[1]) - over) < Tolerance);
        Assert.True(Math.Abs(G.DistanceToAxis(th[2]) - over) < Tolerance);
        // the thumb lies along the handle from the index finger's ring to the middle finger's
        Assert.True(Math.Abs(Vector3.Dot(th[1] - th[2], G.Axis) - (HandGrip.Offset(0) - HandGrip.Offset(1))) < Tolerance);
        for (float t = 0f; t <= 1f; t += 0.05f)
            Assert.True(G.DistanceToAxis(Vector3.Lerp(th[0], th[1], t)) > G.HandleRadius + HandGrip.ThumbRadius - 0.001f);
    }

    [Theory, InlineData(GripId.Sword), InlineData(GripId.Case), InlineData(GripId.Cart)]
    public void The_closing_thumb_never_passes_through_the_handle(GripId id)
    {
        var g = HandGrip.Of(id);
        var th = new Vector3[3];
        g.ThumbPoints(th);
        for (int part = 0; part < 2; part++)
            for (float t = 0f; t <= 1f; t += 0.02f)
            {
                float off = g.DistanceToAxis(Vector3.Lerp(th[part], th[part + 1], t)) - g.HandleRadius - HandGrip.ThumbRadius;
                Assert.True(off > 0f, $"{off * 1000f:F1} mm at {t:F2} of part {part}");
            }
    }

    [Theory, MemberData(nameof(Grips))]
    public void The_palm_does_not_intersect_the_handle(GripId id)
    {
        var G = HandGrip.Of(id);
        var (centre, half) = HandGrip.PalmBox;
        float BoxDistance(Vector3 p)
        {
            var q = Vector3.Abs(p - centre) - half;
            return Vector3.Max(q, Vector3.Zero).Length() + Math.Min(Math.Max(q.X, Math.Max(q.Y, q.Z)), 0f);
        }
        // along the whole handle, as far as it reaches either side of the fist
        for (float s = -0.2f; s <= 0.12f; s += 0.005f)
        {
            var onAxis = G.Centre + G.Axis * s;
            Assert.True(BoxDistance(onAxis) > G.HandleRadius - 0.001f, $"the handle at {s:F3} m is inside the palm ({BoxDistance(onAxis) * 1000:F1} mm from it)");
        }
    }

    [Fact]
    public void The_handle_runs_diagonally_across_the_palm_and_the_blade_points_forward_off_the_forearm()
    {
        // the handle's axis against the hand's own direction (the forearm's): 30 to 45 degrees, the blade forward and across
        float off = MathF.Acos(G.Axis.Y) * 180f / MathF.PI;
        Assert.InRange(off, 30f, 45f);
        // the fingers leave perpendicular to the axis, in the palm's plane
        Assert.True(Math.Abs(Vector3.Dot(G.Axis, G.Finger)) < 1e-5f);
        Assert.Equal(0f, G.Axis.Z);
        // the four fingers stack along the handle, a finger's width apart, the index at the blade's side
        for (int i = 0; i < 3; i++)
            Assert.InRange(HandGrip.Offset(i) - HandGrip.Offset(i + 1), HandGrip.FingerWide, HandGrip.FingerWide * 1.3f);
        Assert.True(HandGrip.Offset(0) > 0f && HandGrip.Offset(3) < 0f);
    }

    [Fact]
    public void The_swords_numbers_are_the_ones_the_fist_was_built_from_before_the_grip_became_a_value()
    {
        var g = HandGrip.Sword;
        Assert.Equal(0.013f, g.HandleRadius);
        Assert.Equal(50f, g.DiagonalDeg);
        Assert.Equal(0.005f, g.AtHandle);
        Assert.Equal(GripKind.Wrap, g.Kind);
        Assert.Equal(0.0225f, g.RingRadius, 5);
        Assert.True((g.Centre - new Vector3(0f, 0.082f, 0.0285f)).Length() < 1e-6f);
        var th = new Vector3[3];
        g.ThumbPoints(th);
        Assert.Equal(new Vector3(0.026f, 0.048f, 0.012f), th[0]);
        // over the index and middle fingers at 3.6 rad, RingRadius + FingerThick / 2 + ThumbRadius from the axis
        Assert.Equal(0.0225f + 0.0095f + 0.0085f, g.DistanceToAxis(th[1]), 4);
    }

    [Fact]
    public void The_microphones_thumb_lies_along_the_handle_towards_the_head_on_the_fingers_open_side()
    {
        var g = HandGrip.Microphone;
        Assert.Equal(GripKind.WrapThumbAlong, g.Kind);
        var th = new Vector3[3];
        g.ThumbPoints(th);
        // touching the handle, parallel to it, reaching past the index finger's ring towards the working end
        Assert.Equal(g.HandleRadius + HandGrip.ThumbRadius, g.DistanceToAxis(th[1]), 4);
        Assert.Equal(g.HandleRadius + HandGrip.ThumbRadius, g.DistanceToAxis(th[2]), 4);
        var along = th[2] - th[1];
        Assert.Equal(HandGrip.ThumbAlongReach, Vector3.Dot(along, g.Axis), 4);
        Assert.True(Vector3.Cross(along, g.Axis).Length() < 1e-4f);
        // opposite the fingers: more than 120 degrees from the middle of the arc they cover, round the handle
        var toThumb = th[1] - g.RingCentre(0);
        toThumb -= g.Axis * Vector3.Dot(toThumb, g.Axis);
        var f = g.Finger;
        var n = new Vector3(0f, 0f, 1f);
        float mid = HandGrip.Wrap * 0.5f;
        var toFingers = f * MathF.Sin(mid) - n * MathF.Cos(mid);
        float angle = MathF.Acos(Vector3.Dot(Vector3.Normalize(toThumb), toFingers)) * 180f / MathF.PI;
        Assert.True(angle > 120f, $"the thumb is {angle:F0} degrees from the fingers' middle");
    }

    [Fact]
    public void The_microphones_fingers_stay_below_its_collar_and_the_thumb_too()
    {
        var g = HandGrip.Microphone;
        const float collarFoot = 0.045f, handleFoot = -0.075f;   // MicModel's grip tube ends at the collar
        // where on the handle (its own axis, from the mesh origin) each ring sits
        for (int i = 0; i < 4; i++)
        {
            float at = g.AtHandle + HandGrip.Offset(i);
            Assert.InRange(at - HandGrip.FingerWide * 0.5f, handleFoot, collarFoot);
            Assert.InRange(at + HandGrip.FingerWide * 0.5f, handleFoot, collarFoot);
        }
        var th = new Vector3[3];
        g.ThumbPoints(th);
        float tip = g.AtHandle + Vector3.Dot(th[2] - g.Centre, g.Axis) + HandGrip.ThumbRadius;
        Assert.True(tip < collarFoot, $"the thumb's tip reaches {tip * 1000f:F0} mm on the handle, the collar starts at {collarFoot * 1000f:F0}");
    }

    [Fact]
    public void Only_the_grips_own_hands_close()
    {
        Assert.True(HandGrip.Closes(GripId.Sword, true) && HandGrip.Closes(GripId.Sword, false));
        Assert.True(HandGrip.Closes(GripId.LapBar, true) && HandGrip.Closes(GripId.LapBar, false));
        Assert.True(HandGrip.Closes(GripId.Microphone, true));
        Assert.False(HandGrip.Closes(GripId.Microphone, false));
        Assert.True(HandGrip.Closes(GripId.Case, true) && !HandGrip.Closes(GripId.Case, false));
        Assert.True(HandGrip.Closes(GripId.Cart, true) && HandGrip.Closes(GripId.Cart, false));
        // the guitar's fist is the fretting hand's: the figure's left, the rig's right (left = false)
        Assert.True(HandGrip.Closes(GripId.Guitar, false));
        Assert.False(HandGrip.Closes(GripId.Guitar, true));
        // a drumstick in each hand
        Assert.True(HandGrip.Closes(GripId.Stick, true) && HandGrip.Closes(GripId.Stick, false));
        Assert.False(HandGrip.Closes(GripId.None, true) || HandGrip.Closes(GripId.None, false));
    }

    [Fact]
    public void The_guitars_neck_grip_is_declared_where_the_neck_is_authored()
    {
        var g = HandGrip.Guitar;
        Assert.Equal(GripKind.WrapThumbAlong, g.Kind);   // the thumb along the back of the neck, opposite the fingers over the fretboard
        Assert.Equal(0.019f, g.HandleRadius);           // the neck tube's radius where the fingers sit (JazzInstruments)
        Assert.Equal(70f, g.DiagonalDeg);               // the neck nearer the forearm's line than the microphone's
        Assert.Equal(0f, g.AtHandle);                   // the mesh's origin at the fingers' middle on the neck
        Assert.Equal(HandGrip.Guitar, HandGrip.Of(GripId.Guitar));
        // the thumb lies along the handle on the fingers' open side, as the microphone's does
        var th = new Vector3[3];
        g.ThumbPoints(th);
        Assert.Equal(g.HandleRadius + HandGrip.ThumbRadius, g.DistanceToAxis(th[1]), 4);
        Assert.Equal(g.HandleRadius + HandGrip.ThumbRadius, g.DistanceToAxis(th[2]), 4);
    }

    [Fact]
    public void The_drumsticks_grip_is_a_hammer_wrap_on_a_thin_stick()
    {
        var g = HandGrip.Stick;
        Assert.Equal(GripKind.Wrap, g.Kind);
        Assert.Equal(0.0075f, g.HandleRadius);          // the stick tube's radius (JazzInstruments)
        Assert.Equal(50f, g.DiagonalDeg);
        Assert.Equal(0f, g.AtHandle);
        Assert.Equal(HandGrip.Stick, HandGrip.Of(GripId.Stick));
        // the thumb closes over the index and middle fingers, as the sword's does
        var th = new Vector3[3];
        g.ThumbPoints(th);
        float over = g.RingRadius + HandGrip.FingerThick * 0.5f + HandGrip.ThumbRadius;
        Assert.Equal(over, g.DistanceToAxis(th[1]), 4);
        Assert.Equal(over, g.DistanceToAxis(th[2]), 4);
    }

    [Fact]
    public void A_paws_finger_rings_have_the_same_axis_and_a_wider_radius()
    {
        var g = HandGrip.Microphone;
        var thin = new Vector3[HandGrip.Segments + 1];
        var fat = new Vector3[HandGrip.Segments + 1];
        g.RingPoints(1, thin);
        g.RingPoints(1, fat, HandGrip.PawFingerThick);
        float t = g.DistanceToAxis(thin[3]), f = g.DistanceToAxis(fat[3]);
        Assert.True(f - t > 0.002f, $"{(f - t) * 1000f:F1} mm wider");
    }
}

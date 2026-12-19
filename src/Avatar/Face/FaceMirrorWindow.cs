namespace UnitSport.Avatar.Face;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests).

/// <summary>
/// The timing of the first-person face mirror (#2495, <c>Player/FaceMirror</c>): it slides up while a face is held,
/// lingers <see cref="LingerSeconds"/> after the face has ended, then slides back down. It moves by a linear
/// <see cref="Slide"/> that only ever climbs or falls at a fixed rate, so a new pick during the linger or the slide
/// out brings it back up from where it is, with no jump. Not <c>allowed</c> (third person, riding, VR) it is away at once.
/// </summary>
public sealed class FaceMirrorWindow
{
    /// <summary>How long the window stays after the face has ended, s.</summary>
    public const double LingerSeconds = 2.0;
    /// <summary>A full slide up, s.</summary>
    public const double SlideInSeconds = 0.35;
    /// <summary>A full slide down, s.</summary>
    public const double SlideOutSeconds = 0.3;

    /// <summary>0 away .. 1 fully up, linear in time.</summary>
    public double Slide { get; private set; }

    /// <summary>Seconds of linger left (the full time while a face is held).</summary>
    public double Linger { get; private set; }

    /// <summary>Anywhere but away, or still wanted: the picture must be drawn.</summary>
    public bool Active => Slide > 0.0 || Linger > 0.0;

    /// <summary>Whether it is moving up or staying (not sliding down).</summary>
    public bool Up => Linger > 0.0;

    /// <summary>Where the window is, 0 away .. 1 up: <see cref="Slide"/> eased (a smoothstep, in and out).</summary>
    public float Position => Ease(Slide);

    /// <summary>The easing of a slide.</summary>
    public static float Ease(double slide)
    {
        float s = (float)System.Math.Clamp(slide, 0.0, 1.0);
        return s * s * (3f - 2f * s);
    }

    /// <summary>One frame: <paramref name="held"/> a face is held now, <paramref name="allowed"/> the mirror may be shown at all.</summary>
    public void Step(double dt, bool held, bool allowed)
    {
        if (!allowed)
        {
            Slide = 0.0;
            Linger = 0.0;
            return;
        }
        if (held) Linger = LingerSeconds;
        else if (Linger > 0.0) Linger = System.Math.Max(0.0, Linger - dt);
        double rate = Up ? dt / SlideInSeconds : -dt / SlideOutSeconds;
        Slide = System.Math.Clamp(Slide + rate, 0.0, 1.0);
    }

    /// <summary>
    /// Singing along in third person (#2501): the camera is this far round from the face's direction (0 deg looking at the
    /// face, 180 deg right behind the head) when the face is hidden from it, and back under <see cref="SeenBelowDegrees"/>
    /// it sees the face again: two limits, so the edge does not flicker.
    /// </summary>
    public const double HiddenAboveDegrees = 100.0, SeenBelowDegrees = 80.0;

    /// <summary>Whether the camera, <paramref name="degrees"/> round from the face's direction, cannot see the face: the new state from the old one (<paramref name="hidden"/>).</summary>
    public static bool FaceHidden(double degrees, bool hidden) =>
        hidden ? degrees >= SeenBelowDegrees : degrees > HiddenAboveDegrees;
}

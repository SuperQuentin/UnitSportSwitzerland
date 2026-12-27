using System;
using System.Collections.Generic;
using UnitSport.Core;

namespace UnitSport.Adventure.Rewards;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/rephotography.md).

/// <summary>
/// An old photograph to take again (#2639, main story step 5): where its photographer stood, which way the camera looked
/// and how wide, what it shows. It is a <see cref="PhotoSpot"/> (<see cref="Spot"/>, a disc of a few metres and not 150)
/// with a framing on top. The picture is <c>assets/adventure/oldphotos/&lt;id&gt;.jpg</c>, rendered from the game itself
/// (<c>tools/oldphoto.sh</c>), never a real archive photograph.
/// </summary>
/// <param name="Id">Lower case and dashes: the picture's file name and the id in saves. Never renamed once shipped.</param>
/// <param name="StandE">The stand, LV95 (as <see cref="PhotoSpot.StandE"/>).</param>
/// <param name="Heading">Which way the camera looked, degrees from true north, clockwise.</param>
/// <param name="Pitch">Up from the horizontal, degrees.</param>
/// <param name="Zoom">The phone lens that frames it (<see cref="Lenses"/>): what the player must pick.</param>
/// <param name="TargetE">What it shows: a point the camera must see from the stand (the server checks the line of sight).</param>
public sealed record OldPhoto(string Id, string Title, int Year, double StandE, double StandN, float Heading, float Pitch, float Zoom,
    double TargetE, double TargetN, float TargetAlt, string Target)
{
    /// <summary>One line on its back, shown under the two pictures.</summary>
    public string Caption { get; init; } = "";
    /// <summary>How far from the stand still counts, metres: a few steps. Wider only where nobody could stand closer.</summary>
    public float Radius { get; init; } = 8;
    /// <summary>
    /// How far the search's centre lies from the stand, metres east and north: the quest marker shows that centre, so the last
    /// steps are found with the ghost. (0, 0) marks the stand itself.
    /// </summary>
    public (double East, double North) Hunt { get; init; }
    /// <summary>Extra slack for the framing (1: the usual): for a picture whose edges are hard to tell.</summary>
    public float Slack { get; init; } = 1;

    /// <summary>The phone's lenses (×), the only zooms there are to match.</summary>
    public static readonly float[] Lenses = [1f, 2f, 5f];
    /// <summary>The phone's vertical field of view at 1×, degrees.</summary>
    public const float LensFov = 58f;
    /// <summary>The picture's shape, width over height, inside its white border.</summary>
    public const float Aspect = 4f / 3f;
    /// <summary>The white border, as a share of the whole print's height (the same width on all four sides).</summary>
    public const float Border = 0.045f;
    /// <summary>The whole print's shape, its border included.</summary>
    public const float PrintAspect = Aspect * (1 - 2 * Border) + 2 * Border;

    /// <summary>The picture's vertical field of view, degrees.</summary>
    public float Fov => FovOf(Zoom);

    public static float FovOf(float zoom) => (float)(2 * Math.Atan(Math.Tan(LensFov * Math.PI / 360) / zoom) * 180 / Math.PI);

    /// <summary>The photo spot under it: the same judge checks the stand and the line of sight.</summary>
    public PhotoSpot Spot => new(SpotId, Title, StandE, StandN, Radius, TargetE, TargetN, TargetAlt, Target);

    /// <summary>What an album photo that matched it carries (<c>PhotoMeta.Spot</c>): the pair is kept that way.</summary>
    public string SpotId => Prefix + Id;
    public const string Prefix = "old:";
}

/// <summary>
/// The old photographs (#2639), the same list on every peer. The prologue's Bettmerhorn first; step 6 of #2393 adds the
/// others (how: <c>docs/notes/adventure/rephotography.md</c>).
/// </summary>
public static class OldPhotos
{
    public static readonly OldPhoto[] All =
    [
        // the edge of the summit plateau, some 10 m north of the top: nothing in front, the ice from its bend to Konkordia. From
        // further back the ridge hides it: every point of these 5 m has its line of sight a metre clear of the ground or more
        new("bettmerhorn-1957", "The Aletsch from the Bettmerhorn", 1957, 2649326, 1140566, 341, -8, 1, 2648549, 1143455, 2195, "the Great Aletsch Glacier")
        {
            Caption = "\"Papa says the ice has always been here.\"",
            Hunt = (30, -45),
            Radius = 5,
        },
    ];

    /// <summary>The checks' photos (<c>--story-test</c>); empty for players.</summary>
    public static List<OldPhoto> Extra { get; } = new();

    /// <summary>An old photo by its id, or by the spot id an album photo carries; null for none.</summary>
    public static OldPhoto? Resolve(string id)
    {
        if (id.StartsWith(OldPhoto.Prefix, StringComparison.Ordinal)) id = id[OldPhoto.Prefix.Length..];
        foreach (var p in All)
            if (p.Id == id) return p;
        foreach (var p in Extra)
            if (p.Id == id) return p;
        return null;
    }
}

/// <summary>
/// How a camera stands to an old photo (#2639): how far from the stand and which way it lies, how far the view is off. The
/// ghost, its guides and the judge all read this one, so what looks right is right.
/// </summary>
/// <param name="Metres">Horizontal distance to the stand.</param>
/// <param name="ToStand">The stand's bearing from here, degrees from the way the camera looks (0 ahead, 90 to the right).</param>
/// <param name="Turn">Degrees to turn to the right to look its way (negative: left).</param>
/// <param name="Tilt">Degrees to look up (negative: down).</param>
/// <param name="ZoomOff">The picture's magnification over this view's: over 1, zoom in.</param>
public readonly record struct RephotoAim(double Metres, double ToStand, double Turn, double Tilt, double ZoomOff, bool There, bool Framed, bool Zoomed)
{
    /// <summary>Everything matches (the line of sight aside, which only the server knows).</summary>
    public bool Match => There && Framed && Zoomed;
    /// <summary>0 at the ghost's edge (<see cref="Rephoto.GhostRange"/>) to 1 on the stand, on a scale of ratios: each halving of the distance warms as much.</summary>
    public float Warmth { get; init; }
}

/// <summary>
/// The rephotography judge (#2639): the stand and the line of sight by <see cref="PhotoJudge"/>, and the framing compared with
/// the old picture's. Forgiving enough for a thumbstick: <see cref="FrameSlack"/> of the picture's height either way.
/// </summary>
public static class Rephoto
{
    /// <summary>The ghost shows within this of the stand, metres.</summary>
    public const float GhostRange = 300;
    /// <summary>How far the view may be turned or tilted off, as a share of the picture's vertical field of view (58° at 1×: 5.8°).</summary>
    public const float FrameSlack = 0.10f;
    /// <summary>...and never less than this, degrees (a 5× lens is 12.7° high).</summary>
    public const float MinSlackDeg = 1.8f;
    /// <summary>The magnification may differ by this factor (the lens still easing, a rounding): never a whole lens step.</summary>
    public const float ZoomSlack = 1.15f;

    public static float SlackDeg(OldPhoto p) => Math.Max(p.Fov * FrameSlack, MinSlackDeg) * p.Slack;

    /// <summary>How a camera at LV95 (<paramref name="e"/>, <paramref name="n"/>) looking along a bearing from true north stands to the photo.</summary>
    public static RephotoAim Aim(OldPhoto p, double e, double n, float yawDeg, float pitchDeg, float fovDeg)
    {
        double metres = GlobalPos.HorizontalDistance(p.StandE, p.StandN, e, n);
        double bearing = Math.Atan2(p.StandE - e, p.StandN - n) * 180 / Math.PI - Terrain.Format.SwissGeodesy.GridConvergenceDeg(e, n);
        double turn = PhotoJudge.AngleDiff(p.Heading, yawDeg), tilt = p.Pitch - pitchDeg;
        // a turn sweeps less of the picture the higher the camera looks
        double across = turn * Math.Cos(p.Pitch * Math.PI / 180);
        double zoom = Math.Tan(fovDeg * Math.PI / 360) / Math.Tan(p.Fov * Math.PI / 360);
        double slack = SlackDeg(p);
        float warmth = metres <= p.Radius ? 1
            : metres >= GhostRange ? 0
            : (float)(Math.Log(GhostRange / metres) / Math.Log(GhostRange / p.Radius));
        return new RephotoAim(metres, metres < 0.01 ? 0 : PhotoJudge.AngleDiff(bearing, yawDeg), turn, tilt, zoom,
            metres <= p.Radius, Math.Abs(across) <= slack && Math.Abs(tilt) <= slack, zoom <= ZoomSlack && zoom >= 1 / ZoomSlack)
        { Warmth = warmth };
    }

    public static RephotoAim Aim(OldPhoto p, GlobalPos at, float yawDeg, float pitchDeg, float fovDeg)
    {
        var (e, n, _) = at.Lv95;
        return Aim(p, e, n, yawDeg, pitchDeg, fovDeg);
    }

    /// <summary>
    /// The server's verdict on a shot: the body where the server has it, the framing the client reports, the line of sight over
    /// the coarse terrain (<paramref name="ground"/>; null where unknown: clear) along the old picture's own view.
    /// </summary>
    public static PhotoVerdict Judge(OldPhoto p, GlobalPos at, float eyeAlt, float yawDeg, float pitchDeg, float fovDeg, Func<double, double, float?> ground)
    {
        var (e, n, _) = at.Lv95;
        return Judge(p, e, n, eyeAlt, yawDeg, pitchDeg, fovDeg, ground);
    }

    public static PhotoVerdict Judge(OldPhoto p, double e, double n, float eyeAlt, float yawDeg, float pitchDeg, float fovDeg, Func<double, double, float?> ground)
    {
        var aim = Aim(p, e, n, yawDeg, pitchDeg, fovDeg);
        if (!aim.There) return PhotoVerdict.NotThere;
        if (!aim.Zoomed) return PhotoVerdict.OffZoom;
        if (!aim.Framed) return PhotoVerdict.OffTarget;
        // the framing is the old picture's: the rest is judged along that, so a target near its edge is never lost to the slack
        return PhotoJudge.Judge(p.Spot, e, n, eyeAlt, p.Heading, p.Pitch, p.Fov, ground);
    }

    public static string Why(PhotoVerdict v) => v switch
    {
        PhotoVerdict.NotThere => "Not quite where it was taken.",
        PhotoVerdict.OffTarget => "Not lined up with the old photo yet.",
        PhotoVerdict.OffZoom => "The old photo was taken with another lens. Try the zoom.",
        PhotoVerdict.Blocked => "Something is in the way of the view.",
        PhotoVerdict.Unknown => "That photo is not asked for now.",
        _ => "",
    };
}

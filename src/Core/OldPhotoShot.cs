using System.Globalization;
using System.IO;
using Godot;
using UnitSport.Adventure.Rewards;
using UnitSport.Phone;

namespace UnitSport.Core;

/// <summary>
/// <c>--oldphoto &lt;id&gt;,&lt;out.png&gt;[,&lt;seconds&gt;]</c> (#2639, driven by <c>tools/oldphoto.sh</c>): one picture from an old photo's stand,
/// along its own axes and through its lens, so the ghost lies on the view to the pixel. The world is the one the arguments
/// give: the region as it is, or a copy with the ice of 1957 (<c>tools/oldphoto/ice.py</c>). The period look comes after it
/// (<c>tools/oldphoto/print.py</c>).
/// </summary>
public static class OldPhotoShot
{
    public const string Flag = "--oldphoto";
    /// <summary>The camera over the ground at the stand, metres: the phone held up before the eyes.</summary>
    private const float HeldM = 1.55f;

    public static OldPhoto? Requested => CmdArgs.Value(Flag)?.Split(',') is { Length: >= 2 } parts ? OldPhotos.Resolve(parts[0]) : null;

    /// <summary>The shot queue of the picture, written beside it.</summary>
    public static string Queue(OldPhoto photo, WorldOrigin origin)
    {
        var parts = CmdArgs.Value(Flag)!.Split(',');
        string outPath = parts[1], queue = Path.ChangeExtension(outPath, ".queue");
        var at = origin.Frame.ToWorld(photo.StandE, photo.StandN, photo.TargetAlt);
        var turn = RephotoGhost.PhotoBasis(photo, TrueNorth.NorthBearing(origin.Frame, at)).GetEuler();
        string seconds = parts.Length > 2 ? parts[2] : "12";
        File.WriteAllText(queue, string.Create(CultureInfo.InvariantCulture,
            $"fov {photo.Fov}\n{at.X},g{HeldM},{at.Z},{Mathf.RadToDeg(turn.X)},{Mathf.RadToDeg(turn.Y)},{seconds},{outPath}\nquit\n"));
        return queue;
    }
}

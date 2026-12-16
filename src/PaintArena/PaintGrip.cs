using Godot;

namespace UnitSport.PaintArena;

/// <summary>
/// Where the marker is and where both hands go (#2408), pure maths in the figure's own frame (x right, y up, -z ahead, from the feet): the aim sets the
/// marker's transform, then each fist is solved onto a socket of the marker (two-bone reach in <c>HumanMeshBuilder.ApplyGrip</c>), never the marker onto the hands.
/// Driven by values a remote peer has too: the view's pitch (and the team and charge for what is drawn on it).
/// </summary>
public static class PaintGrip
{
    /// <summary>The pitch (rad, up positive) the marker follows the view to, both ways.</summary>
    public static float Tilt(float pitch) => Mathf.Clamp(pitch, -PaintTuning.MarkerTiltMax, PaintTuning.MarkerTiltMax);

    /// <summary>The marker's transform in the figure's frame at a view pitch: its model origin is the grip hand's socket, the barrel along -Z tipped to the aim, about the middle of the two sockets.</summary>
    public static Transform3D Marker(float pitch)
    {
        var basis = new Basis(Vector3.Right, Tilt(pitch));
        var half = new Vector3(0f, 0f, PaintTuning.MarkerSocketGap * 0.5f);   // the grip socket's offset from the middle, in the marker's own frame
        return new Transform3D(basis, PaintTuning.MarkerPivotBody + basis * half);
    }

    /// <summary>The socket of the grip hand (the figure's right) in the marker's own frame.</summary>
    public static Vector3 GripSocket => Vector3.Zero;

    /// <summary>The socket of the fore-end hand (the figure's left) in the marker's own frame: ahead of the grip along the barrel.</summary>
    public static Vector3 ForeSocket => new(0f, 0f, -PaintTuning.MarkerSocketGap);

    /// <summary>Both sockets in the figure's frame: (grip hand, fore-end hand).</summary>
    public static (Vector3 Grip, Vector3 Fore) Sockets(float pitch)
    {
        var m = Marker(pitch);
        return (m * GripSocket, m * ForeSocket);
    }

    /// <summary>Rounds a point to a step, so a bone is not reposed for noise.</summary>
    public static Vector3 Snap(Vector3 v, float step = 0.005f) => (v / step).Round() * step;
}

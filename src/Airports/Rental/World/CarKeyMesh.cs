using Godot;
using UnitSport.Avatar;

namespace UnitSport.Airports.Rental;

/// <summary>A rental car's key in the hand (#2935): the fob pinched by its middle, its ring and paper tag hanging ahead of the fingers. No logo.</summary>
public static class CarKeyMesh
{
    /// <summary>The fob, metres.</summary>
    public const float Long = 0.07f, High = 0.036f, Thick = 0.012f;
    // as the boarding pass is pinched (PassMesh): from the wrist, towards the palm's inside, the thumb's side, the finger tips' lean
    private const float FromWrist = 0.062f, FromPalm = 0.0214f, TowardsThumb = 0.032f, Lean = 0.2134f;

    /// <summary>The key in the item hand's bone frame.</summary>
    public static readonly Transform3D InHand = Held();

    private static Transform3D Held()
    {
        var ahead = new Vector3(0, Mathf.Cos(Lean), Mathf.Sin(Lean));
        var basis = new Basis(-ahead, Vector3.Right, -ahead.Cross(Vector3.Right));
        return new Transform3D(basis, new Vector3(TowardsThumb, FromWrist, FromPalm) + ahead * (Long / 2));
    }

    public static void Append(MeshScratch s)
    {
        Color shell = new(0.12f, 0.13f, 0.15f), press = new(0.42f, 0.44f, 0.48f), steel = new(0.72f, 0.74f, 0.77f), tag = new(0.93f, 0.75f, 0.2f), ink = new(0.13f, 0.14f, 0.17f);
        s.Box(Vector3.Zero, new Vector3(Long, High, Thick), shell);
        foreach (float x in new[] { 0.014f, -0.004f }) s.Box(new Vector3(x, 0, -Thick / 2 - 0.0006f), new Vector3(0.012f, 0.014f, 0.0012f), press);
        // away from the wrist (built, the mesh is turned half round: that is +x here): the ring's eye, and the rental's tag on it
        s.Box(new Vector3(Long / 2 + 0.006f, 0, 0), new Vector3(0.012f, 0.005f, 0.003f), steel);
        s.Box(new Vector3(Long / 2 + 0.036f, 0, 0), new Vector3(0.05f, 0.03f, 0.0014f), tag);
        s.Box(new Vector3(Long / 2 + 0.036f, 0, -0.001f), new Vector3(0.034f, 0.006f, 0.0006f), ink);
    }
}

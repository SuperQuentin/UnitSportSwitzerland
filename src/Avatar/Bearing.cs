using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// How a person carries themself in a walk (#309): <paramref name="Lean"/> from the hips, <paramref name="Stoop"/> from the chest,
/// <paramref name="Nod"/> of the head (all rad, forward), how far the arms <paramref name="Swing"/> against the gait's own (1) and stand out from the body
/// (<paramref name="Splay"/>, rad). The default is the plain gait, untouched.
/// </summary>
public readonly record struct Bearing(float Lean, float Stoop, float Nod, float Swing, float Splay, bool On);

public static partial class HumanMeshBuilder
{
    /// <summary>A gait as <paramref name="b"/> carries it: turns about the joints only, so no limb changes its length and the feet stay where they were.</summary>
    private static Rig Borne(in Rig r, Bearing b)
    {
        if (!b.On) return r;
        Vector3 hip = r.Hip, chest = r.Chest;
        Basis lean = new(Vector3.Right, b.Lean), stoop = new(Vector3.Right, b.Stoop);
        Vector3 Leant(Vector3 p) => hip + lean * (p - hip);
        var leantChest = Leant(chest);
        Vector3 Up(Vector3 p) => leantChest + stoop * (Leant(p) - leantChest);
        var headBase = Up(r.HeadBase);
        // the eyes stay on the way ahead: the head comes back up by most of what the body went down, then nods on its own
        var head = new Basis(Vector3.Right, (b.Lean + b.Stoop) * 0.2f + b.Nod);
        (Vector3 S, Vector3 E, Vector3 W) Arm(Vector3 s, Vector3 e, Vector3 w)
        {
            var to = Up(s);
            float side = s.X < 0f ? -1f : 1f, swung = Mathf.Atan2(e.Z - s.Z, s.Y - e.Y);
            // about the shoulder, forward positive: an arm hangs, whatever the back does
            var turn = new Basis(Vector3.Back, b.Splay * side) * new Basis(Vector3.Right, swung * (1f - b.Swing));
            return (to, to + turn * (e - s), to + turn * (w - s));
        }
        var (sl, el, wl) = Arm(r.ShoulderL, r.ElbowL, r.WristL);
        var (sr, er, wr) = Arm(r.ShoulderR, r.ElbowR, r.WristR);
        return r with
        {
            Waist = Leant(r.Waist), Chest = leantChest, Neck = Up(r.Neck), HeadBase = headBase, HeadTop = headBase + head * (r.HeadTop - r.HeadBase),
            ShoulderL = sl, ElbowL = el, WristL = wl, ShoulderR = sr, ElbowR = er, WristR = wr,
        };
    }
}

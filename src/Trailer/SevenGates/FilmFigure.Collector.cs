using System;
using Godot;
using UnitSport.Avatar;

namespace UnitSport.Trailer;

// The Collector: the suit's skinned body under rigid parts that ride its bones, cut in two by a plane in the shader
// (a second figure on the same bones for the upper half) and burnt away.
public sealed partial class FilmFigure
{
    private const float BurnSeconds = 3.2f;

    private readonly MeshInstance3D[] _parts = new MeshInstance3D[HumanMeshBuilder.GatePartCount];
    private ShaderMaterial? _lowerMat, _upperMat, _partMat;
    private SkinnedFigure? _upper;

    private void BuildCollector()
    {
        _lowerMat = HumanMeshBuilder.CollectorMaterial();
        _upperMat = HumanMeshBuilder.CollectorMaterial();
        _partMat = HumanMeshBuilder.CollectorMaterial();
        _figure.MaterialOverride = _lowerMat;
        _upper = new SkinnedFigure { MaterialOverride = _upperMat, Visible = false };
        _upper.Show(_open);
        _figure.Share(_upper);
        _body.AddChild(_upper);
        var meshes = HumanMeshBuilder.GateParts();
        for (int i = 0; i < meshes.Length; i++)
            _body.AddChild(_parts[i] = new MeshInstance3D { Mesh = meshes[i], MaterialOverride = _partMat });
    }

    private void ShowCollector(double t, ReadOnlySpan<Vector3> joints)
    {
        double severedAt = double.MaxValue, burnAt = double.MaxValue;
        foreach (var b in _beats)
        {
            if (b.Move == Move.Severed) severedAt = Math.Min(severedAt, b.T);
            if (b.Move == Move.Burn) burnAt = Math.Min(burnAt, b.T);
        }
        bool cut = t >= severedAt;
        float s = cut ? (float)(t - severedAt) : 0f;
        float burn = t >= burnAt ? Mathf.Clamp((float)(t - burnAt) / BurnSeconds, 0f, 1f) : 0f;

        // the cut: a diagonal plane through the chest, down to its left
        var centre = Flip(joints[4].Lerp(joints[3], 0.6f));
        var normal = new Vector3(0.50f, 1f, 0f).Normalized();
        var downhill = new Vector3(-1f, 0.50f, 0f).Normalized();
        if (downhill.Y > 0f) downhill = -downhill;
        float slide = cut ? 0.05f * Smooth(0f, 0.12f, s) + 0.55f * Mathf.Pow(Mathf.Clamp((s - 0.35f) / 1.3f, 0f, 1f), 2f) : 0f;
        float tip = cut ? 0.55f * Mathf.Pow(Mathf.Clamp((s - 0.6f) / 1.1f, 0f, 1f), 2f) : 0f;
        var turn = new Basis(Vector3.Back, -Mathf.Sign(downhill.X) * tip);
        var upper = new Transform3D(turn, centre + downhill * slide - turn * centre);

        _upper!.Visible = cut;
        _upper.Transform = upper;
        var plane = new Vector4(normal.X, normal.Y, normal.Z, normal.Dot(centre));
        float glow = cut ? 1f - 0.5f * Smooth(0.3f, 1.5f, s) : 0f;
        Set(_lowerMat!, burn, plane, cut ? -1f : 0f, glow);
        Set(_upperMat!, burn, plane, cut ? 1f : 0f, glow);
        _partMat!.SetShaderParameter("dissolve", burn);

        var bell = HumanMeshBuilder.GateBellPivot;
        float swing = 0.32f * Mathf.Sin(Mathf.Tau * (float)(t * 0.9)) + 0.10f * Mathf.Sin((float)t * 13f) * (1f - burn);
        if (cut || burn > 0f) swing = 0f;
        for (int i = 0; i < _parts.Length; i++)
        {
            int bone = i switch
            {
                HumanMeshBuilder.GateHead => HumanMeshBuilder.BoneHead,
                HumanMeshBuilder.GateMantle => HumanMeshBuilder.FilmSpineBone(3.5f),
                HumanMeshBuilder.GateBell => HumanMeshBuilder.FilmSpineBone(3.25f),
                HumanMeshBuilder.GateClawRight => HumanMeshBuilder.BoneHandL,   // the rig's left is its right
                _ => HumanMeshBuilder.BoneHandR,
            };
            var move = _figure.BoneMove(bone);
            if (i == HumanMeshBuilder.GateBell)
                move *= new Transform3D(new Basis(Vector3.Back, swing), bell) * new Transform3D(Basis.Identity, -bell);
            // head, mantle, bell and the claws on their arms all go with the upper half
            _parts[i].Transform = cut ? upper * move : move;
        }
    }

    private static void Set(ShaderMaterial m, float burn, Vector4 plane, float side, float glow)
    {
        m.SetShaderParameter("dissolve", burn);
        m.SetShaderParameter("cut", plane);
        m.SetShaderParameter("cut_side", side);
        m.SetShaderParameter("cut_glow", glow);
    }
}

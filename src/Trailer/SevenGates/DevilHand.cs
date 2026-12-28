using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

public enum DevilPose { Open, Point, Crush, Write }

/// <summary>
/// The Devil's hand (#3150): a long grey hand with black claws, a white shirt edge and a dark red cuff. Origin at the wrist,
/// fingers toward -Z, palm toward +Y, the thumb on the side of +X times <c>thumb</c>, the arm running back along +Z.
/// <c>size</c> is wrist to middle claw, metres. <see cref="Close"/> closes it (0 the pose as is, 1 a fist, or the whole grab for Crush).
/// </summary>
public sealed partial class DevilHand : Node3D, IFilmPiece
{
    private static readonly Color Skin = new("a8979e"), Joint = new("9c8a93"), Claw = new("15090c"),
        Red = new("7c0d16"), RedDark = new("4e070d"), White = new("f4efe8"), Gold = new("d8a42f");

    private readonly DevilPose _pose;
    private readonly float _size;
    private readonly int _side;
    private readonly Node3D _hand = new();
    private readonly Node3D[][] _fingers = new Node3D[4][];
    private readonly Node3D[] _thumb = new Node3D[2];

    public Func<double, float>? Close { get; init; }
    public Func<Vector3, float>? Floor { set { } }

    public DevilHand(float size, DevilPose pose = DevilPose.Open, int thumb = 1)
    {
        (_size, _pose, _side) = (size, pose, thumb);
        _hand.Scale = Vector3.One * size;
        AddChild(_hand);

        var palm = new FilmMesh();
        palm.Ball(new(0f, 0f, -0.25f), new(0.215f, 0.085f, 0.26f), Skin, 16, 10);
        palm.Ball(new(thumb * 0.11f, 0.022f, -0.16f), new(0.1f, 0.062f, 0.15f), Skin, 12, 8, new Basis(Vector3.Up, thumb * 0.35f));
        palm.Cone(new(0f, 0f, 0.1f), new(0f, 0f, -0.13f), 0.105f, 0.14f, Skin, 14);
        Arm(palm);
        _hand.AddChild(palm.Node());

        // index to little finger: x, knuckle z, segment lengths, radius, splay
        (float X, float Z, float A, float B, float C, float R, float Spread)[] f =
        [
            (0.138f, -0.44f, 0.19f, 0.15f, 0.12f, 0.058f, -0.10f), (0.045f, -0.47f, 0.22f, 0.17f, 0.13f, 0.061f, -0.02f),
            (-0.052f, -0.455f, 0.20f, 0.16f, 0.12f, 0.058f, 0.06f), (-0.144f, -0.41f, 0.16f, 0.12f, 0.11f, 0.050f, 0.17f),
        ];
        for (int i = 0; i < 4; i++)
        {
            var root = new Node3D { Position = new(thumb * f[i].X, 0f, f[i].Z), Rotation = new(0f, thumb * f[i].Spread, 0f) };
            _hand.AddChild(root);
            var a = Bone(root, 0f, f[i].A, f[i].R, f[i].R * 0.86f, false);
            var b = Bone(a, f[i].A, f[i].B, f[i].R * 0.88f, f[i].R * 0.72f, false);
            var c = Bone(b, f[i].B, f[i].C, f[i].R * 0.74f, f[i].R * 0.45f, true);
            _fingers[i] = [a, b, c];
        }
        var mount = new Node3D { Position = new(thumb * 0.15f, 0.01f, -0.15f), Rotation = new(0f, -thumb * 0.75f, 0f) };
        _hand.AddChild(mount);
        _thumb[0] = Bone(mount, 0f, 0.19f, 0.075f, 0.06f, false);
        _thumb[1] = Bone(_thumb[0], 0.19f, 0.15f, 0.062f, 0.037f, true);

        if (pose == DevilPose.Write) Quill();
        Show(0);
    }

    /// <summary>Between the thumb's and the index's tips: what is held is put here. As last shown, in the parent's frame.</summary>
    public Vector3 PinchAt() => Transform * (_hand.Transform * ((Tip(_thumb[1], 0.15f) + Tip(_fingers[0][2], 0.12f)) / 2f));

    /// <summary>The tip of the index claw, as last shown, in the parent's frame.</summary>
    public Vector3 IndexTip() => Transform * (_hand.Transform * Tip(_fingers[0][2], 0.12f));

    /// <summary>The nib of the quill (Write pose), in the parent's frame.</summary>
    public Vector3 QuillTip() => Transform * (_hand.Transform * _nib);

    private Vector3 _nib;

    // a point of a finger's last bone, in the hand's frame
    private Vector3 Tip(Node3D bone, float length)
    {
        var t = new Transform3D(Basis.Identity, new Vector3(0f, 0f, -length));
        for (Node3D n = bone; n != _hand; n = n.GetParent<Node3D>()) t = n.Transform * t;
        return t.Origin;
    }

    public void Show(double t)
    {
        float close = Mathf.Clamp(Close?.Invoke(t) ?? 0f, 0f, 1f);
        float idle = 0.03f * Mathf.Sin((float)t * 2.3f);
        for (int i = 0; i < 4; i++)
        {
            (float a, float b, float c) = _pose switch
            {
                DevilPose.Point => i == 0 ? (0.02f, 0.04f, 0.05f) : (1.35f, 1.45f, 1.0f),
                DevilPose.Write => i == 0 ? (0.45f, 0.5f, 0.3f) : (0.75f + i * 0.14f, 0.9f, 0.6f),
                DevilPose.Crush => (0.1f, 0.3f, 0.35f),
                _ => (0.08f + 0.05f * i, 0.18f + 0.04f * i, 0.16f),
            };
            // Crush: from the spread claw to the closed one; the others close over their pose
            float aim = _pose == DevilPose.Crush ? 1.05f : 1.4f, aim2 = _pose == DevilPose.Crush ? 1.15f : 1.5f;
            float wave = _pose == DevilPose.Write ? 0f : idle * (1f + i * 0.3f);
            _fingers[i][0].Rotation = new(Mathf.Lerp(a + wave, aim, close), 0f, 0f);
            _fingers[i][1].Rotation = new(Mathf.Lerp(b, aim2, close), 0f, 0f);
            _fingers[i][2].Rotation = new(Mathf.Lerp(c, 0.95f, close), 0f, 0f);
        }
        (float x, float y, float x2) = _pose switch
        {
            DevilPose.Point => (0.55f, 0.75f, 0.45f),
            DevilPose.Write => (0.42f, 0.5f, 0.2f),
            DevilPose.Crush => (0.15f, -0.15f, 0.2f),
            _ => (0.12f, 0.05f, 0.2f),
        };
        _thumb[0].Rotation = new(Mathf.Lerp(x, 0.7f, close), _side * Mathf.Lerp(y, 0.6f, close), 0f);
        _thumb[1].Rotation = new(Mathf.Lerp(x2, 0.7f, close), 0f, 0f);
    }

    // a joint at the end of the parent bone, with its bone along -Z and, on the last one, the claw
    private static Node3D Bone(Node3D parent, float at, float length, float r0, float r1, bool claw)
    {
        var node = new Node3D { Position = new(0f, 0f, -at) };
        parent.AddChild(node);
        var m = new FilmMesh();
        m.Ball(Vector3.Zero, Vector3.One * r0 * 1.02f, Joint, 10, 6);
        m.Cone(Vector3.Zero, new(0f, 0f, -length), r0, r1, Skin, 10);
        if (claw)
        {
            var end = new Vector3(0f, 0f, -length);
            m.Ball(end, Vector3.One * r1, Skin, 8, 5);
            var bend = end + new Vector3(0f, -r1 * 0.25f, -0.07f);
            m.Cone(end + new Vector3(0f, -r1 * 0.3f, 0.03f), bend, r1 * 1.02f, r1 * 0.62f, Claw, 8);
            m.Cone(bend, bend + new Vector3(0f, r1 * 0.9f, -0.085f), r1 * 0.62f, 0.002f, Claw, 8);
        }
        node.AddChild(m.Node());
        return node;
    }

    // the shirt's edge and the cuff, the sleeve running back
    private static void Arm(FilmMesh m)
    {
        m.Cone(new(0f, 0f, 0.03f), new(0f, 0f, 0.14f), 0.135f, 0.14f, White, 20);
        m.Cone(new(0f, 0f, 0.115f), new(0f, 0f, 0.42f), 0.165f, 0.185f, Red, 20);
        m.Torus(new Transform3D(Basis.Identity, new(0f, 0f, 0.13f)), 0.165f, 0.012f, Gold, 28, 6);
        m.Torus(new Transform3D(Basis.Identity, new(0f, 0f, 0.4f)), 0.183f, 0.016f, RedDark, 28, 6);
        m.Cone(new(0f, 0f, 0.415f), new(0f, 0f, 1.05f), 0.17f, 0.215f, RedDark, 20);
        foreach (float z in new[] { 0.2f, 0.28f, 0.36f })
            m.Ball(new(-0.176f, 0.035f, z), Vector3.One * 0.022f, Gold, 8, 6);
    }

    // a black feather with a red edge, its nib on the page under the pinch
    private void Quill()
    {
        _nib = new Vector3(_side * 0.2f, 0.2f, -0.86f);
        var up = new Vector3(_side * 0.42f, 0.02f, 0.28f);
        var m = new FilmMesh();
        m.Cone(_nib, _nib + (up - _nib) * 0.1f, 0.001f, 0.014f, Gold, 8);
        m.Cone(_nib + (up - _nib) * 0.1f, up, 0.014f, 0.01f, White, 8);
        var along = (up - _nib).Normalized();
        var side = along.Cross(Vector3.Up).Normalized();
        for (int i = 0; i < 9; i++)
        {
            float k = 0.55f + i * 0.085f, w = 0.18f * Mathf.Sin(Mathf.Pi * (i + 0.8f) / 10f);
            var p = _nib.Lerp(up, k) + Vector3.Up * 0.007f * (i % 3);
            var q = _nib.Lerp(up, k + 0.11f) + Vector3.Up * 0.007f * (i % 3);
            foreach (float s in new[] { -1f, 1f })
                m.Tri(p, q + along * 0.05f, q + side * s * w + Vector3.Up * 0.02f * i / 9f, i % 3 == 2 ? Red : Claw, side.Cross(along));
        }
        var node = m.Node(new StandardMaterial3D { VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled, Roughness = 0.8f });
        _hand.AddChild(node);
    }
}

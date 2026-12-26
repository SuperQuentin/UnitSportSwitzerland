using Godot;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.World;

/// <summary>
/// The realistic styles' exposure under trees (#2731): looks up the trees round the camera when it has moved and lets the
/// exposure follow (<see cref="CanopyModel"/>). Owned by <see cref="DayNight"/>.
/// </summary>
public sealed class CanopyEye
{
    private const int FloatsPerTree = 16;
    private readonly float[] _parts = new float[CanopyModel.Parts];
    private Vector3 _at = new(float.MaxValue, 0f, 0f);
    private float _hidden, _gain = 1f;
    private double _since;

    /// <summary>The exposure's factor now; the last one while the camera is indoors (<paramref name="cam"/> null).</summary>
    public float Follow(Camera3D? cam, float night, double delta)
    {
        if (!StyleKit.SkyDrawsSun) return _gain = 1f;
        _since += delta;
        bool jumped = false;
        if (cam != null && _since >= 0.25)
        {
            var at = cam.GlobalPosition;
            float moved = at.DistanceSquaredTo(_at);
            // trees also come while the camera stands: a tile is built. Once a second is enough for that
            if (moved > 1f || _since >= 1.0)
            {
                jumped = moved > 40f * 40f;
                (_at, _since) = (at, 0);
                _hidden = Look(at);
            }
        }
        float to = CanopyModel.Gain(_hidden, night);
        return _gain = jumped ? to : CanopyModel.Follow(_gain, to, (float)delta);
    }

    private float Look(Vector3 at)
    {
        System.Array.Clear(_parts);
        foreach (var (tile, trees) in NearTrees.Registered)
        {
            if (!GodotObject.IsInstanceValid(tile) || !tile.IsInsideTree() || !tile.IsVisibleInTree()) continue;
            // the eye in the tile's own frame, where its trees' numbers are
            var eye = tile.GlobalTransform.AffineInverse() * at;
            const float r = CanopyModel.ReachM;
            if (eye.X < -r || eye.Z < -r || eye.X > 1000f + r || eye.Z > 1000f + r) continue;
            Add(trees.Conifers, trees.ConiferCount, eye);
            Add(trees.Broadleaves, trees.BroadleafCount, eye);
        }
        return CanopyModel.Hidden(_parts);
    }

    private void Add(float[] trees, int count, Vector3 eye)
    {
        for (int i = 0, o = 0; i < count; i++, o += FloatsPerTree)
        {
            float x = trees[o + 3] - eye.X, z = trees[o + 11] - eye.Z;
            if (x * x + z * z >= CanopyModel.ReachM * CanopyModel.ReachM) continue;
            CanopyModel.Add(_parts, x, z, trees[o + 7] + trees[o + 5] - eye.Y, trees[o]);
        }
    }
}

using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.Ramp;

/// <summary>The lamps that flash on a vehicle's roof (#3006): blue on a fire engine called out, orange on the follow-me car. A soft disc over each lamp, always facing the eye.</summary>
public partial class RampRig
{
    private List<(MeshInstance3D Node, int Turn)>? _flashes;
    private static readonly Mesh?[] Discs = new Mesh?[2];

    private static Mesh Disc(bool blue)
    {
        ref var had = ref Discs[blue ? 0 : 1];
        if (had != null) return had;
        var c = blue ? new Color(0.15f, 0.35f, 1f) : new Color(1f, 0.55f, 0.05f);
        var fall = new Gradient { Offsets = [0, 0.12f, 0.3f, 1], Colors = [new Color(1, 1, 1), c.Lightened(0.5f), c with { A = 0.45f }, c with { A = 0 }] };
        var paint = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, DisableFog = true,
            AlbedoTexture = new GradientTexture2D { Gradient = fall, Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1, 0.5f) },
        };
        return had = new QuadMesh { Size = Vector2.One * (blue ? 1.3f : 0.9f), Material = paint };
    }

    /// <summary>Its lamps on or off; on they flash in turn, by the clock everybody has.</summary>
    public void Flash(bool on, double t)
    {
        if (!on && _flashes == null) return;
        if (_flashes == null)
        {
            _flashes = [];
            void Add(float x, float y, float z, int turn)
            {
                var n = Small(new MeshInstance3D { Mesh = Disc(Vehicle == RampVehicle.FireEngine), Position = Node(new Vector3(x, y, z)), Visible = false });
                AddChild(n);
                _flashes.Add((n, turn));
            }
            float side = RampKit.Of(Vehicle).Width / 2 - 0.35f;
            if (Vehicle == RampVehicle.FireEngine) foreach (int s in stackalloc[] { -1, 1 }) { Add(s * side, 3.52f, 6.1f, s > 0 ? 1 : 0); Add(s * side, 3.47f, -2.2f, s > 0 ? 0 : 1); }
            else if (Vehicle == RampVehicle.FollowMe) Add(0, 2.25f, -0.2f, 0);
            else if (Vehicle is RampVehicle.BirdCar or RampVehicle.SecurityCar) foreach (int s in stackalloc[] { -1, 1 }) Add(s * 0.5f, 1.92f, 1.9f, s > 0 ? 1 : 0);
            else if (Vehicle == RampVehicle.Plough) foreach (int s in stackalloc[] { -1, 1 }) Add(s * 0.8f, 3.05f, 5.0f, s > 0 ? 1 : 0);
        }
        // twice shortly, then the other side
        double beat = t / 0.9 % 1;
        int now = !on ? -1 : (int)(beat * 8) switch { 0 or 2 => 0, 4 or 6 => 1, _ => -1 };
        foreach (var (n, turn) in _flashes) if (n.Visible != (turn == now)) n.Visible = turn == now;
    }

    [Core.Showcase("Airport")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseLamps()
    {
        foreach (var v in new[] { RampVehicle.FireEngine, RampVehicle.FollowMe, RampVehicle.BirdCar, RampVehicle.Plough, RampVehicle.SecurityCar })
            yield return ($"Ramp: {v}, its lamps on", () => { var r = Create(v); r.Flash(true, 0); return r; });
    }
}

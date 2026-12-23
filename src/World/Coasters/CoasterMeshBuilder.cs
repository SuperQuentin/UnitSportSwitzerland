using Godot;
using UnitSport.Core;
using UnitSport.Styles;

namespace UnitSport.World.Coasters;

/// <summary>
/// The models of a steel launched coaster (#2585): the three-tube track (two rails over a spine, V struts between), its
/// supports, the launch and brake gear between the rails, the station, and the train. All in the layout's or a car's own metres.
/// </summary>
public static class CoasterMeshBuilder
{
    public const float HalfGauge = 0.5f, RailRadius = 0.065f, SpineRadius = 0.155f;

    private static readonly Color TrackBlue = new(0.045f, 0.27f, 0.66f), Tie = new(0.035f, 0.20f, 0.52f), Steel = new(0.60f, 0.63f, 0.67f),
        Gear = new(0.24f, 0.25f, 0.28f), Concrete = new(0.42f, 0.42f, 0.45f), Roof = new(0.10f, 0.12f, 0.17f), Plate = new(0.33f, 0.34f, 0.38f);

    /// <summary>The colour of a lamp strip, unshaded.</summary>
    public static readonly Color Glow = new(0.25f, 0.85f, 1.6f);

    /// <summary>The track from <paramref name="from"/> to <paramref name="to"/>, m of heartline: rails and spine, or the struts between.</summary>
    public static ArrayMesh Track(CoasterTrack track, double from, double to, bool struts)
    {
        var m = new CoasterMesh();
        if (struts)
        {
            int n = Math.Max(1, (int)Math.Round((to - from) / 1.2));
            for (int i = 0; i < n; i++)
            {
                var f = track.At(from + (i + 0.5) * (to - from) / n);
                var spine = CoasterSupports.SpineAt(f, track.Heart);
                Vector3 Rail(float s) => f.At - f.Up * track.Heart + f.Right * (s * HalfGauge);
                m.Tube(spine, Rail(-1), 0.05f, Tie, 5);
                m.Tube(spine, Rail(1), 0.05f, Tie, 5);
                m.Tube(Rail(-1) - f.Up * 0.05f, Rail(1) - f.Up * 0.05f, 0.04f, Tie, 5);
            }
            return m.Build();
        }
        int count = (int)Math.Ceiling(to - from) + 1;
        var (left, right, middle, side, up) = (new Vector3[count], new Vector3[count], new Vector3[count], new Vector3[count], new Vector3[count]);
        for (int i = 0; i < count; i++)
        {
            var f = track.At(from + (to - from) * i / (count - 1));
            (side[i], up[i], middle[i]) = (f.Right, f.Up, CoasterSupports.SpineAt(f, track.Heart));
            left[i] = f.At - f.Up * track.Heart - f.Right * HalfGauge;
            right[i] = left[i] + f.Right * (2 * HalfGauge);
        }
        m.Sweep(left, side, up, RailRadius, 6, TrackBlue);
        m.Sweep(right, side, up, RailRadius, 6, TrackBlue);
        m.Sweep(middle, side, up, SpineRadius, 8, TrackBlue);
        return m.Build();
    }

    /// <summary>The launch's motors and the brakes' fins between the rails.</summary>
    public static ArrayMesh Drives(CoasterTrack track, IEnumerable<CoasterZone> zones)
    {
        var m = new CoasterMesh();
        foreach (var z in zones)
        {
            double length = track.Wrap(z.To - z.From), pace = z.Drive == CoasterDrive.Launch ? 1.6 : z.Drive == CoasterDrive.Brake ? 1.2 : 2.4;
            for (double s = pace / 2; s < length; s += pace)
            {
                var f = track.At(z.From + s);
                var at = f.At - f.Up * (track.Heart + 0.14f);
                if (z.Drive == CoasterDrive.Launch)
                    foreach (float x in new[] { -0.13f, 0.13f }) m.Box(at + f.Right * x, new Vector3(0.09f, 0.26f, 1.2f), Gear, f.Basis);
                else if (z.Drive == CoasterDrive.Brake) m.Box(at, new Vector3(0.05f, 0.22f, 0.9f), Steel, f.Basis);
                else m.Tube(at - f.Right * 0.1f, at + f.Right * 0.1f, 0.14f, Gear, 10, caps: true);
            }
        }
        return m.Build();
    }

    public static CoasterMesh Supports(IEnumerable<CoasterSupport> supports) => Supports(supports, 8);

    private static CoasterMesh Supports(IEnumerable<CoasterSupport> supports, int sides)
    {
        var m = new CoasterMesh();
        foreach (var s in supports)
        {
            m.Box(s.Foot + new Vector3(0, 0.1f, 0), new Vector3(s.Radius * 4.4f, 0.24f, s.Radius * 4.4f), Concrete);
            m.Tube(s.Foot, s.Head, s.Radius, Steel, sides, s.Radius * 0.85f, caps: true);
            if (s.Head.DistanceSquaredTo(s.Spine) > 0.01f) m.Tube(s.Head, s.Spine, s.Radius * 0.85f, Steel, sides, Mathf.Min(s.Radius * 0.6f, SpineRadius * 0.7f));   // thinner than the spine it enters, so their faces never lie together
            if (s.Brace is { } brace)
            {
                m.Box(brace + new Vector3(0, 0.1f, 0), new Vector3(s.Radius * 3.4f, 0.24f, s.Radius * 3.4f), Concrete);
                m.Tube(brace, s.Foot with { Y = s.Head.Y * 0.82f }, s.Radius * 0.7f, Steel, sides, s.Radius * 0.55f);
            }
        }
        return m;
    }

    public static ArrayMesh Station(float top, float rail)
    {
        var m = new CoasterMesh();
        foreach (var p in CoasterStation.Pieces(top, rail))
        {
            if (!p.Rail) { m.Box(p.Centre, p.Size, p.Size.Y > 1.8f && p.Centre.X != 0 ? Concrete : Plate, p.Turn); continue; }
            // a railing: two bars and its posts
            bool lengthways = p.Size.Z > p.Size.X;
            var along = p.Turn * (lengthways ? new Vector3(0, 0, p.Size.Z / 2) : new Vector3(p.Size.X / 2, 0, 0));
            var lift = Vector3.Up * 0.5f;
            m.Tube(p.Centre - along + lift, p.Centre + along + lift, 0.03f, Steel, 6);
            m.Tube(p.Centre - along, p.Centre + along, 0.02f, Steel, 5);
            int posts = Mathf.Max(1, Mathf.RoundToInt(along.Length() * 2 / 1.6f));
            for (int i = 0; i <= posts; i++)
            {
                var at = p.Centre + along * (2f * i / posts - 1);
                m.Tube(at - Vector3.Up * 0.6f, at + lift, 0.025f, Steel, 5);
            }
        }
        foreach (var post in CoasterStation.Posts()) m.Tube(post, post with { Y = CoasterStation.RoofHigh }, 0.13f, Steel, 8);
        float wide = CoasterStation.RampOuter - CoasterStation.Service + 1.2f, middle = (CoasterStation.RampOuter + CoasterStation.Service) / 2;
        m.Box(new Vector3(middle, CoasterStation.RoofHigh + 0.15f, 0), new Vector3(wide, 0.3f, CoasterStation.HalfLength * 2 + 1.6f), Roof);
        return m.Build();
    }

    /// <summary>The lamp strips: along the launch, under the roof's edge and the platform's.</summary>
    public static ArrayMesh Lamps(CoasterTrack track, CoasterZone launch, Transform3D station, float top)
    {
        var m = new CoasterMesh();
        for (double s = launch.From; s < launch.To; s += 2.4)
        {
            var f = track.At(s);
            foreach (float x in new[] { -1f, 1f }) m.Box(f.At - f.Up * (track.Heart + 0.12f) + f.Right * (x * (HalfGauge + 0.16f)), new Vector3(0.05f, 0.05f, 1.3f), Glow, f.Basis);
        }
        float wide = CoasterStation.RampOuter - CoasterStation.Service + 1.2f, middle = (CoasterStation.RampOuter + CoasterStation.Service) / 2, half = CoasterStation.HalfLength + 0.82f;
        void Strip(Vector3 at, Vector3 size) => m.Box(station * at, size, Glow, station.Basis);
        foreach (float s in new[] { -1f, 1f })
        {
            Strip(new Vector3(middle + s * (wide / 2 + 0.02f), CoasterStation.RoofHigh + 0.15f, 0), new Vector3(0.05f, 0.08f, half * 2));
            Strip(new Vector3(middle, CoasterStation.RoofHigh + 0.15f, s * half), new Vector3(wide, 0.08f, 0.05f));
            Strip(new Vector3(s * (CoasterStation.Edge + 0.01f), top - 0.08f, 0), new Vector3(0.03f, 0.05f, CoasterStation.HalfLength * 2));
        }
        return m.Build();
    }

    /// <summary>What stops a body: the supports, the station, and the track itself as a coarse beam.</summary>
    public static Vector3[] Solid(CoasterTrack track, IEnumerable<CoasterSupport> supports, Transform3D station, float top, float rail)
    {
        var m = Supports(supports, 5);
        foreach (var p in CoasterStation.Pieces(top, rail)) m.Box(station * p.Centre, p.Size, Steel, station.Basis * p.Turn);
        foreach (var post in CoasterStation.Posts()) m.Box(station * (post + Vector3.Up * (CoasterStation.RoofHigh / 2)), new Vector3(0.26f, CoasterStation.RoofHigh, 0.26f), Steel, station.Basis);
        float wide = CoasterStation.RampOuter - CoasterStation.Service + 1.2f, middle = (CoasterStation.RampOuter + CoasterStation.Service) / 2;
        m.Box(station * new Vector3(middle, CoasterStation.RoofHigh + 0.15f, 0), new Vector3(wide, 0.3f, CoasterStation.HalfLength * 2 + 1.6f), Steel, station.Basis);
        int n = (int)(track.Length / 2);
        for (int i = 0; i < n; i++)
        {
            var f = track.At((i + 0.5) * track.Length / n);
            m.Box(f.At - f.Up * (track.Heart + 0.3f), new Vector3(1.15f, 0.75f, (float)(track.RailLength / n) + 0.15f), Steel, f.Basis);
        }
        return m.Faces();
    }

    public static StandardMaterial3D GlowMaterial() => new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Glow };

    // ---- the viewer --------------------------------------------------------------------------------

    [Showcase("World", "Coaster")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        static MeshInstance3D Part(Mesh mesh, Vector3 at = default) => new() { Mesh = mesh, Position = at, MaterialOverride = StyleKit.Material(MaterialRole.Prop) };
        Node3D Car(bool first, bool last, bool riders)
        {
            var root = new Node3D();
            var up = new Vector3(0, BlueFire.Heart + 0.2f, 0);
            root.AddChild(Part(CoasterCar.Body(BlueFire.Train.CarPitch, BlueFire.Heart, first, last), up));
            var bars = CoasterCar.Bars();
            for (int row = 0; row < 2; row++) root.AddChild(Part(bars, up + CoasterCar.BarPivot(row)));
            for (int seat = 0; riders && seat < CoasterCar.SeatsPerCar; seat++)
            {
                var figure = new Avatar.SkinnedFigure { Name = "Rider", MaterialOverride = Avatar.HumanMeshBuilder.FigureMaterial(), Position = up + CoasterCar.Hip(seat) };
                figure.Show(new Avatar.FigureLook(Avatar.HumanPalette.ForRider(seat + 1), Grip: Avatar.GripId.LapBar));
                Avatar.HumanMeshBuilder.PoseLapBar(figure);
                root.AddChild(figure);
            }
            return root;
        }
        yield return ("Front car", () => Car(true, false, false));
        yield return ("Front car with riders", () => Car(true, false, true));
        yield return ("Last car", () => Car(false, true, false));
        yield return ("Blue Fire", () =>
        {
            var root = new Node3D();
            var track = BlueFire.Track;
            var station = CoasterStation.Frame(track, BlueFire.StationAt);
            root.AddChild(Part(Track(track, 0, track.Length, false)));
            root.AddChild(Part(Track(track, 0, track.Length, true)));
            root.AddChild(Part(Supports(BlueFire.Supports).Build()));
            return root;
        });
        yield return ("Station", () => Part(Station(CoasterStation.Top(BlueFire.Track, BlueFire.StationAt), 2.5f)));
    }
}

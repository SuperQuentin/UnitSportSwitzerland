using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Bots;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--doorseen [E_N_index]</c> (#2342), windowed through <c>tools/probe.sh</c>, offline: an open street door and the sign over it are
/// looked at from every side a visitor stands on, and both must be in every picture. The owner saw the doorway turn into plain wall and the
/// sign lose its letters while the player stood still before them. At each pose three pictures: as the game draws it, with the doorway's quad
/// and the letters taken out (what their absence looks like), and without occlusion culling (what should be seen).
/// Then the same after the origin has moved with the door open. Pictures of the bad poses go to <c>test_output/doorseen/</c>.
/// </summary>
public partial class DoorSeenProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--doorseen");

    private const string Dir = "test_output/doorseen";
    private static readonly float[] Distances = { 1.5f, 2.5f, 4f, 6f, 9f, 14f };
    private static readonly float[] Angles = { -60, -40, -20, 0, 20, 40, 60 };

    private readonly Func<FootPlayer?> _me;
    private readonly WorldOrigin _origin;
    private Camera3D _cam = null!;

    public DoorSeenProbe(ItemController items, Func<FootPlayer?> me, WorldOrigin origin) : base(items, "doorseen") => (_me, _origin) = (me, origin);
    public DoorSeenProbe() : this(null!, () => null, null!) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { Expect(false, $"threw: {e.Message}\n{e.StackTrace}"); }
        await Finish(0);
    }

    private async Task Run()
    {
        if (DisplayServer.GetName() == "headless") { Fail("needs a picture: run it windowed, through tools/probe.sh"); return; }
        System.IO.Directory.CreateDirectory(Dir);
        await Until(() => GetViewport().GetCamera3D() != null && Chat != null, 120);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => Me is { } p && p.IsOnFloor(), 300)) { Fail("no player on the ground"); return; }
        var me = Me!;
        var im = InteriorManager.Instance!;
        string? door = CmdArgs.Value("--doorseen", notFlag: true);
        if (door == null && !await Until(() => (door = DoorIndex.NearestEntrance(me.GlobalPosition, 60f)?.Key.ToString()) != null, 60)) { Fail("no street door near the start"); return; }
        var crowd = new BotDoorCrowd(me, door!, () => new List<FootPlayer>(), Seconds);
        if (!await Until(() => crowd.PutBefore(4f, 3f), 120)) { Fail($"{door} is not in the world"); return; }
        // the buildings round the player in cells, their occluders with them (#553)
        await Until(() => Occluders().Any(), 60);
        if (!await crowd.Ready(60)) { Fail($"{door} does not open"); return; }
        _cam = new Camera3D { Name = "DoorSeenCamera", Fov = 75 };
        GetParent().AddChild(_cam);
        _cam.MakeCurrent();
        await Seconds(2);
        // any setting changed turns the main view's occlusion culling on (ChunkManager.ApplySettings): as it is for a player who has been in the settings
        GameSettings.NotifyChanged();
        await Until(() => GetViewport().UseOcclusionCulling, 5);
        Expect(GetViewport().UseOcclusionCulling, "the view culls what buildings hide");
        Tell(im.BuiltLink(door!)!);

        int seen = await Round(im, door!, "start");
        Expect(seen > 10, $"the doorway was judged from enough places ({seen})");

        // the origin moves with the door open: 1 km each way, as a flight or a long ride does it
        var shifter = OriginShifter.Instance;
        if (shifter == null) { Fail("no origin shifter"); return; }
        foreach (var (dE, dN) in new[] { (1000, 1000), (-2000, -2000), (1000, 1000) })
        {
            var (toE, toN, _) = _origin.ToGlobal(Vector3.Zero).Moved(dE, dN).Lv95;
            Expect(shifter.ShiftTo(toE, toN, exact: true), $"the origin moves by {dE}, {dN}");
            await Seconds(0.5);
            await Round(im, door!, $"shift{dE}", few: true);
        }
    }

    private IEnumerable<OccluderInstance3D> Occluders() =>
        GetTree().Root.FindChildren("*", nameof(OccluderInstance3D), true, false).OfType<OccluderInstance3D>();

    /// <summary>What culls round the door: whether the view culls, and every occluder triangle box that stands over the doorway.</summary>
    private void Tell(DoorLink link)
    {
        GD.Print($"{Log} occlusion culling {GetViewport().UseOcclusionCulling}, {Occluders().Count()} occluders; the doorway at {link.Outside.Origin}");
        foreach (var o in Occluders())
        {
            if (o.Occluder is not ArrayOccluder3D a) continue;
            var v = a.Vertices;
            for (int i = 0; i + 7 < v.Length; i += 8)
            {
                var c = Enumerable.Range(0, 8).Select(k => link.Outside.AffineInverse() * (o.GlobalTransform * v[i + k])).ToArray();
                var lo = c.Aggregate((p, q) => p.Min(q));
                var hi = c.Aggregate((p, q) => p.Max(q));
                if (lo.X < 25 && hi.X > -25 && lo.Z < 25 && hi.Z > -25)
                    GD.Print($"{Log} occluder {i / 8} of {o.GetParent().Name}, in the doorway's frame: {string.Join(" ", c.Take(4).Select(p => $"({p.X:F1}, {p.Z:F1})"))}, y {lo.Y:F1} to {hi.Y:F1}");
            }
        }
    }

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task<Image> Picture()
    {
        await Frames(3);
        return GetViewport().GetTexture().GetImage();
    }

    /// <summary>The letters over this door: the Label3D nodes of the sign nearest the doorway's head.</summary>
    private List<Label3D> Letters(DoorLink link)
    {
        var over = link.Outside * new Vector3(0, link.OutsideHeight + 0.5f, 0);
        return GetTree().Root.FindChildren("*", nameof(Label3D), true, false).OfType<Label3D>().Where(l => l.GlobalPosition.DistanceTo(over) < 1f).ToList();
    }

    /// <summary>Every pose round the door; the number that could be judged.</summary>
    private async Task<int> Round(InteriorManager im, string door, string name, bool few = false)
    {
        int judged = 0;
        var bad = new List<string>();
        foreach (float d in Distances)
            foreach (float a in Angles)
            {
                if (few && (d is not (2.5f or 6f) || Math.Abs(a) > 40)) continue;
                if (im.BuiltLink(door) is not { Passable: true })
                {
                    im.OpenDoorForCamera(door);
                    if (!await Until(() => im.BuiltLink(door) is { Passable: true }, 20)) { Expect(false, $"{name}: {door} opens again"); return judged; }
                }
                var link = im.BuiltLink(door)!;
                var f = link.Outside;
                float r = Mathf.DegToRad(a);
                _cam.GlobalPosition = f * new Vector3(Mathf.Sin(r) * d, 1.6f, Mathf.Cos(r) * d);
                _cam.LookAt(f * new Vector3(0, 1.7f, 0), f.Basis.Y);
                var letters = Letters(link);
                var quad = link.OutsideQuads[0]!;
                var drawn = await Picture();
                // what it looks like without them
                uint layers = quad.Layers;
                quad.Layers = 0;
                foreach (var l in letters) l.Layers = 0;
                var without = await Picture();
                quad.Layers = layers;
                foreach (var l in letters) l.Layers = 1;
                // and what there is to see
                bool culls = GetViewport().UseOcclusionCulling;
                GetViewport().UseOcclusionCulling = false;
                var all = await Picture();
                GetViewport().UseOcclusionCulling = culls;

                var doorway = Grid(f, -link.OutsideWidth / 2 + 0.1f, link.OutsideWidth / 2 - 0.1f, 0.6f, link.OutsideHeight - 0.15f);
                string pose = string.Create(CultureInfo.InvariantCulture, $"{name} {d:0.0} m {a:0} deg");
                float there = Differ(all, without, doorway), got = Differ(drawn, without, doorway);
                string? why = null;
                if (there < 0.3f) why = d <= 6f ? $"the doorway is wall even without culling ({there:P0})" : null;
                else if (got < there / 2) why = $"the doorway is wall ({got:P0} of it drawn, {there:P0} without culling)";
                else judged++;
                foreach (var l in letters)
                {
                    var box = l.GetAabb();
                    var text = Grid(l.GlobalTransform, box.Position.X, box.End.X, box.Position.Y, box.End.Y, 40, 12);
                    float t0 = Differ(all, without, text), t1 = Differ(drawn, without, text);
                    if (t0 > 0.05f && t1 < t0 / 2) why = (why == null ? "" : why + "; ") + $"the sign has lost \"{l.Text}\" ({t1:P0} of {t0:P0})";
                }
                if (why == null) continue;
                bad.Add($"{pose}: {why}");
                string file = $"{Dir}/{pose.Replace(' ', '_')}";
                drawn.SavePng(file + "_drawn.png");
                all.SavePng(file + "_all.png");
            }
        foreach (string b in bad) GD.Print($"{Log} bad {b}; {im.Portals?.Why(im.BuiltLink(door)!)}");
        (await Picture()).SavePng($"{Dir}/{name}.png");
        Expect(bad.Count == 0, $"{name}: the open doorway and the sign's letters are in every picture ({bad.Count} bad, {judged} good)");
        return judged;
    }

    private static List<Vector3> Grid(Transform3D f, float x0, float x1, float y0, float y1, int nx = 8, int ny = 8)
    {
        var into = new List<Vector3>(nx * ny);
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < ny; j++)
                into.Add(f * new Vector3(Mathf.Lerp(x0, x1, (i + 0.5f) / nx), Mathf.Lerp(y0, y1, (j + 0.5f) / ny), 0.02f));
        return into;
    }

    /// <summary>The share of <paramref name="points"/> on the screen whose colour differs between two pictures.</summary>
    private float Differ(Image a, Image b, List<Vector3> points)
    {
        var view = GetViewport().GetVisibleRect().Size;
        int n = 0, other = 0;
        foreach (var p in points)
        {
            if (_cam.IsPositionBehind(p)) continue;
            var at = _cam.UnprojectPosition(p) / view;
            if (at.X is < 0 or >= 1 || at.Y is < 0 or >= 1) continue;
            n++;
            var ca = a.GetPixel((int)(at.X * a.GetWidth()), (int)(at.Y * a.GetHeight()));
            var cb = b.GetPixel((int)(at.X * b.GetWidth()), (int)(at.Y * b.GetHeight()));
            if (Math.Abs(ca.R - cb.R) + Math.Abs(ca.G - cb.G) + Math.Abs(ca.B - cb.B) > 0.06f) other++;
        }
        return n == 0 ? 0 : other / (float)n;
    }
}

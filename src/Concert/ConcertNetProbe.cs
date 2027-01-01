using System.Net.Sockets;
using System.Threading.Tasks;
using Godot;
using UnitSport.Concert.Protocols;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertnet A|B|C</c> with <c>--connect</c> (driven by <c>tools/concertnetcheck.sh</c>, #885): an
/// operator hosts a set and runs it from a controller, another player gets it.
/// <list type="bullet">
/// <item>A logs in (admin), hosts set 7 at the nearest stadium, turns its show input on (Art-Net and
/// OSC), then plays a controller: ArtDmx packets to its own port 6454 at 30 Hz, then an OSC blackout
/// to port 9000.</item>
/// <item>B must hear the set announced (seed 7, A its operator), receive the relayed universes with
/// the bytes A's controller sent, and get the blackout cue.</item>
/// <item>A holds a screen effect (#2597) and sets the crowd's emoji level (#2552); B and C, a client that joins after, hold both.</item>
/// <item>Then A pulls a rig over MVR-xchange (#960, loopback) from a station of its own and commits
/// ours back; B must get the pulled rig.</item>
/// </list>
/// </summary>
public partial class ConcertNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--concertnet");

    public ConcertNetProbe(ItemController items) : base(items, "concertnet", "CN", "concertnet_") { }
    public ConcertNetProbe() : this(null!) { }

    protected override void Fail(string why) => Expect(false, why);

    private const int Seed = 7;
    private static ConcertService? Svc => ConcertService.Instance;

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150)) { await Finish(0); return; }
        switch (_role)
        {
            case "A": await RunA(); break;
            case "B": await RunB(); break;
            default: await RunC(); break;
        }
        await Finish(2.0);
    }

    private async Task RunA()
    {
        Chat?.Send("/login test");
        await Seconds(1.5);
        Say("hello");
        if (!await Heard("B", "ready", 60)) { Fail("B never got ready"); return; }
        if (!await ServerHasUsAt(Terrain.Stadiums.StadiumCatalog.Geneva.Name)) return;
        Chat?.Send($"/concert host {Seed}");
        Expect(await Until(() => Svc?.SeedFor(0) == Seed, 10), $"the server confirms set {Seed} hosted");
        // #994: a word where the seed goes is refused, not a new random set; the songs answer
        Chat?.Send("/concert host status");
        Expect(await Until(() => _heard.Any(l => l.Contains("is not a set number")), 10) && Svc?.SeedFor(0) == Seed, "'/concert host status' is refused, the set stays");
        Chat?.Send("/concert song");
        Expect(await Until(() => _heard.Any(l => l.Contains("no CDs to play") || l.Contains(" next \"")), 10), "the server answers /concert song");
        Chat?.Send("/concert input artnet on");
        Chat?.Send("/concert input osc on");
        await Seconds(0.5);
        Expect(Svc?.Input is { ArtNetOn: true, OscOn: true }, "the show input listens (Art-Net 6454, OSC 9000)");

        // a controller: Art-Net to our own port, 30 frames a second for four seconds
        using var udp = new UdpClient();
        var slots = new byte[512];
        for (int frame = 0; frame < 120; frame++)
        {
            slots[0] = (byte)frame;
            slots[1] = 0xAB;
            slots[511] = 0xCD;
            var packet = ArtNet.EncodeDmx(0, (byte)frame, slots);
            udp.Send(packet, packet.Length, "127.0.0.1", ArtNet.Port);
            await Seconds(1.0 / 30);
        }
        Expect(Svc?.Input?.ArtNetPackets >= 100, $"the input read the controller's packets ({Svc?.Input?.ArtNetPackets})");
        var blackout = Osc.Encode("/concert/blackout", 1f);
        udp.Send(blackout, blackout.Length, "127.0.0.1", Osc.DefaultPort);
        if (!await Heard("B", "got", 30)) Fail("B never got the show");

        // the screens' video effect (#2597), cued by name
        Chat?.Send("/concert cue fx kaleidoscope");
        if (!await Heard("B", "fx ok", 30)) Fail("B never got the screen effect");

        // the desk's level of the emoji over the crowd (#2552): B hears it now, C joins after and must hold it
        Chat?.Send("/concert cue emoji 0.25");
        Expect(await Until(() => Svc?.EmojiOf(0) is 0.25f, 10), $"the emoji level is set ({Svc?.EmojiOf(0)})");
        if (!await Heard("B", "emoji ok", 30)) Fail("B never got the emoji level");
        if (!await Heard("C", "late ok", 90)) Fail("C, who joined late, never got the held effect and the emoji level");

        // an MVR rig on the set (#941): set 13's patch through the file format, sent as the operator
        var mvr = Mvr.MvrFile.Write(Mvr.RigData.FromPatch(new StagePlan(ConcertPlanner.Plan(Terrain.Stadiums.StadiumCatalog.Geneva, 13)).Patch, "net"), "net");
        var import = Mvr.MvrFile.Read(mvr, "netcheck.mvr", out string? error);
        Expect(import != null, $"A reads the MVR ({error})");
        if (import != null)
        {
            // and its scene objects (#958): one truss piece's mesh, three pieces of it; a face red, one textured (#973)
            var box = new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(0, 0.4f, 0), new Vector3(0, 0, 0.4f) };
            var texture = Mvr.MvrImages.Shrink(Mvr.MvrImages.EncodePng(2, 2, new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255 }))!;
            import.Rig.Meshes.Add(Mvr.RigData.Quantise(new Mvr.MvrMesh(box, new[] { 0, 1, 2, 0, 2, 3, 0, 3, 1, 1, 3, 2 }, Colors.Silver)
            {
                Colors = new[] { Colors.Silver, Colors.Red, Colors.Silver, Colors.Silver },
                Uvs = new[] { Vector2.Zero, Vector2.Right, Vector2.Down, Vector2.One }, TriangleImages = new[] { 0, -1, -1, -1 }, Images = new[] { texture },
            }, import.Rig.AddTexture));
            for (int i = 0; i < 3; i++)
                import.Rig.Objects.Add(new Mvr.RigData.ObjectRow { Mesh = 0, Xf = Mvr.RigData.X(new Transform3D(Basis.Identity, new Vector3(i * 2f, 12f, 0))) });
            // and a GDTF body (#961) on its first head type: base, yoke and head primitives
            var headType = import.Rig.Types.First(t => (FixtureKind)t.Kind is FixtureKind.Spot or FixtureKind.Beam or FixtureKind.Wash);
            import.Rig.AddBody(headType, new Mvr.GdtfBody(Mvr.GdtfBody.Primitive("Base", new Vector3(0.3f, 0.3f, 0.13f)),
                Mvr.GdtfBody.Primitive("Yoke", new Vector3(0.35f, 0.12f, 0.3f)), Mvr.GdtfBody.Primitive("Head", new Vector3(0.22f, 0.19f, 0.24f)),
                new Vector3(0, 0, -0.28f), new Vector3(0, 0, -0.38f), new Vector3(0, 0, -0.51f)));
            // and its screens' video sources (#975): an NDI source on one, a cached file's hash on another
            var screens = import.Rig.Fixtures.Where(f => f.Screen != null).ToArray();
            if (screens.Length > 0) { screens[0].VideoSource = (int)Mvr.VideoSource.Ndi; screens[0].VideoName = "netcheck NDI"; }
            if (screens.Length > 1) { screens[1].VideoSource = (int)Mvr.VideoSource.File; screens[1].VideoName = "clip.ogv"; screens[1].VideoHash = new string('A', 64); }
            Svc?.SendRig(0, import.Rig.Pack());
            Say($"rig {import.Rig.Fixtures.Count}");
            if (!await Heard("B", "rig ok", 30)) Fail("B never got the rig");
            Svc?.SendRig(0, Array.Empty<byte>());
            if (!await Heard("B", "own ok", 30)) Fail("B never got the set's own rig back");
        }
        await Xchange();
        Expect(Svc?.ScreenPickOf(0) == ScreenFx.PickOf(ScreenEffect.Kaleidoscope), "the screens' effect is still held after the rigs");
        Chat?.Send("/concert release");
        Expect(await Until(() => Svc?.SeedFor(0) == null, 10), "released: tonight's show is back");
    }

    /// <summary>
    /// MVR-xchange (#960) on loopback: the game's station joins a station of the probe's own, pulls the
    /// rig it offers (saved, imported, sent to the set: B must get it), commits ours back, and leaves.
    /// </summary>
    private async Task Xchange()
    {
        Chat?.Send("/concert xchange on NetCheck local");
        var game = ConcertMvrTool.Station;
        Expect(game is { Listening: true }, "the game's MVR-xchange station listens on loopback");
        if (game == null) return;
        var desk = new Mvr.MvrXchangeStation("NetCheck", "Probe desk", Mvr.MvrXchange.NewUuid()) { SaveFolder = OS.GetUserDataDir() + "/concert/xchange_probe" };
        desk.Start(System.Net.IPAddress.Loopback, 0, discovery: false);
        try
        {
            var mvr = Mvr.MvrFile.Write(Mvr.RigData.FromPatch(new StagePlan(ConcertPlanner.Plan(Terrain.Stadiums.StadiumCatalog.Geneva, 21)).Patch, "xchange"), "xchange");
            desk.CommitFile(mvr, "NetCheck xchange.mvr", "set 21 from a lighting desk");
            Chat?.Send($"/concert xchange join 127.0.0.1:{desk.Port}");
            Expect(await Until(() => game.Offers().Length == 1, 10), $"the game joins the desk and sees its file ({game.Offers().Length} offered)");
            int n = Mvr.MvrFile.Read(mvr, "x.mvr", out _)?.Rig.Fixtures.Count ?? -1;
            Chat?.Send("/concert xchange pull 1");
            Say($"xrig {n}");
            if (!await Heard("B", "xrig ok", 30)) Fail("B never got the rig pulled over MVR-xchange");
            Svc?.SendRig(0, Array.Empty<byte>());
            if (!await Heard("B", "xown ok", 30)) Fail("B never got the set's own rig back after the pull");

            // the desk joins back, as mDNS would make it: a JOIN alone gives no address to reach the game at
            desk.Join(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, game.Port));
            Expect(await Until(() => desk.Peers().Any(p => p.Joined && p.EndPoint?.Port == game.Port), 10), "the desk joins the game back");
            Chat?.Send("/concert xchange commit from the net check");
            Expect(await Until(() => desk.Offers().Length == 1, 10), $"the desk hears the game's commit ({desk.Offers().Length})");
            if (desk.Offers().FirstOrDefault() is { } ours)
            {
                desk.Pull(ours);
                string? saved = null;
                string heard = "";
                Expect(await Until(() => { while (desk.Events.TryDequeue(out var e)) { saved ??= e.Saved; heard = e.Line; } return saved != null; }, 15), $"the desk pulls the game's rig ({heard})");
                string sent = System.IO.Path.Combine(ConcertMvrTool.FolderPath, ours.Commit.FileName);
                Expect(saved != null && System.IO.File.Exists(sent) && System.IO.File.ReadAllBytes(saved).AsSpan().SequenceEqual(System.IO.File.ReadAllBytes(sent)),
                    $"byte for byte ({ours.Commit.FileName}, {ours.Commit.FileSize} bytes)");
            }
            Chat?.Send("/concert xchange off");
            Expect(ConcertMvrTool.Station == null && await Until(() => desk.Peers().All(p => !p.Joined), 10), "off: the game leaves the group");
        }
        finally { desk.Stop(); }
    }

    /// <summary>The late joiner: the set, its held screen effect (#2597) and its emoji level (#2552) were there before it came.</summary>
    private async Task RunC()
    {
        Expect(await Until(() => Svc?.SeedFor(0) == Seed, 30), $"a late joiner gets the hosted set (seed {Svc?.SeedFor(0)})");
        Expect(await Until(() => Svc?.ScreenPickOf(0) == ScreenFx.PickOf(ScreenEffect.Kaleidoscope), 30), $"and its held screen effect (pick {Svc?.ScreenPickOf(0)})");
        Expect(await Until(() => Svc?.EmojiOf(0) is 0.25f, 10), $"with the emoji level ({Svc?.EmojiOf(0)})");
        Say("late ok");
    }

    private async Task RunB()
    {
        if (!await Heard("A", "hello", 60)) { Fail("A never said hello"); return; }
        Say("ready");
        Expect(await Until(() => Svc?.SeedFor(0) == Seed, 30), $"the set A hosts is announced (seed {Svc?.SeedFor(0)})");
        Expect(await Until(() => Svc?.FramesReceived >= 20, 30), $"A's universes arrive relayed ({Svc?.FramesReceived} frames)");
        var last = Svc?.LastFrame;
        Expect(last is { Length: 512 } && last[1] == 0xAB && last[511] == 0xCD, "with the bytes A's controller sent");
        Expect(await Until(() => Svc?.CuesOf(0) is { Blackout: true }, 20), "the OSC blackout reaches this peer as a cue");
        Say("got");
        Expect(await Until(() => Svc?.ScreenPickOf(0) == ScreenFx.PickOf(ScreenEffect.Kaleidoscope), 30), $"the screens' effect reaches this peer (pick {Svc?.ScreenPickOf(0)})");
        Say("fx ok");
        Expect(await Until(() => Svc?.EmojiOf(0) is 0.25f, 20), $"the operator's emoji level reaches this peer ({Svc?.EmojiOf(0)})");
        Say("emoji ok");

        // the rig A imports reaches this peer, and goes with A's "own rig"
        if (await HeardStarting("A", "rig ", 30) is { } said && int.TryParse(said[4..], out int n))
        {
            Expect(await Until(() => Svc?.RigFor(0)?.Fixtures.Count == n, 20), $"A's imported rig arrives ({Svc?.RigFor(0)?.Fixtures.Count} of {n} fixtures, from {Svc?.RigFor(0)?.Source})");
            Expect(Svc?.RigFor(0) is { Objects.Count: 3, Meshes.Count: 1 } r && r.Meshes[0].TriangleCount == 4, $"with its scene objects ({Svc?.RigFor(0)?.Objects.Count} pieces of 3)");
            Expect(Svc?.RigFor(0) is { Textures.Count: 1, Meshes: [{ VertexColors: not null, Runs: [-1, 3, 0, 1] }] },
                $"with their faces' colours and texture ({Svc?.RigFor(0)?.Textures.Count} textures of 1)");
            if (ConcertRig.Live.Count > 0)
            {
                Expect(await Until(() => ConcertRig.Live.Values.Any(r => r.ObjectsDrawn == 3), 20), "and the stage draws them");
                Expect(ConcertRig.Live.Values.Any(r => r.TexturesDrawn == 1), "with their texture");
            }
            Expect(Svc?.RigFor(0) is { Bodies.Count: 3 } rb && rb.Types.Count(t => t.Body != null) == 1, $"with a type's GDTF body ({Svc?.RigFor(0)?.Bodies.Count} meshes of 3)");
            if (ConcertRig.Live.Count > 0)
                Expect(await Until(() => ConcertRig.Live.Values.Any(r => r.BodiesDrawn > 0), 20), "and the rig draws its heads with it");
            var got = Svc?.RigFor(0)?.Fixtures.Where(f => f.Screen != null).ToArray() ?? Array.Empty<Mvr.RigData.FixtureRow>();
            Expect(got.Length == 0 || got[0] is { VideoSource: (int)Mvr.VideoSource.Ndi, VideoName: "netcheck NDI" },
                $"with its screens' video sources ({string.Join(", ", got.Take(2).Select(f => $"{(Mvr.VideoSource)f.VideoSource} {f.VideoName}"))})");
            Expect(got.Length < 2 || got[1] is { VideoSource: (int)Mvr.VideoSource.File, VideoName: "clip.ogv" } && got[1].VideoHash == new string('A', 64), "and a file's hash");
            Say("rig ok");
            Expect(await Until(() => Svc?.RigFor(0) == null, 20), "and goes when A gives the set its own rig back");
            Say("own ok");
        }
        else Fail("A never sent a rig");
        // the rig A pulls over MVR-xchange (#960) reaches this peer the same way
        if (await HeardStarting("A", "xrig ", 60) is { } x && int.TryParse(x[5..], out int m))
        {
            Expect(await Until(() => Svc?.RigFor(0)?.Fixtures.Count == m, 20), $"A's rig pulled over MVR-xchange arrives ({Svc?.RigFor(0)?.Fixtures.Count} of {m} fixtures)");
            Say("xrig ok");
            Expect(await Until(() => Svc?.RigFor(0) == null, 20), "and goes again");
            Say("xown ok");
        }
        else Fail("A never pulled a rig over MVR-xchange");
        Expect(await Until(() => Svc?.SeedFor(0) == null, 20), "and the release");
    }
}

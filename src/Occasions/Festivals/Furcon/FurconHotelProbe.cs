using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// A check that goes into the convention's synthetic hotel for real (<see cref="InteriorManager.EnterBeside"/>, its walls, staff and stage built) on the
/// fixture world and works it by the player's own input events: the bar (<see cref="FurconBarProbe"/>) and the DJ (<see cref="FurconSongProbe"/>).
/// Windowed (<c>tools/probe.sh</c>), each keeps the pictures of what it did.
/// </summary>
public abstract partial class FurconHotelProbe : ChatProbe
{
    private readonly Func<FootPlayer?> _me;

    protected FurconHotelProbe(ItemController items, Func<FootPlayer?> me, string tag, string shots) : base(items, tag, "", shots) => _me = me;

    protected override FootPlayer? Me => _me();

    protected InteriorLayout Hotel { get; private set; } = null!;
    protected InteriorNode Node { get; private set; } = null!;
    protected static FurconService Svc => FurconService.Instance!;

    protected static bool Windowed => DisplayServer.GetName() != "headless";

    public override async void _Ready()
    {
        if (Windowed) DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath("res://test_output/furcon"));
        FurconBots.Cap = 0;
        try { if (await Enter()) await Run(); }
        catch (Exception e) { Expect(false, $"threw: {e.Message}\n{e.StackTrace}"); }
        FurconService.SharedNow = () => Net.ClockSync.ServerNow;
        FurconService.WaitNow = () => GameClock.Now;
        await Finish(0);
    }

    protected abstract Task Run();

    /// <summary>The convention's day and hour.</summary>
    protected async Task<bool> At(DateOnly date, int day, double hour)
    {
        OccasionManager.Instance!.OverrideDate(date);
        Svc.Hour = () => hour;
        if (!await Until(() => Svc.Running?.Day == day, 15)) return false;
        Svc.Tick();
        return true;
    }

    private async Task<bool> Enter()
    {
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => Me is { } me && me.IsOnFloor() && FurconService.Instance?.Running != null, 120)) { Expect(false, "the player stands in the world at a running convention"); return false; }
        if (InteriorManager.Instance is not { } im) { Expect(false, "an interior manager (--systems ...,interiors)"); return false; }
        var hotel = FurconInsideProbe.Synthetic(Landmarks.Con[0], 50, 32, 21);
        if (hotel == null) { Expect(false, "the synthetic hotel is planned"); return false; }
        Hotel = hotel;
        FurconInteriors.Planned(hotel);
        var e = hotel.AllEntrances()[0];
        var sill = new Vector3(e.X, hotel.EntranceY(e) + 0.05f, e.Z) + new Vector3(e.InX, 0, e.InZ).Normalized() * 0.8f;
        if (!await im.EnterBeside(Me!, hotel, () => sill) || im.CurrentNode is not { } node) { Expect(false, "the player is inside the hotel"); return false; }
        Node = node;
        // the hotel stands on its real tile, 100 km from the fixture's where it was built: the shift there tilted its node by the arc between them. Put where the server
        // has it (a door's reach is judged by that), the player with it
        var mine = node.ToLocal(Me!.GlobalPosition);
        node.GlobalTransform = InteriorManager.PlacementFor(hotel, im.Origin!);
        Me.GlobalPosition = node.ToGlobal(mine);
        if (MouseCapture.TestWindow) MouseCapture.Mode = Input.MouseModeEnum.Captured;   // in game, as a player is (a test window takes no real pointer)
        // the space tables know no synthetic building: say where the one player stands
        FurconInteriors.Override = _ => Stands();
        return true;
    }

    private InsideAt? Stands()
    {
        if (Me is not { Indoors: true } me || !IsInstanceValid(Node)) return null;
        var at = Node.ToLocal(me.GlobalPosition);
        int f = InteriorManager.FloorAt(Hotel, at.Y);
        if (f < 0 || f >= Hotel.Floors.Count) return null;
        int r = InteriorNav.RoomAt(Hotel.Floors[f], new Vector2(at.X, at.Z));
        return r < 0 ? null : new InsideAt(Hotel, f, r, at);
    }

    /// <summary>The player before a piece: <paramref name="off"/> m off its front, <paramref name="aside"/> m along it, looking at its middle.</summary>
    protected async Task Before(FurniturePlan p, float off, float aside = 0)
    {
        var me = Me!;
        var b = new Basis(Vector3.Up, p.Turns * Mathf.Pi / 2);
        var foot = new Vector3(p.X, Hotel.FloorY(p.Floor) + p.Lift, p.Z);
        me.Velocity = Vector3.Zero;
        me.GlobalPosition = Node.ToGlobal(foot + b * new Vector3(aside, 0.05f, p.D / 2 + off));
        await Frames(2);
        await Until(() => me.IsOnFloor(), 2);
        var to = Node.ToGlobal(foot + b * new Vector3(aside, 1.2f, 0)) - me.EarFrame.Origin;
        me.LookYaw = Mathf.Atan2(-to.X, -to.Z) - me.GlobalRotation.Y;
        me.LookPitch = Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length());
        await Frames(3);
    }

    /// <summary>
    /// What stands in a room goes with it (<see cref="RoomSight"/>): from outside its shut door <paramref name="things"/> are not drawn and nothing in there
    /// is in reach; they are drawn as soon as the door is told open. <paramref name="piece"/> says which room.
    /// </summary>
    protected async Task BehindItsDoor(FurniturePlan piece, string offer, params (string Name, Node3D? Thing)[] things)
    {
        var me = Me!;
        var im = InteriorManager.Instance!;
        int room = InteriorNav.RoomAt(Hotel.Floors[piece.Floor], new Vector2(piece.X, piece.Z));
        string what = Hotel.Floors[piece.Floor].Rooms[room].Type.ToString();
        int door = Hotel.InnerDoors.FindIndex(d => d.Floor == piece.Floor && d.Room == room);
        if (Node.Sight is not { } sight || door < 0) { Expect(false, $"the {what} has a door of its own"); return; }
        var content = sight.ContentOf(piece.Floor, room);
        foreach (var (name, thing) in things) Expect(thing != null && content?.IsAncestorOf(thing) == true, $"{name} hangs under the {what}");
        var (at, outward) = InteriorManager.InnerDoorway(Hotel, Hotel.InnerDoors[door]);
        var way = Node.GlobalBasis * -outward;
        me.Velocity = Vector3.Zero;
        me.GlobalPosition = Node.ToGlobal(at + outward * 1.0f + Vector3.Up * 0.05f);
        me.LookYaw = Mathf.Atan2(-way.X, -way.Z) - me.GlobalRotation.Y;
        me.LookPitch = 0;
        bool Shut() => Enumerable.Range(0, Hotel.InnerDoors.Count).All(i => !im.InnerDoorOpen(Hotel.Key, i) && Node.InnerSwing(i) <= 0f);
        bool Seen(Node3D? thing) => thing?.IsVisibleInTree() == true;
        var behind = Node.ToGlobal(at - outward * 1.2f + Vector3.Up * 1.3f);
        await Frames(5);
        Expect(await Until(() => Shut() && things.All(t => !Seen(t.Thing)), 20), $"behind the {what}'s shut door nothing of it is drawn ({string.Join(", ", things.Where(t => Seen(t.Thing)).Select(t => t.Name))})");
        Expect(!InteractAim.Sees(me, behind) && Prompt().Contains("Open the door") && !Prompt().Contains(offer), $"and E is the door's, not what is behind it ({Prompt()})");
        await Press(PlayerInput.InteractMount);
        Expect(im.InnerDoorOpen(Hotel.Key, door) && things.All(t => Seen(t.Thing)), $"E opens it: all of it is there ({string.Join(", ", things.Where(t => !Seen(t.Thing)).Select(t => t.Name))} missing)");
        Expect(await Until(() => Node.InnerSwing(door) >= 1f && InteractAim.Sees(me, behind), 3), "and in sight through the open door");
    }

    /// <summary>
    /// A host stays where they work whatever the guest does (playtest of 23 Dec 2026: the DJ slid out of his booth): one behind <paramref name="piece"/> at every
    /// Turns, guests to both sides, near and far. The barman within his counter; the DJ's feet on their spot, both hands on the platters, his face to the guest.
    /// </summary>
    protected async Task KeepsTheirPlace(FurniturePlan piece)
    {
        var me = Me!;
        var hosts = new List<FurconHost>();
        for (int turns = 0; turns < 4; turns++)
        {
            var host = FurconHost.At(new FurniturePlan { Type = piece.Type, W = piece.W, D = piece.D, H = piece.H, Turns = turns }, 0);
            Node.AddChild(host);
            hosts.Add(host);
        }
        bool dj = piece.Type == FurnitureType.DjBooth;
        float front = piece.D / 2;
        var bad = new List<string>();
        var mine = Node.ToLocal(me.GlobalPosition);
        foreach (var (x, z) in new[] { (-4.2f, 0.6f), (-2.2f, 1.2f), (-1.0f, 0.8f), (0f, 0.6f), (1.0f, 0.8f), (2.2f, 1.2f), (4.2f, 0.6f), (0f, 7f) })
        {
            // the counter goes round the guest, who stands still
            foreach (var h in hosts) h.Position = mine - h.Basis * new Vector3(x, 0, front + z);
            double till = GameClock.Now + (dj ? 1.6 : 4.5), settled = till - 0.4;
            while (GameClock.Now < till)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                foreach (var h in hosts)
                {
                    var at = h.Figure.Position;
                    string who = FormattableString.Invariant($"turned {h.Piece.Turns}, guest {x:F1}/{z:F1}: ");
                    if (Math.Abs(at.X) > h.Span + 0.001f || Math.Abs(at.Z - InteriorNode.StaffAt(h.Piece)!.Value - (dj ? FurconHost.Nearer : 0)) > 0.001f) bad.Add(FormattableString.Invariant($"{who}stands at {at}, his span is {h.Span:F2}"));
                    if (!dj) continue;
                    if (at.X != 0 || h.Figure.Basis.Z.DistanceTo(Vector3.Forward) > 0.001f) bad.Add($"{who}his feet moved ({at})");
                    foreach (float side in new[] { -1f, 1f })
                    {
                        var off = h.WristAt(side < 0) - InteriorNode.PlatterAt(h.Piece, side);
                        if (Math.Abs(off.X) > InteriorNode.PlatterHalf || Math.Abs(off.Z) > InteriorNode.PlatterHalf || off.Y is < 0 or > 0.12f) bad.Add($"{who}the {(side < 0 ? "right" : "left")} hand is {off} from its platter");
                    }
                    if (GameClock.Now < settled) continue;
                    var face = h.Figure.Basis * h.Figure.HeadPose.Basis * Vector3.Forward;
                    float turned = Mathf.Atan2(face.X, face.Z), wants = z > 5 ? 0 : Math.Clamp(Mathf.Atan2(x - at.X, front + z - at.Z), -1f, 1f);
                    if (Math.Abs(turned - wants) > 0.12f) bad.Add(FormattableString.Invariant($"{who}he looks {turned:F2} rad aside, the guest is {wants:F2}"));
                }
            }
        }
        Expect(bad.Count == 0, dj ? $"the DJ stays at his decks at every turn of the booth, hands on both platters, his head to the guest ({bad.Count}: {bad.FirstOrDefault()})"
            : $"the barman stays within his counter at every turn of it ({bad.Count}: {bad.FirstOrDefault()})");
        foreach (var h in hosts) h.Free();
    }

    protected async Task Frames(int n)
    {
        for (int i = 0; i < n; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    protected string Prompt() => InteriorManager.Instance?.Interacting(Me!, out _)?.Text ?? "(none)";

    /// <summary>The prompt as it is on the screen in this frame, not what the rule would answer.</summary>
    protected static string Shown => InteriorManager.Instance?.PromptShown ?? "";

    /// <summary>One event down, dealt with at once; its release a frame later. For what must hold in the very frame.</summary>
    protected static void Now(InputEvent down)
    {
        Input.ParseInputEvent(down);
        Input.FlushBufferedEvents();
    }

    protected Task Press(string action) => Event(on => new InputEventAction { Action = action, Pressed = on });
    protected Task Wheel(MouseButton way) => Event(on => new InputEventMouseButton { ButtonIndex = way, Pressed = on });
    protected Task Pad(JoyButton button) => Event(on => new InputEventJoypadButton { ButtonIndex = button, Pressed = on });
    protected Task Tap(Key key) => Event(on => new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = on });

    /// <summary>An input event down and up, as the engine gets it from a device.</summary>
    private async Task Event(Func<bool, InputEvent> make)
    {
        Input.ParseInputEvent(make(true));
        await Frames(2);
        Input.ParseInputEvent(make(false));
        await Frames(2);
    }

    /// <summary>Windowed: a picture of the screen now.</summary>
    protected async Task Picture(string name)
    {
        if (!Windowed) return;
        await Frames(4);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GD.Print($"{Log} shot {Shot(name)}");
    }

    /// <summary>Windowed: a picture from an eye of its own at a point of a piece's frame, then back to the player's.</summary>
    protected async Task Picture(string name, FurniturePlan p, Vector3 eye, Vector3 look)
    {
        if (!Windowed) return;
        var was = GetViewport().GetCamera3D();
        var frame = Node.GlobalTransform * new Transform3D(new Basis(Vector3.Up, p.Turns * Mathf.Pi / 2), new Vector3(p.X, Hotel.FloorY(p.Floor) + p.Lift, p.Z));
        var cam = new Camera3D { Fov = 60, Near = 0.05f };
        GetTree().Root.AddChild(cam);
        cam.LookAtFromPosition(frame * eye, frame * look, Vector3.Up);
        cam.MakeCurrent();
        await Picture(name);
        was?.MakeCurrent();
        cam.QueueFree();
    }
}

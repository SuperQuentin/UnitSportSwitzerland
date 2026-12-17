using Godot;
using UnitSport.Adventure;
using UnitSport.Adventure.Navigation;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Ui;
using UnitSport.Bots;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furcontrack --furcon --at 2658829,1176011 --chunks &lt;real tiles&gt;</c> (#2342): "Find your way" at the real hotel. From 250 m the beacon
/// stands over the main street door; at the door it is low over the sill; through the door it is the room, under the world with the player,
/// never 3 km above; a hostel room tracked from inside the hotel is the way out; walking into the room ends it. Windowed
/// (<c>tools/probe.sh</c>) it saves <c>test_output/furcon/track_*.png</c>.
/// </summary>
public partial class FurconTrackProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--furcontrack");

    private readonly Func<FootPlayer?> _me;

    public FurconTrackProbe(ItemController items, Func<FootPlayer?> me) : base(items, "furcontrack", "", "furcon/track_") => _me = me;
    public FurconTrackProbe() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        FurconBots.Cap = 0;
        System.IO.Directory.CreateDirectory(ProjectSettings.GlobalizePath("res://test_output/furcon"));
        Bank.Scratch = true;
        try { await Run(); }
        catch (Exception e) { Expect(false, $"threw: {e.Message}\n{e.StackTrace}"); }
        await Finish(0);
    }

    private void Face(Vector3 at, float pitch)
    {
        var d = at - Me!.GlobalPosition;
        Me.LookYaw = Mathf.Atan2(-d.X, -d.Z);
        Me.LookPitch = pitch;
    }

    private async Task Act(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        await Seconds(0.1);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        await Seconds(0.1);
    }

    private async Task Picture(string name)
    {
        await Seconds(1);
        if (DisplayServer.GetName() != "headless") GD.Print($"{Log} shot {Shot(name)}");
    }

    private async Task Run()
    {
        await Until(() => GetViewport().GetCamera3D() != null, 120);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => Me is { } p && p.IsOnFloor() && FurconService.Instance is { State.On: true, Running: not null }, 300)) { Fail("no player on the ground at a running convention"); return; }
        var im = InteriorManager.Instance!;
        var me = Me!;
        var track = FurconTrack.Instance!;
        var marker = TargetMarker.Instance!;
        var adv = AdventureService.Instance!;
        var toasts = new List<string>();
        var svc = FurconService.Instance!;
        var prev = svc.Toast;
        svc.Toast = t => { toasts.Add(t); GD.Print($"{Log} toast: {t}"); prev?.Invoke(t); };

        string? Main(BuildingType type) => DoorIndex.All().Where(d => d.Landmark == type).OrderBy(d => d.Key.Slot).Select(d => d.Key.ToString()).FirstOrDefault();
        string? door = null;
        Expect(await Until(() => (door = Main(BuildingType.ConHotel)) != null && Main(BuildingType.ConHostel) != null, 120), $"both main doors are drawn ({door}, {Main(BuildingType.ConHostel)})");
        if (door == null || !DoorKey.TryParse(door, out var key)) return;
        Vector3 Sill() => DoorIndex.Find(key)!.Value.World;
        Vector3 Out() => DoorIndex.Find(key)!.Value.Outward;

        AdventureLog.Open(FestivalPage.TabId);
        await Seconds(0.5);
        // the pad's way: the D-pad down to the buttons, A on them
        string Focus() => GetViewport().GuiGetFocusOwner()?.Name.ToString() ?? "";
        for (int i = 0; i < 12 && Focus() != "TrackNow"; i++) await Act("ui_down");
        Expect(Focus() == "TrackNow", $"the D-pad reaches the button of the event on now ({Focus()})");
        await Act("ui_accept");
        Expect(track.Place == svc.State.Headline?.Place && track.Place != null, $"A tracks it ({track.Place})");
        await Picture("journal");
        await Act("ui_accept");
        Expect(track.Place == null && adv.TrackedPlace == null, "A again stops it");
        for (int i = 0; i < 3 && Focus() != "TrackPick" && Focus() != "TrackPlace"; i++) await Act("ui_down");
        string picked = Focus();
        for (int i = 0; i < 2 && Focus() != "TrackPlace"; i++) await Act("ui_right");
        Expect(Focus() == "TrackPlace", $"and the picked place's button ({picked}, {Focus()})");
        GameShell.Instance?.Back();
        await Seconds(0.5);

        // ---- outside ------------------------------------------------------------------------------------------
        track.Follow(FurconPlace.Bar);
        me.GlobalPosition = Sill() + Out() * 45 + new Vector3(0, 8, 0);
        await Until(() => me.IsOnFloor(), 20);
        Expect(await Until(() => marker.Foot.DistanceTo(Sill()) < 0.3f, 10), $"outside, the marker's foot is the hotel's main door ({marker.Foot} for {Sill()}, '{adv.TrackedPlace?.Label}')");
        Expect(await Until(() => marker.Height is > 3 and < 10, 5), $"a little high from 45 m ({marker.Height:F1} m)");
        Face(Sill(), 0.1f);
        await Picture("near");
        track.Follow(FurconPlace.HostelCommon);
        DoorKey.TryParse(Main(BuildingType.ConHostel)!, out var hk);
        Expect(await Until(() => marker.Foot.DistanceTo(DoorIndex.Find(hk)!.Value.World) < 0.3f, 10), $"a hostel room: the hostel's main door ('{adv.TrackedPlace?.Label}')");
        track.Follow(FurconPlace.Bar);
        var far = Sill() + Out() * 250;
        if (NavTarget.GroundUnder(me.Origin!.ToGlobal(far)) is { } g) far.Y = me.Origin.ToWorld(0, 0, g).Y + 2;
        me.GlobalPosition = far;
        await Seconds(3);
        Expect(marker.Foot.DistanceTo(Sill()) < 0.3f && marker.Height > 15, $"from 250 m the same door, the beacon {marker.Height:F0} m high");
        Face(Sill(), 0.05f);
        await Picture("far");

        // ---- in by the main door --------------------------------------------------------------------------------
        var crowd = new BotDoorCrowd(me, door, () => new List<FootPlayer>(), Seconds);
        if (!await Until(() => crowd.PutBefore(1.4f), 120)) { Expect(false, "the door is not in the world"); return; }
        await Seconds(1);
        Expect(track.Place == FurconPlace.Bar && marker.Foot.DistanceTo(Sill()) < 0.3f && marker.Height < 3, $"at the door: still followed, low over the sill ({marker.Height:F1} m)");
        for (int i = 0; i < 12 && im.BuiltLink(door) is not { Open: true }; i++)
        {
            if (!im.IsOpen(door))
            {
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.InteractMount, Pressed = true });
                await Seconds(0.1);
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.InteractMount, Pressed = false });
            }
            await Until(() => im.BuiltLink(door) is { Open: true }, 10);
        }
        Expect(await Until(() => im.BuiltLink(door) is { Passable: true }, 30), "the door opens");
        string? why = await crowd.Walk(true, 1.5f, 40);
        if (why != null || im.Current is not { } l) { Expect(false, $"the player walks in ({why})"); return; }

        // ---- inside ----------------------------------------------------------------------------------------------
        Vector3 Room(string place)
        {
            var s = ConPlaces.Of(l).First(c => c.Place == place);
            return InteriorManager.PlacementFor(l, me.Origin!) * new Vector3(s.X, l.FloorY(s.Floor), s.Z);
        }
        Expect(await Until(() => adv.TrackedPlace?.Label == "Hotel bar" && marker.Foot.DistanceTo(Room(FurconPlace.Bar)) < 0.3f, 10), $"inside, the marker is the bar itself ({marker.Foot} for {Room(FurconPlace.Bar)})");
        Expect(Math.Abs(marker.Foot.Y - me.GlobalPosition.Y) < 3 && marker.Height < 10, $"on the player's floor, not in the world above (player y {me.GlobalPosition.Y:F1})");
        Face(Room(FurconPlace.Bar), 0f);
        await Picture("inside");

        track.Follow(FurconPlace.HostelCommon);
        float nearest = l.AllEntrances().Min(e => im.InsideDoorAt(l, e).DistanceTo(me.GlobalPosition));
        Expect(await Until(() => adv.TrackedPlace?.Label.StartsWith("Way out") == true && l.AllEntrances().Any(e => im.InsideDoorAt(l, e).DistanceTo(marker.Foot) < 0.3f), 5),
            $"a hostel room from inside the hotel: the way out, {nearest:F1} m off ('{adv.TrackedPlace?.Label}')");
        Face(marker.Foot, 0f);
        await Picture("wayout");

        track.Follow(FurconPlace.Bar);
        await Seconds(0.6);
        me.GlobalPosition = Room(FurconPlace.Bar) + new Vector3(0, 0.3f, 0);
        Expect(await Until(() => track.Place == null && adv.TrackedPlace == null, 10) && toasts[^1] == "You are at the hotel bar.", $"in the bar it ends and says so ({toasts[^1]})");
    }
}

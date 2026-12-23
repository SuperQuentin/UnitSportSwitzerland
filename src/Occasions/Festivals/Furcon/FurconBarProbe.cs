using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconbar</c> (#2342, playtest note 9 "why can't I scroll to select the drink I want, and maybe make me interact with the barman"): the barman
/// stands behind the hotel bar's counter in reach of a guest, E talks to him and opens the menu, the wheel, the D-pad and the arrows move the pick and
/// nothing else (the hotbar, the zoom, the emote wheel, the mode, the phone), Use steps round, E orders and he hands it over, a second order is refused
/// with the wait, Esc and walking away shut the menu.
/// <c>--furconbar --festival test --date 2027-10-28 --world fixture --chunks fixture:flat --systems ui,physics,occasions,adventure,interiors</c>;
/// windowed it also keeps pictures in <c>test_output/furcon/</c>.
/// </summary>
public partial class FurconBarProbe : FurconHotelProbe
{
    public static bool Requested => CmdArgs.Has("--furconbar");

    public FurconBarProbe(ItemController items, Func<FootPlayer?> me) : base(items, me, "furconbar", "furcon/bar_") { }
    public FurconBarProbe() : this(null!, () => null) { }

    private static FurconInside Bar => FurconInside.Instance!;

    /// <summary>The highlighted row's drink, as drawn.</summary>
    private static string Row => Bar.MenuText.Split('\n').FirstOrDefault(l => l.StartsWith('>'))?[2..].Split("  ")[0] ?? "";

    private static bool Agree() => Row.Length > 0 && Row == DrinkRules.Menu[Bar.Selected].Name && Shown.Contains($"Order: {Row}");

    private static void Notch(MouseButton way)
    {
        Now(new InputEventMouseButton { ButtonIndex = way, Pressed = true });
        Now(new InputEventMouseButton { ButtonIndex = way, Pressed = false });
    }

    protected override async Task Run()
    {
        var me = Me!;
        GameSettings.Current.FursuitCode = me.FursuitCode = Fursuits.Presets[0].Suit.Encode();
        Expect(await At(new DateOnly(2027, 10, 29), 3, 22.5) && Svc.State.Now.Any(i => i.Activity == FurconActivity.Bar), "22:30 on Friday: the bar is open");
        var counter = Hotel.Furniture.First(f => f.Type == FurnitureType.BarCounter);

        // ---- the barman ------------------------------------------------------------------------------------
        await Before(counter, 0.8f);
        var man = FurconHost.Barman;
        Expect(man != null && Node.IsAncestorOf(man), "a barman stands in the hotel");
        if (man == null) return;
        Expect(man.Figure.Mesh != null && man.Figure.Skin!.Look.Palette.Fursuit != null, "in a suit, a figure with a mesh");
        Expect(Node.GetChildren().Count(n => n.Name.ToString().StartsWith("Staff_BarCounter") || n.Name.ToString().StartsWith("Staff_DjBooth")) == 0, "and no plain clerk stands in him");
        var at = man.Figure.Position;
        Expect(at.Z > -counter.D / 2 + 0.5f && at.Z < counter.D / 2 - 0.8f && Math.Abs(at.X) < counter.W / 2, $"between the bottles and the counter ({at})");
        int poses = man.Figure.Poses;
        var mesh = man.Figure.Mesh;
        await Seconds(1.5);
        Expect(man.Figure.Poses > poses && man.Figure.Mesh == mesh, $"he moves by his bones ({man.Figure.Poses - poses} poses, the same mesh)");
        float aside = Math.Abs(man.ToLocal(me.GlobalPosition).X - man.Figure.Position.X);
        Expect(aside is > 0.7f and < 1.7f, $"he has come to the guest, a little aside ({aside:F2} m)");
        await KeepsTheirPlace(counter);
        await Picture("0_barman");
        await Picture("0_barman_close", counter, new Vector3(-0.4f, 1.6f, counter.D / 2 + 1.0f), man.Figure.Position + new Vector3(0, 1.35f, 0));

        // ---- before talking --------------------------------------------------------------------------------
        Expect(Prompt().Contains("Talk to the barman"), $"E offers to talk to him ({Prompt()})");
        Expect(Bar.MenuText == "" && !FurconInside.TakesUse, "no menu, and Use is still the hand's");
        int slot = _items.Inventory.Selected;

        // ---- E: the greeting and the menu ------------------------------------------------------------------
        await Press(PlayerInput.InteractMount);
        Expect(Bar.MenuText.StartsWith("The bar"), $"E opens the menu ({Bar.MenuText.Replace('\n', '|')})");
        Expect(man.Line.Contains("lovely fur") && Bar.MenuText.Contains(man.Line) && man.Now == HostMove.Greet, $"he waves and greets ({man.Line})");
        var lines = Bar.MenuText.Split('\n');
        Expect(lines[2].Contains("Alpine spritz") && lines[2].Contains("alcohol-free") && lines[2].StartsWith(">"), $"alcohol-free first, and picked ({lines[2]})");
        Expect(lines[7].Contains("Kirsch punch") && lines[7].Contains("12%"), $"the strength at the right ({lines[7]})");
        Expect(Bar.MenuText.Contains("Free, one drink every 20 minutes"), "and what it costs");
        var rect = Bar.Menu.GetGlobalRect();
        var view = GetViewport().GetVisibleRect().Size;
        Expect(rect.Position.X > view.X * 0.6f && rect.End.X <= view.X + 1 && rect.Position.Y >= 0 && rect.End.Y <= view.Y, $"beside the view, off its middle ({rect} of {view})");
        Expect(Prompt().Contains("Order: Alpine spritz"), $"E orders now ({Prompt()})");

        // ---- the wheel and its twins move the pick, and nothing else ----------------------------------------
        await Seconds(0.5);
        float zoom = me.ViewZoom;
        for (int i = 0; i < 4; i++) await Wheel(MouseButton.WheelDown);
        Expect(Bar.Selected == 4 && Prompt().Contains("Mountain mule"), $"four notches down: the fifth drink ({Bar.Selected})");
        await Wheel(MouseButton.WheelUp);
        Expect(Bar.Selected == 3, $"one up ({Bar.Selected})");
        // the row, the words on the screen and what E orders are one thing, in the very frame of the notch
        for (int i = 0; i < 6; i++)
        {
            Notch(i is 1 or 3 or 5 ? MouseButton.WheelUp : MouseButton.WheelDown);
            Expect(Agree(), $"notch {i + 1}: the row and the prompt on the screen agree at once ({Row}, {Shown})");
            await Frames(1);
        }
        await Picture("1_menu");
        await Pad(JoyButton.DpadUp);
        Expect(Bar.Selected == 2, $"D-pad up ({Bar.Selected})");
        await Pad(JoyButton.DpadDown);
        Expect(Bar.Selected == 3, $"D-pad down ({Bar.Selected})");
        await Tap(Key.Up);
        Expect(Bar.Selected == 2, $"arrow up ({Bar.Selected})");
        await Tap(Key.Down);
        Expect(Bar.Selected == 3, $"arrow down ({Bar.Selected})");
        for (int i = 0; i < 9; i++) await Wheel(MouseButton.WheelDown);
        Expect(Bar.Selected == 5, $"it stops at the last ({Bar.Selected})");
        await Press(PlayerInput.UseItem);
        Expect(Bar.Selected == 0, $"Use goes round to the first ({Bar.Selected})");
        Expect(_items.UsablePlayer == null, "and leaves the held item alone");
        await Wheel(MouseButton.WheelDown);
        await Seconds(0.4);
        Expect(_items.Inventory.Selected == slot && Math.Abs(me.ViewZoom - zoom) < 0.02f, $"the hotbar and the zoom stayed ({_items.Inventory.Selected}, {me.ViewZoom:F2} from {zoom:F2})");
        Expect(Me == me && !me.Creative && me.PhoneState == 0 && !UiFocus.TextEntryActive, "and no emote wheel, mode change or phone came of it");

        // ---- the order --------------------------------------------------------------------------------------
        int served = Svc.Drinks;
        await Press(PlayerInput.InteractMount);
        Expect(Svc.Drinks == served + 1 && Svc.DrinksSeen == 1, $"E orders the berry fizz and it is served ({Svc.Drinks})");
        Expect(man.Now == HostMove.Serve && man.Line.Contains("berry fizz"), $"he pours and says so ({man.Now}, {man.Line})");
        Expect(Bar.MenuText == "" && Svc.MyDrinkWait > 1100, $"the menu makes room, the next one is known to be {Svc.MyDrinkWait:F0} s off");
        await Frames(2);
        var (said, asks) = (_items.Ui.ToastRect, InteriorManager.Instance!.PromptRect);
        Expect(_items.Ui.ToastShowing && Shown.Contains("Talk to the barman") && !said.Intersects(asks), $"the drink's message and the prompt are both read, neither over the other ({said}, {asks})");
        Expect(await Until(() => man.GlassOut, 2), "a glass is in his hand");
        await Seconds(1.0);
        await Picture("2_serve");
        await Picture("2_serve_close", counter, new Vector3(0.6f, 1.7f, counter.D / 2 + 1.0f), new Vector3(man.Figure.Position.X, 1.2f, 0.4f));
        Expect(await Until(() => man.Now == HostMove.Idle, 5) && man.GlassOut, "and stands on the counter after");
        Expect(await Until(() => !_items.Ui.ToastShowing, 4), "the message goes");
        await Frames(2);
        Expect(InteriorManager.Instance!.PromptRect.Position.Y > asks.Position.Y + 20, "and the prompt is back on its line");
        await Picture("3_glass", counter, new Vector3(-1.0f, 1.8f, counter.D / 2 + 1.0f), new Vector3(0, 1.1f, 0.6f));

        // ---- again, too soon ---------------------------------------------------------------------------------
        await Press(PlayerInput.InteractMount);
        Expect(man.Line.Contains("Your next one is in 20 min") && Bar.MenuText.Contains("Next drink in 20 min"), $"back again: he says when ({Bar.MenuText.Replace('\n', '|')})");
        await Press(PlayerInput.InteractMount);
        Expect(Svc.Drinks == served + 1 && man.Now == HostMove.No && Bar.MenuText.Contains("One drink every 20 minutes"), $"ordering all the same he shakes his head ({man.Line})");
        await Picture("4_refused");

        // ---- E right behind a notch: the drink of the row it is on ---------------------------------------------
        await Press(PlayerInput.Menu);
        int given = -2;
        double later = 0;
        FurconService.WaitNow = () => GameClock.Now + later;
        void Heard(long peer, int kind, string line) => given = kind;
        Svc.BarAnswered += Heard;
        foreach (int gap in new[] { 0, 1, 2 })
        {
            later += DrinkRules.CooldownSeconds + 1;
            await Frames(2);
            await Press(PlayerInput.InteractMount);
            Expect(Bar.MenuText != "" && Agree(), $"the menu open again, its row and the prompt agree ({Row}, {Shown})");
            Notch(gap == 1 ? MouseButton.WheelUp : MouseButton.WheelDown);
            for (int i = 0; i < gap; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            string row = Row, shown = Shown;
            given = -2;
            await Press(PlayerInput.InteractMount);
            Expect(await Until(() => given != -2, 2) && given >= 0 && DrinkRules.Menu[given].Name == row && shown.Contains($"Order: {row}"),
                $"E {gap} frames after a notch: the row {row}, the prompt \"{shown}\", served {(given >= 0 ? DrinkRules.Menu[given].Name : "nothing")}");
        }
        Svc.BarAnswered -= Heard;
        await Press(PlayerInput.InteractMount);

        // ---- out of it ---------------------------------------------------------------------------------------
        await Press(PlayerInput.Menu);
        Expect(Bar.MenuText == "" && MouseCapture.Mode != Input.MouseModeEnum.Visible, "Esc leaves the menu, and opens no other");
        await Frames(2);
        Expect(_items.UsablePlayer == me, "the hand has its Use back");
        await Press(PlayerInput.InteractMount);
        Expect(Bar.MenuText != "", "E opens it again");
        await Before(counter, 4.0f);
        Expect(await Until(() => Bar.MenuText == "", 3), "walking off shuts it");
        Expect(!Prompt().Contains("barman"), $"and nobody is talked to from there ({Prompt()})");
        await BehindItsDoor(counter, "barman", ("the barman", man), ("his figure", man.Figure));
        await At(new DateOnly(2027, 10, 29), 3, 12);
        await Before(counter, 0.8f);
        await Press(PlayerInput.InteractMount);
        Expect(man.Line.Contains("in the evening"), $"at noon he says when he pours ({man.Line})");
    }
}

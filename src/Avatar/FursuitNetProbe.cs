using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Avatar;

/// <summary>
/// <c>--fursuitcheck A|B</c> with <c>--connect</c> (driven by <c>tools/fursuitcheck.sh</c>, #2178): a fursuit over loopback. A starts in a
/// preset suit (<c>--fursuit fox</c>); B must see A's <c>FootPlayer.FursuitCode</c>, decode the same suit and have A's walker built
/// with it (its palette and its fur material). A then wears another preset at run time and B follows; a code that does not decode
/// is refused before it reaches the wire (B sees no suit); finally A takes the suit off and B sees the plain figure again.
/// </summary>
public partial class FursuitNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--fursuitcheck");

    public FursuitNetProbe(ItemController items) : base(items, "fursuit", "FS") { }
    public FursuitNetProbe() : this(null!) { }

    private static Fursuit Preset(string name) => Fursuits.Presets.First(p => p.Name.EndsWith(name, StringComparison.OrdinalIgnoreCase)).Suit;

    private FootPlayer? Other() => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>().FirstOrDefault(p => p != Me && !p.IsMultiplayerAuthority() && !p.Npc);

    /// <summary>A's walking figure on this peer.</summary>
    private SkinnedFigure? Figure() => Other()?.GetChildren().OfType<SkinnedFigure>().FirstOrDefault();

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150)) { await Finish(0); return; }
        await Seconds(1.0);
        if (_role == "A") await RunA(Me!); else await RunB();
        await Finish(1.0);
    }

    private async Task RunA(FootPlayer me)
    {
        var fox = Preset("fox");
        var wolf = Preset("wolf");
        Expect(Fursuit.Decode(GameSettings.Current.FursuitCode)?.Equals(fox) == true, "--fursuit fox is this run's suit");
        Expect(await Until(() => me.FursuitCode == fox.Encode(), 5), "the suit is published on A's player");
        Expect(await Until(() => me.WalkPalette.Fursuit?.Equals(fox) == true, 5), "A's own body is drawn in the suit");
        Expect(await Heard("B", "ready", 150), "B joined");
        Say("fox");
        Expect(await Heard("B", "sawfox", 60), "B saw the fox");
        // another suit at run time, as the builder sets it
        GameSettings.Current.FursuitCode = wolf.Encode();
        GameSettings.NotifyChanged();
        Expect(await Until(() => me.FursuitCode == wolf.Encode(), 5), "the new suit is published");
        Say("wolf");
        Expect(await Heard("B", "sawwolf", 60), "B saw the wolf");
        // a code that does not decode is never put on the wire
        GameSettings.Current.FursuitCode = new string('A', Fursuit.MaxCodeLength + 10);
        GameSettings.NotifyChanged();
        Expect(await Until(() => me.FursuitCode == "", 5), "a bad code is refused");
        Say("bad");
        Expect(await Heard("B", "sawbad", 60), "B saw no suit for a bad code");
        GameSettings.Current.FursuitCode = "";
        GameSettings.NotifyChanged();
        Say("off");
        Expect(await Heard("B", "sawoff", 60), "B saw the plain figure");
    }

    private async Task RunB()
    {
        var fox = Preset("fox");
        var wolf = Preset("wolf");
        Say("ready");
        Expect(await Until(() => Other() != null, 30), "A is visible here");
        Expect(await Until(() => Other()?.FursuitCode == fox.Encode(), 60), "A's suit arrived as FursuitCode");
        Expect(Fursuit.Decode(Other()?.FursuitCode)?.Equals(fox) == true, "it decodes to the fox preset");
        Expect(await Until(() => Other()?.WalkPalette.Fursuit?.Equals(fox) == true, 10), "A's figure here is built with the suit");
        Expect(await Until(() => Figure()?.MaterialOverride is { } m && m == FursuitPaint.MaterialFor(fox), 10),
            $"A's figure here draws with the fox's fur material (found {Figure()?.MaterialOverride?.GetType().Name ?? "no figure"})");
        Say("sawfox");
        await Heard("A", "wolf", 60);
        Expect(await Until(() => Other()?.FursuitCode == wolf.Encode() && Other()?.WalkPalette.Fursuit?.Equals(wolf) == true, 30), "B follows A's new suit");
        Say("sawwolf");
        await Heard("A", "bad", 60);
        Expect(await Until(() => Other() is { } a && a.FursuitCode == "" && a.WalkPalette.Fursuit == null, 30), "a refused code leaves no suit");
        Say("sawbad");
        await Heard("A", "off", 60);
        Expect(await Until(() => Other() is { } a && a.FursuitCode == "" && a.WalkPalette.Fursuit == null, 30), "no suit after A takes it off");
        Say("sawoff");
    }
}

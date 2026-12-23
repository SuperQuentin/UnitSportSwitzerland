using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconnet suit</c> with <c>--connect</c> (driven by <c>tools/furconnetcheck.sh</c>, #2342 phase 2): a server on the fixture with the
/// convention running (<c>--festival test --date 2027-10-28</c>, its sky hour 12:30 by <c>--festivalhour</c>) and Tom in a fursuit on site,
/// dancing. What reaches the owner is read on the client, the remote end of the server's judging:
/// <list type="number">
/// <item>the server's heat for Tom (it reads his replicated suit and dance) arrives as <c>TellHeat</c> and rises tenth by tenth, and the
/// messages are as few as the changes of the tenth, never one a second;</item>
/// <item>the programme (lunch, the lounge) reached him, so the server's clock is the one the heat uses;</item>
/// <item>a drink asked at the bar from the grass is refused by the server and the refusal reaches Tom as a toast (the request and the
/// answer both cross the wire); the bar is shut at lunch, and the answer says so.</item>
/// </list>
/// </summary>
public partial class FurconNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--furconnet");

    public FurconNetProbe(ItemController items) : base(items, "furconnet", "FN") { }
    public FurconNetProbe() : this(null!) { }

    private static FurconService Svc => FurconService.Instance!;
    private readonly List<string> _toasts = new();

    public override async void _Ready()
    {
        _role = Role ?? "SUIT";
        if (!await Joined(150, () => FurconService.Instance != null)) return;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        var prev = Svc.Toast;
        Svc.Toast = t => { _toasts.Add(t); GD.Print($"{Log} toast: {t}"); prev?.Invoke(t); };

        Expect(await Until(() => Svc.State is { On: true } && Svc.State.Now.Any(i => i.Activity == FurconActivity.LoungeHotel), 60), "the programme reached the client: the lounge is open");
        Expect(MealRules.Window(Svc.State.Now)?.Activity == FurconActivity.Lunch, "and lunch is served (the server's 12:30)");
        Expect(Svc.MyTenths == 0, "a fresh arrival is cool");

        // a suit, on the dance floor on site: the server reads both from the replicated body
        GameSettings.Current.FursuitCode = Avatar.Fursuits.Presets[0].Suit.Encode();   // published to the player by the client's world
        Expect(await Until(() => Me!.FursuitCode != "", 10), "the suit is on");
        Me!.DanceId = 1;
        Expect(await Until(() => Svc.MyTenths >= 2, 150), $"the heat rose and the server told us ({Svc.MyTenths} tenths)");
        int tenths = Svc.MyTenths, messages = Svc.HeatMessages;
        Expect(messages >= 1 && messages <= tenths + 1, $"one message a tenth, not one a second ({messages} messages for {tenths} tenths)");
        await Seconds(20);
        Expect(Svc.HeatMessages <= Svc.MyTenths + 1, $"still no more than a message a tenth ({Svc.HeatMessages} for {Svc.MyTenths})");

        // the bar from the grass
        int seen = _toasts.Count;
        Svc.AskDrink(0);
        Expect(await Until(() => _toasts.Count > seen, 20), "the server answered the order");
        string answer = _toasts.Count > seen ? _toasts[seen] : "";
        Expect(answer.StartsWith("The bar is closed"), $"the bar is shut at lunch ({answer})");

        // the con desk from the grass: the request crosses the wire, the server sees where he stands
        seen = _toasts.Count;
        Svc.AskRegister();
        Expect(await Until(() => _toasts.Count > seen, 20) && _toasts[seen] == "Come to the con desk." && !Svc.MyBadge, $"nobody registers from the grass ({(_toasts.Count > seen ? _toasts[seen] : "no answer")})");

        // back to cool: stop dancing and take the suit off; the server cools it and tells again
        Me.DanceId = 0;
        GameSettings.Current.FursuitCode = "";
        Expect(await Until(() => Svc.MyTenths < tenths, 120), $"off the floor and out of the suit it cools ({Svc.MyTenths})");
        await Finish(2.0);
    }
}

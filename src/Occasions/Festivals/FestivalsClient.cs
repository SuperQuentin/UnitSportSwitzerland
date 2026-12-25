using Godot;
using UnitSport.Adventure;
using UnitSport.Core;

namespace UnitSport.Occasions.Festivals;

/// <summary>
/// The festivals (#1269) on the client: the running list from the server (offline this client's own), the Journal's Festival
/// tab, then one row per festival. A new festival is a row in <see cref="Rows"/>.
/// </summary>
internal static class FestivalsClient
{
    /// <summary>A festival's own nodes (its game, whatever else it draws), then its check and its two-client probe when asked for.</summary>
    private sealed record Row(Action<ClientContext> Play, Func<bool> CheckAsked, Func<ClientContext, Node> Check, Func<bool> ProbeAsked, Func<ClientContext, Node> Probe);

    private static readonly Row[] Rows =
    {
        // the Désalpe's herd and its game (#1269 part 7): dress the cows, drive them down, vote at the fair
        new(w => { w.Add(new Desalpe.DesalpeHerd(() => w.Origin, () => w.Ground)); w.Add(new Desalpe.DesalpeGame(w.ActivePlayer)); },
            () => Desalpe.DesalpeCheck.Requested, w => new Desalpe.DesalpeCheck(w.Items, w.Player),
            () => Desalpe.DesalpeNetProbe.Role != null, w => new Desalpe.DesalpeNetProbe(w.Items)),
        // the Christmas market (#1348): E at a stall tastes or buys, E at the Samichlaus takes his bag
        new(w => w.Add(new Christmas.ChristmasGame(w.ActivePlayer)),
            () => Christmas.ChristmasCheck.Requested, w => new Christmas.ChristmasCheck(w.Items, w.Player),
            () => Christmas.ChristmasNetProbe.Role != null, w => new Christmas.ChristmasNetProbe(w.Items)),
        // Montreux Jazz (#1394): E at the stage-front rail marks the listener, jump on the beat claps the band back for the bis
        new(w => w.Add(new MontreuxJazz.JazzGame(w.ActivePlayer)),
            () => MontreuxJazz.JazzCheck.Requested, w => new MontreuxJazz.JazzCheck(w.Items, w.Player),
            () => MontreuxJazz.JazzNetProbe.Role != null, w => new MontreuxJazz.JazzNetProbe(w.Items)),
        // the Zibelemärit (#1373): E at a stall tastes or buys; confetti eggs and Räppli thrown on the square count
        new(w => w.Add(new Zibelemaerit.ZibeleGame(w.ActivePlayer)),
            () => Zibelemaerit.ZibeleCheck.Requested, w => new Zibelemaerit.ZibeleCheck(w.Items, w.Player),
            () => Zibelemaerit.ZibeleNetProbe.Role != null, w => new Zibelemaerit.ZibeleNetProbe(w.Items)),
        // the Escalade (#1351): E at the marmite smashes it, at the pot ladles the soupe, at the start line begins the Course
        new(w => w.Add(new Escalade.EscaladeGame(w.ActivePlayer)),
            () => Escalade.EscaladeCheck.Requested, w => new Escalade.EscaladeCheck(w.Items, w.Player),
            () => Escalade.EscaladeNetProbe.Role != null, w => new Escalade.EscaladeNetProbe(w.Items)),
        // the Fasnacht (#1357): E at the Larven stall, the Morgestraich lantern or the Guggenmusik stage; Räppli with the item's Use
        new(w => w.Add(new Fasnacht.FasnachtGame(w.ActivePlayer)),
            () => Fasnacht.FasnachtCheck.Requested, w => new Fasnacht.FasnachtCheck(w.Items, w.Player),
            () => Fasnacht.FasnachtNetProbe.Role != null, w => new Fasnacht.FasnachtNetProbe(w.Items)),
        // the Sechseläuten (#1358): E at the pyre bets (Use steps the minute) or grills, at the Weibel takes the purse
        new(w => w.Add(new Sechselaeuten.SechseGame(w.ActivePlayer)),
            () => Sechselaeuten.SechselaeutenCheck.Requested, w => new Sechselaeuten.SechselaeutenCheck(w.Items, w.Player),
            () => Sechselaeuten.SechselaeutenNetProbe.Role != null, w => new Sechselaeuten.SechselaeutenNetProbe(w.Items)),
        // the Chalandamarz (#1356): E at the stand begins the procession, E on the march beat rings the Treichel
        new(w => w.Add(new Chalanda.ChalandaGame(w.ActivePlayer)),
            () => Chalanda.ChalandaCheck.Requested, w => new Chalanda.ChalandaCheck(w.Items, w.Player),
            () => Chalanda.ChalandaNetProbe.Role != null, w => new Chalanda.ChalandaNetProbe(w.Items)),
        // the 1 August (#1355): the lampion stand, the fireworks stand and the walk's post on E, the Höhenfeuer on the summits, a box of fireworks on the use key
        new(w => { w.Add(new August1.August1Game(w.ActivePlayer)); w.Add(new August1.Hoehenfeuer(() => w.Origin, () => w.World.GetViewport().GetCamera3D())); },
            () => August1.August1Check.Requested, w => new August1.August1Check(w.Items, w.Player),
            () => August1.August1NetProbe.Role != null, w => new August1.August1NetProbe(w.Items)),
    };

    /// <summary>A festival game has the use key: the item in the hand must not take it too.</summary>
    public static bool TakesUse => Fahnen.FahnenGame.Swinging || Desalpe.DesalpeGame.TakesUse || Sechselaeuten.SechseGame.TakesUse;

    public static void Start(ClientContext w, AdventureService adventure)
    {
        var festivals = FestivalService.Create(adventure, server: false, networked: w.Networked);
        festivals.InRegion = w.InRegion;
        festivals.Start = () => w.Start;
        FestivalPage.Register();
        // Steinstossen (#1269 part 3): the attempt's wire, the stone, its arc and its stakes
        SteinService.Create(festivals, adventure, server: false, networked: w.Networked);
        SteinGame.Create(w.World, w.Player, w.Origin, w.GroundAt);
        w.Add(SteinCheck.Requested, () => new SteinCheck(w.Items, w.Player));
        w.Add(SteinNetProbe.Role != null, () => new SteinNetProbe(w.Items));
        w.Add(new Horn.HornGame(w.Player, () => w.Origin, () => w.Ground));

        foreach (var row in Rows)
        {
            row.Play(w);
            w.Add(row.CheckAsked(), () => row.Check(w));
            w.Add(row.ProbeAsked(), () => row.Probe(w));
        }

        // the Älplerfest's own, and what covers them all: after every festival is there
        w.Add(Horn.HornCheck.Requested, () => new Horn.HornCheck(w.Items, w.Player));
        w.Add(Horn.HornNetProbe.Role != null, () => new Horn.HornNetProbe(w.Items));
        w.Add(FestivalCheck.Requested, () => new FestivalCheck(w.Items, w.Player));
        w.Add(FireworksCheck.Requested, () => new FireworksCheck(w.Items, w.Player));
        w.Add(Fahnen.FahnenCheck.Requested, () => new Fahnen.FahnenCheck(w.Items, w.Player));
        w.Add(FestivalNetProbe.Role != null, () => new FestivalNetProbe(w.Items));
        w.Add(Fahnen.FahnenNetProbe.Role != null, () => new Fahnen.FahnenNetProbe(w.Items));
    }
}

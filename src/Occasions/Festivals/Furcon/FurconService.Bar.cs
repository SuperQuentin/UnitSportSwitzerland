using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Net;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// What the barman does with an answer of <see cref="ServeDrink"/> (#2342, playtest note 9): a drink served is told to everyone (one small message, each
/// player's drinks being 20 minutes apart), so whoever stands at the bar sees it handed over; a refusal only to the one who asked. The owner learns from
/// it when their next drink is.
/// </summary>
public partial class FurconService
{
    /// <summary>When this player may have the next free drink, on <see cref="GameClock.Now"/>; the server judges by its own.</summary>
    private double _myNextDrink;

    /// <summary>Client: seconds until this player's next free drink, 0 when one may be had.</summary>
    public double MyDrinkWait => Math.Max(0, _myNextDrink - GameClock.Now);

    /// <summary>Client: what the barman last answered (who, the drink or -1, his line); the bar's menu shows it.</summary>
    public event Action<long, int, string>? BarAnswered;

    /// <summary>Client: how many drinks this peer saw handed over (checks).</summary>
    public int DrinksSeen { get; private set; }

    /// <summary>Authority: the barman's answer to <paramref name="peer"/>, drink <paramref name="kind"/> served, or -1 and why not.</summary>
    private void AnswerBar(long peer, int kind, string line)
    {
        if (!_networked) { TellBar(peer, kind, line); return; }
        if (Multiplayer.MultiplayerPeer == null) return;
        if (kind >= 0) Rpc(MethodName.TellBar, peer, kind, line);
        else if (peer > 0 && Multiplayer.GetPeers().Contains((int)peer)) RpcId(peer, MethodName.TellBar, peer, kind, line);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellBar(long peer, int kind, string line)
    {
        if (kind < -1 || kind >= DrinkRules.Menu.Length || line.Length > 200) return;
        long me = LocalPeerId;
        if (kind >= 0)
        {
            DrinksSeen++;
            if (peer == me) _myNextDrink = GameClock.Now + DrinkRules.CooldownSeconds;
            var body = BodyOf?.Invoke(peer);
            FurconHost.Barman?.Serve(body != null && GodotObject.IsInstanceValid(body) ? body.GlobalPosition : null, kind, line);
        }
        else FurconHost.Barman?.Say(line, HostMove.No);
        BarAnswered?.Invoke(peer, kind, line);
    }
}

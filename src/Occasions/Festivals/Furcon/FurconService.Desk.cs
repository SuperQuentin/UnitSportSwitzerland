using Godot;
using UnitSport.Adventure;
using UnitSport.Interiors;
using UnitSport.Items;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// Registration (#2342): at the con desk of the hotel's lobby or the hostel's a visitor registers and is handed the convention's badge, once an edition of the
/// convention, whichever desk and whichever day. Kept in the player's festival record on the server, as the Jazz pass is, so it outlives a reconnect. Asking again costs
/// nothing and says what is on.
/// </summary>
public partial class FurconService
{
    /// <summary>The mark in <see cref="FestivalInstance.Played"/>.</summary>
    private const string BadgeMark = "conbadge";

    /// <summary>How far from the desk the server still registers someone, m (the client's prompt reaches less).</summary>
    public const float DeskReach = 2.6f;

    /// <summary>Authority: visitors registered since start (checks).</summary>
    public int Registrations { get; private set; }

    /// <summary>Client (and offline): whether the local player is registered at the convention running now.</summary>
    public bool MyBadge => Running is { } run && _festivals.Mine.Instances.GetValueOrDefault(run.Instance)?.Played.ContainsKey(BadgeMark) == true;

    /// <summary>Authority: registers the peer standing at a con desk. Null when they were (or had been already), else why not, in the player's words.</summary>
    public string? ServeRegister(long peer)
    {
        if (!Authority) return "Not here.";
        if (BodyOf?.Invoke(peer) is { Bot: true }) return "The desk is for visitors.";   // a bot has no record to keep a badge in
        if (Running is not { } run || !State.On) return "The con desk is closed: the convention is not on.";
        if (!_adventure.Active(peer) || _adventure.Progress(peer) is not { } p) return "No adventuring now.";
        if (FurconInteriors.Where(peer) is not { } at || !FurconInteriors.AtDesk(at, DeskReach)) return "Come to the con desk.";
        var played = p.Get(FestivalBook.Section).Of(run.Instance, run.Id).Played;
        string on = State.Now.FirstOrDefault() is { } item ? $" On now: {item.Title}." : "";
        if (!played.TryAdd(BadgeMark, 1)) { Say(peer, "You are registered already, have fun!" + on); return null; }
        _adventure.Touch(peer, FestivalBook.Section);
        _adventure.Grant(peer, new Item(ItemId.ConBadge), "furcon");
        Registrations++;
        GD.Print($"[furcon] peer {peer} registers at the con desk of the {(at.Layout.Type == BuildingType.ConHostel ? "hostel" : "hotel")}");
        Say(peer, $"Welcome to {FurconBrand.Name}! You are registered: your badge is in your pack." + on);
        return null;
    }

    /// <summary>Client: registers at the con desk the player stands at; the answer is a toast.</summary>
    public void AskRegister()
    {
        if (Authority) { if (ServeRegister(AdventureService.LocalPeer) is { } why) Toast?.Invoke(why); return; }
        RpcId(1, MethodName.AskRegisterRpc);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskRegisterRpc()
    {
        if (!Authority) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (ServeRegister(peer) is { } why) Say(peer, why);
    }
}

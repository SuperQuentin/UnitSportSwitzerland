using Godot;
using UnitSport.Bots;
using UnitSport.Interiors;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.Net;

/// <summary>
/// <c>/tp &lt;bot&gt;</c> (#2342): a bot is gone to as a player is, by its name in any case and without its accents. Offline by anyone, online by whoever may <c>/tp</c> to a player (an
/// admin, outside a round): a bot's name opens nothing more. A bot inside a building is met there, beside it, or at the building's door when the player cannot go in (a vehicle, the fly camera).
/// </summary>
public partial class ChatManager
{
    /// <summary>Offline: goes to the bot called <paramref name="name"/>.</summary>
    private void TeleportToBotHere(string name)
    {
        if (BotDirector.Instance is not { } dir || dir.Named(name) is not { } found || dir.Get(found.Id) is not { } bot)
        {
            LineReceived?.Invoke($"No bot matching '{name}'. Offline: /tp <bot>, /tp <E> <N> (LV95, e.g. /tp 2600000 1200000) or /tp <lat> <lon> (e.g. /tp 42.9849 -81.2453); '/tp <player>' needs a multiplayer game.", ChatKind.Error);
            return;
        }
        var body = bot.Body;
        if (InteriorManager.Instance?.BotInterior(body) is var (layout, placement))
        {
            var last = placement.AffineInverse() * body.GlobalPosition;
            GoBeside(layout, () =>
            {
                // where it is by then, if still in there
                if (IsInstanceValid(body) && body.InteriorKey == layout.Key && InteriorManager.Instance?.BotInterior(body) is var (_, now)) last = now.AffineInverse() * body.GlobalPosition;
                return last;
            }, found.Name);
            return;
        }
        LineReceived?.Invoke(Teleporter?.TeleportTo(body.Global, found.Name) == true ? $"Teleported to {found.Name}" : "Nothing to teleport here.",
            Teleporter == null ? ChatKind.Error : ChatKind.System);
    }

    /// <summary>Server: an admin goes to a bot (the rights are judged by the caller, as for a player).</summary>
    private void TeleportToBot(long sender, long id, string name)
    {
        if (BotDirector.Instance?.Get(id)?.Body is not { } body) return;
        if (RefusedInMatch(sender, sender)) return;
        if (Core.Rounds.PlayingIn(id) is { } mode) { ReplyTo(sender, $"{name} is in {mode.Label}: everyone plays it on equal terms.", ChatKind.Error); return; }
        if (body.Indoors && InteriorManager.Instance?.SendBeside(sender, body, name) == true) return;
        var (e, n, _) = body.Global.Lv95;
        SendTeleport(sender, e, n, name);
    }

    /// <summary>Client: listens for the server's order to go beside someone inside (<see cref="InteriorManager.SendBeside"/>).</summary>
    public void HookBeside(InteriorManager interiors) => interiors.OnGoBeside = (layout, local, name) => GoBeside(layout, () => local, name);

    private async void GoBeside(InteriorLayout layout, System.Func<Vector3> where, string name)
    {
        try
        {
            if (Teleporter?.ActiveTarget() is FootPlayer { Ride: RideKind.OnFoot } me && InteriorManager.Instance is { } interiors)
            {
                LineReceived?.Invoke($"{name} is inside a building: going in...", ChatKind.System);
                if (await interiors.EnterBeside(me, layout, where)) { LineReceived?.Invoke($"Teleported to {name}, inside", ChatKind.System); return; }
            }
            // in a vehicle or the fly camera, or the inside could not be made: the street before its door
            if (Teleporter?.TeleportTo(InteriorManager.BeforeDoor(layout), $"the door {name} is behind") == true)
                LineReceived?.Invoke($"{name} is inside this building: you are before its door.", ChatKind.System);
            else LineReceived?.Invoke("Nothing to teleport here.", ChatKind.Error);
        }
        catch (System.Exception e) { GD.PushError($"[chat] going beside {name}: {e}"); }
    }
}

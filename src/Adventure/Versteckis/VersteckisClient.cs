using UnitSport.Core;

namespace UnitSport.Adventure.Versteckis;

/// <summary>
/// Versteckis (#1268): World/Versteckis on every client (RPCs route by path): the games, the disguises of the bodies met, its
/// own game's HUD, decor and round kit; offline it draws only what a check gives it.
/// </summary>
internal static class VersteckisClient
{
    public static void Start(ClientContext w)
    {
        var versteckis = VersteckisManager.CreateClient(w.Origin);
        versteckis.LocalPlayer = w.ActivePlayer;
        versteckis.Inventory = () => w.Items.Inventory;
        versteckis.Teleport = w.Teleport;
        versteckis.AddAnchor = node => w.Ground?.AddAnchor(node);
        versteckis.RemoveAnchor = node => w.Ground?.RemoveAnchor(node);
        versteckis.Source = () => w.TileFiles;
        versteckis.GroundAt = p => w.Ground is { } ground && ground.TryGetSurface(p, out float h) ? h : null;
        w.Add(versteckis);
        w.Add(VersteckisCheck.Requested, () => new VersteckisCheck(w.Items, w.Player));
        w.Add(VersteckisNetProbe.Role != null, () => new VersteckisNetProbe(w.Items));
        w.Add(VersteckisBotProbe.Requested, () => new VersteckisBotProbe(w.Items));
    }
}

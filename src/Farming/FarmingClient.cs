using UnitSport.Core;

namespace UnitSport.Farming;

/// <summary>Farming (#494) on the client: the same node paths as the server's, which owns the cells and the sales; offline this client does both.</summary>
internal static class FarmingClient
{
    /// <summary>Selling the produce: World/FarmSales and World/FarmStands, and the specialty buyers' offices.</summary>
    public static void StartSales(ClientContext w)
    {
        FarmSales.Create(w.World, w.Origin, server: false, w.Items);
        var stands = FarmStands.Create(w.World, w.Origin, server: false);
        stands.Items = w.Items;
        stands.Source = () => w.TileFiles;
        // the specialty buyers' offices and signs, beside their access roads
        FarmBuyerYards.Create(w.World, w.Origin, () => w.TileFiles, w.GroundAt);
        w.Add(SellCheck.Requested, () => new SellCheck(w.Items, w.Origin));
        w.Add(BuyerCheck.Requested, () => new BuyerCheck(w.Origin));
        w.Add(SellNetProbe.Role != null, () => new SellNetProbe(w.Items));
        w.Add(CoopNetProbe.Role != null, () => new CoopNetProbe(w.Items));
    }

    /// <summary>The fields: the worked cells near the camera, drawn, and the hoe, seeds and harvest by hand (World/Farm).</summary>
    public static void StartFields(ClientContext w)
    {
        FarmField.Create(w.World, w.TileFiles, w.Origin, w.Chunks, dedicated: false, earth: w.Earth?.Ground);
        // the herds on the pastures (#863): worked out here from the fields, drawn, beamed up by the server
        Herds.Create(w.World, w.Ground!, w.Origin, dedicated: false);
        w.Add(new HandFarming(w.Items, w.Origin));
        w.Add(FarmProbe.Requested, () => new FarmProbe(w.Items, w.Origin));
        w.Add(HandFarmCheck.Requested, () => new HandFarmCheck(w.Items, w.Origin));
        w.Add(FarmNetProbe.Role != null, () => new FarmNetProbe(w.Items, w.Origin));
    }
}

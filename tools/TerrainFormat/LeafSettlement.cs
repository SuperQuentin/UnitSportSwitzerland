namespace UnitSport.Terrain.Format;

/// <summary>
/// A leaf's settlement classes (#2697 part 2): S1's map (<see cref="SettlementMap"/>, 40 x 40 cells of 25 m) laid on the
/// leaf's stand-in square (its anchor frame shifted by <see cref="Offset"/>, as the game's <c>LeafStandIn</c> lays its
/// buildings), each cell the class the flat world's map gives at the cell's middle. On a leaf the game's map would otherwise
/// be computed from the leaf's own buildings alone: cut at the leaf's edge, a town's edge read as open country or a village,
/// and its altitude ellipsoidal (about 50 m over LHN95). The leaf build samples it from the LV95 tiles after the town-block
/// rule (<see cref="TownBlockRule.Apply"/>), as the flat game reads them, so a building keeps its flat class on earth.
/// One byte per cell, Brotli; a leaf without the section keeps the game's own map.
/// </summary>
public static class LeafSettlement
{
    public const ushort Version = 1;

    /// <summary>The stand-in square's shift from the leaf's anchor frame (the game's <c>LeafStandIn.Offset</c>), metres.</summary>
    public const double Offset = 500;

    public const int Cells = SettlementMap.Side * SettlementMap.Side;

    public static LeafSection Encode(SettlementClass[] cells)
    {
        if (cells.Length != Cells) throw new ArgumentException($"a settlement section is {Cells} cells, not {cells.Length}");
        var bytes = new byte[Cells];
        for (int i = 0; i < Cells; i++) bytes[i] = (byte)cells[i];
        return new(LeafKind.Settlement, Version, 0, LeafPack.Pack(s => s.Write(bytes)));
    }

    public static SettlementClass[] Decode(LeafSection s)
    {
        LeafPack.CheckKind(s, LeafKind.Settlement, Version);
        using var m = LeafPack.Unpack(s.Payload);
        var bytes = m.ToArray();
        if (bytes.Length != Cells) throw new InvalidDataException($"settlement section of {bytes.Length} bytes, not {Cells}");
        var cells = new SettlementClass[Cells];
        for (int i = 0; i < Cells; i++) cells[i] = (SettlementClass)bytes[i];
        return cells;
    }

    /// <summary>
    /// The leaf's cells from the flat world's maps: each cell's middle in the stand-in square, through the leaf's anchor to
    /// LV95, read off the map of the LV95 tile holding it (<paramref name="mapOf"/>; null where there is no tile: open country).
    /// </summary>
    public static SettlementClass[] Sample(CubeKey leaf, Func<TileId, SettlementMap?> mapOf)
    {
        var cells = new SettlementClass[Cells];
        var anchor = leaf.Anchor;
        for (int r = 0; r < SettlementMap.Side; r++)
            for (int c = 0; c < SettlementMap.Side; c++)
            {
                double x = (c + 0.5) * SettlementMap.CellM - Offset, z = (r + 0.5) * SettlementMap.CellM - Offset;
                var (e, n, _) = SwissGeodesy.FromEcef(anchor.ToEcef(x, 0, z));
                var id = TileId.FromLv95(e, n);
                var (lx, lz) = id.Local(e, n);
                cells[r * SettlementMap.Side + c] = mapOf(id)?.At((float)lx, (float)lz) ?? SettlementClass.OpenCountry;
            }
        return cells;
    }
}

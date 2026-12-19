namespace UnitSport.Items;

/// <summary>What counts as a gun, decided by the item tables and never by a list of ids (#2498): a weapon that spends ammunition (<see cref="Weapons"/>) or a signal launcher. Every gun is its own object with a <see cref="GunSerial"/>.</summary>
public static class Guns
{
    public static bool IsGun(ItemId id) => id != ItemId.None && (Weapons.Get(id) is { Melee: false } || ItemDefs.Get(id)?.Use == ItemUse.Signal);
}

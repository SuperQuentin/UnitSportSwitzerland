using System;
using System.Linq;
using System.Text.Json;
using Godot;
using UnitSport.Adventure.Errands;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Occasions;
using UnitSport.World;

namespace UnitSport.Npc;

/// <summary>
/// The character sheets in the running game (#2344, docs/notes/npc/sheets.md): the tables read once, the moment of this world, and the
/// area data once there is some (<see cref="Areas"/>, #2346). Nothing is kept: a sheet is drawn when it is wanted. Main thread.
/// </summary>
public static class NpcPeople
{
    public const string TablesPath = "res://assets/npc/people.json";

    private static NpcTables? _tables;

    /// <summary>The shipped tables; empty ones (people without a story) when the file does not read.</summary>
    public static NpcTables Tables
    {
        get
        {
            if (_tables != null) return _tables;
            try { return _tables = NpcTables.Parse(Godot.FileAccess.GetFileAsString(TablesPath)); }
            catch (JsonException e)
            {
                GD.PushWarning($"[npc] {TablesPath}: {e.Message}");
                return _tables = new NpcTables();
            }
        }
    }

    /// <summary>The neighbourhoods (#2346); null until the area data sets it.</summary>
    public static INpcAreas? Areas { get; set; }

    /// <summary>Now in this world: the calendar's day, the world's hour, the occasions the world runs (not a player's own choice of them).</summary>
    public static NpcMoment Now => new(Calendar.Today, DayNight.Instance?.Hour ?? WorldClock.Hour,
        OccasionManager.Instance is { } o ? o.Known.Where(k => o.WorldRuns(k.Id)).Select(k => k.Id).ToArray() : null);

    /// <summary>A giver's sheet now: who it is never changes, its day does.</summary>
    public static NpcSheet Of(Giver giver) => NpcSheet.ForGiver(giver, PoiCatalogueHost.Current, Now, Tables, Areas);
}

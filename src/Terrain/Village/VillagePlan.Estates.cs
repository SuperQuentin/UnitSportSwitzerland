using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Village;

/// <summary>
/// The way to an estate's stairwells (#3145): a housing estate's block stands in lawn, so its entrances' steps ended on grass. Each
/// door of such a block gets a slab path to the nearest paving (a car park, a square), sidewalk, street or footpath. Everywhere:
/// a town's other doors stand on paving (<see cref="Ctx.Ways"/>), an estate's do not.
/// </summary>
public static partial class VillagePlan
{
    /// <summary>An estate path's width, and how far from the door it looks for something paved (metres).</summary>
    public const float EstatePathWidth = 2f, EstatePathMax = 15f;

    /// <summary>It runs this far onto a paved area, whose edge on the ground is a metre's lattice (metres).</summary>
    public const float EstatePathOnto = 0.6f;

    /// <summary>With a street or footpath this close behind the paving's edge it runs on to that: the ground's colours blend over
    /// a few metres, so a narrow strip of paving before a sidewalk still looks like lawn (metres).</summary>
    public const float EstatePathOn = 4f;

    /// <summary>How far from the wall the slabs start, metres: under the door's lowest step, so no grass shows between them.</summary>
    public const float EstatePathFrom = 0.25f;

    /// <summary>A <see cref="DriveVariant"/> bit: concrete slabs with joints, not gravel or asphalt.</summary>
    public const int DriveSlabs = 1 << 27;

    /// <summary>The turns off straight out an estate's path tries from its landing's end, degrees, the least first.</summary>
    private static readonly float[] EstateTurns = [15f, -15f, 30f, -30f, 45f, -45f, 60f, -60f, 75f, -75f, 90f, -90f];

    /// <summary>The covers one walks on as paving, once a village's town paving is yards and banks (<see cref="VillageGround"/>).</summary>
    public static bool IsPaved(CoverClass c) => CoverFormat.IsParking(c) || c is CoverClass.ParkingPaved or CoverClass.PavedArea
        or CoverClass.TownPaving or CoverClass.Gravel or CoverClass.Platform;

    /// <summary>Whether a tile has an estate's block, whose doors ask for the ground's cover (<see cref="VillageInput.Paved"/>).</summary>
    public static bool HasEstate(BuildingTile? tile) => tile != null && tile.Buildings.Any(b => b.Estate != EstateRule.Form.None);

    private sealed partial class Ctx
    {
        private bool _estatesDone;

        /// <summary>The paths of the estates' doors, once a plan: before the plot edges where there are any, which then leave them a gap.</summary>
        public void EstateWays(List<(Vector2 At, float Half, EdgeDoor Door, bool Taken)>? gaps = null, RoadReach? ways = null)
        {
            if (_estatesDone) return;
            _estatesDone = true;
            if (!input.DoorWays || !HasEstate(input.Tile)) return;
            gaps ??= [];
            ways ??= new RoadReach(input.Roads, paths: true);
            _cover ??= new Dictionary<long, List<Vector2>>();
            for (int di = 0; di < input.Doors.Count; di++)
            {
                var d = input.Doors[di];
                if (_served.Contains(di) || d.Vehicle || d.Width <= 0 || d.Out.LengthSquared() < 1e-4f) continue;
                if (d.Building < 0 || d.Building >= input.Tile.Buildings.Count || input.Tile.Buildings[d.Building].Estate == EstateRule.Form.None) continue;
                var o = d.Out.Normalized();
                var from = d.At + o * WayStart;
                if (PavedReach(from, o, 0.3f, ways) != null) { _served.Add(di); continue; }   // on paving already
                float? straight = PavedReach(from, o, EstatePathMax - WayStart, ways);
                // the shortest clear way: straight out, else square off the door and then to one side
                (Vector2 Dir, float Len)? best = straight is { } s && EstateClear(from, o, s, WayStart, gaps) ? (o, s) : null;
                var land = from + o * Landing;
                float most = best is { } b ? b.Len - Landing : EstatePathMax - WayStart - Landing;
                if (best is not { Len: <= 5f } && EstateClear(from, o, Landing, WayStart, gaps))
                    foreach (float turn in EstateTurns)
                    {
                        float a = Mathf.DegToRad(turn);
                        var dir = o.Rotated(a);
                        // a turn has to save something over going straight on
                        if (PavedReach(land, dir, most, ways) is not { } len || best != null && len > most * 0.6f) continue;
                        if (!EstateClear(land, dir, len, WayStart + Landing, gaps)) continue;
                        (best, most) = ((dir, len), len);
                    }
                if (best is not { } way) continue;
                float under = WayStart - EstatePathFrom;
                var wall = from - o * under;
                if (way.Dir == o && way.Len == straight)
                    Leg(d, wall, o, way.Len + under, false, 0, gaps, EstatePathWidth, DriveSlabs);
                else
                {
                    Leg(d, wall, o, Landing + EstatePathWidth * 0.5f + under, false, DriveMid, gaps, EstatePathWidth, DriveSlabs);
                    Leg(d, land, way.Dir, way.Len, false, 0, gaps, EstatePathWidth, DriveSlabs);
                }
                _served.Add(di);
            }
        }

        /// <summary>How far along <paramref name="dir"/> the first paving, street or footpath is, within <paramref name="most"/>, or null;
        /// a speck of paving is none, nor the frayed edge of a patch beside the way: it is paved over the path's width.</summary>
        private float? PavedReach(Vector2 from, Vector2 dir, float most, RoadReach ways)
        {
            var side = new Vector2(-dir.Y, dir.X) * (EstatePathWidth * 0.5f);
            for (float t = 0; t <= most; t += 0.25f)
            {
                var p = from + dir * t;
                if (!input.Area.Contains(p, 0.5f)) return null;
                if (ways.Edge(p) <= 0f) return t;
                if (input.Paved is { } paved && paved(p) && paved(p + dir * 1.5f) && paved(p + dir * 0.75f + side) && paved(p + dir * 0.75f - side))
                {
                    for (float on = t; on <= Math.Min(most, t + EstatePathOn); on += 0.25f)
                        if (ways.Edge(from + dir * on) <= 0f) return on;
                    return t + EstatePathOnto;
                }
            }
            return null;
        }

        /// <summary>Whether a leg keeps off every building by its half width (less on its first metres, past its own wall), and off
        /// frontage outside a gap. <paramref name="off"/>: how far from the door it starts.</summary>
        private bool EstateClear(Vector2 from, Vector2 dir, float len, float off, List<(Vector2 At, float Half, EdgeDoor Door, bool Taken)> gaps)
        {
            if (!WayClear_(from, dir, len, gaps)) return false;
            for (float t = 0; t <= len; t += 0.5f)
                if (Near(from + dir * t, Math.Min(EstatePathWidth * 0.5f + 0.1f, MathF.Max(WayClear, off - 0.3f)))) return false;
            return true;
        }
    }
}

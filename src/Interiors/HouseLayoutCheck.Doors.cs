using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Interiors;

/// <summary>
/// An approved drawing whose house's main door moved to its register entrance (#3267). The website drew it round the door of its
/// day and only the server knows the drawing, so the door may come to stand on any wall. The register's point is walked once round
/// a drawn house on a leaf, a metre at a time: at every place the drawing stays, and a doorway stands behind the door.
/// </summary>
public partial class HouseLayoutCheck
{
    /// <summary>How far the doorway inside may stand from the door outside, m: the limit past which a street door reads as locked.</summary>
    private const float SameDoor = 3f;

    private void MovedDoor()
    {
        foreach (bool cornered in new[] { false, true })
            foreach (float turn in new[] { 0f, 30f })
            {
                var flatId = TileId.FromLv95(2499500, 1118500);
                var b = cornered ? LShape(500, 500, turn, 4.5f) : Box(500, 500, 12, 8, 6, turn);
                var o = BuildingOutline.Compute(b, flatId);
                if ((cornered ? Draw(o, b.Egid) : Layout(o)) is not { } h) { Check(false, "moved door: no drawing"); continue; }
                var leafId = LeafStandIn.Id(CubeKey.FromEcef(SwissGeodesy.ToEcef(2499500, 1118500, 0), LeafFrames.LeafLevel));
                (float X, float Z) OnLeaf(float x, float z)
                {
                    var (e, n) = flatId.Global(x, z);
                    var (lx, lz) = GlobalPos.Lv95In(leafId, e, n);
                    return ((float)lx, (float)lz);
                }
                var there = (float[])b.Triangles.Clone();
                for (int k = 0; k + 2 < there.Length; k += 3) (there[k], there[k + 2]) = OnLeaf(there[k], there[k + 2]);
                (float U, float V)[] ring = cornered ? [(-6, -4), (6, -4), (6, 0), (0, 0), (0, 4), (-6, 4)] : [(-6, -4), (6, -4), (6, 4), (-6, 4)];
                float c = MathF.Cos(Mathf.DegToRad(turn)), s = MathF.Sin(Mathf.DegToRad(turn));

                HouseLayouts.Set([h]);
                int places = 0, dropped = 0, noDoorway = 0, invalid = 0, elsewhere = 0;
                float worst = 0;
                var said = new List<string>();
                for (int side = 0; side < ring.Length; side++)
                {
                    var (p, q) = (ring[side], ring[(side + 1) % ring.Length]);
                    float len = MathF.Abs(q.U - p.U) + MathF.Abs(q.V - p.V);
                    for (float d = 1; d < len; d++)
                    {
                        float u = p.U + (q.U - p.U) * d / len, v = p.V + (q.V - p.V) * d / len;
                        var (px, pz) = OnLeaf(500 + u * c - v * s, 500 + u * s + v * c);
                        var tile = new BuildingTile
                        {
                            Id = leafId, Profile = RulesProfileId.Switzerland,
                            Buildings = [new Building { Kind = b.Kind, Egid = b.Egid, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = there, EntrancePoints = [px, pz] }],
                        };
                        places++;
                        _warned.Clear();
                        string at = string.Create(CultureInfo.InvariantCulture, $"wall {side} at {d:F0} of {len:F0} m");
                        var fp = BuildingFootprint.Compute(tile, 0, null, null);
                        var l = InteriorGenerator.Generate(tile, 0, null, null);
                        if (fp == null || l == null) { Check(false, $"moved door, {at}: no plan"); continue; }
                        if (new Vector2(fp.Door.Position.X, fp.Door.Position.Z).DistanceTo(new Vector2(px, pz)) > 2.5f)   // half a window column, at most { elsewhere++; said.Add($"{at}: the door stands elsewhere"); }
                        if (l.House == null) { dropped++; said.Add($"{at}: the drawing is dropped: {string.Join("; ", _warned)}"); continue; }
                        if (InteriorValidator.Validate(l) is { Count: > 0 } wrong) { invalid++; said.Add($"{at}: {wrong[0]}"); }
                        if (l.EntranceOf(fp.Door.KeyIn(leafId).ToString()) is not { } way || InteriorGenerator.EntryRoom(l.GroundFloor.Rooms, way) is not int) { noDoorway++; said.Add($"{at}: no doorway"); continue; }
                        var (gap, turned) = InteriorGenerator.DoorGap(l, way);
                        worst = Math.Max(worst, gap);
                        if (gap > SameDoor || turned > 45) { noDoorway++; said.Add(string.Create(CultureInfo.InvariantCulture, $"{at}: the doorway is {gap:F1} m from the door, turned {turned:F0}")); }
                    }
                }
                HouseLayouts.Set([]);
                string what = $"{(cornered ? "L" : "box")} turned {turn}";
                GD.Print(string.Create(CultureInfo.InvariantCulture, $"[houselayout] moved door, {what}: {places} places, {dropped} drop the drawing, {noDoorway} without a doorway at the door, {invalid} invalid, {elsewhere} with the door elsewhere, doorway at most {worst:F1} m from the door"));
                foreach (string line in said.Take(30)) GD.Print($"[houselayout]   {line}");
                Check(places > 0 && dropped + noDoorway + invalid == 0, $"moved door, {what}: the drawing or its way in is lost at {dropped + noDoorway + invalid} of {places} places");
            }
    }
}

using System;
using System.Linq;
using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// A housing-estate block's street level (#2675, S39): a concrete canopy over each of its doors, and a plinth along the foot
// of its walls, broken at the doors. Appended to the building's own mesh at High detail (no draw call of its own, no
// material of its own), built once with the tile or leaf, never per frame. Its balcony bands and loggias are a facade dress
// the shader draws (FacadeDress.EstateBand, EstateLoggia: building.gdshaderinc town_dress), no triangle of their own: as
// balcony pieces they cost 29 % more triangles on Onex, Le Lignon, Meyrin and Lausanne's tiles (--balconycheck --estates).
public static partial class BuildingMeshBuilder
{
    /// <summary>A canopy's reach past the door on each side, its depth out of the wall and its slab's thickness, metres.</summary>
    public const float CanopySide = 0.6f, CanopyDepth = 1.3f, CanopyThick = 0.16f;

    /// <summary>How far over the door's head a canopy's underside is, metres.</summary>
    public const float CanopyOverHead = 0.35f;

    /// <summary>A plinth's top over the ground floor, how far it stands out of the wall, and the gap it leaves round a door, metres.</summary>
    public const float PlinthOverFloor = 0.55f, PlinthOut = 0.08f, PlinthDoorGap = 0.2f;

    /// <summary>The plinth's colour: a darker washed concrete than the render above (linear).</summary>
    private static readonly Color PlinthColor = new Color(0.55f, 0.54f, 0.51f).SrgbToLinear();

    /// <summary>The share of estate blocks whose balconies run as continuous bands; the rest are loggias (Onex, Meyrin, Les Avanchets).</summary>
    public const float EstateBandShare = 0.55f;

    /// <summary>
    /// An estate block's dress: bands or loggias, by its register building so that it is the same on every tile, leaf and peer
    /// (without one, its height and outline's size, which no frame changes).
    /// </summary>
    public static FacadeDress EstateDress(Building b)
    {
        uint key = b.Egid != 0 ? b.Egid : (uint)MathF.Round((b.MaxY - b.MinY) * 10f) * 2654435761u ^ (uint)b.TriangleCount * 40503u;
        key ^= key >> 16; key *= 0x7feb352du; key ^= key >> 15; key *= 0x846ca68bu; key ^= key >> 16;
        return (key & 0xffff) / 65536f < EstateBandShare ? FacadeDress.EstateBand : FacadeDress.EstateLoggia;
    }

    /// <summary>The canopies over the doors of building <paramref name="index"/> and the plinth along its walls' foot.</summary>
    private static void AppendEstate(Building b, int index, DoorSpot[]? doors, Color wall, FacadeSink sink)
    {
        var slab = Balconies.Concrete;
        if (doors != null)
            foreach (var d in doors)
            {
                if (d.Index != index) continue;
                var o = new Vector3(d.Outward.X, 0f, d.Outward.Z);
                if (o.LengthSquared() < 1e-6f) continue;
                AppendCanopy(d.Position, o.Normalized(), d.Width, d.Height, slab, sink);
            }
        AppendPlinth(b, index, doors, sink);
    }

    /// <summary>A flat concrete canopy over a door at <paramref name="at"/> (its sill, on the wall) facing <paramref name="out_"/>: 10 triangles.</summary>
    private static void AppendCanopy(Vector3 at, Vector3 out_, float width, float height, Color color, FacadeSink sink)
    {
        color.A = 1f;
        var along = new Vector3(out_.Z, 0f, -out_.X);
        float hw = Mathf.Max(width, 0.9f) / 2f + CanopySide;
        float y0 = at.Y + Mathf.Max(height, 2.0f) + CanopyOverHead, y1 = y0 + CanopyThick;
        // a hair out of the wall, so its back edge never fights the wall's own faces
        var w0 = new Vector3(at.X, 0f, at.Z) + out_ * 0.02f;
        Vector3 P(float a, float o, float y) => w0 + along * a + out_ * o + new Vector3(0f, y, 0f);
        var side = color * 0.88f; side.A = 1f;
        var under = color * 0.72f; under.A = 1f;
        Face(sink, P(-hw, 0f, y1), P(hw, 0f, y1), P(hw, CanopyDepth, y1), P(-hw, CanopyDepth, y1), Vector3.Up, color, Plain);
        Face(sink, P(-hw, CanopyDepth, y0), P(hw, CanopyDepth, y0), P(hw, CanopyDepth, y1), P(-hw, CanopyDepth, y1), out_, side, Plain);
        Face(sink, P(-hw, 0f, y0), P(-hw, CanopyDepth, y0), P(-hw, CanopyDepth, y1), P(-hw, 0f, y1), -along, side, Plain);
        Face(sink, P(hw, 0f, y0), P(hw, CanopyDepth, y0), P(hw, CanopyDepth, y1), P(hw, 0f, y1), along, side, Plain);
        Face(sink, P(-hw, 0f, y0), P(hw, 0f, y0), P(hw, CanopyDepth, y0), P(-hw, CanopyDepth, y0), Vector3.Down, under, Plain);
    }

    /// <summary>
    /// The plinth: along each wall triangle's foot (an edge at the solid's base), from the base to <see cref="PlinthOverFloor"/>
    /// over the ground floor, a little out of the wall, broken round the building's doors. 8 triangles a piece.
    /// </summary>
    private static void AppendPlinth(Building b, int index, DoorSpot[]? doors, FacadeSink sink)
    {
        float baseY = b.MinY, topY = b.FloorY + PlinthOverFloor;
        if (topY <= baseY + 0.2f) return;
        Span<(float A0, float A1)> keep = stackalloc (float, float)[8];
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (p0, p1, p2) = b.Tri(t);
            var n = (p1 - p0).Cross(p2 - p0);
            if (n.LengthSquared() < 1e-8f) continue;
            n = n.Normalized();
            if (MathF.Abs(n.Y) > 0.2f) continue;   // a roof or a floor, not a wall
            // the triangle's foot: its edge whose both ends stand at the base
            Vector3 a, c;
            if (Foot(p0, p1)) (a, c) = (p0, p1);
            else if (Foot(p1, p2)) (a, c) = (p1, p2);
            else if (Foot(p2, p0)) (a, c) = (p2, p0);
            else continue;
            var out_ = new Vector3(n.X, 0f, n.Z).Normalized();
            var dir = new Vector3(c.X - a.X, 0f, c.Z - a.Z);
            float len = dir.Length();
            if (len < 0.5f) continue;
            dir /= len;
            // the pieces left between the doors on this wall
            int k = 0;
            keep[k++] = (0f, len);
            if (doors != null)
                foreach (var d in doors)
                {
                    if (d.Index != index || d.Outward.Dot(out_) < 0.8f) continue;
                    var rel = new Vector3(d.Position.X - a.X, 0f, d.Position.Z - a.Z);
                    if (MathF.Abs(rel.Dot(out_)) > 1f) continue;
                    float u = rel.Dot(dir), half = Mathf.Max(d.Width, 0.9f) / 2f + PlinthDoorGap;
                    for (int j = 0; j < k && k < keep.Length; j++)
                    {
                        var (s0, s1) = keep[j];
                        if (u + half <= s0 || u - half >= s1) continue;
                        keep[j] = (s0, Mathf.Max(s0, u - half));
                        keep[k++] = (Mathf.Min(s1, u + half), s1);
                    }
                }
            var w0 = new Vector3(a.X, 0f, a.Z);
            Vector3 P(float s, float o, float y) => w0 + dir * s + out_ * o + new Vector3(0f, y, 0f);
            var side = PlinthColor * 0.88f; side.A = 1f;
            for (int j = 0; j < k; j++)
            {
                var (s0, s1) = keep[j];
                if (s1 - s0 < 0.3f) continue;
                Face(sink, P(s0, PlinthOut, baseY), P(s1, PlinthOut, baseY), P(s1, PlinthOut, topY), P(s0, PlinthOut, topY), out_, PlinthColor, Plain);
                Face(sink, P(s0, 0f, topY), P(s1, 0f, topY), P(s1, PlinthOut, topY), P(s0, PlinthOut, topY), Vector3.Up, side, Plain);
                Face(sink, P(s0, 0f, baseY), P(s0, PlinthOut, baseY), P(s0, PlinthOut, topY), P(s0, 0f, topY), -dir, side, Plain);
                Face(sink, P(s1, 0f, baseY), P(s1, PlinthOut, baseY), P(s1, PlinthOut, topY), P(s1, 0f, topY), dir, side, Plain);
            }
        }

        bool Foot(Vector3 p, Vector3 q) => p.Y <= baseY + 0.3f && q.Y <= baseY + 0.3f;
    }
}

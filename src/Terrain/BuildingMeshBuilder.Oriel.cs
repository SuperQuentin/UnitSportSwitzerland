using System;
using System.Linq;
using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// The Engadin house's oriel (#2544, the Erker of S29 #2533): a small bay on the first floor over the house door, on a
// corbelled base, under its own little sloped roof, with windows on its three faces. Appended to the building's own mesh
// at High detail (no draw call of its own), built once with the tile, never per frame.
public static partial class BuildingMeshBuilder
{
    /// <summary>Builds without the oriels: `--no-oriel` for before/after shots.</summary>
    public static bool OrielOff { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-oriel");

    /// <summary>An oriel's size: its width along the wall, its depth out of it, the corbel's height under it, metres.</summary>
    public const float OrielWidth = 1.9f, OrielDepth = 0.7f, OrielCorbel = 0.6f;

    /// <summary>
    /// Whether an Engadin house has an oriel (<see cref="EngadinHouses.HasOriel"/>), and where: over its main door, the
    /// door's place on the wall and its way out. Null for any other look, a house built since <see cref="EngadinHouses.OldBefore"/>,
    /// a house with no door, or the other half.
    /// </summary>
    public static (Vector3 At, Vector3 Out)? OrielOf(RegionalLook look, int year, int index, uint seed, DoorSpot[]? doors)
    {
        if (OrielOff || doors == null || !EngadinHouses.HasOriel(look, year, seed)) return null;
        foreach (var d in doors)
        {
            if (d.Index != index || d.Slot != 0) continue;
            var o = new Vector3(d.Outward.X, 0f, d.Outward.Z);
            if (o.LengthSquared() < 1e-6f) return null;
            return (d.Position, o.Normalized());
        }
        return null;
    }

    /// <summary>
    /// The oriel over a door at <paramref name="at"/> (its sill, on the wall) facing <paramref name="out_"/>: its floor a
    /// storey up, one storey tall; the corbel slopes from the wall under it; its roof slopes back into the wall. Walls in
    /// the house's render, windows on the front and both sides, the roof in the house's roof colour. 56 triangles.
    /// </summary>
    private static void AppendOriel(Vector3 at, Vector3 out_, float storey, Color wall, Color roof, FacadeSink sink)
    {
        wall.A = 1f;
        roof.A = 1f;
        var along = new Vector3(out_.Z, 0f, -out_.X);
        float h = Mathf.Clamp(storey, 2.4f, 3.4f);
        float y0 = at.Y + h, y1 = y0 + h * 0.92f;
        float hw = OrielWidth / 2f, dp = OrielDepth;
        // a hair out of the wall, so its back edge never fights the wall's own faces
        var w0 = new Vector3(at.X, 0f, at.Z) + out_ * 0.02f;
        Vector3 P(float a, float o, float y) => w0 + along * a + out_ * o + new Vector3(0f, y, 0f);
        var side = wall * 0.9f; side.A = 1f;
        var under = wall * 0.72f; under.A = 1f;

        // the walls: the front and the two sides
        Face(sink, P(-hw, dp, y0), P(hw, dp, y0), P(hw, dp, y1), P(-hw, dp, y1), out_, wall, Plain);
        Face(sink, P(-hw, 0f, y0), P(-hw, dp, y0), P(-hw, dp, y1), P(-hw, 0f, y1), -along, side, Plain);
        Face(sink, P(hw, dp, y0), P(hw, 0f, y0), P(hw, 0f, y1), P(hw, dp, y1), along, side, Plain);
        // the corbel: from the wall below up to the floor's front edge, and its two side triangles
        float yc = y0 - OrielCorbel;
        var slope = (out_ * OrielCorbel - Vector3.Up * dp).Normalized();
        Face(sink, P(-hw, 0f, yc), P(hw, 0f, yc), P(hw, dp, y0), P(-hw, dp, y0), slope, under, Plain);
        Face(sink, P(-hw, 0f, yc), P(-hw, dp, y0), P(-hw, 0f, y0), P(-hw, 0f, y0), -along, side, Plain);
        Face(sink, P(hw, 0f, yc), P(hw, 0f, y0), P(hw, dp, y0), P(hw, dp, y0), along, side, Plain);
        // the roof: from its eave over the front back up into the wall, with a little overhang, and its side triangles
        float rise = dp * 0.6f, eave = 0.12f;
        var up = (out_ * rise + Vector3.Up * (dp + eave)).Normalized();
        Face(sink, P(-hw - eave, dp + eave, y1), P(hw + eave, dp + eave, y1), P(hw + eave, 0f, y1 + rise), P(-hw - eave, 0f, y1 + rise), up, roof, Plain);
        Face(sink, P(-hw - eave, dp + eave, y1), P(-hw - eave, 0f, y1 + rise), P(-hw - eave, 0f, y1), P(-hw - eave, 0f, y1), -along, roof * 0.8f, Plain);
        Face(sink, P(hw + eave, dp + eave, y1), P(hw + eave, 0f, y1), P(hw + eave, 0f, y1 + rise), P(hw + eave, 0f, y1), along, roof * 0.8f, Plain);
        Face(sink, P(-hw - eave, dp + eave, y1), P(hw + eave, dp + eave, y1), P(hw + eave, 0f, y1), P(-hw - eave, 0f, y1), Vector3.Down, under, Plain);

        // the windows: a white frame and the glass a little in front of it, on the front and the sides
        var frame = new Color(0.86f, 0.85f, 0.82f).SrgbToLinear();
        var glass = new Color(0.16f, 0.19f, 0.23f).SrgbToLinear();
        float wy0 = y0 + h * 0.30f, wy1 = y0 + h * 0.72f;
        void Window(Vector3 c, Vector3 n, Vector3 a, float half)
        {
            Face(sink, c - a * (half + 0.07f) + n * 0.01f + Vector3.Up * (wy0 - 0.07f), c + a * (half + 0.07f) + n * 0.01f + Vector3.Up * (wy0 - 0.07f),
                c + a * (half + 0.07f) + n * 0.01f + Vector3.Up * (wy1 + 0.07f), c - a * (half + 0.07f) + n * 0.01f + Vector3.Up * (wy1 + 0.07f), n, frame, Plain);
            Face(sink, c - a * half + n * 0.02f + Vector3.Up * wy0, c + a * half + n * 0.02f + Vector3.Up * wy0,
                c + a * half + n * 0.02f + Vector3.Up * wy1, c - a * half + n * 0.02f + Vector3.Up * wy1, n, glass, Plain);
        }
        Window(P(0f, dp, 0f), out_, along, 0.45f);
        Window(P(-hw, dp * 0.5f, 0f), -along, out_, 0.18f);
        Window(P(hw, dp * 0.5f, 0f), along, out_, 0.18f);
    }
}

using System;
using Godot;

namespace UnitSport.PaintArena;

/// <summary>Whose paint a cell holds. The byte is the atlas value, so it never changes meaning.</summary>
public enum PaintTeam : byte { None = 0, A = 1, B = 2 }

/// <summary>
/// One flat rectangle of an arena that can hold paint, in arena-local metres (docs/notes/combat/paint-arena.md).
/// <c>Origin</c> is a corner, <c>U</c> and <c>V</c> are unit axes, <c>Normal = U x V</c> is the side paint lives on.
/// The panel owns <c>SizeU x SizeV</c> metres of cells of <see cref="PaintGrid.Cell"/>, both multiples of it.
/// <b>A ramp</b> is the one tilted kind: its <c>V</c> is the slope direction, <c>SizeV</c> is the horizontal run (a
/// multiple of the cell, so a cell is 0.25 m along the run and a little longer along the slope) and
/// <c>Rise</c> the height gained over it; flat panels have <c>Rise</c> 0. <c>CellX/CellY</c> are the panel's
/// place in the atlas, filled in by <see cref="PaintGrid"/>.
/// </summary>
public readonly record struct PaintPanel(
    Vector3 Origin, Vector3 U, Vector3 V, float SizeU, float SizeV, bool Paintable, bool Scoring,
    int CellX = 0, int CellY = 0, float Rise = 0f)
{
    public Vector3 Normal => U.Cross(V);
    public int CellsU => (int)MathF.Round(SizeU / PaintGrid.Cell);
    public int CellsV => (int)MathF.Round(SizeV / PaintGrid.Cell);
    public bool IsRamp => Rise != 0f;

    /// <summary>The length of the panel along V: the run, or the slope's length for a ramp.</summary>
    public float LengthV => IsRamp ? MathF.Sqrt(SizeV * SizeV + Rise * Rise) : SizeV;

    /// <summary>The point at <paramref name="u"/> metres along U and <paramref name="v"/> metres of run along V.</summary>
    public Vector3 Point(float u, float v) => Origin + U * u + V * (v / SizeV * LengthV);

    /// <summary>
    /// Where <paramref name="local"/> falls on the panel: <paramref name="u"/> metres along U, <paramref name="v"/> metres of
    /// run along V (inside when both are within the sizes); returns the signed distance from its plane (positive in front).
    /// </summary>
    public float Project(Vector3 local, out float u, out float v)
    {
        var rel = local - Origin;
        u = rel.Dot(U);
        v = rel.Dot(V) * SizeV / LengthV;
        return rel.Dot(Normal.Normalized());
    }

    public PaintPanel Placed(int cellX, int cellY) => this with { CellX = cellX, CellY = cellY };
}

/// <summary>
/// One splash of paint: centre and radius in whole centimetres (arena-local), the team and the seed of its
/// irregular outline. Quantised on purpose: the same splats in the same order give the same cells on every machine.
/// </summary>
public readonly record struct Splat(int X, int Y, int Z, int Radius, PaintTeam Team, ushort Seed)
{
    public static Splat At(Vector3 local, float radius, PaintTeam team, ushort seed) =>
        new(Cm(local.X), Cm(local.Y), Cm(local.Z), Math.Max(1, Cm(radius)), team, seed);

    private static int Cm(float metres) => (int)MathF.Round(metres * 100f);

    public Vector3 Centre => new(X * 0.01f, Y * 0.01f, Z * 0.01f);
    public float RadiusM => Radius * 0.01f;
}

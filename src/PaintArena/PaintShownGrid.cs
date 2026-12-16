using System;
using System.Collections.Generic;

namespace UnitSport.PaintArena;

// Plain C#, no Godot: linked into the unit tests (docs/plans/paint-arena-phase2.md section 4).

/// <summary>
/// What a client draws and reads: the <see cref="Confirmed"/> grid, which only numbered splats from the server change and which is the one
/// that is checksummed, and <see cref="Shown"/>, the same cells plus the shooter's own predicted splats until the server's arrive or they
/// expire. A prediction never touches the confirmed grid, so a checksum compares paint the server has said and nothing else.
/// </summary>
public sealed class PaintShownGrid
{
    private readonly double[] _expires;
    private readonly List<int> _pending = new(256);
    private readonly List<int> _cells = new(256);

    public PaintGrid Confirmed { get; }
    /// <summary>The grid to draw, to dive in and to climb by: its counts are not kept.</summary>
    public PaintGrid Shown { get; }
    public int Pending => _pending.Count;

    public PaintShownGrid(ArenaLayout layout)
    {
        Confirmed = new PaintGrid(layout);
        Shown = new PaintGrid(layout);
        _expires = new double[Confirmed.Cells.Length];
    }

    /// <summary>How long a prediction lives: the round trip twice and a margin, at least 0.6 s.</summary>
    public static double Lifetime(double rtt) => Math.Max(0.6, 2.0 * rtt + 0.3);

    /// <summary>Shows the cells a splat of our own will take, until <paramref name="now"/> + <paramref name="lifetime"/> unless the server's copy arrives.</summary>
    public void Predict(in Splat s, double now, double lifetime)
    {
        _cells.Clear();
        Confirmed.Cover(s, _cells);
        foreach (int idx in _cells)
        {
            if (_expires[idx] == 0) _pending.Add(idx);
            _expires[idx] = now + lifetime;
            Shown.Show(idx, (byte)s.Team);
        }
        if (_cells.Count > 0) Shown.Touch();
    }

    /// <summary>The server's splat, in its order: the confirmed grid takes it, and its cells show the confirmed colour whatever was predicted there.</summary>
    public void Confirm(in Splat s)
    {
        _cells.Clear();
        Confirmed.Apply(s, _cells);
        foreach (int idx in _cells)
        {
            _expires[idx] = 0;
            Shown.Show(idx, Confirmed.Cells[idx]);
        }
        if (_cells.Count > 0) Shown.Touch();
        // a cell the server's splat left alone keeps its prediction until it expires; the swap-remove below drops the confirmed ones
        for (int i = _pending.Count - 1; i >= 0; i--)
            if (_expires[_pending[i]] == 0) { _pending[i] = _pending[^1]; _pending.RemoveAt(_pending.Count - 1); }
    }

    /// <summary>Forgets predictions whose time is up: those cells show the confirmed colour again.</summary>
    public void Expire(double now)
    {
        bool changed = false;
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            int idx = _pending[i];
            if (_expires[idx] > now && _expires[idx] != 0) continue;
            _expires[idx] = 0;
            Shown.Show(idx, Confirmed.Cells[idx]);
            _pending[i] = _pending[^1];
            _pending.RemoveAt(_pending.Count - 1);
            changed = true;
        }
        if (changed) Shown.Touch();
    }

    /// <summary>A snapshot from the server replaces everything, predictions included.</summary>
    public bool Load(ReadOnlySpan<byte> cells)
    {
        if (!Confirmed.Load(cells)) return false;
        Shown.Load(cells);
        foreach (int idx in _pending) _expires[idx] = 0;
        _pending.Clear();
        return true;
    }

    /// <summary>A snapshot (<see cref="PaintWire.PackSnapshot"/>) replaces everything: false, nothing changed, when it is malformed.</summary>
    public bool LoadSnapshot(ReadOnlySpan<byte> data, out uint number)
    {
        number = 0;
        if (!PaintWire.TryLoadSnapshot(Confirmed, data, out number)) return false;
        Shown.Load(Confirmed.Cells);
        foreach (int idx in _pending) _expires[idx] = 0;
        _pending.Clear();
        return true;
    }

    /// <summary>The checksum of the confirmed grid, to compare with the server's.</summary>
    public uint Checksum() => Confirmed.Checksum();
}

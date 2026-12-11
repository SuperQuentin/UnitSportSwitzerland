using Godot;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>
/// <c>--trafficcheck --at E,N --tracks --signals [--trains N] [--seconds N]</c> (#2063 phase 6): the trains obey the signals.
/// <c>--trains N</c> keeps N trains round the point. Five times a second it counts the pairs of trains standing in one block
/// (<see cref="Traffic.TrainsSharingABlock"/>: units on one rail edge with no signal between them); at the end the trains held at
/// red, moved on once clear, signals cleared, run past at danger (a train put on the rail too near a red one), given up and spawns
/// refused. Passes, beside the tracks' own bars, when no two trains stood in one block, some train was held at red and moved on,
/// and signals were cleared.
/// </summary>
public partial class TrafficProbe
{
    private readonly bool _signals = CmdArgs.Has("--signals");
    private int _sharedSamples, _signalSamples, _peakShared;
    private bool _trainsSet;

    private void SignalsSample(bool sample)
    {
        if (!_trainsSet)
        {
            _trainsSet = true;
            if (CmdArgs.Int("--trains") is { } n) _traffic.TrainTarget = n;
        }
        if (!sample) return;
        _signalSamples++;
        int shared = _traffic.TrainsSharingABlock();
        if (shared > 0 && _sharedSamples++ < 6 && Origin is { } o)
        {
            var (e, n) = o.ToLv95(_traffic.SharedAt);
            GD.Print(FormattableString.Invariant($"[trafficcheck] two trains in one block at {e:F0},{n:F0}: {_traffic.SharedWhy}"));
        }
        _peakShared = Math.Max(_peakShared, shared);
    }

    /// <summary>The signals' line and bar.</summary>
    private bool SignalsReport()
    {
        var g = _traffic.Rails;
        int signals = g?.RailSignals.Count ?? 0, placed = g?.RailSignals.Count(s => s.Edge is not null) ?? 0;
        GD.Print(FormattableString.Invariant(
            $"[trafficcheck] signals (#2063 phase 6): {signals} in the rail graph ({placed} on an edge), {g?.RailBlocks.Count ?? 0} blocks; with {_traffic.TrainCount} trains at the end; {_traffic.SignalsCleared} signals cleared, {_traffic.HeldAtRed} times held at red, {_traffic.MovedOn} moved on, {_traffic.PassedAtDanger} past at danger, {_traffic.GaveUp} gave up, {_traffic.SpawnsRefused} spawns refused; two trains in one block in {_sharedSamples} of {_signalSamples} samples (peak {_peakShared} pairs)"));
        return placed > 0 && _sharedSamples == 0 && _traffic.SignalsCleared > 0 && _traffic.HeldAtRed > 0 && _traffic.MovedOn > 0;
    }
}

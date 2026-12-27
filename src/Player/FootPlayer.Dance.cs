using Godot;
using UnitSport.Avatar;

namespace UnitSport.Player;

/// <summary>
/// The dance's pick and tempo (#728, #2501): which move a dancer does in a bar slot, from hashes only (every peer
/// agrees, <see cref="DancePick"/>), and the clock that keeps it inside the tempo it is authored for (<see cref="DanceTempo"/>).
/// </summary>
public partial class FootPlayer
{
    /// <summary>What a pick depended on: the same key, the same move. Two are kept (this slot's, and the one the last move flows out of).</summary>
    private readonly record struct PickKey(int Cd, double Started, int Slot, int Section, float Bpm, bool Crowd, int Style);

    private PickKey _pickKey0, _pickKey1;
    private int _pickMove0 = -1, _pickMove1 = -1;

    /// <summary>The move this dancer does at <paramref name="bar"/> of <paramref name="m"/> (#728, <see cref="DancePick"/>).</summary>
    private int DanceMoveAt(Items.RadioManager.Music m, int bar, Audio.Cd.MusicStyle style)
    {
        const int per = HumanMeshBuilder.BarsPerMove;
        int slot = Mathf.FloorToInt(bar / (float)per);
        var now = m.SectionOfBar(bar, slot * per, out _);
        bool crowd = _danceCrowd >= 2;
        var key = new PickKey(m.CdId, m.StartedAt, slot, now.SectionIndex, now.Bpm, crowd, (int)style);
        if (key == _pickKey0) return _pickMove0;
        if (key == _pickKey1) return _pickMove1;
        // the history behind the pick is walked from the song's start: kept, so a slot costs it once, not every frame
        var (kind, index) = DancePick.Pick(slot, (int)style, DanceSeed(), crowd, now, new Items.RadioBody.Slots(m.CdId),
            HumanMeshBuilder.MoveEnergy(style), HumanMeshBuilder.MoveTempo(style));
        bool rat = style == Audio.Cd.MusicStyle.RatDance;
        int move = kind switch
        {
            // to the chess type beat the crowd's move is the rat's swing, the first of its moves (#370)
            DanceSlotKind.CrowdPogo => rat ? 0 : HumanMeshBuilder.GroupPogo,
            DanceSlotKind.CrowdJump => rat ? 0 : HumanMeshBuilder.GroupJump,
            DanceSlotKind.BreakDown => HumanMeshBuilder.BreakDown,
            DanceSlotKind.BreakWindmill => HumanMeshBuilder.BreakPowerWindmill,
            DanceSlotKind.BreakHeadspin => HumanMeshBuilder.BreakPowerHeadspin,
            _ => index,
        };
        _pickKey1 = _pickKey0; _pickMove1 = _pickMove0;
        _pickKey0 = key; _pickMove0 = move;
        return move;
    }

    /// <summary>
    /// The multiplier of the move's clock (#2501): x0.5, x1 or x2 so the move runs inside its range at the tempo the dancers
    /// move at (<paramref name="danceBpm"/>), times how many grid beats that tempo takes (a hard drop's grid is at half the
    /// real tempo, <paramref name="gridBpm"/>). A break set keeps the grid: its slots are counted on it.
    /// </summary>
    private static float DanceClockScale(Audio.Cd.MusicStyle style, int move, float danceBpm, float gridBpm)
    {
        if (gridBpm <= 0f || move >= HumanMeshBuilder.BreakMoves) return 1f;
        if (danceBpm <= 0f) danceBpm = gridBpm;
        return DanceTempo.Scale(danceBpm, HumanMeshBuilder.TempoOf(style, move)) * (danceBpm / gridBpm);
    }
}

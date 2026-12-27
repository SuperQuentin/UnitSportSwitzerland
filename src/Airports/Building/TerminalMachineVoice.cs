using Godot;
using UnitSport.Audio;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// A lift or a cabin as it is heard (#3007). It is told where the machine is each step, by the clock all share, and plays what
/// begins there; nothing is made or played while nobody is near.
/// </summary>
public partial class TerminalMachineVoice : Node3D
{
    /// <summary>How far it is heard, metres.</summary>
    private const float Far = 28;
    private bool _cabin;
    private AudioStreamPlayer3D? _doors, _bell, _ride;
    private float _open = float.NaN;
    private bool _warned;

    /// <summary>How many sounds began, for the checks.</summary>
    public int Played { get; private set; }

    /// <param name="cabin">A cabin to another building; else a lift.</param>
    public static TerminalMachineVoice Create(bool cabin, Vector3 at) => new() { Name = "Voice", _cabin = cabin, Position = at };

    /// <param name="open">How far the doors are open, 0..1.</param>
    /// <param name="speed">Of its full speed, 0..1.</param>
    /// <param name="leaves">The doors shut in a moment.</param>
    public void Now(float open, float speed, bool leaves)
    {
        float before = _open;
        _open = open;
        if (GetViewport()?.GetCamera3D() is not { } ears || ears.GlobalPosition.DistanceSquaredTo(GlobalPosition) > Far * Far)
        {
            if (_ride is { Playing: true }) _ride.Stop();
            (_open, _warned) = (float.NaN, leaves);
            return;
        }
        // (who comes near while the doors move hears them from the next time on)
        if (before == 0 && open > 0)
        {
            Play(ref _bell, _cabin ? TerminalSounds.CabinArrives : TerminalSounds.LiftBell, -9);
            Play(ref _doors, _cabin ? TerminalSounds.CabinDoors : TerminalSounds.LiftDoors, -8);
        }
        else if (before >= 1 && open < 1) Play(ref _doors, _cabin ? TerminalSounds.CabinDoors : TerminalSounds.LiftDoors, -8);
        if (leaves && !_warned && _cabin) Play(ref _bell, TerminalSounds.CabinLeaves, -12);
        _warned = leaves;

        if (speed <= 0.01f) { if (_ride is { Playing: true }) _ride.Stop(); return; }
        if (_ride is not { Playing: true }) Play(ref _ride, _cabin ? TerminalSounds.CabinRide : TerminalSounds.LiftRide, -40);
        _ride!.VolumeDb = (_cabin ? -8 : -16) + Mathf.LinearToDb(MathF.Max(0.02f, speed));
        _ride.PitchScale = 0.7f + 0.35f * speed;
    }

    private void Play(ref AudioStreamPlayer3D? player, AudioStreamWav sound, float db)
    {
        if (player == null)
        {
            SfxBus.Ensure();
            AddChild(player = new AudioStreamPlayer3D { Bus = SfxBus.Name, UnitSize = 5, MaxDistance = Far });
        }
        player.Stream = sound;
        player.VolumeDb = db;
        player.Play();
        Played++;
    }
}

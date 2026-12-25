using Godot;
using UnitSport.Gpx;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain;

namespace UnitSport.Core.Probes;

/// <summary>
/// What a probe may take from the client world, once its spectator exists: what a game area may (<see cref="ClientContext"/>),
/// and what only a tool that measures or drives the world needs.
/// </summary>
internal sealed class ProbeContext : ClientContext
{
    public required CachingChunkSource Cache { get; init; }
    /// <summary>The tiles as they are streamed, before the cache.</summary>
    public required IChunkSource Streamed { get; init; }
    public required Terrain.Format.TerrainManifest Manifest { get; init; }

    /// <summary>The earth world's globe; null on the flat one.</summary>
    public World.Globe? Globe { get; init; }
    /// <summary>The tiles of the world being played: the leaves' on earth.</summary>
    public required Func<IChunkSource?> WorldSource { get; init; }

    public required Func<GpxSession?> Gpx { get; init; }
    public required Action ToggleMode { get; init; }
    public required Action<GameMode> EnterMode { get; init; }

    // made after the player's probes started: only the world tools read these
    public Loot.Gathering Gathering { get; set; } = null!;
    public Birds.BirdLife Birds { get; set; } = null!;

    /// <summary>For a tool that drives the spectator camera itself: no fly controls, the pointer free.</summary>
    public void FreeSpectator()
    {
        Spectator.SetProcess(false);
        Spectator.SetProcessUnhandledInput(false);
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
    }
}

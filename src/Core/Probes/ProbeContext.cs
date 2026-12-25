using Godot;
using UnitSport.Gpx;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain;

namespace UnitSport.Core.Probes;

/// <summary>
/// What a probe may take from the client world, once its spectator exists: the loaded map, who plays, and the few things
/// a probe does to the world. The values never change afterwards; what is made later or replaced is a function, asked
/// when it is needed.
/// </summary>
internal sealed class ProbeContext
{
    public required ClientWorld World { get; init; }
    public required WorldOrigin Origin { get; init; }
    public required ChunkManager Chunks { get; init; }
    public required CachingChunkSource Cache { get; init; }
    /// <summary>The tiles as they are streamed, before the cache.</summary>
    public required IChunkSource Streamed { get; init; }
    public required Terrain.Format.TerrainManifest Manifest { get; init; }
    public required SpectatorCamera Spectator { get; init; }

    /// <summary>The earth world and its globe; null on the flat one.</summary>
    public Terrain.Earth.EarthWorld? Earth { get; init; }
    public World.Globe? Globe { get; init; }
    /// <summary>The tiles of the world being played: the leaves' on earth.</summary>
    public required Func<IChunkSource?> WorldSource { get; init; }

    /// <summary>The ground of the world being played, earth or flat.</summary>
    public IWorldGround? Ground => Earth?.Ground ?? Chunks.Ground;

    public required Func<FootPlayer?> Player { get; init; }
    public required Func<bool> OnFoot { get; init; }
    public required Func<Node3D?> Players { get; init; }
    public required Func<GpxSession?> Gpx { get; init; }
    public required Func<ChatManager?> Chat { get; init; }
    public required Func<bool> EarthIdle { get; init; }
    public required Func<string?> EarthStatus { get; init; }
    public required Action ToggleMode { get; init; }
    public required Action<GameMode> EnterMode { get; init; }

    // made after the player's probes started: only the probes that use the items, and the world tools, read these
    public Items.ItemController Items { get; set; } = null!;
    public Loot.Gathering Gathering { get; set; } = null!;
    public Birds.BirdLife Birds { get; set; } = null!;

    public void Add(Node probe) => World.AddChild(probe);

    /// <summary>For a tool that drives the spectator camera itself: no fly controls, the pointer free.</summary>
    public void FreeSpectator()
    {
        Spectator.SetProcess(false);
        Spectator.SetProcessUnhandledInput(false);
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
    }
}

using Godot;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain;

namespace UnitSport.Core;

/// <summary>
/// What a game area may take from the client world when it starts itself (<c>AdventureClient</c>, <c>FestivalsClient</c>...,
/// #2812): the loaded map, who plays, and the few things an area does to the world. The values never change afterwards;
/// what is made later or replaced is a function, asked when it is needed.
/// </summary>
internal class ClientContext
{
    /// <summary>The parent of every node an area makes: RPCs route by path, so a node's name and place here are the server's.</summary>
    public required ClientWorld World { get; init; }
    public required WorldOrigin Origin { get; init; }
    public required ChunkManager Chunks { get; init; }
    public required SpectatorCamera Spectator { get; init; }

    /// <summary>The earth world; null on the flat one.</summary>
    public Terrain.Earth.EarthWorld? Earth { get; init; }
    public required Func<bool> EarthIdle { get; init; }
    public required Func<string?> EarthStatus { get; init; }

    /// <summary>The world is a server's: this client plays, it does not decide. False offline, where it plays the server's part too.</summary>
    public required bool Networked { get; init; }
    /// <summary>Where the world starts, LV95: the fixture course's start on one, else the usual one.</summary>
    public required (double E, double N) Start { get; init; }
    /// <summary>Whether a place (LV95) stands on the region's own data.</summary>
    public required Func<double, double, bool> InRegion { get; init; }

    /// <summary>The ground of the world being played, earth or flat.</summary>
    public IWorldGround? Ground => Earth?.Ground ?? Chunks.Ground;
    /// <summary>What the world's tiles hold, loaded by the ground's names (#1684): the leaves' stand-ins on earth.</summary>
    public IChunkSource? TileFiles => Ground?.Content ?? Chunks.Source;

    /// <summary>The ground's height in the world's frame at a place in it, or null where there is none yet.</summary>
    public float? GroundAt(Vector3 at) => Ground is { } ground && ground.TryGetHeight(at, out float h) ? h : null;
    /// <summary>The same at an LV95 place.</summary>
    public float? GroundAt(double e, double n) => GroundAt(Origin.ToWorld(e, n, 0));

    /// <summary>This machine's own player, whatever it rides.</summary>
    public required Func<FootPlayer?> Player { get; init; }
    public required Func<bool> OnFoot { get; init; }
    /// <summary>This machine's own player while it is the one being played: null on the fly camera, in a replay.</summary>
    public FootPlayer? ActivePlayer() => OnFoot() ? Player() : null;
    /// <summary>The players' node, null offline.</summary>
    public required Func<Node3D?> Players { get; init; }
    /// <summary>A peer's body here, or null.</summary>
    public FootPlayer? BodyOf(long peer) => Players()?.GetNodeOrNull<FootPlayer>(peer.ToString(System.Globalization.CultureInfo.InvariantCulture));
    public required Func<ChatManager?> Chat { get; init; }

    /// <summary>A line on the screen for a moment.</summary>
    public required Action<string> Toast { get; init; }

    /// <summary>Puts the player (or the fly camera) at an LV95 place, told by its name; false when it may not go.</summary>
    public required Func<double, double, string?, bool> Teleport { get; init; }
    /// <summary>The place search, opened.</summary>
    public required Action OpenPlaceSearch { get; init; }

    /// <summary>The items in this machine's hands. Made after the context: everything that starts before them must not read it.</summary>
    public Items.ItemController Items { get; set; } = null!;

    public void Add(Node node) => World.AddChild(node);

    /// <summary>A check or a probe, made only when it was asked for on the command line.</summary>
    public void Add(bool requested, Func<Node> probe)
    {
        if (requested) World.AddChild(probe());
    }
}

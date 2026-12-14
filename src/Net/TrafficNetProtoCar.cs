using Godot;

namespace UnitSport.Net;

/// <summary>
/// One vehicle of <see cref="TrafficNetProto"/>'s "sync" mode (#2062 phase 1, a measurement prototype): a node with its own
/// <see cref="MultiplayerSynchronizer"/>, as a replicated body is today (an ECEF position in three doubles, its ENU
/// velocity, its true heading and the server time of the state). Nothing is drawn.
/// </summary>
public partial class TrafficNetProtoCar : Node
{
    [Export] public double NetX { get; set; }
    [Export] public double NetY { get; set; }
    [Export] public double NetZ { get; set; }
    [Export] public Vector3 NetVel { get; set; }
    [Export] public float NetYaw { get; set; }
    [Export] public double NetTime { get; set; }

    public int Index;

    private static readonly string[] Props = { ".:NetX", ".:NetY", ".:NetZ", ".:NetVel", ".:NetYaw", ".:NetTime" };

    public static TrafficNetProtoCar Create(int index, float hz)
    {
        var car = new TrafficNetProtoCar { Name = $"tp_{index}", Index = index };
        var config = new SceneReplicationConfig();
        foreach (string p in Props)
        {
            var path = new NodePath(p);
            config.AddProperty(path);
            config.PropertySetSpawn(path, true);
            config.PropertySetReplicationMode(path, SceneReplicationConfig.ReplicationMode.Always);
        }
        car.AddChild(new MultiplayerSynchronizer
        {
            Name = "Sync", RootPath = new NodePath(".."), ReplicationConfig = config,
            ReplicationInterval = 1f / hz, DeltaInterval = 1f / hz,
        });
        return car;
    }
}

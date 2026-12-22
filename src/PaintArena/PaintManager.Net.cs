using Godot;
using UnitSport.Core;
using UnitSport.Net;

namespace UnitSport.PaintArena;

/// <summary>
/// The paint arena's own traffic (#2408 phase 2, steps 11 and 12): the RPCs of channel 7 and the debug lag. A client says <c>PaintFire</c>, <c>PaintClaim</c> and
/// <c>PaintResync</c> (every byte of them is judged by <c>PaintManager.Judge.cs</c>: nothing a client sends is trusted); the server says <c>Splats</c> (the numbered paint),
/// <c>Snapshot</c>, <c>Check</c> (a checksum at a splat number), <c>Shots</c> (other players' arcs, to draw), <c>VitalsTold</c> (the player's own health and tank) and
/// <c>EventsTold</c> (hits, downs and ups). One channel keeps the paint, its checksum and its repair in order; the lobby and the arena's doors stay on channel 0.
/// <para>
/// <c>--paintlag ms[,jitter]</c> holds everything this process sends and receives on channel 7 for that many milliseconds (jitter either way), in order: a client
/// with 40,15 has about 80 ms more of round trip. It delays no body state and no channel 0 message, so a real network is still a manual test.
/// </para>
/// </summary>
public partial class PaintManager
{
    public const int Channel = 7;

    private static readonly PaintLag? LagSetting = PaintLag.Parse(CmdArgs.Value("--paintlag"));
    private readonly PaintLag _lag = new() { Delay = LagSetting?.Delay ?? 0, Jitter = LagSetting?.Jitter ?? 0 };
    /// <summary>The debug lag is on in this process.</summary>
    public bool Lagged => _lag.On;

    /// <summary>Bytes of channel 7 payload received (a client) or sent (the server), headers of the transport not counted: the cost the checks report.</summary>
    public long PaintBytes { get; private set; }

    // ==== client to server =========================================================================================

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = Channel)]
    private void PaintFire(byte[] data)
    {
        if (!_server) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (_lag.On) HoldFire(peer, data); else JudgeFire(peer, data);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = Channel)]
    private void PaintClaim(byte[] data)
    {
        if (!_server) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (_lag.On) HoldClaim(peer, data); else JudgeClaim(peer, data);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = Channel)]
    private void PaintResync(byte[] data)
    {
        if (!_server) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (_lag.On) HoldResync(peer, data); else JudgeResync(peer, data);
    }

    private void HoldFire(long peer, byte[] data) => _lag.Post(Now, () => JudgeFire(peer, data));
    private void HoldClaim(long peer, byte[] data) => _lag.Post(Now, () => JudgeClaim(peer, data));
    private void HoldResync(long peer, byte[] data) => _lag.Post(Now, () => JudgeResync(peer, data));

    // ==== server to client =========================================================================================

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = Channel)]
    private void Splats(byte[] data)
    {
        if (_server) return;
        if (_lag.On) HoldSplats(data); else TookSplats(data);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = Channel)]
    private void Snapshot(byte[] data)
    {
        if (_server) return;
        if (_lag.On) HoldSnapshot(data); else TookSnapshot(data);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = Channel)]
    private void Check(byte[] data)
    {
        if (_server) return;
        if (_lag.On) HoldCheck(data); else TookCheck(data);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = Channel)]
    private void EventsTold(byte[] data)
    {
        if (_server) return;
        if (_lag.On) HoldEvents(data); else TookEvents(data);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable, TransferChannel = Channel)]
    private void ShotsTold(byte[] data)
    {
        if (_server) return;
        if (_lag.On) HoldShots(data); else TookShots(data);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = Channel)]
    private void VitalsTold(byte[] data)
    {
        if (_server) return;
        if (_lag.On) HoldVitals(data); else TookVitals(data);
    }

    private void HoldSplats(byte[] data) => _lag.Post(Now, () => TookSplats(data));
    private void HoldSnapshot(byte[] data) => _lag.Post(Now, () => TookSnapshot(data));
    private void HoldCheck(byte[] data) => _lag.Post(Now, () => TookCheck(data));
    private void HoldEvents(byte[] data) => _lag.Post(Now, () => TookEvents(data));
    private void HoldShots(byte[] data) => _lag.Post(Now, () => TookShots(data));
    private void HoldVitals(byte[] data) => _lag.Post(Now, () => TookVitals(data));

    // ==== sending (the lag holds a client's too) ====================================================================

    private void ToServer(StringName method, byte[] data)
    {
        if (_lag.On) HoldSend(method, data); else RpcId(1, method, data);
    }

    private void HoldSend(StringName method, byte[] data) => _lag.Post(Now, () => { if (IsInsideTree() && Multiplayer.MultiplayerPeer != null) RpcId(1, method, data); });

    private void ToPeer(long peer, StringName method, byte[] data)
    {
        if (!Connected(peer)) return;
        PaintBytes += data.Length;
        if (_lag.On) HoldSendTo(peer, method, data); else RpcId(peer, method, data);
    }

    private void HoldSendTo(long peer, StringName method, byte[] data) => _lag.Post(Now, () => { if (IsInsideTree() && Connected(peer)) RpcId(peer, method, data); });

    private static readonly StringName MPaintFire = MethodName.PaintFire, MPaintClaim = MethodName.PaintClaim, MPaintResync = MethodName.PaintResync;
    private static readonly StringName MSplats = MethodName.Splats, MSnapshot = MethodName.Snapshot, MCheck = MethodName.Check, MEvents = MethodName.EventsTold,
        MShots = MethodName.ShotsTold, MVitals = MethodName.VitalsTold;
}

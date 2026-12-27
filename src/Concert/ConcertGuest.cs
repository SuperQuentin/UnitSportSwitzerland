using Godot;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// The guest on a concert's stage (#2501): reads the players from the state every peer already has (their positions, and whether they
/// sing along: <see cref="Singing"/>), runs <see cref="StageGuest"/> on them and keeps where the guest stands and how much the show has
/// picked them out, for the follow spot (<see cref="LightDesk"/>), the cameras (<see cref="ConcertCameras"/>) and the lead's turn
/// (<see cref="ConcertPerformers"/>). Nothing is sent: every peer sees the same players in the same places, so every peer finds the same
/// guest. Client side only (the dedicated server draws nothing); allocates nothing per frame.
/// </summary>
public sealed class ConcertGuest
{
    private readonly StageGuest _guest = new();
    private readonly GuestCandidate[] _scratch = new GuestCandidate[StageGuest.Capacity];
    private readonly StagePlan _plan;
    private Vector3 _at;
    private bool _placed;

    /// <summary>A check's players, in the stage's frame, in place of the ones in the tree (<c>--concertstagecheck</c>); null: the real ones.</summary>
    internal GuestCandidate[]? Script { get; set; }
    /// <summary>A check holds the attention where it is for a picture (the guest and the lead go on being drawn).</summary>
    internal bool Freeze { get; set; }

    public ConcertGuest(StagePlan plan) => _plan = plan;

    /// <summary>The attention, 0..1 (<see cref="StageGuest.Attention"/>).</summary>
    public float Attention => _guest.Attention;
    /// <summary>Someone is picked out: the stage is following them.</summary>
    public bool Active => _guest.Id != 0 && _guest.Raw > 0f;
    public long Id => _guest.Id;
    /// <summary>The peer whose own body the guest is; 0 nobody, or a scripted or a server-run one.</summary>
    public long Peer => Active && GodotObject.InstanceFromId((ulong)_guest.Id) is FootPlayer { Npc: false } p ? p.GetMultiplayerAuthority() : 0;
    /// <summary>Where they stand, in the rig's frame, their feet, eased; null when nobody is picked out.</summary>
    public Vector3? At => Active ? _at : null;

    private readonly Dictionary<ulong, double> _sangAt = new();
    private readonly List<ulong> _stale = new();
    /// <summary>How long after singing a player doing another emote (a special move, a few bars) still counts as singing along, s.</summary>
    private const double MoveBridge = 10.0;

    /// <summary>
    /// THE seam with the Sing emote (part B of #2501): whether this player is singing along, from <see cref="FootPlayer.SingingAlong"/> (the
    /// Sing emote, replicated through <c>DanceId</c>, the same on every peer). A special move after a new best swaps <c>DanceId</c> for a
    /// few bars: another emote within <see cref="MoveBridge"/> seconds of singing is still singing along, so the spotlight keeps its guest.
    /// </summary>
    private bool Singing(FootPlayer p)
    {
        ulong id = p.GetInstanceId();
        double now = Core.GameClock.Now;
        if (p.SingingAlong || p.DancingDuet)
        {
            _sangAt[id] = now;
            return true;
        }
        return p.HandsOnShow && _sangAt.TryGetValue(id, out double was) && now - was < MoveBridge;
    }

    /// <summary>The deck, in the stage's frame (a round stage's is square about its centre).</summary>
    public DeckArea Deck
    {
        get
        {
            var e = _plan.Event;
            float hw = e.Width / 2f;
            return _plan.Round ? new DeckArea(-hw, hw, -hw, hw, 2.5f) : new DeckArea(-hw, hw, -e.Depth, 0f, 2.5f);
        }
    }

    /// <summary>One frame. <paramref name="rig"/> the node the stage hangs on, <paramref name="leadSings"/> whether the lead's part is sung now.</summary>
    public void Step(Node3D rig, bool leadSings, float dt)
    {
        var e = _plan.Event;
        float leadX = 0f, leadZ = _plan.Round ? 0f : -e.Depth * 0.35f;
        int n = 0;
        if (Script is { } scripted)
        {
            for (; n < scripted.Length && n < _scratch.Length; n++) _scratch[n] = scripted[n];
        }
        else
        {
            var origin = _plan.Origin;
            var fwd = _plan.Forward;
            var right = new Vector2(-fwd.Y, fwd.X);
            bool duet = false;
            foreach (var p in FootPlayer.InTree)
            {
                if (n >= _scratch.Length) break;
                if (!GodotObject.IsInstanceValid(p) || !p.IsInsideTree()) continue;
                var local = rig.ToLocal(p.GlobalPosition);
                var d = new Vector2(local.X, local.Z) - origin;
                // a long way from the stage: not a guest, and no need to test it
                if (d.LengthSquared() > 60f * 60f) continue;
                duet |= p.DancingDuet;
                _scratch[n++] = new GuestCandidate((long)p.GetInstanceId(), d.Dot(right), d.Dot(fwd), local.Y - e.DeckHeight, Singing(p));
            }
            // a dancer is picked out whether or not the lead's part is sung (#2888): a duet goes on through the breaks
            leadSings |= duet;
        }
        if (_sangAt.Count > 32)
        {
            _stale.Clear();
            double now = Core.GameClock.Now;
            foreach (var kv in _sangAt) if (now - kv.Value > MoveBridge) _stale.Add(kv.Key);
            foreach (var k in _stale) _sangAt.Remove(k);
        }
        _guest.Step(_scratch.AsSpan(0, n), Deck, leadX, leadZ, leadSings, Freeze ? 0f : dt);
        if (!Active) { _placed = false; return; }
        var feet = _plan.StagePoint(_guest.X, e.DeckHeight + _guest.Up, _guest.Z);
        _at = !_placed ? feet : _at.Lerp(feet, 1f - MathF.Exp(-dt * 4f));
        _placed = true;
    }

    /// <summary>Back to nobody (a rebuilt rig, out of range).</summary>
    public void Reset()
    {
        _guest.Reset();
        _placed = false;
    }
}

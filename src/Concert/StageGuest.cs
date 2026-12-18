// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, SingAlongTests).

using System;

namespace UnitSport.Concert;

/// <summary>A player who might be picked out: where they stand in the stage's frame and whether they are singing along.</summary>
/// <param name="Id">Whoever the caller says they are, stable while they are there; 0 is nobody.</param>
/// <param name="X">Across the deck, m (the stage's frame: x across, z towards the audience).</param>
/// <param name="Z">Along the deck, m, 0 at its front edge.</param>
/// <param name="Up">Height over the deck's top, m.</param>
public readonly record struct GuestCandidate(long Id, float X, float Z, float Up, bool Singing);

/// <summary>The deck, as a box of the stage's frame; <see cref="MaxUp"/> how far over it a body may be (a jump) and still be on it.</summary>
public readonly record struct DeckArea(float MinX, float MaxX, float MinZ, float MaxZ, float MaxUp)
{
    /// <summary>Whether (<paramref name="x"/>, <paramref name="z"/>, <paramref name="up"/>) is on the deck, the box grown by <paramref name="margin"/> (shrunk when negative).</summary>
    public bool Contains(float x, float z, float up, float margin) =>
        x >= MinX - margin && x <= MaxX + margin && z >= MinZ - margin && z <= MaxZ + margin
        && up >= -0.6f - margin && up <= MaxUp + margin;
}

/// <summary>How slowly the stage picks a guest out and lets go (all in seconds, metres).</summary>
public sealed record GuestTuning
{
    /// <summary>Seconds of singing on the deck, in a sung part, for the attention to go from nothing to full.</summary>
    public float RiseSeconds { get; init; } = 4f;
    /// <summary>Seconds for it to go from full to nothing once the guest stops, steps off, or the sung part ends.</summary>
    public float FallSeconds { get; init; } = 6f;
    /// <summary>A player who sang is still singing along this long after, s: the gap between two phrases.</summary>
    public float SingHold { get; init; } = 2.5f;
    /// <summary>The lead's sung part goes on this long after the voice stops, s.</summary>
    public float LeadHold { get; init; } = 2f;
    /// <summary>The deck test needs a body this far inside the deck's edge to let it in, m (the box shrunk)...</summary>
    public float EnterMargin { get; init; } = -0.3f;
    /// <summary>...and this far outside it to put it out (the box grown): a band of a metre, so the edge does not flicker.</summary>
    public float ExitMargin { get; init; } = 0.7f;
    /// <summary>Another singer takes over only when this much nearer the lead, m...</summary>
    public float SwitchGain { get; init; } = 1.5f;
    /// <summary>...and this long, s, after the last switch.</summary>
    public float SwitchDwell { get; init; } = 3f;
}

/// <summary>
/// Who the concert picks out on its stage, and how much (#2501): the player on the deck who sings along while the lead's part is
/// sung. Pure: the caller hands it the candidates (every peer reads them from replicated state, so every peer finds the same
/// guest), the deck, whether the lead sings and the frame's time.
/// <para>
/// <see cref="Attention"/> rises over a few seconds of singing on the deck during a sung part and falls as gradually when the guest
/// stops, steps off, leaves, or the part ends; short silences between phrases are held, the deck's edge has a hysteresis band, and
/// among several singers the nearest the lead keeps it until another is clearly nearer. A guest who leaves or respawns mid-hold
/// fades out where they last stood. Allocates nothing after construction.
/// </para>
/// </summary>
public sealed class StageGuest
{
    /// <summary>Candidates remembered at once; more than this on a deck is not a stage but a crowd.</summary>
    public const int Capacity = 16;

    private struct Track
    {
        public long Id;
        public bool Seen, OnDeck;
        public float SingLeft, X, Z, Up, Dist;
    }

    private readonly Track[] _tracks = new Track[Capacity];
    private int _count;
    private readonly GuestTuning _t;
    private float _leadLeft, _raw, _sinceSwitch = 99f;

    public StageGuest(GuestTuning? tuning = null) => _t = tuning ?? new GuestTuning();

    /// <summary>The picked-out player, 0 when nobody is (it stays while the attention lets go, even when they are gone).</summary>
    public long Id { get; private set; }
    /// <summary>Where they stood last (stage frame), also after they left.</summary>
    public float X { get; private set; }
    public float Z { get; private set; }
    public float Up { get; private set; }
    /// <summary>The attention before its easing, 0..1: linear in time.</summary>
    public float Raw => _raw;
    /// <summary>The attention, 0..1, eased (smoothstep): what the lights, the cameras and the lead's turn follow.</summary>
    public float Attention => _raw * _raw * (3f - 2f * _raw);
    /// <summary>Whether the guest is engaged this frame: on the deck, singing (held), in a sung part.</summary>
    public bool Engaged { get; private set; }

    /// <summary>Forgets everyone (a new show, a rig rebuilt).</summary>
    public void Reset()
    {
        _count = 0; Id = 0; _raw = 0f; _leadLeft = 0f; _sinceSwitch = 99f; Engaged = false;
    }

    /// <summary>
    /// One frame of <paramref name="dt"/> seconds. <paramref name="leadX"/>, <paramref name="leadZ"/> where the lead stands;
    /// <paramref name="leadSings"/> whether their part is sung now.
    /// </summary>
    public void Step(ReadOnlySpan<GuestCandidate> players, in DeckArea deck, float leadX, float leadZ, bool leadSings, float dt)
    {
        dt = float.IsFinite(dt) ? Math.Clamp(dt, 0f, 0.25f) : 0f;
        _leadLeft = leadSings ? _t.LeadHold : Math.Max(0f, _leadLeft - dt);
        bool part = _leadLeft > 0f;
        _sinceSwitch += dt;
        for (int i = 0; i < _count; i++) _tracks[i].Seen = false;
        foreach (var c in players)
        {
            if (c.Id == 0 || !float.IsFinite(c.X) || !float.IsFinite(c.Z) || !float.IsFinite(c.Up)) continue;
            int k = Find(c.Id);
            if (k < 0)
            {
                if (_count >= Capacity) continue;
                k = _count++;
                _tracks[k] = new Track { Id = c.Id };
            }
            ref var t = ref _tracks[k];
            t.Seen = true;
            t.OnDeck = deck.Contains(c.X, c.Z, c.Up, t.OnDeck ? _t.ExitMargin : _t.EnterMargin);
            t.SingLeft = t.OnDeck && c.Singing ? _t.SingHold : Math.Max(0f, t.SingLeft - dt);
            (t.X, t.Z, t.Up) = (c.X, c.Z, c.Up);
            float dx = c.X - leadX, dz = c.Z - leadZ;
            t.Dist = MathF.Sqrt(dx * dx + dz * dz);
        }
        // gone players leave the table (the guest's last place is kept apart)
        for (int i = _count - 1; i >= 0; i--)
            if (!_tracks[i].Seen) _tracks[i] = _tracks[--_count];

        int cur = Id != 0 ? Find(Id) : -1;
        int best = -1;
        for (int i = 0; i < _count; i++)
            if (Engages(_tracks[i], part) && (best < 0 || _tracks[i].Dist < _tracks[best].Dist)) best = i;
        bool curEngaged = cur >= 0 && Engages(_tracks[cur], part);
        if (best >= 0 && !curEngaged)
        {
            if (Id != _tracks[best].Id) _sinceSwitch = 0f;
            Id = _tracks[best].Id;
            cur = best;
            curEngaged = true;
        }
        else if (curEngaged && best >= 0 && best != cur && _sinceSwitch >= _t.SwitchDwell && _tracks[best].Dist < _tracks[cur].Dist - _t.SwitchGain)
        {
            Id = _tracks[best].Id;
            _sinceSwitch = 0f;
            cur = best;
        }
        Engaged = curEngaged;
        if (cur >= 0) (X, Z, Up) = (_tracks[cur].X, _tracks[cur].Z, _tracks[cur].Up);
        _raw = Math.Clamp(_raw + (Engaged ? dt / _t.RiseSeconds : -dt / _t.FallSeconds), 0f, 1f);
        if (_raw <= 0f && !Engaged) Id = 0;
    }

    private static bool Engages(in Track t, bool part) => part && t.OnDeck && t.SingLeft > 0f;

    private int Find(long id)
    {
        for (int i = 0; i < _count; i++) if (_tracks[i].Id == id) return i;
        return -1;
    }
}

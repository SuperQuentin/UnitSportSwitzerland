using System;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Avatar;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// The lead dancing a duet with the guest (#2888): whose dance the duet players copy (<see cref="LeadDanceNow"/>), the partner the
/// lead walks to (<see cref="DuetPlace"/>) and the song's choreography (<see cref="StageDuet"/>). Nothing is sent: the players,
/// their <c>DanceId</c>, the song and the shared clock are the same on every peer.
/// </summary>
public partial class ConcertPerformers
{
    /// <summary>The attention from which the lead joins a picked duet player.</summary>
    private const float JoinAttention = 0.3f;
    /// <summary>The lead is beside their partner from this near, m.</summary>
    private const float Arrived = 2.5f;

    /// <summary>The player the show has picked out (<see cref="ConcertGuest.Id"/>), 0 nobody.</summary>
    internal ulong GuestId { get; set; }
    /// <summary>The lead's dance as drawn this frame, for the duet players to do with them; null while the lead does not dance.</summary>
    internal DanceParams? LeadDanceNow { get; private set; }
    /// <summary>The duet's choreography now (<see cref="StageDuet"/>), the same whether or not the lead has a partner.</summary>
    internal DuetState DuetNow { get; private set; }
    /// <summary>The choreography's beat now: the song's own, or the desk's made-up one's.</summary>
    internal double DuetBeat { get; private set; }
    /// <summary>The duet player the lead dances with, 0 none.</summary>
    internal ulong Partner { get; private set; }
    /// <summary>The plan's own place for the lead now, for the checks: where they go back to.</summary>
    internal StageState? PlanNow => _planNow;

    private StageState? _planNow;
    private StageDuet? _duet;
    private (int Cd, CdAnalysis? Analysis, int Desk) _duetKey = (int.MinValue, null, 0);
    private DuetPlace? _place;
    private double _duetOffset, _partnerAway, _placeTry;
    private float _partnerX, _partnerZ;

    /// <summary>The lead's place beside their partner, dancing the duet's moves.</summary>
    private sealed class DuetPlace : IStageBlocking
    {
        private readonly StageDuet _duet;
        private readonly double _offset, _stepBeats;
        private readonly float _rate, _yaw;

        public float X { get; }
        public float Z { get; }
        public StageSong Song { get; }

        public DuetPlace(StageDuet duet, StageSong song, double offset, float x, float z, bool round)
        {
            _duet = duet;
            Song = song;
            _offset = offset;
            X = x; Z = z;
            _yaw = round ? MathF.Atan2(x, z) : 0f;
            _stepBeats = StageSong.StepBeatsOf(song.Bpm);
            _rate = (float)(song.Bpm / 60.0 / _stepBeats);
        }

        public StageState At(double beat)
        {
            var d = _duet.At(beat - _offset);
            double stride = beat / _stepBeats * 0.5;
            return new StageState(X, Z, 0f, 0f, _yaw, (float)(stride - Math.Floor(stride)), _rate, d.Move, d.MoveBeats, 0f);
        }

        /// <summary>The bounce under the duet's move, m, as the plan's own is (<see cref="ShowBlocking.BounceAt"/>).</summary>
        public float Dip(double beat)
        {
            var d = _duet.At(beat - _offset);
            if (Song.Bars.Length == 0) return 0f;
            var section = Song.Bars[Math.Clamp((int)Math.Floor((beat - _offset) / 4.0), 0, Song.Bars.Length - 1)];
            return StageBounce.Height(Song.FeltBpm) * StageBounce.Push(section, Song.Ballad) * StageBounce.Allows(d.Move)
                * StageBounce.Dip(beat * Song.FeltBpm / Song.Bpm);
        }
    }

    private StageSong? _song;

    /// <summary>The choreography for what plays now and the lead's place in the duet; before the lead is stepped.</summary>
    private void StepDuet(CdInfo? cd, double gridBeats, bool dancing, float dt)
    {
        LeadDanceNow = null;
        var key = cd != null ? (cd.Id, cd.Analysis, 0) : dancing && _desk.Music == null
            ? (0, (CdAnalysis?)null, 1 + (int)Math.Floor(_desk.Beat / (LightDesk.SongBars * 4.0))) : (int.MinValue, null, 0);
        if (key != _duetKey)
        {
            _duetKey = key;
            _song = cd != null ? SongOf(cd) : key.Item3 > 0 ? DeskSong(key.Item3 - 1) : null;
            _duet = _song != null ? new StageDuet(_song) : null;
            _duetOffset = cd != null || key.Item3 == 0 ? 0 : (key.Item3 - 1) * LightDesk.SongBars * 4.0;
            _place = null;
        }
        if (_duet == null) { EndDuet(); return; }
        DuetBeat = (cd != null ? gridBeats : _desk.Beat) - _duetOffset;
        DuetNow = _duet.At(DuetBeat);

        var partner = PartnerNow();
        if (GuestId != 0 && GuestId != Partner && GuestAttention > JoinAttention
            && GodotObject.InstanceFromId(GuestId) is FootPlayer { DancingDuet: true } guest)
        {
            partner = guest;
            Partner = GuestId;
            _place = null;
            _placeTry = 0;
            (_partnerX, _partnerZ) = StageSpot(guest);
        }
        if (partner == null) { Partner = 0; _place = null; return; }
        if (_floor == null) return;   // a DJ keeps to the decks
        var (x, z) = StageSpot(partner);
        // they keep their place until the partner has been well away from it for a second
        _partnerAway = new Vector2(x - _partnerX, z - _partnerZ).Length() > 1.5f ? _partnerAway + dt : 0;
        _placeTry -= dt;
        if (_partnerAway > 1.0) { _place = null; _placeTry = 0; _partnerAway = 0; }
        if (_place != null || _placeTry > 0 || !_placed) return;
        _placeTry = 1.0;
        _partnerX = x; _partnerZ = z;
        if (StageDuet.Place(_floor, _shown.X, _shown.Z, x, z) is { } at)
            _place = new DuetPlace(_duet, _song!, _duetOffset, at.X, at.Z, _floor.Round);
    }

    /// <summary>The choreography of what plays, partner or not (the checks).</summary>
    internal StageDuet? Choreography => _duet;

    /// <summary>The duet as the cameras film it: the choreography, the two places (stage frame) and the partner.</summary>
    internal readonly record struct DuetPairing(StageDuet Duet, double Offset, object Place, float LeadX, float LeadZ, float X, float Z, FootPlayer Partner);

    /// <summary>The duet once the lead has arrived beside their partner; null before, and with none.</summary>
    internal DuetPairing? Pairing => _place != null && ReferenceEquals(Blocking, _place) && PartnerNow() is { } p
        ? new DuetPairing(_duet!, _duetOffset, _place, _place.X, _place.Z, _partnerX, _partnerZ, p) : null;

    /// <summary>Where the lead is going in the duet, the plan a camera looks ahead on; null with no partner.</summary>
    internal IStageBlocking? DuetPlaceNow => _place;

    /// <summary>How far a backing artist is kept to the side of the two, m, past their own roam.</summary>
    private const float OutOfWay = 2.2f;

    /// <summary>
    /// The x a backing artist whose mark is at (<paramref name="x"/>, <paramref name="z"/>) steps aside while the lead dances a duet: those
    /// roaming between the two or behind them (<see cref="InDuetsWay"/>), to the nearer side; 0 for the rest.
    /// </summary>
    private float AsideFor(float x, float z, float roam)
    {
        if (_place == null || !InDuetsWay(x, z, roam, _place.X, _place.Z, _partnerX)) return 0f;
        float left = MathF.Min(_place.X, _partnerX) - OutOfWay - roam, right = MathF.Max(_place.X, _partnerX) + OutOfWay + roam;
        return (x - left < right - x ? left : right) - x;
    }

    /// <summary>Whether someone roaming about (x, z) comes between the two or right behind them as the front sees it.</summary>
    internal static bool InDuetsWay(float x, float z, float roam, float leadX, float leadZ, float partnerX) =>
        x + roam > MathF.Min(leadX, partnerX) - 0.5f && x - roam < MathF.Max(leadX, partnerX) + 0.5f && z - roam * 0.55f < leadZ + 1.5f;

    /// <summary>The partner while they still dance on the deck.</summary>
    private FootPlayer? PartnerNow() =>
        Partner != 0 && GodotObject.InstanceFromId(Partner) is FootPlayer { DancingDuet: true } p && p.IsInsideTree() && OnDeck(p) ? p : null;

    private bool OnDeck(FootPlayer p)
    {
        var (x, z) = StageSpot(p);
        var e = _plan.Event;
        float hw = e.Width / 2f + 0.7f;
        return MathF.Abs(x) <= hw && (_plan.Round ? MathF.Abs(z) <= hw : z >= -e.Depth - 0.7f && z <= 0.7f + (_floor?.Catwalk + _floor?.BStage ?? 0f));
    }

    /// <summary>A player's place in the stage's frame (x across, z towards the audience).</summary>
    private (float X, float Z) StageSpot(Node3D p)
    {
        var local = ToLocal(p.GlobalPosition);
        var d = new Vector2(local.X, local.Z) - _plan.Origin;
        var fwd = _plan.Forward;
        return (d.Dot(new Vector2(-fwd.Y, fwd.X)), d.Dot(fwd));
    }

    /// <summary>No duet: the show is off, out of range, or nothing to dance to.</summary>
    internal void EndDuet()
    {
        LeadDanceNow = null;
        Partner = 0;
        _place = null;
        DuetNow = default;
    }

    /// <summary>Who plays.</summary>
    internal string Artist => _plan.Event.Artist;

    /// <summary>The way the crowd is from a place on the stage, world: the front, or in the round, outwards.</summary>
    internal Vector3 CrowdWay(Node3D at)
    {
        var (x, z) = StageSpot(at);
        float yaw = _plan.Round ? MathF.Atan2(x, z) : 0f;
        return GlobalBasis * (_plan.StagePoint(MathF.Sin(yaw), 0f, MathF.Cos(yaw)) - _plan.StagePoint(0f, 0f, 0f));
    }
}

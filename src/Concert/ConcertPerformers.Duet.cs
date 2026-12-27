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
    private DuetTravel? _travel;
    private (int Cd, CdAnalysis? Analysis, int Desk) _duetKey = (int.MinValue, null, 0);
    /// <summary>The lead's plan in the duet, and the partner's: the pair's way, or by where the partner stands.</summary>
    private DuetPlace? _place, _partnerPlace, _way, _partnerWay;
    private double _duetOffset, _partnerAway, _offWay, _placeTry;
    private float _partnerX, _partnerZ, _gapWas = -1f, _gapClock, _closing;
    /// <summary>The partner is on their spot of the pair's way; the lead has been beside them once.</summary>
    private bool _following, _joined;

    /// <summary>The partner is on the pair's way from this near their spot, m, and off it from this far for this long, s.</summary>
    private const float OnWay = 0.6f, OffWay = 1.2f, OffWayFor = 0.75f;
    /// <summary>The walk a partner is taken over to their spot at, m/s: the lead's own catch-up pace, so the two arrive together.</summary>
    private const float WalkOver = 0.9f;
    /// <summary>The most they step it up to on the way over, m/s.</summary>
    private const float Hurry = 1.6f;
    /// <summary>Walking over beside the lead they have about this much less way to go than the lead: less of a lead on it, and they step up, m.</summary>
    private const float Abreast = 0.2f;
    /// <summary>The lead keeps making for their spot this long after the partner last closed on theirs, s.</summary>
    private const float ClosingHold = 3f;
    private double _setOff, _carriedAt;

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
            _travel = null;
            Unplace();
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
            Unplace();
            (_partnerX, _partnerZ) = StageSpot(guest);
        }
        if (partner == null) { Partner = 0; Unplace(); return; }
        if (_floor == null) return;   // a DJ keeps to the decks
        _travel ??= new DuetTravel(_duet, _song!, _floor);
        var (x, z) = StageSpot(partner);
        double beat = DuetBeat + _duetOffset;

        // on the pair's way, the lead walks it with them (#3058); off it, the lead stays by them
        float off = float.MaxValue;
        if (_travel.Fits)
        {
            var spot = _travel.Spot(DuetBeat, false);
            off = new Vector2(x - spot.X, z - spot.Z).Length();
        }
        _offWay = _following && off > OffWay ? _offWay + dt : 0;
        if (!_following && off < OnWay && _placed) _following = true;
        else if (_offWay > OffWayFor) _following = false;
        // walking to their spot (their replicated speed, and the gap shrinking): the lead makes for theirs at once, and the two walk over
        // held through a short stop (the two seconds before they are walked again), dropped as soon as they walk the other way
        _gapClock += dt;
        if (_gapClock >= 0.25f)
        {
            if (_gapWas >= 0f && partner.Anim.X > 0.3f) _closing = off < _gapWas - 0.06f ? ClosingHold : off > _gapWas + 0.1f ? 0f : _closing;
            (_gapWas, _gapClock) = (off, 0f);
        }
        _closing -= dt;
        if (Pairing != null) _joined = true;
        if (_travel.Fits && _placed && (_following || _closing > 0f))
        {
            _way ??= new DuetPlace(_duet, _travel, _song!, _duetOffset, true, _floor.Round, beat);
            _partnerWay ??= new DuetPlace(_duet, _travel, _song!, _duetOffset, false, _floor.Round, beat);
            (_place, _partnerPlace) = (_way, _partnerWay);
            (_partnerX, _partnerZ) = (x, z);
            return;
        }
        if (_place != null && ReferenceEquals(_place, _way))
        {
            _place = _partnerPlace = null;
            _placeTry = 0;
        }

        // they keep their place until the partner has been well away from it for a second
        _partnerAway = new Vector2(x - _partnerX, z - _partnerZ).Length() > 1.5f ? _partnerAway + dt : 0;
        _placeTry -= dt;
        if (_partnerAway > 1.0) { _place = _partnerPlace = null; _placeTry = 0; _partnerAway = 0; }
        if (_place != null || _placeTry > 0 || !_placed) return;
        _placeTry = 1.0;
        _partnerX = x; _partnerZ = z;
        // beside them on the side the pair's way has the lead, so that walking over they never cross
        float side = _travel.Fits ? _travel.Spot(DuetBeat, true).X - _travel.Spot(DuetBeat, false).X : 0f;
        if (StageDuet.Place(_floor, _shown.X, _shown.Z, x, z, side) is not { } at) return;
        var sides = _travel.Fits ? _travel : null;
        _place = new DuetPlace(_duet, _song!, _floor, _duetOffset, true, at.X, at.Z, x, z, beat, sides);
        _partnerPlace = new DuetPlace(_duet, _song!, _floor, _duetOffset, false, at.X, at.Z, x, z, beat, sides);
    }

    private void Unplace()
    {
        (_place, _partnerPlace, _way, _partnerWay) = (null, null, null, null);
        (_following, _joined, _placeTry, _offWay, _partnerAway, _gapWas, _gapClock, _closing) = (false, false, 0, 0, 0, -1f, 0f, 0f);
    }

    /// <summary>The two walk the pair's way together.</summary>
    internal bool Following => _following;
    /// <summary>The plan of <paramref name="id"/> as the lead's partner; null for anyone else, or with no place yet.</summary>
    internal DuetPlace? PartnerPlan(ulong id) => id == Partner ? _partnerPlace : null;

    /// <summary>
    /// The velocity, world m/s, that keeps <paramref name="me"/> on the pair's way (#3058): their own walk takes them, so it replicates as
    /// any walk. Zero with no lead there yet, no open way, or no move to start (a glance, a drop's sequence).
    /// </summary>
    internal Vector3 CarryWish(FootPlayer me)
    {
        if (_duet == null || _travel is not { Fits: true } travel || _floor == null || me.GetInstanceId() != Partner || !_placed) return Vector3.Zero;
        if (!_joined) return Vector3.Zero;   // the lead comes over first
        var (x, z) = StageSpot(me);
        var to = travel.Spot(DuetBeat, false);
        var next = travel.Spot(DuetBeat + 0.25, false);
        float per = (float)(_song!.Bpm / 60.0 / 0.25);
        var wish = new Vector2(next.X - to.X, next.Z - to.Z) * per;
        var err = new Vector2(to.X - x, to.Z - z);
        // standing within a band mate's room, no straight way is ever open: they walk out of it
        if (err.Length() > OnWay && (_duet.DropOver(DuetBeat, DuetBeat + 1) >= 0 || _floor.Clear(x, z) && !_floor.Open(x, z, to.X, to.Z))) return Vector3.Zero;
        if (err.Length() < 0.05f && wish.Length() < 0.05f) return Vector3.Zero;
        // setting off gently, so the lead (who sets off on seeing them go) is beside them all the way
        double now = Core.GameClock.Now;
        if (now - _carriedAt > 0.3) _setOff = now;
        _carriedAt = now;
        // the lead walks by the song's clock and they by their own steps: further from their spot than the lead from theirs (a hitch), they step it up
        var lead = travel.Spot(DuetBeat, true);
        float behind = err.Length() - new Vector2(lead.X - _shown.X, lead.Z - _shown.Z).Length();
        float over = WalkOver * Mathf.Min(1f, 0.4f + (float)(now - _setOff) / 2.5f) + Mathf.Max(0f, behind + Abreast) * 2f;
        wish = (wish + err * 2f).LimitLength(err.Length() > OnWay ? Mathf.Min(over, Hurry) : DuetTravel.Speed);
        return GlobalBasis * (_plan.StagePoint(wish.X, 0f, wish.Y) - _plan.StagePoint(0f, 0f, 0f));
    }

    /// <summary>Whether <paramref name="at"/> (world) is within <paramref name="near"/> m of the partner's spot on the pair's way.</summary>
    internal bool NearSpot(Node3D at, float near)
    {
        if (_travel is not { Fits: true } travel) return false;
        var (x, z) = StageSpot(at);
        var to = travel.Spot(DuetBeat, false);
        return new Vector2(to.X - x, to.Z - z).Length() < near;
    }

    /// <summary>The partner's spot on the pair's way at the choreography's beat, stage frame; for the checks.</summary>
    internal (float X, float Z) WaySpot(double beat) => _travel?.Spot(beat, false) ?? default;

    /// <summary>How far <paramref name="me"/> and the lead are from their spots of the pair's way, m; for the checks.</summary>
    internal (float Partner, float Lead) WayErrors(Node3D me)
    {
        if (_travel is not { Fits: true } travel) return (float.MaxValue, float.MaxValue);
        var (x, z) = StageSpot(me);
        var (partner, lead) = (travel.Spot(DuetBeat, false), travel.Spot(DuetBeat, true));
        return (new Vector2(partner.X - x, partner.Z - z).Length(), new Vector2(lead.X - _shown.X, lead.Z - _shown.Z).Length());
    }

    /// <summary>
    /// The partner's planted steps on the pair's way (#3058), for their own figure turned <paramref name="turned"/> rad left of the crowd;
    /// null off the way.
    /// </summary>
    internal HumanMeshBuilder.StageStep? PartnerStep(FootPlayer me, float turned)
    {
        if (!_following || PartnerPlan(me.GetInstanceId()) is not { } path) return null;
        double beat = DuetBeat + _duetOffset;
        var state = path.At(beat);
        var (x, z) = StageSpot(me);
        // too far off the plan for its footprints to be under them
        if (new Vector2(x - state.X, z - state.Z).Length() > 0.5f) return null;
        double stepBeats = path.StepBeats;
        var body = state with { X = x, Z = z, Yaw = state.Yaw - turned };
        // their own walk trails the plan a little: the planted steps go on until the body has stopped too (Anim.X, replicated)
        float speed = MathF.Max(me.Anim.X, MathF.Max(state.Speed, MathF.Max(path.At(beat - stepBeats).Speed, path.At(beat + stepBeats).Speed)));
        return HumanMeshBuilder.StageStep.From(StageFeet.At(path, beat, stepBeats), body) with { Moving = Mathf.Clamp(speed / 0.25f, 0f, 1f) };
    }

    /// <summary>
    /// <paramref name="lead"/>, the lead's dance, as partner <paramref name="id"/> does it (#3058): the same move, on their own beat when
    /// either is behind or ahead.
    /// </summary>
    internal DanceParams PartnerDance(ulong id, DanceParams lead)
    {
        if (Pairing == null || PartnerPlan(id) is not { } path) return lead;
        double beat = DuetBeat + _duetOffset;
        if (path.LagAt(beat) == 0f && _place!.LagAt(beat) == 0f) return lead;
        float beats = path.At(beat).MoveBeats;
        int bar = (int)(beats / 4f);
        return lead with { BeatPhase = beats - MathF.Floor(beats), BarPhase = beats / 4f - bar, Bar = bar, Bounce = path.Dip(beat) };
    }

    /// <summary>The choreography of what plays, partner or not (the checks).</summary>
    internal StageDuet? Choreography => _duet;

    /// <summary>The duet as the cameras film it: the choreography, the two dancers' plans (stage frame) and the partner.</summary>
    internal readonly record struct DuetPairing(StageDuet Duet, double Offset, DuetPlace Lead, DuetPlace Other, FootPlayer Partner);

    /// <summary>The duet once the lead has arrived beside their partner; null before, and with none.</summary>
    internal DuetPairing? Pairing => _place != null && ReferenceEquals(Blocking, _place) && PartnerNow() is { } p
        ? new DuetPairing(_duet!, _duetOffset, _place, _partnerPlace!, p) : null;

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
        if (_place == null) return 0f;
        // where the lead is in the duet now: the two walk (#3058)
        var (leadX, leadZ) = _following ? (_shown.X, _shown.Z) : (_place.X, _place.Z);
        if (!InDuetsWay(x, z, roam, leadX, leadZ, _partnerX)) return 0f;
        float left = MathF.Min(leadX, _partnerX) - OutOfWay - roam, right = MathF.Max(leadX, _partnerX) + OutOfWay + roam;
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
        Unplace();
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

using Godot;
using UnitSport.Avatar;
using UnitSport.Concert;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Player;

/// <summary>
/// Dancing with the artist (#2888, docs/notes/concert/stage-duet.md): the "Duet" emote. On a playing concert's deck the figure does
/// the lead's own move on the lead's own beat with both hands free, faces the crowd, and, being the one the show picked out, turns
/// to the lead and meets their eye where <see cref="StageDuet"/> says. Anywhere else it dances to the music, or a step touch.
/// Everything is drawn from the replicated <see cref="FootPlayer.DanceId"/> and this peer's concert rig.
/// </summary>
public partial class FootPlayer
{
    private static int _duetEmote = -1;

    /// <summary>The Duet emote's <see cref="DanceId"/>.</summary>
    public static int DuetDanceId => EmoteDanceBase + (_duetEmote >= 0 ? _duetEmote : _duetEmote = HumanMeshBuilder.EmoteIndex("Duet"));

    /// <summary>The Duet emote is held, on any peer's copy.</summary>
    public bool DancingDuet => DanceId == DuetDanceId;

    /// <summary>How near the lead E offers a duet, m.</summary>
    private const float DuetOffer = 10f;

    /// <summary>The artists this player dances with now, set as the dance is stepped.</summary>
    private ConcertPerformers? _duetWith;
    private readonly LeadGaze _duetGaze = new();
    private float _duetWeight, _duetYaw;

    /// <summary>E on the deck near the lead: "Dance with" them, their figure outlined. The last thing E offers, before the music's own dance.</summary>
    public Interaction? DuetInteraction()
    {
        if (DanceId != 0 || !CanEmote || ConcertRig.DuetAt(GlobalPosition) is not { Lead: { } lead } artists
            || lead.GlobalPosition.DistanceTo(GlobalPosition) > DuetOffer) return null;
        return new($"Dance with {artists.Artist}", Outline.Of(lead), InBar: true);
    }

    private bool TryDuet()
    {
        if (DuetInteraction() == null) return false;
        DanceId = DuetDanceId;
        return true;
    }

    /// <summary>The lead's move of this frame as this dancer draws it, or null when there is no artist to dance with.</summary>
    private DanceParams? StepDuet()
    {
        _duetWith = DancingDuet && Ride == RideKind.OnFoot ? ConcertRig.DuetAt(GlobalPosition) : null;
        return _duetWith?.LeadDanceNow is { } lead
            ? _duetWith.PartnerDance(GetInstanceId(), lead) with { Weight = _danceWeight, Mic = 0f, MicLow = 0f, MicAt = default, TwoHands = true }
            : null;
    }

    /// <summary>The partner's planted steps while the two walk the stage (#3058); null otherwise.</summary>
    private HumanMeshBuilder.StageStep? DuetStep(in Transform3D turn)
    {
        if (_duetWith is not { } artists || !IsInstanceValid(artists) || DrawnDance == null) return null;
        // how the figure is drawn this frame, left of the crowd: the footprints are solved in its frame. A frame late, a turning figure
        // swung its planted feet round with it
        var drawn = -(GlobalBasis * BodyPose.Basis * turn.Basis).Z with { Y = 0f };
        return artists.PartnerStep(this, (artists.CrowdWay(this) with { Y = 0f }).SignedAngleTo(drawn, Vector3.Up));
    }

    /// <summary>The duet may walk this player: false after a wish of their own, until they stand near their spot again.</summary>
    private bool _walkedAlong = true;
    private float _carryIdle;

    /// <summary>
    /// The walk the duet asks of its partner this physics step (#3058), a world wish of length up to 1; zero none. Their own stick, keys or
    /// bot wish (<paramref name="moving"/>) win at once, and they are left alone until they stand back near the spot. Never in VR nor seen
    /// from their own eye: walking a player's view about unasked makes them ill, so there only the lead moves, round them.
    /// </summary>
    internal Vector3 DuetCarry(float dt, bool moving)
    {
        if (!DancingDuet || Ride != RideKind.OnFoot || ConcertRig.DuetAt(GlobalPosition) is not { } artists)
        {
            (_walkedAlong, _carryIdle) = (true, 0f);
            return Vector3.Zero;
        }
        if (moving) { (_walkedAlong, _carryIdle) = (false, 0f); return Vector3.Zero; }
        if (!Npc && (XR.XrSession.Active || BodyFromEye)) return Vector3.Zero;
        _carryIdle += dt;
        if (!_walkedAlong && _carryIdle > 2f && artists.NearSpot(this, 1.5f)) _walkedAlong = true;
        return _walkedAlong ? artists.CarryWish(this) / Mathf.Max(0.1f, WalkSpeed) : Vector3.Zero;
    }

    /// <summary>
    /// The drawn figure's turn (the body, the camera and what is replicated are never turned): round to the crowd, and on to the
    /// lead for the one they dance with. Sets the head's and eyes' gaze. Not for one's own body seen from its eye.
    /// </summary>
    private Transform3D DuetPose(float dt)
    {
        // walking off on their own, the figure faces the way it goes, its legs under it
        bool away = _duetWith is { } a && IsInstanceValid(a) && !a.Following && MathX.FlatLength(Velocity) > 0.4f;
        _duetWeight = Mathf.MoveToward(_duetWeight, _duetWith != null && !away ? 1f : 0f, dt * 3f);
        if (_duetWeight <= 0f || BodyFromEye)
        {
            _duetGaze.Reset();
            _walker!.SetGaze(0f);
            return Transform3D.Identity;
        }
        if (_duetWith is { } artists && IsInstanceValid(artists))
        {
            var crowd = artists.CrowdWay(this) with { Y = 0f };
            var now = -(GlobalBasis * BodyPose.Basis).Z with { Y = 0f };
            _duetYaw = now.SignedAngleTo(crowd, Vector3.Up);
            float face = 0f, look = 0f, bearing = 0f;
            if (artists.Partner == GetInstanceId() && artists.Lead is { } lead)
            {
                bearing = crowd.SignedAngleTo((lead.GlobalPosition - GlobalPosition) with { Y = 0f }, Vector3.Up);
                (face, look) = (artists.DuetNow.Face, artists.DuetNow.Look);
            }
            _duetGaze.Duet(dt, bearing, face, look, _walker.PoseHeadYaw);
        }
        else _duetGaze.Duet(dt, 0f, 0f, 0f);
        _walker!.SetGaze(_duetGaze.Head * _duetWeight);
        return new Transform3D(new Basis(Vector3.Up, (_duetYaw + _duetGaze.Body) * _duetWeight), Vector3.Zero);
    }

    /// <summary>The lead dances with this player, and their head and eyes are on them.</summary>
    private bool DuetMeeting => _duetWeight > 0f && _duetWith is { } artists && IsInstanceValid(artists)
        && artists.Partner == GetInstanceId() && artists.DuetNow.Look > 0.05f;

    /// <summary>The face of a dancer meeting their partner's eye: the eyes on them and a smile.</summary>
    private void DuetFace(ref Avatar.Face.FaceState face)
    {
        var artists = _duetWith!;
        face.GazeX = Mathf.Clamp(_duetGaze.Eyes * _duetWeight, -1f, 1f);
        face.Smile = Mathf.Max(face.Smile, 0.8f * artists.DuetNow.Look);
    }

    /// <summary>The drawn figure's head turn and eyes, for the checks.</summary>
    internal LeadGaze DuetGaze => _duetGaze;
    /// <summary>Whether the duet may walk them, for the checks.</summary>
    internal bool DuetWalksThem => _walkedAlong;
    /// <summary>The drawn figure, for the checks.</summary>
    internal SkinnedFigure? DrawnFigure => _walker;
}

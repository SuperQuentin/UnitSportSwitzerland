using Godot;
using UnitSport.Avatar;
using UnitSport.Concert;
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
            ? lead with { Weight = _danceWeight, Mic = 0f, MicLow = 0f, MicAt = default, TwoHands = true }
            : null;
    }

    /// <summary>
    /// The drawn figure's turn (the body, the camera and what is replicated are never turned): round to the crowd, and on to the
    /// lead for the one they dance with. Sets the head's and eyes' gaze. Not for one's own body seen from its eye.
    /// </summary>
    private Transform3D DuetPose(float dt)
    {
        _duetWeight = Mathf.MoveToward(_duetWeight, _duetWith != null ? 1f : 0f, dt * 3f);
        if (_duetWeight <= 0f || BodyFromEye)
        {
            _duetGaze.Reset();
            _walker!.SetGaze(0f);
            return Transform3D.Identity;
        }
        if (_duetWith is { } artists && IsInstanceValid(artists))
        {
            var crowd = artists.CrowdWay(this) with { Y = 0f };
            var now = -_walker!.GlobalBasis.Z with { Y = 0f };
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
    /// <summary>The drawn figure, for the checks.</summary>
    internal SkinnedFigure? DrawnFigure => _walker;
}

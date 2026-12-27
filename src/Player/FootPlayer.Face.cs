using Godot;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Avatar.Face;

namespace UnitSport.Player;

/// <summary>
/// The walker's face (#657, docs/notes/avatar/procedural-faces.md): an expression from replicated
/// state (being down, the face held off the wheel's Faces pages (#2168), the emote or dance, a blow's
/// flinch), the eyes on a camera close by, and the held face's effects over the head
/// (<see cref="HeadFxNode"/>). Each peer drives its own copy. Blinking and idle glances are the shader's own.
/// </summary>
public partial class FootPlayer
{
    private readonly FaceAnimator _face = new();
    /// <summary>
    /// The lips a film's script draws this frame (#3123, a spoken line: <see cref="LipLine"/>), over the held face or mood;
    /// null: none. Film only: not replicated, no player, bot or NPC has it.
    /// </summary>
    public LipShape? FilmLips { get; set; }

    /// <summary>The dance's CD has a vocal analysis: the lips move at a voice's speed.</summary>
    private bool _singing;

    /// <summary>Past this from the camera a face stops moving, m: a few pixels nobody reads.</summary>
    public const float FaceDrawDistance = 30f;
    /// <summary>Within this a face looks at the camera, m.</summary>
    private const float FaceLookDistance = 8f;

    /// <summary>The face's expression, the state drawn last, for probes.</summary>
    public FaceState DrawnFace => _face.State;

    /// <summary>
    /// The face picked on the emote wheel's Faces pages (#2168): a <see cref="FaceExpression"/>, 0
    /// (Neutral) none, shown for <see cref="HeldFaces.LifeOf"/> (6 s, a few faces shorter or longer) from
    /// its last pick, whatever the body does, then let go by the body's authority (<see cref="TickHeldFace"/>):
    /// the copies follow through the same replication. Replicated on change like
    /// <see cref="DanceId"/>, written by the body's authority (the owner, or the server for a bot) through
    /// <see cref="SetHeldFace"/>; every peer reads it through <see cref="HeldExpression"/>, which draws a
    /// number out of range as none. Drawn wherever the walker's own face is (on foot, swimming,
    /// climbing, sitting, dancing); a rider's or a driver's figure is part of its vehicle's mesh and has no face of its own.
    /// </summary>
    [Export] public int HeldFace { get; set; }

    /// <summary>The held face as drawn: none for a number no expression has.</summary>
    public FaceExpression HeldExpression => HeldFaces.Clamp(HeldFace);

    /// <summary>
    /// Holds <paramref name="face"/> (Neutral lets go): the wheel on the owner's peer, a bot's brain on the
    /// server (#837: the same method). Refused off the body's authority, whose synchroniser would not
    /// send it, and for a number no expression has. Allowed in every state: being down or knocked out
    /// shows over it for its moment (<see cref="HeldFaces.Mood"/>).
    /// </summary>
    public bool SetHeldFace(FaceExpression face)
    {
        if (!IsMultiplayerAuthority() || (int)face < 0 || face > HeldFaces.Last) return false;
        HeldFace = (int)face;
        _heldAt = Core.GameClock.Now;   // a new pick, the same face or another, restarts its time
        return true;
    }

    /// <summary>When the held face was picked, on the game clock (the authority's only).</summary>
    private double _heldAt;

    /// <summary>Seconds left of the held face, for probes (the authority's only; 0 without one).</summary>
    public double HeldFaceLeft => HeldFace == 0 ? 0.0 : Math.Max(0.0, HeldFaces.LifeOf(HeldExpression) - (Core.GameClock.Now - _heldAt));

    /// <summary>
    /// The authority lets a held face go once its time is up (#2168), every frame whatever the body does;
    /// every copy follows through the replicated <see cref="HeldFace"/>. A recording's puppet keeps what it was given.
    /// </summary>
    private void TickHeldFace()
    {
        if (HeldFace != 0 && !Puppet && HeldFaces.Expired(HeldExpression, _heldAt, Core.GameClock.Now)) HeldFace = 0;
    }

    /// <summary>
    /// What the face shows, from replicated state only, so every peer agrees: down, then the held face,
    /// then the emote's, a dance's or a selfie's (#2168, <see cref="HeldFaces.Mood"/>).
    /// </summary>
    public FaceExpression FaceMood => HeldFaces.Mood(Down == 1, Downed, HeldExpression,
        Emote >= 0 ? FaceExpressions.ForEmote(Emote)
        : DanceId != 0 ? FaceExpression.Happy
        : PhoneState == PhoneSelfieState ? SelfieFace()
        : FaceExpression.Neutral);

    /// <summary>The effects over the head drawn now (none past the face's distance, in the eye's own view, swimming or climbing), for probes.</summary>
    public HeadFx HeadFxShown => _headFx is { } fx && IsInstanceValid(fx) && fx.GetParent() == _walker ? fx.Shown : HeadFx.None;

    private HeadFxNode? _headFx;

    private FaceMirror? _faceMirror;

    /// <summary>
    /// The first-person face mirror (#2495) may be shown: the local owner's figure is drawn from its own eye (first
    /// person, the figure visible: not riding or driving, not in VR, whose eye is the headset), and the player wants it
    /// (<see cref="Core.GameSettings.FaceMirror"/>).
    /// </summary>
    public bool FaceMirrorAllowed => Core.GameSettings.Current.FaceMirror && _camera != null && _walker is { Visible: true } && BodyFromEye && !XR.XrSession.Active
        && IsInsideTree() && !Net.NetworkManager.DedicatedServer;

    /// <summary>
    /// The face mirror may be shown while singing along (#2501): the local owner's figure is drawn (first person or third),
    /// on foot, not in VR (whose eye is the headset), not the dedicated server.
    /// </summary>
    public bool FaceMirrorSingAllowed => _camera != null && _walker is { Visible: true } && !XR.XrSession.Active
        && IsInsideTree() && !Net.NetworkManager.DedicatedServer && Ride == RideKind.OnFoot;

    /// <summary>
    /// How far round from the face's direction the camera is, degrees: 0 looking straight at the face, 180 right behind the
    /// head (#2501: the mirror comes up for a singer whose face the camera does not see). 0 when it cannot be told.
    /// </summary>
    public float FaceCameraDegrees()
    {
        if (_walker is not { } w || !w.IsInsideTree() || GetViewport()?.GetCamera3D() is not { } cam || !TryFaceHeadFrame(out var head, out _)) return 0f;
        var to = cam.GlobalPosition - head.Origin;
        return to.LengthSquared() < 1e-4f ? 0f : Mathf.RadToDeg((-w.GlobalBasis.Z).AngleTo(to));
    }

    /// <summary>
    /// What the face mirror is wanted for now: the singer's face while singing along (#2501, a dance emote whose body the
    /// microphone hides), a face picked on the wheel, close up for its life, else the body: a gesture of the wheel's, a dance of the wheel's or the radio's.
    /// </summary>
    public FaceMirror.Subject FaceMirrorSubject =>
        SingingAlong || HeldExpression != FaceExpression.Neutral ? FaceMirror.Subject.Face
        : DanceId == 0 ? FaceMirror.Subject.None
        : Emote is >= 0 and < FaceExpressions.FirstDanceEmote ? FaceMirror.Subject.Gesture
        : FaceMirror.Subject.Dance;

    /// <summary>The figure's frame in the world, at its feet, for the face mirror's view of the body, and how tall its mesh stands at rest, m.</summary>
    public bool TryBodyFrame(out Transform3D frame, out float top)
    {
        if (_walker is { Skin: { } skin } w && w.IsInsideTree())
        {
            frame = w.GlobalTransform.Orthonormalized();
            top = skin.Mesh.GetAabb().End.Y;
            return true;
        }
        frame = default;
        top = 1.8f;
        return false;
    }

    /// <summary>The face mirror is on screen, in any part of its slide, for probes.</summary>
    public bool FaceMirrorUp => _faceMirror is { Active: true };

    /// <summary>The face mirror, for probes (null until a face was first picked in first person).</summary>
    public FaceMirror? FaceMirrorNode => _faceMirror is { } m && IsInstanceValid(m) ? m : null;

    /// <summary>
    /// The drawn head's frame in the world, at its middle, turning and bobbing with its bone, so the face mirror's camera held to it
    /// sees a face that stays still while the body walks; and how far the figure's mesh rises over it at rest, m (a big fursuit
    /// head, ears or a hat make it more): one number per look, never the stride's.
    /// </summary>
    public bool TryFaceHeadFrame(out Transform3D frame, out float rise)
    {
        if (_walker is { HasHead: true, Skin: { } skin } w && w.IsInsideTree())
        {
            // the bone's origin is the head's base, its Y as long as the head
            var middle = new Vector3(0f, 0.5f, 0f);
            frame = w.GlobalTransform * w.HeadPose;
            frame = new Transform3D(frame.Basis.Orthonormalized(), frame * middle);
            rise = skin.Mesh.GetAabb().End.Y - (skin.BindInverse[Avatar.HumanMeshBuilder.BoneHead].AffineInverse() * middle).Y;
            return true;
        }
        frame = default;
        rise = 0.2f;
        return false;
    }

    /// <summary>A selfie's faces (#889), one after the other, a few seconds each.</summary>
    private static readonly FaceExpression[] SelfieFaces = { FaceExpression.Happy, FaceExpression.Joy, FaceExpression.Wink, FaceExpression.Love };

    /// <summary>The selfie face now: off the shared clock, so every peer shows the same one at the same moment.</summary>
    private static FaceExpression SelfieFace() =>
        SelfieFaces[(int)(Math.Max(0.0, Net.ClockSync.ServerNow) / 2.5) % SelfieFaces.Length];

    /// <param name="posed">The figure went through the gait's posing, so its head mount is where the head is
    /// (not swimming or climbing, whose figures are posed apart): the head's effects show only then.</param>
    private void StepFace(float dt, bool posed = true)
    {
        // the first face, emote or dance in first person: the mirror that shows it (#2495); a singing along, from third person too (#2501)
        if (_faceMirror == null && (FaceMirrorSubject != FaceMirror.Subject.None && FaceMirrorAllowed || SingingAlong && FaceMirrorSingAllowed)) AddChild(_faceMirror = new FaceMirror(this));
        if (_walker is not { Visible: true } walker) return;
        Vector3? look = null;
        if (GetViewport()?.GetCamera3D() is { } cam)
        {
            float dist = cam.GlobalPosition.DistanceTo(walker.GlobalPosition);
            if (dist > FaceDrawDistance) return;
            if (dist < FaceLookDistance) look = cam.GlobalPosition;
        }
        // the mirror's lens, while it is up (#2495)
        if (_faceMirror is { Active: true } mirror) look = mirror.LookTarget;
        // a selfie: into the phone's lens
        if (PhoneState == PhoneSelfieState && _phoneModel is { Visible: true } phone)
            look = phone.GlobalTransform * Phone.PhoneModel.LensPoint;
        // a suit's wearer reading an open phone looks down at it (#2178)
        if (PhoneState is PhoneOpenState && !string.IsNullOrEmpty(FursuitCode) && _phoneModel is { Visible: true } open)
            look = open.GlobalTransform * Phone.PhoneModel.InnerScreenCentre;
        // a held face beats the dance's face to the music (#2168): a dance with a smug face
        var danceFace = HeldFaces.HeldShows(Down == 1, Downed, HeldExpression) ? null : DanceFaceNow();
        // a duet partner's eyes and smile go on the lead (#2888), whatever the music gives the face
        if (DuetMeeting)
        {
            var met = danceFace ?? FaceState.Neutral;
            DuetFace(ref met);
            danceFace = met;
            look = null;   // on their partner, not the camera
        }
        var mood = danceFace == null ? FaceMood : FaceExpression.Neutral;
        var face = danceFace ?? FaceExpressions.Of(mood);
        float ease = danceFace != null && _singing ? FaceAnimator.LipEase : FaceAnimator.Ease;
        if (FilmLips is { } lips)
        {
            LipLine.Over(ref face, lips);
            ease = FaceAnimator.LipEase;
        }
        _face.Step(walker, face, look, dt, ease: ease);
        // the eye never sees them (the own-body layer), the mirror does (#2495)
        ShowHeadFx(walker, danceFace == null && posed && (!BodyFromEye || FaceMirrorUp) ? HeldFaces.HeadFxOf(mood) : HeadFx.None, dt);
    }

    /// <summary>The effects over the head (#2168): a node under the figure, made the first time one shows, at the head's mount.</summary>
    private void ShowHeadFx(Avatar.SkinnedFigure walker, HeadFx fx, float dt)
    {
        if (_headFx is not { } node || !IsInstanceValid(node) || node.GetParent() != walker)
        {
            if (fx == HeadFx.None) return;
            walker.AddChild(node = _headFx = new HeadFxNode());
        }
        // seen from its own eye the figure is on the own-body layer, and so are the effects over its head: only the mirror draws them
        uint layers = BodyFromEye ? Avatar.OwnBody.Layer : Avatar.OwnBody.World | MirrorLayers;
        if (node.DrawLayers != layers)
        {
            node.DrawLayers = layers;
            Avatar.OwnBody.SetLayers(node, layers);
        }
        node.Show(fx);
        node.Step(dt);   // a let-go effect fades out as the face eases back
        if (fx != HeadFx.None) node.Position = _poseMounts.Head;
    }

    /// <summary>
    /// Dancing to music (#728), the radio's dance or one picked on the wheel (#802): the face follows
    /// the CD's analysis on the shared clock (<see cref="DanceFace"/>), the same on every peer. Null
    /// otherwise, and for the wheel's gestures.
    /// </summary>
    private FaceState? DanceFaceNow()
    {
        if (DanceId == 0 || (Emote >= 0 && !FaceExpressions.FollowsMusic(Emote)) || Down == 1 || Downed || DrawnDance is not { Weight: > 0.5f } d
            || _danceMusic is not { } m || !IsInstanceValid(m.Source)) return null;
        double heard = m.Now(Net.ClockSync.ServerNow);   // the song as the listener hears it (#2501)
        var g = Items.RadioGroove.Of(m.CdId, m.StartedAt, heard);
        if (!g.Beating) return null;
        // where a break set is: footwork and power moves concentrate, the freeze is cool
        float beats = (d.Bar & 1) * 4f + (d.BarPhase - Mathf.Floor(d.BarPhase)) * 4f;
        int floor = d.Move == Avatar.HumanMeshBuilder.BreakDown ? (beats >= 5f ? 1 : 0)
            : Avatar.HumanMeshBuilder.IsBreakPower(d.Move) ? (beats < 3.7f ? 1 : beats < 7f ? 2 : 0)
            : 0;
        var hearing = new DanceHearing((int)d.Style, (int)g.Section, g.Level, g.Kick, g.BarKick, g.Burst, g.Beat, d.Bar, floor,
            g.Voice, g.Syllable, g.Vowel, g.Aperture, g.Consonant);
        // how the song feels (#2501): the expression follows it, a new one every two bars
        if (Audio.Cd.CdLibrary.Instance?.Find(m.CdId) is { } cd)
        {
            Audio.Cd.CdAnalysisRuntime.MelodyAt(cd, heard - m.StartedAt, out _, out float hold, out _);
            hearing = hearing with { Mood = Audio.Cd.SongMoodReader.At(cd, heard - m.StartedAt), Hold = hold, Phrase = g.Beat >> 3 };
        }
        _singing = g.Voice >= 0f;
        // singing along: the lips sing the line in full, as a singer's do (the seed's low two bits are the personality, 0 the singer)
        return DanceFace.Target(hearing, SingingAlong ? DanceSeed() & ~3u : DanceSeed());
    }
}

using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.Player;

/// <summary>
/// Singing along (#2501, docs/notes/concert/sing-along.md): the "Sing" emote takes out a handheld microphone, keeps the body
/// dancing as the radio's dance does to the music near it (with a move that leaves the microphone arm alone), sways
/// gently with none, and lip-syncs the CD's vocal. Everything is drawn from the replicated <see cref="FootPlayer.DanceId"/>
/// and the shared clock: the microphone's hand and the phrases' gaps are worked out on every peer.
/// </summary>
public partial class FootPlayer
{
    private static int _singEmote = -1;

    /// <summary>The Sing emote's <see cref="DanceId"/>.</summary>
    public static int SingDanceId => EmoteDanceBase + (_singEmote >= 0 ? _singEmote : _singEmote = HumanMeshBuilder.EmoteIndex("Sing"));

    /// <summary>
    /// The Sing emote is held, on any peer's copy (the next part's spotlight and cameras ask this of a player on the stage).
    /// </summary>
    public bool SingingAlong => DanceId == SingDanceId;

    /// <summary>The microphone's node on the figure's hand while it is out, for the lights and the probes (null before it was first taken out).</summary>
    public Node3D? MicNode => _micNode is { } m && IsInstanceValid(m) ? m : null;

    /// <summary>Where the mouth is in the world while the figure is drawn (the head's mount, down and forward of its middle): what a light aims at.</summary>
    public Vector3 MouthPoint => _walker is { } w && w.IsInsideTree() ? w.GlobalTransform * MouthMount(_poseMounts) : GlobalPosition + Vector3.Up * 1.55f;

    /// <summary>The mouth in the figure's own frame (mounts face -Z).</summary>
    private static Vector3 MouthMount(HumanMeshBuilder.GaitMounts m) => m.Head + new Vector3(0f, -0.045f, -0.10f);

    private Node3D? _micNode;
    /// <summary>0..1 the microphone's way up (taken out at 1), and 0..1 how far it is lowered between the phrases.</summary>
    private float _mic, _micLow;
    private double _voiceAt = double.NegativeInfinity;

    /// <summary>A probe's lowered microphone (0 or 1) whatever the song sings, -1 for none.</summary>
    internal static float MicLowOverride = -1f;

    /// <summary>How long a silence in the vocal must last before the microphone comes down, s.</summary>
    private const double PhraseGap = 0.6;

    /// <summary>The microphone's way up and its lowering, eased every frame on every peer (<see cref="DanceParams.Mic"/>).</summary>
    private void StepMic(float dt)
    {
        bool out_ = SingingAlong && DanceId != 0 && Ride == RideKind.OnFoot;
        _mic = Mathf.MoveToward(_mic, out_ ? 1f : 0f, dt * 3f);
        bool low = _voiceNow >= 0f && GameClock.Now - _voiceAt > PhraseGap;
        _micLow = Mathf.MoveToward(_micLow, MicLowOverride >= 0f ? MicLowOverride : low ? 1f : 0f, dt / 0.35f);
    }

    /// <summary>The vocal's level in the music being danced to, set where the groove is read (-1 with no vocal analysis, or no music).</summary>
    private float _voiceNow = -1f;

    /// <summary>Notes the vocal's level now: a sung phrase goes on while it is above silence.</summary>
    private void HearVoice(float voice)
    {
        _voiceNow = voice;
        if (voice > 0.03f) _voiceAt = GameClock.Now;
    }

    /// <summary>The move of the music's own pick that the microphone arm can take (<see cref="HumanMeshBuilder.SingFits"/>), else one of the standing ones.</summary>
    private int SingMove(Audio.Cd.MusicStyle style, int move, int bar) =>
        SingingAlong && !HumanMeshBuilder.SingFits(style, move) ? HumanMeshBuilder.SingFallback(bar) : move;

    /// <summary>
    /// The microphone in the hand, after the figure is posed (<paramref name="mounts"/> are the mounts it was posed from): out and
    /// aimed at the mouth, or lowered a little to the chest between phrases; scaled in and out as it is taken and put away.
    /// </summary>
    private void PlaceMic(HumanMeshBuilder.GaitMounts mounts)
    {
        if (_walker == null || PoseKind != PoseStride || _mic <= 0.02f || DrawnDance == null)
        {
            if (_micNode is { } gone && IsInstanceValid(gone) && gone.Visible) gone.Visible = false;
            return;
        }
        if (_micNode == null || !IsInstanceValid(_micNode) || _micNode.GetParent() != _walker)
            _walker.AddChild(_micNode = new MicModel());
        var node = _micNode;
        // the item hand is the figure's right: the +X one of the mounts
        var hand = mounts.HandL.X > mounts.HandR.X ? mounts.HandL : mounts.HandR;
        var raised = MouthMount(mounts) + new Vector3(0.012f, -0.055f, -0.02f);
        var lowered = mounts.Chest + new Vector3(0.09f, 0.04f, -0.30f);
        var head = raised.Lerp(lowered, Mathf.SmoothStep(0f, 1f, _micLow));
        var axis = (head - hand).Normalized();
        // the palm is a little way along the arm from the wrist, the grille's centre MicModel.HeadAt up the grip
        node.Transform = new Transform3D(new Basis(new Quaternion(Vector3.Up, axis)) * Basis.FromScale(Vector3.One * Mathf.SmoothStep(0f, 1f, _mic)),
            hand + axis * 0.04f);
        node.Visible = true;
        uint layers = BodyFromEye ? OwnBody.Layer : OwnBody.World | MirrorLayers;
        if (node.GetChildCount() > 0 && node.GetChild(0) is VisualInstance3D v && v.Layers != layers) OwnBody.SetLayers(node, layers);
    }

    /// <summary>
    /// The extra layer the figure is drawn on while the face mirror shows it from third person (#2501), so the mirror's camera
    /// draws the figure without drawing the world a second time; none otherwise.
    /// </summary>
    private uint MirrorLayers => _faceMirror is { Active: true } && !BodyFromEye ? OwnBody.MirrorLayer : 0u;

    /// <summary>The whole figure's turn about itself while a special spin jump is on (<see cref="HumanMeshBuilder.SpinYaw"/>).</summary>
    private static Transform3D SpinPose(DanceParams? dance) =>
        dance is { } d && HumanMeshBuilder.SpinYaw(d) is var yaw && yaw != 0f ? new Transform3D(new Basis(Vector3.Up, yaw), Vector3.Zero) : Transform3D.Identity;
}

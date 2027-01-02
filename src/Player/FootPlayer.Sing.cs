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

    private static int _spin = -1, _knee, _star, _windmill, _headspin;

    /// <summary>
    /// A special move of a new best combo is on (<see cref="Concert.PogoQte"/>), told from the replicated state alone: the three
    /// show-page emotes, or a break move with the special's Starstruck sparkles held. A wheel pick of the same ones looks the same.
    /// </summary>
    public bool ShowMoveOn
    {
        get
        {
            if (DanceId < EmoteDanceBase) return false;
            if (_spin < 0)
            {
                _spin = HumanMeshBuilder.EmoteIndex("Spin jump"); _knee = HumanMeshBuilder.EmoteIndex("Knee slide"); _star = HumanMeshBuilder.EmoteIndex("Star jump");
                _windmill = HumanMeshBuilder.EmoteIndex("Windmill"); _headspin = HumanMeshBuilder.EmoteIndex("Headspin");
            }
            int e = DanceId - EmoteDanceBase;
            return e == _spin || e == _knee || e == _star || (e == _windmill || e == _headspin) && HeldExpression == Avatar.Face.FaceExpression.Starstruck;
        }
    }

    /// <summary>The hands are the show's, not an item's: a held item is not drawn while singing along or through a special move (#2501).</summary>
    public bool HandsOnShow => SingingAlong || DancingDuet || ShowMoveOn;

    /// <summary>The microphone's node on the figure's hand while it is out, for the lights and the probes (null before it was first taken out).</summary>
    public Node3D? MicNode => _micNode is { } m && IsInstanceValid(m) ? m : null;

    /// <summary>Where the mouth is in the world while the figure is drawn (the head's mount, down and forward of its middle): what a light aims at.</summary>
    public Vector3 MouthPoint => _walker is { } w && w.IsInsideTree() ? w.GlobalTransform * HumanMeshBuilder.MouthMount(_poseMounts) : GlobalPosition + Vector3.Up * 1.55f;

    private Node3D? _micNode;
    /// <summary>0..1 the microphone's way up (taken out at 1), and 0..1 how far it is lowered between the phrases.</summary>
    private float _mic, _micLow;
    /// <summary>The microphone's way up and its lowering now, for the checks.</summary>
    internal float MicUp => _mic;
    internal float MicLowered => _micLow;
    /// <summary>How far the lips are open now (the face's jaw), for the checks.</summary>
    internal float FaceJaw => _face.State.Jaw;
    private double _voiceAt = double.NegativeInfinity;

    /// <summary>A probe's lowered microphone (0 or 1) whatever the song sings, -1 for none.</summary>
    internal static float MicLowOverride = -1f;

    /// <summary>How long a silence in the vocal must last before the microphone comes down, s.</summary>
    private const double PhraseGap = 0.6;

    /// <summary>The microphone's way up and its lowering, eased every frame on every peer (<see cref="DanceParams.Mic"/>).</summary>
    /// <summary>A probe's pinned microphone value (0 to 1; -1 for none): the take-out strip's frames.</summary>
    internal static float MicOverride = -1f;

    private void StepMic(float dt)
    {
        bool out_ = SingingAlong && DanceId != 0 && Ride == RideKind.OnFoot;
        // 0.5 s out or away (the hand goes down to the pocket and comes up: HumanMeshBuilder.MicInHand), quicker when another move takes over (a special)
        _mic = MicOverride >= 0f ? MicOverride : Mathf.MoveToward(_mic, out_ ? 1f : 0f, dt * (out_ || DanceId == 0 ? 2f : 3.5f));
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
    /// The microphone in the hand, after the figure is posed (<paramref name="mounts"/> are the mounts it was posed from) (#2546): placed from the
    /// item hand's grip frame and nothing else (<see cref="HandGrip.Microphone"/>, the one description the fist was built from, rule 2 of the hand
    /// and object rules); the pose put the grille at the mouth or at the chest by solving the arm backwards (<c>HumanMeshBuilder.MicArms</c>).
    /// Never scaled: it is out of the pocket at full size (<see cref="HumanMeshBuilder.MicInHand"/>).
    /// </summary>
    private void PlaceMic(HumanMeshBuilder.GaitMounts mounts)
    {
        if (!MicDrawn)
        {
            if (_micNode is { } gone && IsInstanceValid(gone) && gone.Visible) gone.Visible = false;
            return;
        }
        if (_micNode == null || !IsInstanceValid(_micNode) || _micNode.GetParent() != _walker)
            _walker!.AddChild(_micNode = new MicModel());
        var node = _micNode;
        node.Transform = HumanMeshBuilder.MicNodeAt(mounts);
        node.Visible = true;
        uint layers = BodyFromEye ? OwnBody.Layer : OwnBody.World | MirrorLayers;
        if (node.GetChildCount() > 0 && node.GetChild(0) is VisualInstance3D v && v.Layers != layers) OwnBody.SetLayers(node, layers);
    }

    /// <summary>The microphone is drawn, and the item hand closed on it (<see cref="HeldGrip"/>): out, on foot or in the air (a jump on the beat keeps it in hand).</summary>
    private bool MicDrawn => _walker != null && !Net.NetworkManager.DedicatedServer && PoseKind is PoseStride or PoseAir && _mic >= HumanMeshBuilder.MicInHand && DrawnDance != null;

    /// <summary>Where the grille is held for the head this figure wears (<see cref="HumanMeshBuilder.MicAtFor"/>): the suit's muzzle, a hat or a beard moves it out.</summary>
    internal Vector3 MicAim => MicAimed;

    private Vector3 MicAimed
    {
        get
        {
            var skin = _walker?.Skin;
            if (skin != _micAimSkin) { _micAimSkin = skin; _micAim = HumanMeshBuilder.MicAtFor(skin); }   // looked up when the look changes, not every frame
            return _micAim;
        }
    }

    private Avatar.FigureSkin? _micAimSkin;
    private Vector3 _micAim = HumanMeshBuilder.MicAtMouth;

    /// <summary>The grip the figure's hands are built closed on: a sword's, the microphone's, or none.</summary>
    internal GripId HeldGrip => Sword.Drawn ? GripId.Sword : MicDrawn ? GripId.Microphone : ThumbDrawn ? GripId.ThumbsUp : GripId.None;

    private static int _thumbEmote = -2;
    /// <summary>The thumbs-up emote shows with an empty hand: its fist and thumb (#3291).</summary>
    private bool ThumbDrawn => ThumbsUpShown && HeldItemId == 0;
    /// <summary>The thumbs-up emote is on, whatever the hand holds: the sign over the head says it then.</summary>
    private bool ThumbsUpShown => Emote >= 0
        && Emote == (_thumbEmote >= -1 ? _thumbEmote : _thumbEmote = HumanMeshBuilder.EmoteIndex(HumanMeshBuilder.ThumbsUpEmote));

    private Sprite3D? _thumbSign;
    private static ImageTexture? _thumbPicture;
    /// <summary>The sign is seen from this far to that far (m): nearer, the hand itself is seen.</summary>
    private const float ThumbSignNear = 6f, ThumbSignFar = 60f;

    /// <summary>
    /// A hand's thumb is a few pixels from 10 m away: a pixel thumbs-up over the head says it from where one would decide to
    /// walk over (#3291). Built once per figure and only shown or hidden after that; the engine hides it up close.
    /// </summary>
    private void ShowThumbSign(bool on)
    {
        if (_thumbSign == null || !IsInstanceValid(_thumbSign))
        {
            if (!on) return;
            _walker!.AddChild(_thumbSign = new Sprite3D
            {
                Name = "ThumbSign", Texture = _thumbPicture ??= ThumbPicture(), Position = new Vector3(0, 2.05f, 0),
                // the same size on screen near or far, like the name under it (NameTag), and drawn above that name
                FixedSize = true, PixelSize = 0.0036f, Offset = new Vector2(0, 26),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Shaded = false, TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
                VisibilityRangeBegin = ThumbSignNear, VisibilityRangeEnd = ThumbSignFar,
            });
            Styles.ZoomRanges.Track(_thumbSign);
        }
        _thumbSign.Visible = on;
    }

    private static ImageTexture ThumbPicture()
    {
        // #: outline, o: hand, c: cuff
        string[] rows =
        [
            "................",
            ".......##.......",
            "......#oo#......",
            "......#oo#......",
            ".....#oo#.......",
            ".....#oo#.......",
            ".###.#oo#####...",
            "#cc##oooooooo#..",
            "#cc#ooooo####...",
            "#cc#ooooooooo#..",
            "#cc#oooo#####...",
            "#cc#oooooooo#...",
            "#cc#oooo####....",
            "#cc##oooooo#....",
            ".###.######.....",
            "................",
        ];
        var img = Image.CreateEmpty(16, 16, false, Image.Format.Rgba8);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                img.SetPixel(x, y, rows[y][x] switch
                {
                    '#' => new Color("1c1a22"), 'o' => Ui.UiTheme.Amber, 'c' => new Color("3870c8"), _ => new Color(0, 0, 0, 0),
                });
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>
    /// The extra layer the figure is drawn on while the face mirror shows it from third person (#2501), so the mirror's camera
    /// draws the figure without drawing the world a second time; none otherwise.
    /// </summary>
    private uint MirrorLayers => (_faceMirror is { Active: true } && !BodyFromEye ? OwnBody.MirrorLayer : 0u) | HallLayer();

    private uint _hallLayer;
    private double _hallAsked = double.NegativeInfinity;

    /// <summary>A terminal's light on this figure while it is in one (#3349); asked twice a second.</summary>
    private uint HallLayer()
    {
        double now = Core.GameClock.Now;
        if (now - _hallAsked < 0.5) return _hallLayer;
        _hallAsked = now;
        return _hallLayer = Airports.Terminal.HallLight.LayerAt(GlobalPosition);
    }

    /// <summary>The whole figure's turn about itself while a special spin jump is on (<see cref="HumanMeshBuilder.SpinYaw"/>).</summary>
    private static Transform3D SpinPose(DanceParams? dance) =>
        dance is { } d && HumanMeshBuilder.SpinYaw(d) is var yaw && yaw != 0f ? new Transform3D(new Basis(Vector3.Up, yaw), Vector3.Zero) : Transform3D.Identity;
}

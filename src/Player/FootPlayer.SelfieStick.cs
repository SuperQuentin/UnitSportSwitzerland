using UnitSport.Avatar;
using UnitSport.Core;
using Godot;

namespace UnitSport.Player;

/// <summary>
/// The selfie stick of a suit (#2178). A suit's big head does not fit in a selfie taken at arm's length, so in the selfie (<see cref="PhoneSelfieState"/>,
/// already on every peer) the item hand takes a telescoping stick out, it slides out segment by segment, and the open phone travels from the hand
/// to the clamp at its tip, where it looks back at the face: the lens is the phone, so the phone is never in its own picture. Put away, it slides
/// back in, hides and the phone returns to the hand. All of it is derived from the replicated state, the hand and the head's pose: nothing
/// extra goes on the wire. Only a suit uses it; a plain figure's selfie is as it was. Nodes only, nothing allocated, nothing ticks when it is away.
/// </summary>
public partial class FootPlayer
{
    private Phone.SelfieStick? _stick;
    /// <summary>0..1 over the whole motion: the stick appears in the hand (first fifth), then slides out and carries the phone to its tip.</summary>
    private float _stickT;
    private string _stickSuit = "";
    private Color _stickAccent;

    /// <summary>How long it takes to come out and extend, and the share of that it takes to appear in the hand.</summary>
    private const float StickSeconds = 0.6f, StickAppear = 0.2f;

    /// <summary>The vertical view the selfie is framed for, degrees, and the margin round the head (ears and all).</summary>
    public const float StickFov = 75f;
    private const float StickHeadMargin = 1.1f, StickEarReach = 1.75f;

    /// <summary>Whether this figure's selfie is taken on the stick: a suit's, not through a VR owner's real hand.</summary>
    internal bool UsesSelfieStick => !string.IsNullOrEmpty(FursuitCode) && !(IsMultiplayerAuthority() && XR.XrSession.Active);

    /// <summary>The stick as drawn (null until first needed), for the checks.</summary>
    internal Phone.SelfieStick? SelfieStick => _stick;

    /// <summary>0..1: how far through coming out it is (0 away, 1 out and extended), for the checks.</summary>
    internal float SelfieStickProgress => _stickT;

    /// <summary>
    /// Steps the stick and, while it is out, returns where the phone is on it and how far the phone has travelled from the hand to the clamp
    /// (<paramref name="travel"/>, 0 in the hand, 1 in the clamp). False: no stick, the phone is where the hands hold it.
    /// </summary>
    private bool StepSelfieStick(bool held, float dt, out Transform3D mounted, out float travel)
    {
        mounted = default;
        travel = 0f;
        bool want = held && PhoneState == PhoneSelfieState && UsesSelfieStick && HandLocal != null && SuitHead() != null;
        if (!want && _stickT <= 0f) return false;
        _stickT = Mathf.MoveToward(_stickT, want ? 1f : 0f, dt / StickSeconds);
        float appear = Mathf.SmoothStep(0f, 1f, Mathf.Min(_stickT / StickAppear, 1f));
        if (_stickT <= 0f || appear < 0.02f || HandLocal is not { } handFrame || SuitHead() is not { } head)
        {
            if (_stick != null) _stick.Visible = false;
            return false;
        }
        travel = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((_stickT - StickAppear) / (1f - StickAppear), 0f, 1f));
        if (_stick == null)
        {
            _stick = new Phone.SelfieStick();
            AddChild(_stick);
        }
        if (_stickSuit != FursuitCode)
        {
            _stickSuit = FursuitCode;
            _stickAccent = Avatar.Fursuit.Decode(FursuitCode) is { } suit ? suit.Accent.ToColor() : new Color(0.95f, 0.55f, 0.15f);
        }
        _stick.Accent = _stickAccent;

        // where the phone wants to be: out along the line from the face to the hand, a little above it, far enough that the head and its
        // ears fill the viewfinder at the selfie's view (the cover is a tall, narrow screen: its width sets the distance)
        var hand = handFrame.Origin;
        var centre = ToLocal(head.Centre);
        float radius = head.Radius;
        var rel = hand - centre;
        var flat = MathX.Flat(rel);
        flat = flat.LengthSquared() > 1e-4f ? flat.Normalized() : Vector3.Forward;
        const float lift = 0.18f;
        var away = (flat * Mathf.Cos(lift) + Vector3.Up * Mathf.Sin(lift)).Normalized();
        // the cover is narrow: its width holds the head and its ears, which reach further sideways than the sphere's radius
        float across = Phone.PhoneModel.CoverSize.X / Phone.PhoneModel.CoverSize.Y;
        float want3 = StickHeadMargin * radius * StickEarReach / (across * Mathf.Tan(Mathf.DegToRad(StickFov * 0.5f)));
        // never closer than the hand, never further than the stick reaches from it
        float fromHand = Mathf.Clamp(want3 - rel.Length(), 0.06f, Phone.SelfieStick.MaxLength - Phone.SelfieStick.HoldAt);
        var target = hand + (centre + away * (rel.Length() + fromHand) - hand).Normalized() * fromHand;
        var dir = (target - hand).Normalized();
        var side = dir.Cross(Vector3.Up);
        side = side.LengthSquared() > 1e-4f ? side.Normalized() : Vector3.Right;
        var back = side.Cross(dir);
        // the stick: its grip held at its hold point, the pop-in scaling it about the hand
        float length = Mathf.Lerp(Phone.SelfieStick.GripLength, Phone.SelfieStick.HoldAt + fromHand, travel);
        _stick.Transform = new Transform3D(new Basis(side, dir, back).Scaled(Vector3.One * appear), hand - dir * Phone.SelfieStick.HoldAt * appear);
        _stick.TipLength = length;
        // the joint where the clamp stands now, and the phone on the clamp: its back to the face, its up up
        var joint = hand + dir * (length - Phone.SelfieStick.HoldAt) * appear;
        var z = (joint - centre).Normalized();
        var y = Vector3.Up - z * z.Dot(Vector3.Up);
        y = y.LengthSquared() > 1e-4f ? y.Normalized() : dir;
        var x = y.Cross(z);
        var basis = new Basis(x, y, z);
        _stick.ClampTo(basis);
        _stick.Visible = true;
        // the open phone's lower edge, in the middle of the folds' span, is what the clamp holds: 2.4 cm beyond the joint, out of the screen's side
        var edge = joint - z * 0.024f;
        mounted = new Transform3D(basis, edge + x * (Phone.PhoneModel.HalfWidth * 0.5f) + y * (Phone.PhoneModel.Height * 0.5f));
        return true;
    }
}

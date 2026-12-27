using Godot;
using UnitSport.Adventure.Rewards;
using UnitSport.Adventure.Story;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Phone;

/// <summary>
/// The camera app's old photos (#2639, <c>docs/notes/adventure/rephotography.md</c>): while the story asks for one
/// (<see cref="StoryService.WantedPhoto"/>) and its stand is near, the ghost follows the lens; a shot close to it goes to the
/// server; its yes makes the shot a pair and opens "then and now".
/// </summary>
public partial class PhoneController
{
    /// <summary>A shot farther than this many stand radii is an ordinary photo: the server is not asked.</summary>
    private const float AskWithin = 6;
    private bool _compareOn, _matched;
    /// <summary>The shot the server is judging: its album id and the old photo.</summary>
    private (string Id, OldPhoto Photo)? _judged;
    private double _judgedAt;
    private StoryService? _storyHeard;
    private Camera3D? _straight;

    /// <summary>How the lens stands to the wanted photo this frame, or null with no ghost (the checks read it).</summary>
    internal RephotoAim? GhostAim { get; private set; }

    private void ReadyRephoto() => _screens.ComparePressed += () =>
    {
        _compareOn = !_compareOn;
        Play(PhoneSounds.Tap);
    };

    /// <summary>Every frame of the camera app, after the lens is placed.</summary>
    private void StepGhost(FootPlayer p, float dt)
    {
        HearStory();
        var lens = _screens.Lens;
        if (_selfie || StoryService.Instance?.WantedPhoto is not { } photo || p.Origin is not { } origin)
        {
            DropGhost();
            return;
        }
        var (yaw, pitch) = RewardPhotos.Aim(lens, origin);
        var aim = Rephoto.Aim(photo, p.Global, yaw, pitch, lens.Fov);
        if (aim.Metres > Rephoto.GhostRange)
        {
            DropGhost();
            return;
        }
        GhostAim = aim;
        // the right button and LT are free in the camera app (WASD, Space and A walk); on the glass, the button
        bool held = _compareOn || !XR.XrSession.Active && !Platform.IsTouch && !_blocked()
            && (Input.IsMouseButtonPressed(MouseButton.Right) || Input.IsActionPressed(PlayerInput.TriggerLeft));
        var finder = _screens.Finder.Size;
        _screens.Ghost.Show(photo, aim, lens, TrueNorth.NorthBearing(origin.Frame, lens.GlobalPosition), (float)finder.X / finder.Y, held, dt);
        _screens.ShowCompare(true);
        if (aim.Match && !_matched)
        {
            Play(PhoneSounds.Match);
            PlayerInput.Rumble(0.35f, 0.15f, 0.12f);
        }
        _matched = aim.Match;
    }

    private void DropGhost()
    {
        GhostAim = null;
        _matched = _compareOn = false;
        _screens.Ghost.Clear();
        _screens.ShowCompare(false);
    }

    private void HearStory()
    {
        if (_storyHeard == StoryService.Instance) return;
        if (_storyHeard != null && IsInstanceValid(_storyHeard)) _storyHeard.RephotoJudged -= OnRephotoJudged;
        _storyHeard = StoryService.Instance;
        if (_storyHeard != null) _storyHeard.RephotoJudged += OnRephotoJudged;
    }

    private void LeaveStory()
    {
        if (_storyHeard != null && IsInstanceValid(_storyHeard)) _storyHeard.RephotoJudged -= OnRephotoJudged;
        _storyHeard = null;
    }

    /// <summary>
    /// A shot that matches is straightened: rendered from where the player stands along the old photo's own axes, so then and
    /// now lie on each other to the pixel. The lens as it is for any other.
    /// </summary>
    private Camera3D Straight(OldPhoto photo, FootPlayer p)
    {
        var lens = _screens.Lens;
        if (_straight == null || !IsInstanceValid(_straight))
        {
            _straight = new Camera3D { Name = "StraightLens", Current = false };
            _screens.Finder.AddChild(_straight);
            lens.MakeCurrent();
        }
        _straight.Near = lens.Near;
        _straight.Far = lens.Far;
        _straight.CullMask = lens.CullMask;
        _straight.Environment = lens.Environment;
        _straight.Attributes = lens.Attributes;
        _straight.GlobalTransform = new Transform3D(RephotoGhost.PhotoBasis(photo, TrueNorth.NorthBearing(p.Origin!.Frame, lens.GlobalPosition)), lens.GlobalPosition);
        return _straight;
    }

    /// <summary>The shot is in the album: near the stand, the server judges it by the framing the player had.</summary>
    private void AskRephoto(string id, OldPhoto photo, in RephotoAim aim, float yaw, float pitch, float fov)
    {
        if (aim.Metres > photo.Radius * AskWithin || StoryService.Instance is not { } story) return;
        // one at a time: the answer is to the shot asked about (none after 10 s: it was lost with the connection)
        if (_judged != null && RealClock.Now - _judgedAt < 10) return;
        _judged = (id, photo);
        _judgedAt = RealClock.Now;
        story.AskRephoto(photo.Id, yaw, pitch, fov);
    }

    private void OnRephotoJudged(OldPhoto photo, PhotoVerdict verdict)
    {
        if (_judged is not { } shot || shot.Photo.Id != photo.Id) return;
        _judged = null;
        GD.Print($"[phone] old photo {photo.Id}: {verdict}");
        if (verdict != PhotoVerdict.Taken)
        {
            InviteToasts.Instance?.Flash(Rephoto.Why(verdict));
            return;
        }
        Items.PhotoStore.SetSpot(shot.Id, photo.SpotId);
        PlayerInput.Rumble(0.2f, 0.6f, 0.25f);
        // the phone put away meanwhile: the pair waits in the album
        if (_stage == Stage.Open && _screens.Shown == PhoneScreens.Page.Camera) _screens.ShowPair(shot.Id, reveal: true);
        else InviteToasts.Instance?.Flash("Then and now: the pair is in your album");
    }
}

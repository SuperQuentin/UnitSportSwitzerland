using Godot;
using UnitSport.Adventure.Rewards;
using UnitSport.Core;

namespace UnitSport.Phone;

/// <summary>
/// The old photo as a ghost over the phone's viewfinder (#2639, <c>docs/notes/adventure/rephotography.md</c>), one shader on
/// one rectangle. The print is pinned to the direction it was taken in, so it slides over the view as the camera turns and
/// lies on it from the right place. Far off it is faint and blurred; each halving of the distance clears it. Its guides have
/// no words: two sets of corner marks to bring together (the photo's and the viewfinder's: their size is the zoom), an arrow
/// to a photo out of the frame, a dial with the stand on it (up is ahead), all cold blue to warm orange. When it matches the
/// corners close into a golden frame and the ghost thins, so the two pictures become one.
/// </summary>
public partial class RephotoGhost : ColorRect
{
    private static readonly StringName ToPhoto = "to_photo", LensTan = "lens_tan", PhotoTan = "photo_tan", InnerShare = "inner", OpacityName = "opacity",
        Blur = "blur", HeldName = "held", Closed = "closed", Away = "away", Stand = "stand", There = "there", ShownName = "shown", TintName = "tint", PhotoName = "photo";
    private static readonly Color Cold = new(0.42f, 0.70f, 1f), Warm = new(1f, 0.58f, 0.22f);

    private ShaderMaterial _mat = null!;
    private OldPhoto? _photo;
    private float _opacity, _closed, _held, _there;

    /// <summary>The photo shown now, or null.</summary>
    public OldPhoto? Photo => Visible ? _photo : null;
    /// <summary>What is on the glass, for the checks: the ghost's opacity, how far the frame is closed, how far it is held to compare.</summary>
    internal (float Opacity, float Closed, float Held) State => (_opacity, _closed, _held);

    public RephotoGhost()
    {
        Name = "OldPhotoGhost";
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    public override void _Ready()
    {
        Material = _mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://src/Phone/old_photo_ghost.gdshader") };
        _mat.SetShaderParameter(InnerShare, OldPhotoPictures.Inner);
    }

    public void Clear()
    {
        if (!Visible) return;
        Visible = false;
        _photo = null;
        _opacity = _closed = _held = _there = 0f;
    }

    /// <summary>
    /// This frame's ghost: <paramref name="lens"/> the camera, <paramref name="northBearing"/> true north in the world's axes
    /// (<see cref="TrueNorth.NorthBearing"/>), <paramref name="compare"/> while the player holds the old photo up whole.
    /// </summary>
    public void Show(OldPhoto photo, in RephotoAim aim, Camera3D lens, float northBearing, float aspect, bool compare, float dt)
    {
        if (_photo != photo)
        {
            _photo = photo;
            _mat.SetShaderParameter(PhotoName, OldPhotoPictures.Of(photo));
            float half = Mathf.Tan(Mathf.DegToRad(photo.Fov / 2));
            _mat.SetShaderParameter(PhotoTan, new Vector2(half * OldPhoto.Aspect, half));
        }
        Visible = true;
        float t = MathX.Damp(6f, dt);
        // far: a hint of it; at the stand: half and half; matching: thin, the live view is the picture now
        float want = aim.Match ? 0.28f : Mathf.Lerp(0.16f, 0.55f, aim.Warmth);
        _opacity = Mathf.Lerp(_opacity, want, t);
        _closed = Mathf.Lerp(_closed, aim.Match ? 1f : 0f, MathX.Damp(12f, dt));
        _held = Mathf.MoveToward(_held, compare ? 1f : 0f, dt / 0.12f);
        _there = Mathf.Lerp(_there, aim.There ? 1f : 0f, MathX.Damp(12f, dt));

        var basis = PhotoBasis(photo, northBearing).Transposed() * lens.GlobalBasis.Orthonormalized();
        float lensHalf = Mathf.Tan(Mathf.DegToRad(lens.Fov / 2));
        // where the photo's middle lies in the lens; out of the frame, the arrow points there
        var c = basis.Transposed() * Vector3.Forward;
        bool inFrame = c.Z < 0f && Mathf.Abs(c.X / c.Z) < lensHalf * aspect * 0.9f && Mathf.Abs(c.Y / c.Z) < lensHalf * 0.9f;
        var away = inFrame ? Vector2.Zero : new Vector2(c.X, c.Y);
        if (!inFrame && away.LengthSquared() < 0.02f) away = Vector2.Right;   // right behind: any way round
        // the dial: the stand's bearing, its distance on the warmth's scale of ratios
        float to = Mathf.DegToRad((float)aim.ToStand), far = Mathf.Lerp(1f, 0.3f, aim.Warmth);
        _mat.SetShaderParameter(ToPhoto, basis);
        _mat.SetShaderParameter(LensTan, new Vector2(lensHalf * aspect, lensHalf));
        _mat.SetShaderParameter(OpacityName, _opacity);
        _mat.SetShaderParameter(Blur, Mathf.Lerp(4.5f, 0f, Mathf.Clamp(aim.Warmth * 1.15f, 0f, 1f)));
        _mat.SetShaderParameter(HeldName, _held);
        _mat.SetShaderParameter(Closed, _closed);
        _mat.SetShaderParameter(Away, away);
        _mat.SetShaderParameter(Stand, new Vector2(Mathf.Sin(to), Mathf.Cos(to)) * far);
        _mat.SetShaderParameter(There, _there);
        _mat.SetShaderParameter(TintName, Cold.Lerp(Warm, aim.Warmth));
    }

    /// <summary>The old camera's axes in the world: its heading from true north and its pitch, held level.</summary>
    public static Basis PhotoBasis(OldPhoto photo, float northBearing) =>
        new Basis(Vector3.Up, -northBearing - Mathf.DegToRad(photo.Heading)) * new Basis(Vector3.Right, Mathf.DegToRad(photo.Pitch));
}

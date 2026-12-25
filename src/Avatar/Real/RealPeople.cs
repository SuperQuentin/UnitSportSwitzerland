using Godot;
using UnitSport.Core;
using UnitSport.Styles;

namespace UnitSport.Avatar.Real;

/// <summary>
/// The realistic people in the running game (#309): the pack read once, the first time a realistic style draws a figure, and its pictures as the
/// figure shader's textures. Without the pack (a checkout without Git LFS, an export that leaves it out) every style keeps the classic figure.
/// </summary>
public static class RealPeople
{
    private const string File = "res://assets/realistic/people/people.bin";

    private static readonly object Gate = new();
    private static RealPack? _pack;
    private static RealBody? _body;
    private static volatile bool _tried;

    /// <summary>Whether realistic people can be built here: reads the pack the first time it is asked.</summary>
    public static bool Ready
    {
        get
        {
            if (!_tried) Load();
            return _body != null;
        }
    }

    /// <summary>What the applied style's figures are: <see cref="HumanMeshBuilder.RealFull"/>, <see cref="HumanMeshBuilder.RealLight"/> or none.</summary>
    public static int Tier => StyleKit.Applied switch
    {
        VisualStyle.RealisticHigh when !Net.NetworkManager.DedicatedServer && Ready => HumanMeshBuilder.RealFull,
        VisualStyle.RealisticLow when !Net.NetworkManager.DedicatedServer && Ready => HumanMeshBuilder.RealLight,
        _ => HumanMeshBuilder.RealNone,
    };

    /// <summary>A figure at rest; null without the pack.</summary>
    internal static RealMesh? Make(in RealSpec s) => Ready ? _body!.Make(s) : null;

    private static void Load()
    {
        lock (Gate)
        {
            if (_tried) return;
            try
            {
                double from = Core.RealClock.Now;
                if (CmdArgs.Has("--classicpeople")) GD.Print("[people] --classicpeople: the realistic styles keep the classic figures (a before picture, a measure)");
                else if (!Godot.FileAccess.FileExists(File)) GD.Print("[people] no pack: the realistic styles keep the classic figures");
                else
                {
                    _pack = new RealPack(Godot.FileAccess.GetFileAsBytes(File));
                    _body = new RealBody(_pack);
                    GD.Print($"[people] pack read in {(Core.RealClock.Now - from) * 1000.0:F0} ms");
                }
            }
            catch (Exception e)
            {
                _body = null;
                GD.PushWarning($"[people] {File}: {e.Message}: the realistic styles keep the classic figures (git lfs pull?)");
            }
            _tried = true;
        }
    }

    // ---- the pictures --------------------------------------------------------------------------------------------------------------

    private static readonly StringName Faces = "real_faces", FaceMean = "real_face_mean", Hair = "real_hair", Brows = "real_brows", Lash = "real_lash", Moves = "real_moves";
    private static Texture2DArray? _faces, _hair, _brows;
    private static ImageTexture? _moves, _lash;
    private static Vector3[] _mean = [];
    private static bool _drawn, _halved;

    /// <summary>Gives the figures' material the pack's pictures, the hair's at half size for the light style. Main thread; nothing on a headless run.</summary>
    internal static void Apply(ShaderMaterial m, bool half)
    {
        if (DisplayServer.GetName() == "headless" || !Ready) return;
        if (!_drawn || _halved != half)
        {
            double from = Core.RealClock.Now;
            (_drawn, _halved) = (true, half);
            var faces = Pictures(Enumerable.Range(0, RealBody.FacePictures).Select(i => "tex.face" + i).ToArray(), Image.Format.Rgb8, half);
            _mean = faces.Select(Cheeks).ToArray();
            _faces = Array(faces);
            _hair = Array(Pictures(_body!.HairNames.Select(n => "tex.hair." + n).ToArray(), Image.Format.La8, half));
            _brows = Array(Pictures(Enumerable.Range(0, 8).Select(i => "tex.brow" + i).ToArray(), Image.Format.L8, false));
            _lash = ImageTexture.CreateFromImage(Pictures(["tex.lash"], Image.Format.La8, false)[0]);
            _moves ??= MovesOf(_body);
            GD.Print($"[people] pictures in {(Core.RealClock.Now - from) * 1000.0:F0} ms, hair at {_hair?.GetWidth()} px");
        }
        m.SetShaderParameter(Faces, _faces!);
        m.SetShaderParameter(FaceMean, _mean);
        m.SetShaderParameter(Hair, _hair!);
        m.SetShaderParameter(Brows, _brows!);
        m.SetShaderParameter(Lash, _lash!);
        m.SetShaderParameter(Moves, _moves!);
    }

    private static Image[] Pictures(string[] names, Image.Format format, bool half)
    {
        var o = new Image[names.Length];
        Parallel.For(0, names.Length, i =>
        {
            var image = new Image();
            image.LoadWebpFromBuffer(_pack!.Bytes(names[i]));
            if (image.GetFormat() != format) image.Convert(format);
            if (half) image.Resize(image.GetWidth() / 2, image.GetHeight() / 2, Image.Interpolation.Bilinear);
            image.GenerateMipmaps();
            o[i] = image;
        });
        return o;
    }

    private static Texture2DArray? Array(Image[] images)
    {
        var array = new Texture2DArray();
        return array.CreateFromImages(new Godot.Collections.Array<Image>(images)) == Error.Ok ? array : null;
    }

    /// <summary>The colour of a face's cheeks, linear: the picture over it is what the figure's own skin is multiplied by.</summary>
    private static Vector3 Cheeks(Image face)
    {
        var sum = Vector3.Zero;
        int n = 0;
        foreach (float v in new[] { 0.40f, 0.62f })
            for (int y = -12; y <= 12; y += 3)
                for (int x = -12; x <= 12; x += 3)
                {
                    var c = face.GetPixel((int)(0.65f * face.GetWidth()) + x, (int)(v * face.GetHeight()) + y).SrgbToLinear();
                    sum += new Vector3(c.R, c.G, c.B);
                    n++;
                }
        return sum / n;
    }

    private static ImageTexture MovesOf(RealBody body)
    {
        int columns = body.Morphs.Count / RealBody.MorphRows;
        var data = new float[columns * RealBody.MorphRows * 4];
        for (int c = 0; c < columns; c++)
            for (int r = 0; r < RealBody.MorphRows; r++)
            {
                var v = body.Morphs[c * RealBody.MorphRows + r];
                int at = (r * columns + c) * 4;
                (data[at], data[at + 1], data[at + 2], data[at + 3]) = (v.X, v.Y, v.Z, 1f);
            }
        var bytes = new byte[data.Length * 4];
        Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
        return ImageTexture.CreateFromImage(Image.CreateFromData(columns, RealBody.MorphRows, false, Image.Format.Rgbaf, bytes));
    }
}

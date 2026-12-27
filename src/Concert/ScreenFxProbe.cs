using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;

namespace UnitSport.Concert;

/// <summary>
/// <c>--screenfxcheck</c> (#2597, windowed, <c>--world flat</c>; <c>tools/screenfxcheck.sh</c>): every screen effect drawn over a
/// test picture with a face, colour bars and hard edges. Each must compile, differ from the clean picture, not be one colour, be the
/// same when drawn again, and not flash (the whole picture or a quarter of it, more than three times a second, over two seconds at
/// 174 bpm, at variants 0.3 and 0.8). A picture a strobe flashes is shown clean, held effects too; what each effect would have made
/// of its swing is printed. Saves <c>test_output/2597/screens/sheet.png</c> (and <c>sizes.png</c>, the print effects at 256 and 1024 wide), and
/// says what the passes cost at 1024x576.
/// </summary>
public partial class ScreenFxProbe : Node3D
{
    public static bool Requested => CmdArgs.Has("--screenfxcheck");
    private const string Folder = "res://test_output/2597/screens";

    private int _failed;
    private readonly Dictionary<Vector2I, Image[]> _pictures = new();
    private ImageTexture _feed = null!;
    private Vector2I _feedSize;

    private void Check(bool ok, FormattableString what)
    {
        if (!ok) _failed++;
        GD.Print($"[screenfx] {(ok ? "ok  " : "FAIL")} {FormattableString.Invariant(what)}");
    }

    public override void _Ready() => _ = Run();

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task Run()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        System.IO.Directory.CreateDirectory(ProjectSettings.GlobalizePath(Folder));
        var size = new Vector2I(512, 288);
        var fx = new ScreenFxPipeline();
        AddChild(fx);
        var sheet = new List<(string, Image)> { ("clean", Picture(size, 0)) };
        var costs = new List<(string Name, double Gpu, double Cpu)>();
        var clean = Picture(size, 0);

        for (int i = 1; i < ScreenFx.Count; i++)
        {
            var e = (ScreenEffect)i;
            bool compiled = ScreenFxPipeline.ShaderOf(e).GetShaderUniformList().Count > 0;
            var first = await Draw(fx, e, size, 10.3f);
            bool history = fx.History;
            fx.Idle();
            var again = await Draw(fx, e, size, 10.3f);
            fx.Idle();
            var at = Difference(first, clean);
            var (mean, spread) = Spread(first);
            double same = Difference(first, again);
            Check(compiled && at > 0.015 && spread > 0.04 && mean is > 0.02 and < 0.97 && same < 0.004,
                $"{e}: compiled {compiled}, differs {at:F3}, mean {mean:F2}, spread {spread:F2}, drawn again {same:F4}{(history ? ", keeps earlier frames" : "")}");
            sheet.Add((e.ToString(), first));
        }
        fx.Step(_feed, size, default, 0f, "");
        Check(!fx.Busy && !fx.History, $"no effect on: nothing is held ({fx.Busy}, {fx.History})");

        await Flashes(fx, size);
        await Strobed(fx, size);
        await Sheet(sheet, 6, new Vector2I(320, 180), "sheet.png");

        var sizes = new List<(string, Image)>();
        foreach (var e in new[] { ScreenEffect.Halftone, ScreenEffect.Dither, ScreenEffect.PixelArt, ScreenEffect.Ascii, ScreenEffect.Hatching, ScreenEffect.Title })
            foreach (int wide in new[] { 256, 1024 })
            {
                var s = new Vector2I(wide, wide * 9 / 16);
                sizes.Add(($"{e} {wide}", await Draw(fx, e, s, 10.3f)));
                fx.Idle();
            }
        await Sheet(sizes, 2, new Vector2I(640, 360), "sizes.png");

        // the cost of each pass at the largest feed, on the frames it draws
        var big = new Vector2I(1024, 576);
        for (int i = 1; i < ScreenFx.Count; i++)
        {
            var e = (ScreenEffect)i;
            await Draw(fx, e, big, 10.3f);
            RenderingServer.ViewportSetMeasureRenderTime(fx.OutViewport, true);
            double gpu = 0, cpu = 0;
            for (int k = 0; k < 24; k++)
            {
                fx.Step(_feed, big, new ScreenFxFrame(e, 1f, 6f, 0.3f), 10.3f, "Title");
                await Frames(1);
                if (k < 4) continue;
                gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(fx.OutViewport) / 20.0;
                cpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(fx.OutViewport) / 20.0;
            }
            costs.Add((e.ToString(), gpu, cpu));
            fx.Idle();
        }
        costs.Sort((a, b) => b.Gpu.CompareTo(a.Gpu));
        for (int i = 0; i < 6; i++)
            GD.Print(FormattableString.Invariant($"[screenfx] cost at 1024x576: {costs[i].Name} gpu {costs[i].Gpu:F3} ms, cpu {costs[i].Cpu:F3} ms"));
        Check(costs[0].Gpu < 4.0, $"the heaviest pass takes {costs[0].Gpu:F2} ms of GPU");

        GD.Print($"[screenfx] RESULT: {(_failed == 0 ? "PASS" : $"FAIL ({_failed})")}, {ScreenFx.Count - 1} effects, pictures in test_output/2597/screens");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    /// <summary>One effect at full strength at <paramref name="beat"/>, after the quarter beats before it with the face moving across.</summary>
    private async Task<Image> Draw(ScreenFxPipeline fx, ScreenEffect e, Vector2I size, float beat)
    {
        Texture2D shown = null!;
        for (int q = -6; q <= 0; q++)
        {
            Feed(size, -q);
            shown = fx.Step(_feed, size, new ScreenFxFrame(e, 1f, 6f + q * 0.25f, 0.3f), beat + q * 0.25f, "Lia Morand \u00b7 Northern Line");
            await Frames(2);
        }
        shown = fx.Step(_feed, size, new ScreenFxFrame(e, 1f, 6f, 0.3f), beat, "Lia Morand \u00b7 Northern Line");
        await Frames(2);
        var image = shown.GetImage();
        image.Convert(Image.Format.Rgb8);
        return image;
    }

    // two seconds of each effect at 174 bpm on a still picture: what changes is the effect's own doing
    private async Task Flashes(ScreenFxPipeline fx, Vector2I size)
    {
        const float Bpm = 174f;
        const int Samples = 48;
        const float Second = 24f;
        Feed(size, 0);
        int worst = 0;
        string worstName = "none";
        for (int i = 1; i < ScreenFx.Count; i++)
        foreach (float variant in new[] { 0.3f, 0.8f })
        {
            var e = (ScreenEffect)i;
            var levels = new List<float[]>(Samples);
            for (int k = 0; k < Samples; k++)
            {
                float beat = 8f + k / Second * Bpm / 60f;
                var shown = fx.Step(_feed, size, new ScreenFxFrame(e, 1f, beat - 8f, variant), beat, "Title");
                await Frames(1);
                if (k == 0) continue;
                levels.Add(Regions(shown.GetImage()));
            }
            fx.Idle();
            int most = 0;
            for (int r = 0; r < levels[0].Length; r++) most = Math.Max(most, FlashesIn(levels, r, (int)Second));
            if (most > worst) (worst, worstName) = (most, $"{e} at {variant}");
            if (most > 3) Check(false, $"{e} at {variant}: {most} flashes in a second");
        }
        Check(worst <= 3, $"flashes in any second, whole picture or a quarter: {worst} at most ({worstName})");
    }

    // a picture the strobes light: every effect asked for by name gets the clean one, and nothing is held
    private async Task Strobed(ScreenFxPipeline fx, Vector2I size)
    {
        var lit = Picture(size, 0);
        var dark = (Image)lit.Duplicate();
        dark.AdjustBcs(0.3f, 1f, 1f);
        var (bright, dim) = (ImageTexture.CreateFromImage(lit), ImageTexture.CreateFromImage(dark));
        float clean = Regions((Image)lit.Duplicate())[0] - Regions((Image)dark.Duplicate())[0];
        bool allClean = true;
        float most = 0f;
        string mostName = "none";
        for (int i = 1; i < ScreenFx.Count; i++)
        {
            var e = (ScreenEffect)i;
            var held = new ScreenFxInput(10f, 7, ShowSection.Peak, Audio.Cd.SongFeel.Neutral, false, 0, 0f, float.PositiveInfinity,
                ScreenFxLevel.Full, ScreenFx.PickOf(e), false, Strobe: true);
            allClean &= fx.Step(bright, size, ScreenFx.At(held), 10f, "Title") == bright && !fx.Busy;
            // what it would have made of the flash: the picture's swing through it against the clean swing
            var swing = new float[2];
            for (int k = 0; k < 2; k++)
            {
                var feed = k == 0 ? bright : dim;
                Texture2D shown = feed;
                for (int n = 0; n < 2; n++)
                {
                    shown = fx.Step(feed, size, new ScreenFxFrame(e, 1f, 6f, 0.3f), 10.3f, "Title");
                    await Frames(2);
                }
                swing[k] = Regions(shown.GetImage())[0];
                fx.Idle();
            }
            float times = (swing[0] - swing[1]) / clean;
            if (MathF.Abs(times) > most) (most, mostName) = (MathF.Abs(times), e.ToString());
        }
        Check(allClean, $"under a strobe every held effect shows the clean picture and holds nothing");
        GD.Print(FormattableString.Invariant($"[screenfx] (not shown under a strobe) the flash's swing through an effect: up to {most:F2} times the clean one ({mostName})"));
    }

    /// <summary>Mean relative luminance of the picture and of its four quarters, then their saturated red shares.</summary>
    private static float[] Regions(Image image)
    {
        image.Convert(Image.Format.Rgb8);
        image.Resize(64, 36, Image.Interpolation.Bilinear);
        var v = new float[10];
        for (int y = 0; y < 36; y++)
            for (int x = 0; x < 64; x++)
            {
                var c = image.GetPixel(x, y);
                var lin = c.SrgbToLinear();
                float l = 0.2126f * lin.R + 0.7152f * lin.G + 0.0722f * lin.B;
                float red = c.R > 0.6f && c.R / Math.Max(0.001f, c.R + c.G + c.B) >= 0.8f ? 1f : 0f;
                int quarter = 1 + (y >= 18 ? 2 : 0) + (x >= 32 ? 1 : 0);
                v[0] += l / (64 * 36);
                v[quarter] += l / (32 * 18);
                v[5] += red / (64 * 36);
                v[5 + quarter] += red / (32 * 18);
            }
        return v;
    }

    // a flash is a swing of a tenth of full luminance (or of red over a quarter of the area) and back: the most pairs in any window
    private static int FlashesIn(List<float[]> levels, int region, int window)
    {
        float step = region < 5 ? 0.1f : 0.25f;
        var swings = new List<int>();
        float from = levels[0][region];
        int way = 0;
        for (int i = 1; i < levels.Count; i++)
        {
            float v = levels[i][region];
            if (way >= 0 && v - from <= -step) { way = -1; from = v; swings.Add(i); }
            else if (way <= 0 && v - from >= step) { way = 1; from = v; swings.Add(i); }
            else if (way > 0 && v > from || way < 0 && v < from) from = v;
        }
        int most = 0;
        for (int a = 0, b = 0; b < swings.Count; b++)
        {
            while (swings[b] - swings[a] >= window) a++;
            most = Math.Max(most, (b - a + 1) / 2);
        }
        return most;
    }

    private void Feed(Vector2I size, int shift)
    {
        var picture = Picture(size, shift);
        if (_feedSize == size) _feed.Update(picture);
        else
        {
            _feed = ImageTexture.CreateFromImage(picture);
            _feedSize = size;
        }
    }

    /// <summary>A stage as a camera might see it: a gradient, a singer's face and shoulders, colour bars, stripes. <paramref name="shift"/> moves the singer.</summary>
    private Image Picture(Vector2I size, int shift)
    {
        if (!_pictures.TryGetValue(size, out var made)) _pictures[size] = made = new Image[7];
        if (made[shift] != null) return made[shift];
        var image = Image.CreateEmpty(size.X, size.Y, false, Image.Format.Rgb8);
        for (int y = 0; y < size.Y; y++)
            for (int x = 0; x < size.X; x++)
                image.SetPixel(x, y, Pixel((x + 0.5f) / size.X, (y + 0.5f) / size.Y, shift * 0.035f));
        return made[shift] = image;
    }

    private static Color Pixel(float u, float v, float move)
    {
        float Disc(float cx, float cy, float rx, float ry) => MathF.Pow((u - cx) / rx, 2) + MathF.Pow((v - cy) / ry, 2);
        float x = 0.5f + move;
        var c = new Color(0.06f, 0.08f, 0.2f).Lerp(new Color(0.55f, 0.25f, 0.5f), v);
        // beams and a lit truss
        if (MathF.Abs(u - 0.18f - v * 0.12f) < 0.02f + v * 0.03f) c = c.Lerp(new Color(0.5f, 0.8f, 1f), 0.6f);
        if (MathF.Abs(u - 0.84f + v * 0.1f) < 0.02f + v * 0.03f) c = c.Lerp(new Color(1f, 0.75f, 0.35f), 0.6f);
        if (v < 0.07f && (int)(u * 32) % 2 == 0) c = new Color(0.9f, 0.9f, 0.95f);
        // colour bars bottom left, stripes bottom right
        if (v > 0.84f && u < 0.26f) c = Color.FromHsv((int)(u / 0.26f * 6) / 6f, 0.85f, 0.9f);
        if (v > 0.84f && u > 0.74f) c = (int)(u * 60) % 2 == 0 ? Colors.Black : Colors.White;
        // shoulders, neck, hair, face
        if (Disc(x, 1.04f, 0.2f, 0.34f) < 1f) c = new Color(0.85f, 0.2f, 0.25f);
        if (MathF.Abs(u - x) < 0.035f && v is > 0.55f and < 0.74f) c = new Color(0.8f, 0.56f, 0.42f);
        if (Disc(x, 0.38f, 0.15f, 0.29f) < 1f) c = new Color(0.2f, 0.11f, 0.06f);
        if (Disc(x, 0.44f, 0.11f, 0.22f) < 1f) c = new Color(0.93f, 0.69f, 0.53f).Darkened(Math.Max(0f, (u - x) * 1.6f));
        foreach (float side in new[] { -0.045f, 0.045f })
        {
            if (Disc(x + side, 0.4f, 0.025f, 0.028f) < 1f) c = Colors.White;
            if (Disc(x + side, 0.4f, 0.011f, 0.022f) < 1f) c = new Color(0.1f, 0.2f, 0.3f);
            if (MathF.Abs(u - x - side) < 0.03f && MathF.Abs(v - 0.34f) < 0.012f) c = new Color(0.18f, 0.09f, 0.05f);
        }
        if (MathF.Abs(u - x) < 0.008f && v is > 0.43f and < 0.51f) c = new Color(0.78f, 0.5f, 0.38f);
        if (Disc(x, 0.565f, 0.04f, 0.038f) < 1f) c = new Color(0.45f, 0.05f, 0.08f);
        // the mic
        if (Disc(x - 0.07f, 0.66f, 0.028f, 0.05f) < 1f) c = new Color(0.75f, 0.77f, 0.8f);
        if (MathF.Abs(u - (x - 0.07f) + (v - 0.66f) * 0.25f) < 0.01f && v > 0.7f) c = new Color(0.1f, 0.1f, 0.12f);
        return c;
    }

    private static double Difference(Image a, Image b)
    {
        var x = a.GetData();
        var y = b.GetData();
        if (x.Length != y.Length) return 1.0;
        long sum = 0;
        for (int i = 0; i < x.Length; i++) sum += Math.Abs(x[i] - y[i]);
        return sum / 255.0 / x.Length;
    }

    /// <summary>Mean brightness and how far brightness spreads about it.</summary>
    private static (double Mean, double Spread) Spread(Image image)
    {
        var d = image.GetData();
        double sum = 0, square = 0;
        int n = d.Length / 3;
        for (int i = 0; i + 2 < d.Length; i += 3)
        {
            double l = (0.299 * d[i] + 0.587 * d[i + 1] + 0.114 * d[i + 2]) / 255.0;
            sum += l;
            square += l * l;
        }
        double mean = sum / n;
        return (mean, Math.Sqrt(Math.Max(0, square / n - mean * mean)));
    }

    private async Task Sheet(List<(string Name, Image Image)> cells, int columns, Vector2I cell, string file)
    {
        var tall = new Vector2I(cell.X, cell.Y + 22);
        var port = new SubViewport
        {
            Size = new Vector2I(columns * tall.X, (cells.Count + columns - 1) / columns * tall.Y), Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        AddChild(port);
        port.AddChild(new ColorRect { Color = new Color(0.1f, 0.1f, 0.1f), Size = port.Size });
        for (int i = 0; i < cells.Count; i++)
        {
            var at = new Vector2(i % columns * tall.X, i / columns * tall.Y);
            port.AddChild(new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, Texture = ImageTexture.CreateFromImage(cells[i].Image), Position = at,
                Size = (Vector2)cell - new Vector2(4, 4), TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            });
            var name = new Label { Text = cells[i].Name, Position = at + new Vector2(6, cell.Y - 3) };
            name.AddThemeFontSizeOverride("font_size", 16);
            port.AddChild(name);
        }
        await Frames(3);
        port.GetTexture().GetImage().SavePng($"{Folder}/{file}");
        port.QueueFree();
    }
}

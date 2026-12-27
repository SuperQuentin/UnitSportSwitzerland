using Godot;
using UnitSport.Concert;
using UnitSport.Core;

namespace UnitSport.Avatar;

/// <summary>
/// <c>--stagesheet bounce,bpm</c>: the bounce on the beat at that tempo, standing and walking, without it and with it, on the
/// beat and half way to the next; the red line is the head at rest.
/// <c>--stagesheet moves[,first,count]</c> or <c>--stagesheet walk</c> (#2597), with <c>--avatars</c>: the lead's stage moves, a row each
/// at eight moments of two bars, or the footwork walking forwards, backwards, sideways and turned into a crossing, eight moments
/// over two steps; the microphone in the hand as on stage. Turn with <c>--view</c> (180 facing the camera, 90 side on).
/// </summary>
public partial class AvatarPreview
{
    /// <summary>A straight walk at a steady pace, for the sheet.</summary>
    private sealed class SheetWalk : IStageBlocking
    {
        public float Dx, Dz, Yaw, Step;
        public StageState At(double beat) => new((float)(Dx * Step * beat), (float)(Dz * Step * beat), Dx * Step * 2f, Dz * Step * 2f, Yaw,
            (float)(beat * 0.5 % 1.0), 2f, StageMove.Dance, 0f, 0f);
    }

    private void StageSheet(string spec)
    {
        var parts = spec.Split(',');
        if (parts[0] == "bounce")
        {
            BounceSheet(parts.Length > 1 && float.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out float t) ? t : 150f);
            return;
        }
        const int Cols = 8;
        const float Dx = 1.3f, Dy = 2.3f;
        float yaw = Mathf.Pi - Mathf.DegToRad(_viewDegrees);
        bool walk = parts[0] == "walk";
        var walks = new (string Name, float Dx, float Dz, float Yaw, float Step)[]
        {
            ("forwards", 0, 1, 0, 0.65f), ("backwards", 0, -1, 0, 0.45f), ("sideways", 1, 0, 0, 0.3f), ("crossing", 1, 0, 1.15f, 0.6f),
        };
        int total = walk ? walks.Length : (int)StageMove.Moonwalk;
        int first = parts.Length > 1 && int.TryParse(parts[1], out int f) ? Mathf.Clamp(f, 0, total - 1) : 0;
        int count = Mathf.Clamp(parts.Length > 2 && int.TryParse(parts[2], out int c) ? c : 4, 1, total - first);
        for (int row = 0; row < count; row++)
        {
            float y = (count - 1 - row) * Dy;
            var move = walk ? StageMove.Strut : (StageMove)(first + row + 1);
            AddChild(new Label3D
            {
                Text = walk ? walks[first + row].Name : move.ToString(), FontSize = 64, PixelSize = 0.005f, Position = new Vector3(-0.9f, y + 0.9f, 0),
                Modulate = Colors.Black, OutlineSize = 0, HorizontalAlignment = HorizontalAlignment.Right,
            });
            for (int col = 0; col < Cols; col++)
            {
                HumanMeshBuilder.StageStep? step = null;
                float beats = col * 1.0625f;
                if (walk)
                {
                    var w = walks[first + row];
                    var path = new SheetWalk { Dx = w.Dx, Dz = w.Dz, Yaw = w.Yaw, Step = w.Step };
                    beats = 4f + col * 0.25f;
                    step = HumanMeshBuilder.StageStep.From(StageFeet.At(path, beats, 1.0), path.At(beats)) with { Moving = 1f };
                }
                var figure = new SkinnedFigure
                {
                    MaterialOverride = HumanMeshBuilder.FigureMaterial(), Position = new Vector3(col * Dx, y, 0),
                };
                figure.Show(new FigureLook(HumanPalette.ForRider(row + 1), Grip: GripId.Microphone));
                int bar = (int)(beats / 4f);
                var dance = new DanceParams(Audio.Cd.MusicStyle.Pop, HumanMeshBuilder.StageMoveIndex(move), beats - Mathf.Floor(beats), beats / 4f - bar,
                    bar, 1f, Mic: 1f, MicAt: HumanMeshBuilder.MicAtFor(figure.Skin));
                figure.Rotation = new Vector3(0, yaw - HumanMeshBuilder.SpinYaw(dance) + (walk ? -walks[first + row].Yaw : 0f), 0);
                HumanMeshBuilder.PoseStride(figure, 0f, 0f, dance: dance, step: step);
                var mic = new MicModel { Transform = HumanMeshBuilder.MicNodeAt(HumanMeshBuilder.MountsFor(0f, 0f, dance: dance, step: step)) };
                figure.AddChild(mic);
                AddChild(figure);
                AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(1.0f, 0.02f, 0.5f) }, Position = new Vector3(col * Dx, y - 0.01f, 0),
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.35f, 0.35f, 0.4f) },
                });
            }
        }
        float wide = (Cols - 1) * Dx + 5.2f, h = count * Dy;
        var cam = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = Mathf.Max(h + 0.4f, wide * 9f / 16f + 0.2f),
            Position = new Vector3((Cols - 1) * Dx * 0.5f - 1.6f, (count - 1) * Dy * 0.5f + 0.95f, 14f),
        };
        AddChild(cam);
        cam.Current = true;
    }
    private void BounceSheet(float bpm)
    {
        const float Dx = 1.3f, Dy = 2.3f;
        float height = StageBounce.Height(bpm), yaw = Mathf.Pi - Mathf.DegToRad(_viewDegrees);
        var cols = new (string Name, float Bounce, float Beats)[]
        {
            ("before, on the beat", 0f, 4f), ("after, on the beat", height, 4f), ("before, between", 0f, 4.5f), ("after, between", 0f, 4.5f),
        };
        var path = new SheetWalk { Dz = 1, Step = 0.65f };
        for (int row = 0; row < 2; row++)
        {
            bool walk = row == 1;
            float y = (1 - row) * Dy;
            AddChild(new Label3D
            {
                Text = walk ? "walking" : "standing", FontSize = 64, PixelSize = 0.004f, Position = new Vector3(-0.7f, y + 0.9f, 0),
                Modulate = Colors.Black, OutlineSize = 0, HorizontalAlignment = HorizontalAlignment.Right,
            });
            for (int col = 0; col < cols.Length; col++)
            {
                var c = cols[col];
                HumanMeshBuilder.StageStep? step = walk ? HumanMeshBuilder.StageStep.From(StageFeet.At(path, c.Beats, 1.0), path.At(c.Beats)) with { Moving = 1f } : null;
                var figure = new SkinnedFigure { MaterialOverride = HumanMeshBuilder.FigureMaterial(), Position = new Vector3(col * Dx, y, 0), Rotation = new Vector3(0, yaw, 0) };
                figure.Show(new FigureLook(HumanPalette.ForRider(1), Grip: GripId.Microphone));
                int bar = (int)(c.Beats / 4f);
                var dance = new DanceParams(Audio.Cd.MusicStyle.Pop, HumanMeshBuilder.StageMoveIndex(walk ? StageMove.Strut : StageMove.HeadNodGroove),
                    c.Beats - Mathf.Floor(c.Beats), c.Beats / 4f - bar, bar, 1f, Mic: 1f, MicAt: HumanMeshBuilder.MicAtFor(figure.Skin), Bounce: c.Bounce);
                HumanMeshBuilder.PoseStride(figure, 0f, 0f, dance: dance, step: step);
                figure.AddChild(new MicModel { Transform = HumanMeshBuilder.MicNodeAt(HumanMeshBuilder.MountsFor(0f, 0f, dance: dance, step: step)) });
                AddChild(figure);
                foreach (var (size, at, colour) in new[]
                         {
                             (new Vector3(1.0f, 0.02f, 0.5f), new Vector3(col * Dx, y - 0.01f, 0), new Color(0.35f, 0.35f, 0.4f)),
                             (new Vector3(1.2f, 0.008f, 0.01f), new Vector3(col * Dx, y + 1.76f, -0.4f), new Color(0.8f, 0.1f, 0.1f)),
                         })
                    AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = at, MaterialOverride = new StandardMaterial3D { AlbedoColor = colour } });
                if (row == 0)
                    AddChild(new Label3D
                    {
                        Text = c.Name, FontSize = 40, PixelSize = 0.003f, Position = new Vector3(col * Dx, y + 2.1f, 0), Modulate = Colors.Black, OutlineSize = 0,
                    });
            }
        }
        AddChild(new Label3D
        {
            Text = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bpm:F0} bpm, {height * 100f:F1} cm"), FontSize = 64, PixelSize = 0.004f,
            Position = new Vector3(1.95f, 4.9f, 0), Modulate = Colors.Black, OutlineSize = 0,
        });
        var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 5.4f, Position = new Vector3(1.5f, 2.4f, 14f) };
        AddChild(cam);
        cam.Current = true;
    }
}

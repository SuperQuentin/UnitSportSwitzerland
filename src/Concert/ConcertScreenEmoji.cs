using System.Collections.Generic;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Avatar.Face;
using UnitSport.Core;

namespace UnitSport.Concert;

/// <summary>
/// The lyric emoji rising up one of the stage's screens (#2552, docs/notes/audio/lyric-mood.md), over whatever it
/// shows: a few quads flat on the wall, moved, clipped to it and faded by <c>shaders/concert/screen_emoji.gdshader</c>.
/// Born in fixed slots of the song's time (<see cref="EmojiRules.OnScreen"/>), an instance written when its slot comes
/// due: every client shows the same wall, after a seek or coming back too, with nothing on the wire.
/// </summary>
public partial class ConcertScreenEmoji : MultiMeshInstance3D
{
    private static readonly StringName UNow = "now", UGlyphs = "glyphs", UCount = "glyph_count", ULife = "life",
        UWall = "wall", USway = "sway", UTint = "tint";

    private readonly int _screen;
    private readonly Vector2 _wall;
    private readonly long[] _slot;
    private readonly float[] _born;
    private readonly EmojiRules.ScreenEmoji[] _emoji;
    private ShaderMaterial _material = null!;
    private LyricTimeline? _lyrics;
    private int _songId;
    private float _level, _bright = -1f;

    /// <summary>The <paramref name="screen"/>th of the rig's screens, <paramref name="wall"/> its size in m; the node at its centre, +Z to the audience.</summary>
    public ConcertScreenEmoji(int screen, Vector2 wall)
    {
        _screen = screen;
        _wall = wall;
        // two more than are ever in the air: the ones being born
        int n = EmojiRules.ScreenMax(Aspect) + 2;
        (_slot, _born, _emoji) = (new long[n], new float[n], new EmojiRules.ScreenEmoji[n]);
        Name = $"ScreenEmoji{screen}";
    }

    public ConcertScreenEmoji() : this(0, Vector2.One) { }

    private float Aspect => _wall.X / Math.Max(0.1f, _wall.Y);

    /// <summary>Which screen it is, its size, and the song's time it was last drawn at, for the probe.</summary>
    internal int Screen => _screen;
    internal Vector2 Wall => _wall;
    internal double SongT { get; private set; }

    public override void _Ready()
    {
        _material = Material(_wall);
        Multimesh = Quads(_slot.Length);
        Multimesh.CustomAabb = new Aabb(new Vector3(-_wall.X / 2, -_wall.Y / 2, -0.5f), new Vector3(_wall.X, _wall.Y, 1f));
        for (int i = 0; i < _slot.Length; i++) Multimesh.SetInstanceCustomData(i, Empty);
        MaterialOverride = _material;
        CastShadow = ShadowCastingSetting.Off;
        Visible = false;
    }

    private static readonly Color Empty = new(0f, -1000f, 0f, 0f);

    private static ShaderMaterial Material(Vector2 wall)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/concert/screen_emoji.gdshader") };
        m.SetShaderParameter(UGlyphs, HeadFxNode.Atlas);
        m.SetShaderParameter(UCount, (float)HeadFxNode.GlyphCount);
        m.SetShaderParameter(ULife, EmojiRules.ScreenLife);
        m.SetShaderParameter(UWall, wall);
        m.SetShaderParameter(USway, EmojiRules.ScreenSway);
        return m;
    }

    private static MultiMesh Quads(int count)
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = count,
        };
        for (int i = 0; i < count; i++) mm.SetInstanceTransform(i, Transform3D.Identity);
        return mm;
    }

    private static Color Data(in EmojiRules.ScreenEmoji e, float born) =>
        e.Size > 0f ? new Color((float)e.Glyph + e.Seed * 0.9f, born, e.X, e.Size) : Empty;

    /// <summary>
    /// One frame: <paramref name="songT"/> the song's time as heard (-1 between songs), <paramref name="level"/> the
    /// desk's, <paramref name="bright"/> the screen's dimmer under the strobe, <paramref name="camera"/> whether it shows
    /// the camera clip (new ones then keep to its outer thirds).
    /// </summary>
    public void Drive(CdInfo? song, double songT, float level, float bright, bool camera)
    {
        var lyrics = songT >= 0 && level > 0f ? song?.Lyrics : null;
        bool on = lyrics != null && bright > 0.05f;
        if (Visible != on) Visible = on;
        if (lyrics == null) _lyrics = null;
        if (!on) return;
        SongT = songT;
        if (lyrics != _lyrics || song!.Id != _songId || level != _level)
        {
            (_lyrics, _songId, _level) = (lyrics, song!.Id, level);
            Array.Fill(_slot, -1L);
            Array.Clear(_emoji);
            for (int i = 0; i < _slot.Length; i++) Multimesh.SetInstanceCustomData(i, Empty);
        }
        // the slots that could be in the air; one already written is left alone. A seek only changes which these are
        long last = (long)Math.Floor(songT / EmojiRules.ScreenPeriod(Aspect));
        Span<float> axes = stackalloc float[4];
        for (long k = Math.Max(0, last - _slot.Length + 1); k <= last; k++)
        {
            int i = (int)(k % _slot.Length);
            if (_slot[i] == k) continue;
            _slot[i] = k;
            double born = EmojiRules.ScreenBirth(_songId, _screen, k, Aspect);
            LyricMoodRuntime.Sample(song, born, axes);
            _born[i] = (float)born;
            _emoji[i] = EmojiRules.OnScreen(_songId, _screen, k, axes, level, Aspect, camera);
            Multimesh.SetInstanceCustomData(i, Data(_emoji[i], _born[i]));
        }
        _material.SetShaderParameter(UNow, (float)songT);
        if (MathF.Abs(bright - _bright) > 0.01f)
        {
            _bright = bright;
            _material.SetShaderParameter(UTint, new Color(bright, bright, bright));
        }
    }

    /// <summary>Those on the wall now, by slot, for the probe.</summary>
    internal List<(long Slot, EmojiRules.ScreenEmoji Emoji)> InAir()
    {
        var list = new List<(long, EmojiRules.ScreenEmoji)>();
        if (!Visible) return list;
        for (int i = 0; i < _slot.Length; i++)
        {
            float age = (float)SongT - _born[i];
            if (_emoji[i].Size > 0f && age >= 0f && age < EmojiRules.ScreenLife) list.Add((_slot[i], _emoji[i]));
        }
        list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return list;
    }

    /// <summary>A small wall with one of each, caught on their way up: for the model viewer.</summary>
    [Showcase("Concert", "Screen emoji")]
    private static Node3D Showcase()
    {
        var wall = new Vector2(4f, 2.2f);
        var mm = Quads(8);
        for (int i = 0; i < 8; i++)
        {
            var e = new EmojiRules.ScreenEmoji(EmojiRules.Glyph(i / 2, i % 2 == 0), (i - 3.5f) / 9f, 0.3f, 0f);
            // born before a clock that stands still: two rows' heights up the wall
            mm.SetInstanceCustomData(i, Data(e, -EmojiRules.ScreenLife * (i % 2 == 0 ? 0.35f : 0.65f)));
        }
        mm.CustomAabb = new Aabb(new Vector3(-wall.X / 2, -wall.Y / 2, -0.1f), new Vector3(wall.X, wall.Y, 0.2f));
        var root = new Node3D();
        // standing on the viewer's ground
        var up = new Vector3(0f, wall.Y / 2, 0f);
        root.AddChild(new MeshInstance3D
        {
            // a little back: --zfightcheck reads the quads without the shader that draws them proud
            Position = up + new Vector3(0f, 0f, -0.02f), Mesh = new QuadMesh { Size = wall },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.08f, 0.1f, 0.2f) },
        });
        var material = Material(wall);
        material.SetShaderParameter(UTint, Colors.White);
        root.AddChild(new MultiMeshInstance3D { Position = up, Multimesh = mm, MaterialOverride = material });
        return root;
    }
}

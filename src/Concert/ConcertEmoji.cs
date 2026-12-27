using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Avatar.Face;
using UnitSport.Core;

namespace UnitSport.Concert;

/// <summary>
/// Emoji rising from the crowd's heads for what the words sung lean to at that moment (#2552,
/// docs/notes/audio/lyric-mood.md): one MultiMesh of <see cref="EmojiRules.Pool"/> quads. One is spawned by writing
/// one instance; <c>shaders/concert/crowd_emoji.gdshader</c> billboards, raises and fades it off the time uniform,
/// the only thing set a frame. Cosmetic: each client picks its own heads. Under the crowd, so hidden with it.
/// </summary>
public partial class ConcertEmoji : MultiMeshInstance3D
{
    private static readonly StringName UNow = "now", UGlyphs = "glyphs", UCount = "glyph_count", ULife = "life";

    private readonly Vector3[] _heads;
    private readonly float[] _born = new float[EmojiRules.Pool];
    private readonly HeadGlyph[] _glyph = new HeadGlyph[EmojiRules.Pool];
    private readonly float[] _due = new float[4];
    private readonly Random _rng = new();
    private ShaderMaterial _material = null!;
    private float _clock, _latest = -1000f;
    private double _songT = -1;
    private int _next, _songId;

    /// <summary><paramref name="heads"/>: the top of everyone's head, in the crowd's frame.</summary>
    public ConcertEmoji(Vector3[] heads)
    {
        _heads = heads;
        Name = "Emoji";
    }

    public ConcertEmoji() : this(Array.Empty<Vector3>()) { }

    public override void _Ready()
    {
        _material = Material();
        Multimesh = Quads(EmojiRules.Pool);
        // the whole venue and above: never recomputed as instances are written
        Multimesh.CustomAabb = new Aabb(new Vector3(-400f, -20f, -400f), new Vector3(800f, 140f, 800f));
        MaterialOverride = _material;
        CastShadow = ShadowCastingSetting.Off;
        VisibilityRangeEnd = 700f;
        Styles.ZoomRanges.Track(this);
        Clear();
    }

    private static ShaderMaterial Material()
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/concert/crowd_emoji.gdshader") };
        m.SetShaderParameter(UGlyphs, HeadFxNode.Atlas);
        m.SetShaderParameter(UCount, (float)HeadFxNode.GlyphCount);
        m.SetShaderParameter(ULife, EmojiRules.LifeSeconds);
        return m;
    }

    private static MultiMesh Quads(int count) => new()
    {
        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
        Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = count,
    };

    /// <summary>
    /// One frame of the show: <paramref name="songT"/> the song's time as heard (-1 between songs), <paramref name="level"/>
    /// the desk's, <paramref name="eye"/> and <paramref name="look"/> the camera and its direction in the crowd's frame. A song change or a seek starts afresh.
    /// </summary>
    public void Drive(CdInfo? song, double songT, float level, Vector3 eye, Vector3 look, float dt)
    {
        _clock += dt;
        int id = song?.Id ?? 0;
        bool jumped = id != _songId || Math.Abs(songT - _songT - dt) > 0.5;
        (_songId, _songT) = (id, songT);
        bool on = song?.Lyrics != null && songT >= 0 && level > 0f;
        if ((jumped || !on) && _latest > -1000f) Clear();
        if (on)
        {
            Span<float> axes = stackalloc float[4];
            LyricMoodRuntime.Sample(song!, songT, axes);
            for (int a = 0; a < axes.Length; a++)
            {
                float rate = EmojiRules.Rate(axes[a], level);
                _due[a] = rate > 0f ? Math.Min(_due[a] + rate * dt, 3f) : 0f;
                for (; _due[a] >= 1f; _due[a] -= 1f) Spawn(EmojiRules.Glyph(a, axes[a] > 0f), eye, look);
            }
        }
        bool alive = _clock - _latest < EmojiRules.LifeSeconds;
        if (Visible != alive) Visible = alive;
        if (alive) _material.SetShaderParameter(UNow, _clock);
    }

    private void Spawn(HeadGlyph glyph, Vector3 eye, Vector3 look)
    {
        // the pool is a ring: the oldest still in the air means all are
        if (_clock - _born[_next] < EmojiRules.LifeSeconds) return;
        int head = EmojiRules.Pick(_heads, eye, look, _rng);
        if (head < 0) return;
        Multimesh.SetInstanceTransform(_next, new Transform3D(Basis.Identity, _heads[head]));
        Multimesh.SetInstanceCustomData(_next, new Color((float)glyph, _clock, _rng.NextSingle(), 0.85f + 0.3f * _rng.NextSingle()));
        (_born[_next], _glyph[_next], _latest) = (_clock, glyph, _clock);
        _next = (_next + 1) % EmojiRules.Pool;
    }

    private void Clear()
    {
        for (int i = 0; i < EmojiRules.Pool; i++)
        {
            _born[i] = -1000f;
            Multimesh.SetInstanceCustomData(i, new Color(0f, -1000f, 0f, 0f));
        }
        _latest = -1000f;
        _next = 0;
        Array.Clear(_due);
        Visible = false;
    }

    /// <summary>How many are in the air now, of one glyph or of all, for the probe.</summary>
    internal int InAir(HeadGlyph? glyph = null)
    {
        int n = 0;
        for (int i = 0; i < EmojiRules.Pool; i++)
            if (_clock - _born[i] < EmojiRules.LifeSeconds && (glyph == null || _glyph[i] == glyph)) n++;
        return n;
    }

    /// <summary>The eight the crowd can send, the + pole of each axis in front, half way up: for the model viewer.</summary>
    [Showcase("Concert", "Crowd emoji")]
    private static Node3D Showcase()
    {
        var mm = Quads(8);
        for (int i = 0; i < 8; i++)
        {
            // the shader draws each about 0.7 m over its instance: two rows of four between the floor and 1.4 m
            mm.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3((i / 2 - 1.5f) * 0.6f, i % 2 == 0 ? 0.35f : -0.35f, 0f)));
            // born 0.3 s before a clock that stands still: faded in, not yet leaving
            mm.SetInstanceCustomData(i, new Color((float)EmojiRules.Glyph(i / 2, i % 2 == 0), -0.3f, 0f, 1f));
        }
        mm.CustomAabb = new Aabb(new Vector3(-1.2f, 0f, -0.3f), new Vector3(2.4f, 1.4f, 0.6f));
        var root = new Node3D();
        root.AddChild(new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = Material() });
        return root;
    }
}

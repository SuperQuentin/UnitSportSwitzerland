using System.Diagnostics;
using Godot;
using UnitSport.Audio;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>
/// Somebody saying a line (#2564, <c>docs/notes/adventure/story-dialogue.md</c>): how much of the text shows now
/// (<see cref="Shown"/>, for a label's <c>VisibleCharacters</c>), the babble voice syllable by syllable from the speaker's head,
/// and the speaker's jaw. For the dialogue and for a cutscene's subtitles alike: <see cref="Say"/>, read <see cref="Shown"/>,
/// <see cref="Finish"/> to show the rest at once, <see cref="Release"/> when the scene ends. The line is planned and the voice's
/// syllables are made when the line starts; playing it allocates nothing per frame.
/// </summary>
public partial class StorySpeech : Node3D
{
    /// <summary>The voice comes from this far over the speaker's feet, metres.</summary>
    private const float MouthM = 1.5f;
    /// <summary>A syllable this late (a long frame) is dropped rather than played on top of the next, seconds.</summary>
    private const float LateSeconds = 0.15f;
    private const float NearDb = 2, FlatDb = -8;

    private static readonly Dictionary<string, AudioStreamWav[]> Banks = new(StringComparer.Ordinal);

    private readonly Func<Node3D?> _you;
    private readonly HashSet<string> _pinned = new(StringComparer.Ordinal);
    // two voices in turn: a syllable's tail is not cut by the next
    private readonly AudioStreamPlayer3D[] _near = new AudioStreamPlayer3D[2];
    private readonly AudioStreamPlayer[] _flat = new AudioStreamPlayer[2];
    private readonly FaceAnimator _face = new();

    private BabbleLine? _line;
    private AudioStreamWav[]? _bank;
    private Node3D? _speaker;
    private SkinnedFigure? _figure;
    private double _from;
    private int _next, _turn;
    private float _jaw;

    /// <param name="you">The body of the scene's own player (the host's), who says the lines of <see cref="StoryScene.You"/>.</param>
    public StorySpeech(Func<Node3D?> you)
    {
        _you = you;
        Name = "StorySpeech";
    }

    public StorySpeech() : this(() => null) { }

    /// <summary>How many letters of the line show now.</summary>
    public int Shown { get; private set; }
    /// <summary>The whole line stands.</summary>
    public bool Finished => _line == null || Shown >= _line.LetterAt.Length;
    /// <summary>How long the line on now takes to say.</summary>
    public float Seconds => _line?.Seconds ?? 0;
    /// <summary>Syllables sounded since the start (checks).</summary>
    public int Syllables { get; private set; }
    /// <summary>The last line's syllables came from its speaker's place, not flat (checks).</summary>
    public bool Placed { get; private set; }

    public override void _Ready()
    {
        SfxBus.Ensure();
        for (int i = 0; i < 2; i++)
        {
            AddChild(_near[i] = new AudioStreamPlayer3D { Name = "Near" + i, Bus = SfxBus.Name, UnitSize = 5, MaxDistance = 60, VolumeDb = NearDb });
            AddChild(_flat[i] = new AudioStreamPlayer { Name = "Flat" + i, Bus = SfxBus.Name, VolumeDb = FlatDb });
        }
        SetProcess(false);
    }

    public override void _ExitTree() => Release();

    /// <summary>
    /// Starts a line by a cast member, the player (<see cref="StoryScene.You"/>) or a narrator (empty: typed, silent). A speaker
    /// not in this player's phase (on the phone, off the map) is heard flat, without a place.
    /// </summary>
    /// <param name="flat">Heard without a place even when the speaker stands somewhere near: on the phone.</param>
    public void Say(string speaker, string text, bool flat = false)
    {
        Quiet();
        var voice = StoryVoices.Of(speaker);
        _line = BabbleLine.Plan(text, voice);
        _bank = voice != null ? BankOf(voice) : null;
        _speaker = flat ? null : speaker == StoryScene.You ? _you() : voice != null ? CastNode(speaker) : null;
        _figure = _speaker?.GetNodeOrNull<SkinnedFigure>("Figure");
        _face.Reset();
        _from = GameClock.Now;
        _next = 0;
        _jaw = 0;
        Shown = 0;
        Placed = _speaker != null;
        SetProcess(true);
    }

    /// <summary>The rest of the line at once, and the voice stops.</summary>
    public void Finish()
    {
        if (_line == null) return;
        Shown = _line.LetterAt.Length;
        _next = _line.Syllables.Length;
    }

    /// <summary>The scene is over: silence, the last speaker's mouth shut, the cast drawn by distance again.</summary>
    public void Release()
    {
        Quiet();
        _line = null;
        foreach (string cast in _pinned) StoryActors.Instance?.Release(cast);
        _pinned.Clear();
        SetProcess(false);
    }

    private Node3D? CastNode(string cast)
    {
        if (StoryActors.Instance is not { } actors) return null;
        _pinned.Add(cast);
        return actors.NodeOf(cast);
    }

    private void Quiet()
    {
        if (_figure != null && IsInstanceValid(_figure)) FaceAnimator.Apply(_figure, FaceState.Neutral);
        _figure = null;
        _speaker = null;
    }

    public override void _Process(double delta)
    {
        if (_line is not { } line) return;
        float t = (float)(GameClock.Now - _from);
        while (Shown < line.LetterAt.Length && line.LetterAt[Shown] <= t) Shown++;
        while (_next < line.Syllables.Length && line.Syllables[_next].Letter < Shown)
        {
            var y = line.Syllables[_next++];
            if (t - line.LetterAt[y.Letter] < LateSeconds) Sound(y);
        }
        MoveJaw((float)delta);
    }

    private void Sound(in BabbleSyllable y)
    {
        if (_bank == null) return;
        Syllables++;
        _jaw = y.Vowel switch { BabbleVowel.A => 0.7f, BabbleVowel.O => 0.55f, BabbleVowel.E => 0.45f, BabbleVowel.U => 0.3f, _ => 0.25f };
        _turn ^= 1;
        float gain = Mathf.LinearToDb(y.Gain);
        var wave = _bank[(int)y.Vowel * BabbleSynth.Onsets + (int)y.Onset];
        if (_speaker != null && IsInstanceValid(_speaker) && _speaker.IsInsideTree())
        {
            var p = _near[_turn];
            p.GlobalPosition = _speaker.GlobalPosition + new Vector3(0, MouthM, 0);
            p.Stream = wave;
            p.PitchScale = y.Pitch;
            p.VolumeDb = NearDb + gain;
            p.Play();
        }
        else
        {
            var p = _flat[_turn];
            p.Stream = wave;
            p.PitchScale = y.Pitch;
            p.VolumeDb = FlatDb + gain;
            p.Play();
        }
    }

    /// <summary>The jaw opens on each syllable and falls shut; the face is stepped only while there is something to say.</summary>
    private void MoveJaw(float dt)
    {
        if (_figure == null || !IsInstanceValid(_figure))
        {
            if (Finished) SetProcess(false);
            return;
        }
        _jaw *= Mathf.Exp(-11f * dt);
        var face = FaceState.Neutral;
        face.Jaw = _jaw;
        _face.Step(_figure, face, null, dt, ease: FaceAnimator.LipEase);
        if (Finished && _jaw < 0.01f) SetProcess(false);
    }

    /// <summary>A voice's syllables as streams, made at its first line and kept.</summary>
    private static AudioStreamWav[] BankOf(BabbleVoice voice)
    {
        if (Banks.TryGetValue(voice.Id, out var b)) return b;
        long t0 = Stopwatch.GetTimestamp();
        b = new AudioStreamWav[BabbleSynth.Vowels * BabbleSynth.Onsets];
        for (int i = 0; i < b.Length; i++)
            b[i] = Dsp.Encode(BabbleSynth.Syllable(voice, (BabbleVowel)(i / BabbleSynth.Onsets), (BabbleOnset)(i % BabbleSynth.Onsets), Dsp.Rate));
        GD.Print($"[story] the voice of {voice.Id}: {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F1} ms");
        return Banks[voice.Id] = b;
    }

    /// <summary>Each cast voice saying the same words, in the sound player.</summary>
    [SoundShowcase("Story voices")]
    private static IEnumerable<(string, string, Func<float[]>)> Voices() =>
        StoryVoices.All.Select(v => ("Story voices", $"{StoryCast.Get(v.Id)?.Name ?? "The newcomer"}: {v.Sounds}",
            (Func<float[]>)(() => BabbleSynth.Say(v, "Grüezi! So, you found it. What does the ice give back?", Dsp.Rate))));
}

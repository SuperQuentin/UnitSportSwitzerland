using Godot;
using UnitSport.Audio;

namespace UnitSport.Birds;

/// <summary>The coots' dance tune (#3290): an original eight-second chip loop, four bars at 120 bpm (<see cref="CootDance.Beat"/>).</summary>
public static class CootTune
{
    private const float Bpm = 60f / CootDance.Beat;

    public static AudioStreamWav Tune => _tune ??= Build();
    private static AudioStreamWav? _tune;

    /// <summary>The same loop with its tune an octave up, for the soloist (<see cref="CootDance.SoloStart"/>).</summary>
    public static AudioStreamWav Solo => _solo ??= Build(12);
    private static AudioStreamWav? _solo;

    private static AudioStreamWav Build(int up = 0)
    {
        // (MIDI note, beats): a bouncing tune over an oom-pah bass; -1 rests
        float[] lead =
        {
            72, .5f, 76, .5f, 79, .5f, 76, .5f, 81, 1, 79, 1,
            77, .5f, 77, .5f, 74, .5f, 77, .5f, 76, 1, 72, 1,
            72, .5f, 76, .5f, 79, .5f, 84, .5f, 83, .75f, 81, .25f, 79, 1,
            74, .5f, 79, .5f, 77, .5f, 74, .5f, 72, 1.5f, -1, .5f,
        };
        float[] bass =
        {
            48, .5f, 55, .5f, 48, .5f, 55, .5f, 53, .5f, 60, .5f, 48, .5f, 55, .5f,
            53, .5f, 60, .5f, 43, .5f, 50, .5f, 48, .5f, 55, .5f, 48, .5f, 55, .5f,
            48, .5f, 55, .5f, 48, .5f, 55, .5f, 43, .5f, 50, .5f, 43, .5f, 50, .5f,
            43, .5f, 50, .5f, 43, .5f, 50, .5f, 48, .5f, 55, .5f, 48, .5f, -1, .5f,
        };
        for (int i = 0; i < lead.Length; i += 2)
            if (lead[i] >= 0) lead[i] += up;
        var mix = ChipTune.Render(Notes(lead), Notes(bass), Bpm);
        // cut the renderer's tail: the loop is exactly its sixteen beats
        Array.Resize(ref mix, (int)(16 * CootDance.Beat * Dsp.Rate));
        return Dsp.LoopWav(Dsp.Pcm16(Dsp.Normalise(mix, 0.6f)), stereo: false, Dsp.Rate);
    }

    private static ChipTune.Note[] Notes(float[] pairs)
    {
        var notes = new ChipTune.Note[pairs.Length / 2];
        for (int i = 0; i < notes.Length; i++) notes[i] = ChipTune.N((int)pairs[i * 2], pairs[i * 2 + 1]);
        return notes;
    }
}

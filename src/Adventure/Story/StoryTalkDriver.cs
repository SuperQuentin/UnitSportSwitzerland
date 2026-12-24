using System.Threading.Tasks;
using Godot;
using UnitSport.Core;

namespace UnitSport.Adventure.Story;

/// <summary>Plays the dialogue the way a player does (the checks: <see cref="StoryCheck"/>, <see cref="StoryNetProbe"/>): goes on through the lines, answers with the rows given.</summary>
internal static class StoryTalkDriver
{
    private static StoryDialogue Panel => StoryDialogue.Instance!;

    /// <summary>Goes on until the answers are open (true), or the talk is over (false) or <paramref name="seconds"/> are up (false).</summary>
    public static async Task<bool> ToQuestion(Node host, double seconds = 20)
    {
        double end = GameClock.Now + seconds;
        while (GameClock.Now < end && !Panel.Leads) await Frame(host);
        while (GameClock.Now < end && Panel.Leads)
        {
            if (Panel.AnswersOpen) return true;
            Panel.Advance();
            await Frame(host);
        }
        return false;
    }

    /// <summary>Plays a talk to its end, answering each question with the next row; true when it closed in time with every row used.</summary>
    public static async Task<bool> Play(Node host, params int[] rows)
    {
        int at = 0;
        while (await ToQuestion(host))
        {
            if (at >= rows.Length || !Panel.PickRow(rows[at++])) return false;
            await Frame(host);
            if (!Panel.Leads) break;
        }
        return !Panel.Leads && at == rows.Length;
    }

    private static async Task Frame(Node host) => await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame);
}

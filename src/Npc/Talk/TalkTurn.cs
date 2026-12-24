using System;
using System.Collections.Generic;

namespace UnitSport.Npc.Talk;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/conversations.md).

/// <summary>Who wrote a turn: the answer to "where did this line come from", for the log and the checks.</summary>
public enum TalkBy { Written, ServerModel, PlayerModel, News }

/// <summary>
/// One turn of a conversation (#2345): what the NPC says, the question it asks, and three answers the player can pick. The three are
/// three attitudes, in this order: <see cref="Attitude.Warm"/>, <see cref="Attitude.Curious"/>, <see cref="Attitude.Curt"/>.
/// <see cref="Ends"/>: the NPC closes the conversation; the answers are ways to say goodbye. <see cref="MoreAt"/> is the answer that asks
/// for the checked news line (<see cref="More"/>), -1 for none.
/// </summary>
public sealed record TalkTurn(string Line, string Question, IReadOnlyList<string> Options)
{
    public TalkBy By { get; init; } = TalkBy.Written;
    public bool Ends { get; init; }
    public int MoreAt { get; init; } = -1;
    /// <summary>The checked line a news lead-in leads to when the player picks <see cref="MoreAt"/>.</summary>
    public string More { get; init; } = "";
    /// <summary>The news item this turn brought up (its fact id), "" for none.</summary>
    public string NewsId { get; init; } = "";
    /// <summary>The beat of the written small talk this turn used, so it is not used again at once.</summary>
    public string Beat { get; init; } = "";
    /// <summary>The topic of the question, for the next written turn to carry on or change.</summary>
    public string Topic { get; init; } = "";
    /// <summary>What a model turn was about ("job", "topic:...", "goal", "home", "place", "" unknown), for a written stand-in to stay on it.</summary>
    public string Subject { get; init; } = "";
    /// <summary>The line as a model may read it back, when that is not <see cref="Line"/> (a news remark whose place holds a figure); "" for the line.</summary>
    public string Told { get; init; } = "";
}

public enum Attitude { Warm = 0, Curious = 1, Curt = 2 }

/// <summary>The limits of a turn's text: what a validator accepts, whoever wrote it.</summary>
public static class TalkLimits
{
    public const int Options = 3;
    public const int LineChars = 240, QuestionChars = 140, OptionChars = 80;
    public const int LineWords = 45, QuestionWords = 25, OptionWords = 16;
    /// <summary>A reply (the JSON) over this is not read at all.</summary>
    public const int ReplyChars = 2000;
    /// <summary>A conversation ends with the NPC's closing turn after this many turns.</summary>
    public const int MaxTurns = 6;
}

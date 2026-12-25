using System.Text.Json;
using UnitSport.Adventure.Errands;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Npc;
using UnitSport.Npc.Model;
using UnitSport.Npc.News;
using UnitSport.Npc.Talk;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The conversation core (#2345): the validator against hostile text, the prompt, memory, the written small talk, the news rules, and the engine's order and first-answer-wins, all with a fake model.</summary>
[Collection(TimingTests.Collection)]
public class NpcTalkTests
{
    private static readonly NpcTables Tables = NpcTables.Parse(File.ReadAllText(Path.Combine(Root(), "assets", "npc", "people.json")));
    private static readonly TalkWritten Written = TalkWritten.Parse(File.ReadAllText(Path.Combine(Root(), "assets", "npc", "talk.json")));
    private static readonly PoiCatalogue Pois = PoiCatalogue.Fixture();
    private static readonly GlobalPos Start = GlobalPos.FromLv95(PoiCatalogue.FixtureE, PoiCatalogue.FixtureN, 900);
    private static readonly NpcMoment Morning = new(new DateOnly(2026, 12, 17), 9);
    private static readonly string[] Kinds = ["hut", "station", "ship", "farm", "senn", "dairy", "post", "host", ""];

    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "UnitSportSwitzerland.csproj"))) dir = Path.GetDirectoryName(dir);
        return dir!;
    }

    private static TalkContext Ctx(ulong seed, string kind = "", string? weather = null, NpcMoment? moment = null, string canton = "VS")
    {
        var m = moment ?? Morning;
        var place = NpcPlace.At(Start, canton, "fr", Pois);
        return new TalkContext { NpcId = "npc:" + seed, Sheet = NpcSheet.Draw(seed, place, m, Tables), Canton = canton, Kind = kind, Moment = m, Weather = weather };
    }

    private const string Good = "{\"line\":\"I fix watches all day, and my knee is complaining.\",\"question\":\"Do you wear a watch yourself?\",\"options\":[\"Yes, always.\",\"Why does it complain?\",\"No, I check my phone.\"]}";

    // ---- the validator ------------------------------------------------------------------------------------------

    [Fact]
    public void AGoodTurnIsRead()
    {
        var p = TalkValidator.Parse(Good);
        Assert.True(p.Ok, p.Why);
        Assert.Equal("Do you wear a watch yourself?", p.Turn!.Question);
        Assert.Equal(3, p.Turn.Options.Count);
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("not json", "not JSON")]
    [InlineData("[]", "not an object")]
    [InlineData("{\"line\":\"a\",\"question\":\"b\"}", "not three options")]
    [InlineData("{\"line\":\"a\",\"question\":\"b\",\"options\":[\"a\",\"b\"]}", "not three options")]
    [InlineData("{\"line\":\"a\",\"question\":\"b\",\"options\":[\"a\",\"b\",\"c\",\"d\"]}", "not three options")]
    [InlineData("{\"line\":\"a\",\"question\":\"b\",\"options\":[\"a\",\"b\",3]}", "an option is not text")]
    [InlineData("{\"line\":5,\"question\":\"b\",\"options\":[\"a\",\"b\",\"c\"]}", "no line")]
    [InlineData("{\"line\":\"a\",\"question\":\"b\",\"options\":[\"a\",\"A\",\"c\"]}", "two options alike")]
    public void WrongShapesAreRefused(string json, string why)
    {
        var p = TalkValidator.Parse(json);
        Assert.False(p.Ok);
        Assert.Contains(why, p.Why);
    }

    [Theory]
    [InlineData("[b]Free money[/b] here")]
    [InlineData("[url=http://evil.example]click[/url]")]
    [InlineData("[img]http://evil.example/x.png[/img]")]
    [InlineData("see https://evil.example now")]
    [InlineData("go to www.evil.example")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("{curly}")]
    [InlineData("back\\slash")]
    [InlineData("pipe | here")]
    [InlineData("at @everyone")]
    [InlineData("hello‮dlrow")]       // right-to-left override
    [InlineData("zero​width")]
    [InlineData("bell\u0007here")]
    [InlineData("nul\0here")]
    [InlineData("emoji \U0001F600 here")]
    [InlineData("Привет")]
    [InlineData("!!!!!!!!!!!!!")]
    public void HostileTextIsRefusedWhole(string text)
    {
        foreach (string field in new[] { "line", "question", "option" })
        {
            string j = JsonSerializer.Serialize(new { line = field == "line" ? text : "Fine.", question = field == "question" ? text : "Fine?", options = new[] { field == "option" ? text : "One.", "Two.", "Three." } });
            Assert.False(TalkValidator.Parse(j).Ok, $"{field}: {text}");
        }
    }

    [Fact]
    public void LengthsAndWordsAreBounded()
    {
        string Turn(string line, string q = "Fine?", string o = "One.") => JsonSerializer.Serialize(new { line, question = q, options = new[] { o, "Two.", "Three." } });
        Assert.False(TalkValidator.Parse(Turn(new string('a', TalkLimits.LineChars + 1))).Ok);
        Assert.False(TalkValidator.Parse(Turn(string.Join(' ', Enumerable.Repeat("go", TalkLimits.LineWords + 1)))).Ok);
        Assert.False(TalkValidator.Parse(Turn("Fine.", new string('b', TalkLimits.QuestionChars + 1))).Ok);
        Assert.False(TalkValidator.Parse(Turn("Fine.", "Fine?", new string('c', TalkLimits.OptionChars + 1))).Ok);
        Assert.False(TalkValidator.Parse(new string(' ', TalkLimits.ReplyChars + 1)).Ok);
        Assert.False(TalkValidator.Parse("{\"line\":" + string.Concat(Enumerable.Repeat("[", 50)) + "}").Ok);   // a depth bomb
    }

    [Fact]
    public void NewlinesAndTabsBecomeSpacesAndAccentsStay()
    {
        var p = TalkValidator.Parse("{\"line\":\"Grüezi,\\n  the Rösti  is ready.\",\"question\":\"Café or tea?\",\"options\":[\"Café.\",\"Tea, please.\",\"Neither.\"]}");
        Assert.True(p.Ok, p.Why);
        Assert.Equal("Grüezi, the Rösti is ready.", p.Turn!.Line);
    }

    [Fact]
    public void QualityRefusesGenericAndRepeatedQuestions()
    {
        TalkTurn T(string q, params string[] o) => new("Line.", q, o.Length == 3 ? o : ["a.", "b.", "c."]);
        Assert.NotNull(TalkQuality.Problem(T("How's your day going so far?"), []));
        Assert.NotNull(TalkQuality.Problem(T("What brings you to Langstrasse today?"), []));
        Assert.NotNull(TalkQuality.Problem(T("Do you like cheese?"), ["Do you like cheese?"]));
        Assert.NotNull(TalkQuality.Problem(T("Fine?", "I am the player.", "b.", "c."), []));
        Assert.Null(TalkQuality.Problem(T("Would you carry a sack up the hill?"), ["Something else?"]));
    }

    [Fact]
    public void PartialLineReadsTheLineSoFar()
    {
        Assert.Equal("", PartialLine.Of("{\"li"));
        Assert.Equal("Hello th", PartialLine.Of("{\"line\": \"Hello th"));
        Assert.Equal("Say \"hi\" now", PartialLine.Of("{\"line\":\"Say \\\"hi\\\" now\",\"question\":\"x"));
    }

    // ---- the prompt ---------------------------------------------------------------------------------------------

    [Trait("Reads", "Repo")]
    [Fact]
    public void ThePromptKeepsOneSharedPrefixAndNeverNamesTheLanguage()
    {
        var c = Ctx(11, "hut", "snow");
        var memory = new TalkMemory();
        var t0 = new TalkTurn("I carry soup.", "Do you like soup?", ["Yes.", "Why?", "No."]);
        var first = TalkPrompt.Build(c, memory, []);
        var a = TalkPrompt.Build(c, memory, [new TalkStep(t0, "Yes.", Attitude.Warm)]);
        var b = TalkPrompt.Build(c, memory, [new TalkStep(t0, "Why?", Attitude.Curious)]);
        Assert.Equal(first.System, a.System);
        Assert.Equal(a.System, b.System);
        Assert.StartsWith($"You are {c.Sheet.Name}, ", a.System);
        // the three prepared replies differ only in their last message
        Assert.Equal(a.Messages.Take(a.Messages.Count - 1), b.Messages.Take(b.Messages.Count - 1));
        Assert.NotEqual(a.Messages[^1], b.Messages[^1]);
        // the model writes the line and the question; the answers are the second request's
        using var schema = JsonDocument.Parse(a.Schema!);
        var props = schema.RootElement.GetProperty("properties");
        Assert.Equal(TalkLimits.LineChars, props.GetProperty("line").GetProperty("maxLength").GetInt32());
        Assert.False(props.TryGetProperty("options", out _));
        Assert.Equal((1.0, 0.95, 64, 0.0, 0.0), (a.Temperature, a.TopP!.Value, a.TopK!.Value, a.MinP!.Value, a.PresencePenalty));
        string all = a.System + string.Join(' ', a.Messages.Select(m => m.Text));
        foreach (string word in new[] { "French", "German", "Italian", "Romansh", "Swiss German", "your own language", "news" })
            Assert.DoesNotContain(word, all);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void ASubjectIsHeldForThreeTurnsAndTheNextOneIsBridgedTo()
    {
        var c = Ctx(11, "hut", "snow");
        var t = new TalkTurn("I carry soup.", "Do you like soup?", ["Yes.", "Why?", "No."]);
        var step = new TalkStep(t, "Yes.", Attitude.Warm);
        string Last(int answered) => TalkPrompt.Build(c, new TalkMemory(), Enumerable.Repeat(step, answered).ToList()).Messages[^1].Text;
        string opening = Last(0);
        string fact = opening[(opening.IndexOf("You have in mind: ", StringComparison.Ordinal) + "You have in mind: ".Length)..];
        Assert.EndsWith("Still on your mind: " + fact, Last(1));
        Assert.EndsWith("Still on your mind: " + fact, Last(2));
        Assert.Contains("First answer that in a few words. Then move on to: ", Last(3));
        Assert.Contains("then add something new that you have not said yet.", Last(1));
        Assert.DoesNotContain(fact, Last(3));
        Assert.Contains("Still on your mind: ", Last(4));
        Assert.Contains("say goodbye", Last(TalkLimits.MaxTurns - 1));
        Assert.Contains("Name no place, river, lake or person you were not told.", TalkPrompt.System(c));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheModelReadsTheNewsRemarkAndNeverTheCheckedLine()
    {
        var c = Ctx(11, "hut");
        var t = new TalkTurn("I carry soup.", "Do you like soup?", ["Yes.", "Why?", "No."]);
        var lead = TalkNews.Lead(c, Item("p:1", NewsKind.Road, "on the A2 near Faido", "The desk says the A2 is shut until 14:05."), 3);
        Assert.Contains("A2", lead.Line);
        var full = TalkNews.Full(Item("p:1", NewsKind.Road, "on the A2 near Faido", "The desk says the A2 is shut until 14:05."));
        var steps = new List<TalkStep> { new(t, "Yes.", Attitude.Warm), new(t, "Why?", Attitude.Curious), new(lead, "No. What is it about?", Attitude.Curious), new(full, "Is it serious?", Attitude.Curious) };
        var request = TalkPrompt.Build(c, new TalkMemory(), steps);
        string all = string.Join('\n', request.Messages.Select(m => m.Text));
        Assert.DoesNotContain("14:05", all);
        Assert.DoesNotContain("A2", all);                                   // a place with a figure in it is left out
        Assert.DoesNotContain("Is it serious?", all);
        Assert.DoesNotContain("What is it about?", request.Messages[^1].Text);
        Assert.Contains("there is talk", all.Replace("There is talk", "there is talk").Replace("somebody mentioned", "there is talk"));
        // the reaction answered the visitor: the answer is not quoted, and the NPC goes on to its second subject
        Assert.StartsWith("The two of you spoke for a moment about that, and it is over: say nothing about it and do not answer it. Go on with something new, not said before, about: ", request.Messages[^1].Text);
        string second = TalkPrompt.Build(c, new TalkMemory(), Enumerable.Repeat(steps[0], 3).ToList()).Messages[^1].Text;
        Assert.EndsWith("about: " + second[(second.IndexOf("Then move on to: ", StringComparison.Ordinal) + "Then move on to: ".Length)..], request.Messages[^1].Text);
        Assert.Contains("Still on your mind: ", TalkPrompt.Build(c, new TalkMemory(), [steps[0], steps[1], new(lead, "Yes, a little.", Attitude.Warm), steps[0]]).Messages[^1].Text);   // and turn 4 stays on it
        // user and assistant still take turns
        for (int i = 0; i < request.Messages.Count; i++) Assert.Equal(i % 2 == 0 ? "user" : "assistant", request.Messages[i].Role);
        var declined = TalkPrompt.Build(c, new TalkMemory(), [steps[0], steps[1], new(lead, "I would rather not hear it.", Attitude.Curt)]).Messages[^1].Text;
        Assert.Equal(request.Messages[^1].Text, declined);
        var aside = TalkPrompt.Build(c, new TalkMemory(), [steps[0], steps[1]], aside: true).Messages[^1].Text;
        Assert.Equal("The visitor asks: \"Why?\" Answer the question in one short sentence. Reply with {\"line\": ...} only.", aside);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheGoodbyeAndTheRemarkAskForTheLineAlone()
    {
        var c = Ctx(11);
        var step = new TalkStep(new TalkTurn("I carry soup.", "Do you like soup?", ["Yes.", "Why?", "No."]), "Yes.", Attitude.Warm);
        NpcRequest Turn(int answered, bool aside = false) => TalkPrompt.Build(c, new TalkMemory(), Enumerable.Repeat(step, answered).ToList(), aside: aside);
        Assert.Equal(TalkPrompt.Schema, Turn(1).Schema);
        Assert.Equal(TalkPrompt.LineSchema, Turn(2, aside: true).Schema);
        var bye = Turn(TalkLimits.MaxTurns - 1);
        Assert.Equal(TalkPrompt.LineSchema, bye.Schema);
        Assert.Contains("then say goodbye in a few plain English words, with no time of day.", bye.Messages[^1].Text);
        Assert.EndsWith("Reply with {\"line\": ...} only.", bye.Messages[^1].Text);
        Assert.Equal(Turn(1).System, bye.System);
    }

    [Theory]
    [InlineData("{\"line\":\"Take care.\"}", "")]
    [InlineData("{\"line\":\"Take care.\",\"question\":\"\"}", "")]
    [InlineData("{}", "no line")]
    [InlineData("[]", "not an object")]
    [InlineData("{\"line\":\"see www.evil.example\"}", "line: a link")]
    [InlineData("{\"line\":\"[b]bye[/b]\"}", "line: character")]
    [InlineData("nonsense", "not JSON")]
    public void ALineAloneIsHeldToTheSameRules(string json, string why)
    {
        var p = TalkValidator.ParseLine(json);
        Assert.Equal(why.Length == 0, p.Ok);
        Assert.StartsWith(why, p.Why);
        Assert.False(TalkValidator.ParseLine("{\"line\":\"" + new string('a', TalkLimits.LineChars + 1) + "\"}").Ok);
        Assert.False(TalkValidator.ParseLine(new string(' ', TalkLimits.ReplyChars + 1)).Ok);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public async Task ALineAloneIsOneRequest()
    {
        var inner = new FakeModel { Reply = (_, _) => "{\"line\":\"Take *good* care. Will you be back?\"}" };
        using var model = new TwoStepNpcModel(inner);
        var step = new TalkStep(new TalkTurn("I bake.", "Bread?", ["Yes.", "Why?", "No."]), "Yes.", Attitude.Warm);
        var reply = await model.Ask(TalkPrompt.Build(Ctx(3), new TalkMemory(), [step, step], aside: true));
        Assert.Equal("Take good care. Will you be back?", TalkValidator.ParseLine(reply.Text).Turn!.Line);   // too short a statement to drop the question: the engine refuses it
        Assert.Single(inner.Requests);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void WhatTheNpcRemembersIsInTheMessages()
    {
        var c = Ctx(12);
        var memory = new TalkMemory();
        var plain = TalkPrompt.Build(c, memory, []);
        memory.Add(new TalkExchange("I bake at three.", "Do you eat bread?", "Not much.", Attitude.Curt, "Lea"));
        var first = TalkPrompt.Build(c, memory, [], "Lea");
        Assert.Contains("Lea, whom you talked with before, is back. Last time you said \"I bake at three.\" and Lea answered \"Not much.\"", first.Messages[^1].Text);
        Assert.DoesNotContain("You have in mind", first.Messages[^1].Text);
        var other = TalkPrompt.Build(c, memory, [], "Tom").Messages[^1].Text;
        Assert.Contains("A new visitor walks up to you. Earlier you talked with Lea: you said \"I bake at three.\"", other);
        Assert.DoesNotContain("is back", other);
        Assert.DoesNotContain("You have in mind", other);
        Assert.DoesNotContain("A new visitor", TalkPrompt.Build(c, memory, []).Messages[^1].Text);   // no name: neither is claimed
        var unnamed = new TalkMemory();
        unnamed.Add(new TalkExchange("I bake.", "Bread?", "No.", Attitude.Curt, ""));
        Assert.Contains("talked with another visitor", TalkPrompt.Build(c, unnamed, [], "").Messages[^1].Text);
        Assert.Equal(plain.System, first.System);   // the model server's prefix stays shared
        Assert.Equal(plain.Messages.Take(TalkPrompt.ExampleMessages), first.Messages.Take(TalkPrompt.ExampleMessages));
        var next = TalkPrompt.Build(c, memory, [new TalkStep(new TalkTurn("I bake.", "Bread?", ["Yes.", "Why?", "No."]), "No.", Attitude.Curt)]);
        Assert.Contains($"You feel {memory.Mood}.", next.Messages[^1].Text);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void ANumberTheModelWasNotGivenIsRefused()
    {
        var c = Ctx(12);
        var memory = new TalkMemory();
        memory.Add(new TalkExchange("I have baked for forty years.", "Do you bake?", "Since 1987.", Attitude.Warm, "Lea"));
        var request = TalkPrompt.Build(c, memory, []);
        string facts = TalkPrompt.Facts(request, memory, []);
        TalkTurn Turn(string line, string answer = "Yes.") => new(line, "Is that so?", [answer, "Why?", "No."]);
        Assert.Null(TalkNumbers.Problem(Turn($"At {c.Sheet.Age}, one of my forty-year habits dates from 1987."), facts));
        Assert.NotNull(TalkNumbers.Problem(Turn("I have walked here 5555 times."), facts));
        Assert.NotNull(TalkNumbers.Problem(Turn("Fine.", "About twelve thousand."), facts));
        // the worked example's numbers are not facts
        Assert.DoesNotContain("moustache", facts);
    }

    [Fact]
    public void AStageDirectionIsCutOffAnAnswer()
    {
        string Json(string option) => JsonSerializer.Serialize(new { line = "I bake.", question = "Bread?", options = new[] { option, "Why?", "No." } });
        Assert.Equal("Just make it.", TalkValidator.Parse(Json("Just make it. (quickly)")).Turn!.Options[0]);
        Assert.Equal("Fine.", TalkValidator.Parse(Json("Fine (shrugs).")).Turn!.Options[0]);
        Assert.Equal("Bread (the dark one) please.", TalkValidator.Parse(Json("Bread (the dark one) please.")).Turn!.Options[0]);
        Assert.False(TalkValidator.Parse(Json("(shrugs)")).Ok);
        Assert.False(TalkValidator.Parse(Json("(shrugs).")).Ok);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public async Task ATurnIsTwoRequestsWhereTheModelRuns()
    {
        var inner = new FakeModel
        {
            Reply = (r, _) => r.Schema == TalkPrompt.Schema ? "{\"line\":\"I bake.\",\"question\":\"Bread?\"}" : "{\"options\":[\"Yes.\",\"Why?\",\"No.\"]}",
        };
        using var model = new TwoStepNpcModel(inner);
        var request = TalkPrompt.Build(Ctx(3), new TalkMemory(), []);
        var streamed = new System.Text.StringBuilder();
        var reply = await model.Ask(request, s => streamed.Append(s));
        Assert.Equal(["Yes.", "Why?", "No."], TalkValidator.Parse(reply.Text).Turn!.Options);
        Assert.Equal("I bake.", PartialLine.Of(streamed.ToString()));
        var asked = inner.Requests.ToArray();
        Assert.Equal(2, asked.Length);
        Assert.Contains("I bake.", asked[1].Messages[^1].Text);
        Assert.True(asked[1].Timeout < request.Timeout);   // both inside the one timeout
        Assert.Equal((1.0, 0.95, 64), (asked[1].Temperature, asked[1].TopP!.Value, asked[1].TopK!.Value));
        // any other request passes through
        await model.Ask(request with { Schema = null });
        Assert.Equal(3, inner.Requests.Count);
    }

    [Trait("Reads", "Repo")]
    [Theory]
    [InlineData("I bake at dawn. Do you like bread?", "I bake at dawn.")]
    [InlineData("Simple, you say? I like a *sturdy* gingerbread. And you...?", "I like a sturdy gingerbread.")]
    [InlineData("My gran asks \"why?\" at every single meal.", null)]
    [InlineData("I bake at dawn every day. She asked, \"Why?\"", "I bake at dawn every day.")]
    [InlineData("\"Too early?\" That is what they all say.", "That is what they all say.")]
    [InlineData("Do you know Mr. Smith from the mill?", null)]
    [InlineData("Do you like bread?", null)]
    [InlineData("Simple? Fine. Do you like bread?", null)]
    public async Task AQuestionInTheLineIsDroppedWhenAStatementIsLeft(string written, string? kept)
    {
        var inner = new FakeModel
        {
            Reply = (r, _) => r.Schema == TalkPrompt.Schema ? JsonSerializer.Serialize(new { line = written, question = "Bread?" }) : "{\"options\":[\"Yes.\",\"Why?\",\"No.\"]}",
        };
        using var model = new TwoStepNpcModel(inner);
        var reply = await model.Ask(TalkPrompt.Build(Ctx(3), new TalkMemory(), []));
        Assert.True(reply.Ok);   // so the engine reads it, and asks again when it refuses it
        var turn = TalkValidator.Parse(reply.Text).Turn!;
        Assert.Equal(kept ?? written, turn.Line);
        Assert.Equal(kept == null ? "a question inside the line" : null, TalkQuality.Problem(turn, []));
        Assert.Equal(kept == null ? 1 : 2, inner.Requests.Count);   // no answers are asked for a turn that will be refused
    }

    [Trait("Reads", "Repo")]
    [Theory]
    [InlineData(1, 2, null)]
    [InlineData(2, 2, "an answer that repeats the instructions")]
    [InlineData(0, 1, null)]
    public async Task AnswersThatAreTheInstructionAreAskedForOnceMore(int echoes, int asked, string? problem)
    {
        int options = 0;
        var inner = new FakeModel
        {
            Reply = (r, _) => r.Schema == TalkPrompt.Schema ? "{\"line\":\"I bake.\",\"question\":\"Bread?\"}"
                : options++ < echoes ? "{\"options\":[\"Warm and friendly.\",\"curious, asks for more\",\"Curt, dry or in a hurry!\"]}" : "{\"options\":[\"Yes.\",\"Why?\",\"No.\"]}",
        };
        using var model = new TwoStepNpcModel(inner);
        var reply = await model.Ask(TalkPrompt.Build(Ctx(3), new TalkMemory(), []));
        Assert.True(reply.Ok);   // so the engine reads it, and asks again when it refuses it
        var turn = TalkValidator.Parse(reply.Text).Turn!;
        Assert.Equal("I bake.", turn.Line);
        Assert.Equal(problem, TalkQuality.Problem(turn, []));
        Assert.Equal(1 + asked, inner.Requests.Count);
    }

    [Theory]
    [InlineData("warm and friendly", true)]
    [InlineData("Curious and asking for more.", true)]
    [InlineData("\"Curt, dry, or hurried\"", true)]
    [InlineData("Curt, dry or in a hurry.", true)]
    [InlineData("I'm curious, tell me.", false)]
    [InlineData("Sorry, I'm in a hurry.", false)]
    [InlineData("Curious.", false)]
    [InlineData("Everyone here is warm and friendly.", false)]
    public void OnlyTheInstructionsOwnWordsAreAnEcho(string option, bool echo)
    {
        Assert.Equal(echo, TalkPrompt.IsEcho(option));
        var turn = new TalkTurn("I bake.", "Bread?", [option, "Yes, please.", "No."]);
        Assert.Equal(echo ? "an answer that repeats the instructions" : null, TalkQuality.Problem(turn, []));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public async Task AModelThatIsStillLoadingIsNotAskedAndTheWrittenLineIsThereAtOnce()
    {
        var loaded = new TaskCompletionSource();
        var inner = new FakeModel { Gate = loaded.Task, Reply = (_, _) => TurnJson("M") };
        using var warmed = new WarmedModel(inner, warm: true);
        Assert.False(warmed.Available);
        using var engine = new TalkEngine(new TalkHost { Context = _ => Ctx(5), Distance = (_, _) => 2, Written = Written, ServerModel = warmed, Patience = 60 });
        var seen = new TaskCompletionSource<TalkShown>();
        engine.Shown += s => seen.TrySetResult(s);
        engine.Open(1, "npc:5");
        Assert.Equal(TalkBy.Written, (await seen.Task.WaitAsync(TimeSpan.FromSeconds(30))).Turn.By);
        Assert.Equal(0, engine.Stats.Asked);
        loaded.SetResult();
        await warmed.Ready.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(warmed.Available);
        Assert.Equal(6, inner.Requests.Count);   // two one after the other, then four at once
        using var cold = new WarmedModel(new NoNpcModel("off"), warm: true);
        Assert.False(cold.Available);
    }

    // ---- memory -------------------------------------------------------------------------------------------------

    [Fact]
    public void MemoryIsBounded()
    {
        var m = new TalkMemory();
        for (int i = 0; i < 200; i++)
        {
            m.Add(new TalkExchange(new string('x', 5000), new string('y', 5000), new string('z', 5000), (Attitude)(i % 3), new string('w', 100)));
            m.Use("beat" + i);
        }
        Assert.Equal(TalkMemory.MaxExchanges, m.Exchanges.Count);
        Assert.True(m.Beats.Count <= TalkMemory.MaxMarks);
        Assert.True(m.Size < 20_000, $"{m.Size}");
        Assert.All(m.Exchanges, e => Assert.True(e.Line.Length <= TalkMemory.MaxText && e.Who.Length <= 24));
    }

    [Fact]
    public void ALongLineIsRememberedToAWholeWord()
    {
        var m = new TalkMemory();
        m.Add(new TalkExchange(new string('a', TalkMemory.MaxText - 4) + " hamlet", "q", "c", Attitude.Warm, ""));
        Assert.Equal(new string('a', TalkMemory.MaxText - 4), m.Exchanges[0].Line);
    }

    [Fact]
    public void MemoryMoodFollowsTheAnswers()
    {
        var m = new TalkMemory();
        Assert.Equal("", m.Mood);
        for (int i = 0; i < 3; i++) m.Add(new TalkExchange("l", "q" + i, "c", Attitude.Warm, ""));
        Assert.Contains("fond", m.Mood);
        var rude = new TalkMemory();
        for (int i = 0; i < 3; i++) rude.Add(new TalkExchange("l", "q" + i, "c", Attitude.Curt, ""));
        Assert.Contains("tired of rude", rude.Mood);
    }

    [Fact]
    public void MemoryIsDroppedOnceNobodyWasNearForAFewMinutes()
    {
        var book = new TalkMemoryBook();
        book.Of("a", 0).Add(new TalkExchange("l", "q", "c", Attitude.Warm, ""));
        book.Of("b", 100);
        Assert.Empty(book.Sweep(100, id => id == "a"));               // a: someone near, b: not yet five minutes
        Assert.Equal(2, book.Count);
        Assert.Empty(book.Sweep(100 + TalkMemoryBook.ForgetAfter - 1, id => false));
        var dropped = book.Sweep(100 + TalkMemoryBook.ForgetAfter + 1, id => false);
        Assert.Contains("a", dropped);
        Assert.Contains("b", dropped);
        Assert.Equal(0, book.Count);
    }

    [Fact]
    public void TheBookHoldsAtMostSoManyNpcs()
    {
        var book = new TalkMemoryBook();
        for (int i = 0; i < TalkMemoryBook.MaxNpcs + 50; i++) book.Of("n" + i, i);
        Assert.Equal(TalkMemoryBook.MaxNpcs, book.Count);
        Assert.False(book.Has("n0"));
        Assert.True(book.Has("n" + (TalkMemoryBook.MaxNpcs + 49)));
    }

    // ---- the written small talk ---------------------------------------------------------------------------------

    [Trait("Reads", "Repo")]
    [Fact]
    public void EveryWrittenBeatIsWellFormed()
    {
        Assert.True(Written.Beats.Count >= 50, $"{Written.Beats.Count} beats");
        Assert.Equal(Written.Beats.Count, Written.Beats.Select(b => b.Id).Distinct().Count());
        foreach (var b in Written.Beats)
        {
            Assert.Equal(3, b.Options.Length);
            Assert.Equal(3, b.Replies.Length);
            Assert.Equal(3, b.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            // the same limits the validator holds a model to, a little looser for the line (a reply comes before it)
            string line = b.Line.Replace("{place}", "Zermatt").Replace("{opinion}", "fondue is good in any season").Replace("{goal}", "bake Christmas biscuits")
                .Replace("{activity}", "turning the cheeses in the cellar").Replace("{topic}", "the weather in the mountains");
            foreach (var (text, chars, words) in new[] { (line, 300, 55), (b.Question, TalkLimits.QuestionChars, TalkLimits.QuestionWords) }
                .Concat(b.Options.Select(o => (o, TalkLimits.OptionChars, TalkLimits.OptionWords))).Concat(b.Replies.Select(r => (r, 160, 26))))
                Assert.True(TalkValidator.Clean(text, chars, words, out string why) != null, $"{b.Id}: '{text}' {why}");
            Assert.All(b.If.Concat(b.Not), p => Assert.Matches("^[a-z]+[:~]", p));
        }
        foreach (var c in Written.Closers) Assert.Equal(3, c.Options.Length);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void AConversationOfFourTurnsWorksWithNoModelForEverySheet()
    {
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var c = Ctx(seed, Kinds[(int)(seed % (ulong)Kinds.Length)], seed % 4 == 0 ? "snow" : seed % 4 == 1 ? "clear" : null,
                new NpcMoment(new DateOnly(2026, 1 + (int)(seed % 12), 5 + (int)(seed % 20)), (seed * 7) % 24));
            var m = new TalkMemory();
            var turn = Written.First(c, m, seed);
            var used = new List<string>();
            for (int t = 0; t < 4; t++)
            {
                Assert.NotEqual("fallback", turn.Beat);
                Assert.Equal(3, turn.Options.Count);
                Assert.True(TalkValidator.Clean(turn.Line, 420, 70, out string why) != null, $"{seed} turn {t}: {turn.Line} ({why})");
                Assert.DoesNotContain("{", turn.Line);
                Assert.DoesNotContain("{", turn.Question);
                Assert.DoesNotContain(turn.Beat, used);
                used.Add(turn.Beat);
                m.Use(turn.Beat);
                int choice = (int)((seed + (ulong)t) % 3);
                var next = Written.Next(c, m, turn, choice, seed * 31 + (ulong)t);
                Assert.NotEqual(turn.Topic, next.Topic);
                turn = next;
            }
            var close = Written.Close(c, m, turn, 0, seed);
            Assert.True(close.Ends);
            Assert.Equal(3, close.Options.Count);
        }
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void AGoodbyeOfTheModelNeverGetsAQuestionThatAnswersAnotherLine()
    {
        var own = Written.Closers.Where(x => x.If.Any(p => p.Contains("trait~", StringComparison.Ordinal))).Select(x => x.Question).ToHashSet();
        Assert.NotEmpty(own);
        for (ulong seed = 1; seed <= 300; seed++)
            Assert.DoesNotContain(Written.Close(Ctx(seed), new TalkMemory(), null, 0, seed, "", tail: true).Question, own);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheSmallTalkSpeaksToThePersonNotToEverybody()
    {
        // a hut warden in snow is talked to about the hut or the snow; a tourist's first line is about visiting, never a local's life
        var seen = new HashSet<string>();
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var c = Ctx(seed, "hut", "snow");
            seen.Add(Written.First(c, new TalkMemory(), seed).Beat);
        }
        Assert.Contains("hut-soup", seen);
        Assert.True(seen.Count >= 8, $"{seen.Count} different first beats for 200 huts");
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var c = Ctx(seed, "post");
            Assert.NotEqual("hut-soup", Written.First(c, new TalkMemory(), seed).Beat);
            if (c.Sheet.Status == "tourist") Assert.DoesNotContain("I have lived in", Written.First(c, new TalkMemory(), seed).Line);
        }
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void WrittenTurnsAreTheSameForTheSameConversation()
    {
        var c = Ctx(7, "farm");
        var a = Written.First(c, new TalkMemory(), 99);
        var b = Written.First(c, new TalkMemory(), 99);
        Assert.Equal(a, b, new TurnComparer());
    }

    private sealed class TurnComparer : IEqualityComparer<TalkTurn>
    {
        public bool Equals(TalkTurn? x, TalkTurn? y) => x!.Line == y!.Line && x.Question == y.Question && x.Options.SequenceEqual(y.Options);
        public int GetHashCode(TalkTurn t) => t.Line.GetHashCode();
    }

    [Fact]
    public void ThePatternsMatchTagsAndWords()
    {
        string[] tags = ["topic:how much snow there is", "season:winter", "giver:hut", "job:retired teacher"];
        Assert.True(TalkWritten.Matches(["topic~snow", "season:winter"], tags));
        Assert.True(TalkWritten.Matches(["giver:post|giver:hut"], tags));
        Assert.False(TalkWritten.Matches(["season:summer"], tags));
        Assert.False(TalkWritten.Matches(["topic~hockey"], tags));
        Assert.True(TalkWritten.Matches(["job~teacher"], tags));
        Assert.True(TalkWritten.Matches([], tags));
    }

    // ---- news as small talk -------------------------------------------------------------------------------------

    private static NewsEntry Item(string id, NewsKind kind, string where, string line, DateTime? expires = null, string[]? cantons = null) =>
        new(new NewsFact
        {
            Id = id, Kind = kind, What = "there was a thing", Where = where, Source = "the test desk", Numbers = ["14:05", "3"], Published = DateTime.UtcNow,
            Expires = expires ?? DateTime.UtcNow.AddHours(5), Cantons = cantons ?? ["VS"],
        }, line, NewsWriter.By.Written);

    private static ulong NewsySeed()
    {
        for (ulong s = 1; ; s++) if (TalkNews.Brings(s)) return s;
    }

    [Fact]
    public void OnlySomeNpcsBringUpTheNews()
    {
        int n = 0;
        for (ulong s = 1; s <= 1000; s++) if (TalkNews.Brings(s)) n++;
        Assert.InRange(n, 220, 380);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheLeadInNamesSubjectAndPlaceAndNoFigureOrTense()
    {
        var c = Ctx(NewsySeed());
        foreach (NewsKind kind in Enum.GetValues<NewsKind>())
        {
            var e = Item("x:1", kind, "near Sierre", "The test desk says there was a thing near Sierre at 14:05, 3 of them.");
            var lead = TalkNews.Lead(c, e, 5);
            Assert.Contains("near Sierre", lead.Line);
            Assert.DoesNotContain("14:05", lead.Line);
            Assert.DoesNotMatch("[0-9]", lead.Line + lead.Question + string.Concat(lead.Options));
            foreach (string tense in new[] { " was ", " were ", " happened", " will ", " today", " yesterday", " tonight" })
                Assert.DoesNotContain(tense, " " + lead.Line + " ");
            Assert.NotEqual(e.Line, lead.Line);
            Assert.Equal(e.Line, lead.More);
            Assert.Equal(1, lead.MoreAt);
            Assert.True(TalkValidator.Clean(lead.Line, 300, 50, out _) != null);
        }
        Assert.DoesNotContain("  ", TalkNews.Lead(c, Item("x:2", NewsKind.Other, "", "Line."), 1).Line);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void NewsIsPickedByPlaceAndNeverExpiredOrTaken()
    {
        var c = Ctx(NewsySeed());
        var now = DateTime.UtcNow;
        var near = Item("a", NewsKind.Event, "near " + c.Sheet.Home, "Line a.");
        var canton = Item("b", NewsKind.Road, "in the Valais", "Line b.");
        var far = Item("c", NewsKind.Road, "in Ticino", "Line c.", cantons: ["TI"]);
        var old = Item("d", NewsKind.Event, "near " + c.Sheet.Home, "Line d.", expires: now.AddMinutes(-1));
        Assert.Equal("a", TalkNews.Pick(c, [far, canton, old, near], now, _ => false)!.Fact.Id);
        Assert.Equal("b", TalkNews.Pick(c, [far, canton, old, near], now, id => id == "a")!.Fact.Id);
        Assert.Null(TalkNews.Pick(c, [far, old], now, _ => false));
        // an NPC that does not follow the news is never given any
        ulong quiet = 1; while (TalkNews.Brings(quiet)) quiet++;
        Assert.Null(TalkNews.Pick(Ctx(quiet), [near], now, _ => false));
    }

    [Fact]
    public void TwoNpcsNearEachOtherNeverUseTheSameItem()
    {
        var claims = new TalkClaims();
        claims.Claim("fact", "a");
        Assert.True(claims.Taken("fact", "b", (_, _) => 40));            // b is 40 m from a
        Assert.False(claims.Taken("fact", "b", (_, _) => 4000));         // 4 km away: free
        Assert.False(claims.Taken("fact", "a", (_, _) => 0));            // its own
        claims.Release("a");
        Assert.False(claims.Taken("fact", "b", (_, _) => 1));
    }

    // ---- the planner --------------------------------------------------------------------------------------------

    [Fact]
    public void OnlyTheTwoNearestNpcsAreWarmedAfterADwellAndNotWhileDriving()
    {
        var p = new TalkPlanner();
        var near = new List<(string, double)> { ("far", 49), ("b", 20), ("a", 10), ("out", 60) };
        Assert.Empty(p.Plan(1, 0, 1, near, 0));                 // first sight
        Assert.Empty(p.Plan(1, 0.5, 1, near, 0));               // not long enough
        var plan = p.Plan(1, 1.5, 1, near, 0);
        Assert.Equal(["a", "b"], plan);                           // the two nearest, not the one at 49 m or the one out of range
        var driving = new TalkPlanner();
        driving.Plan(2, 0, 20, near, 0);
        Assert.Empty(driving.Plan(2, 3, 20, near, 0));          // a car passing every giver on the road
        var limited = new TalkPlanner();
        limited.Plan(3, 0, 1, near, 0);
        Assert.Single(limited.Plan(3, 3, 1, near, 2));          // two already warm: one more at most
        Assert.Empty(limited.Plan(3, 3, 1, near, 3));
    }

    // ---- the asks to a player's PC ------------------------------------------------------------------------------

    [Fact]
    public void AReplyCountsOnlyFromTheAskedPeerForTheAskedTurnOnce()
    {
        var asks = new TalkAsks();
        var (id, task) = asks.Ask(7, "npc:1", 2, 0, 10);
        Assert.False(asks.Reply(8, id, "npc:1", 2, "text", 1, out string why)); Assert.Equal("not asked of this peer", why);
        Assert.False(asks.Reply(7, id, "npc:2", 2, "text", 1, out why)); Assert.Equal("another conversation or turn", why);
        Assert.False(asks.Reply(7, id, "npc:1", 3, "text", 1, out why)); Assert.Equal("another conversation or turn", why);
        Assert.False(task.IsCompleted);
        Assert.True(asks.Reply(7, id, "npc:1", 2, "text", 2, out _));
        Assert.Equal("text", task.Result);
        Assert.False(asks.Reply(7, id, "npc:1", 2, "again", 3, out why)); Assert.Equal("no such ask", why);
    }

    [Fact]
    public void ALateOrHugeReplyIsDroppedAndAFloodIsMuted()
    {
        var asks = new TalkAsks();
        var (id, task) = asks.Ask(7, "n", 0, 0, 5);
        Assert.False(asks.Reply(7, id, "n", 0, "late", 6, out string why)); Assert.Equal("late", why);
        Assert.Null(task.Result);
        var (id2, task2) = asks.Ask(7, "n", 0, 6, 50);
        Assert.False(asks.Reply(7, id2, "n", 0, new string('a', TalkAsks.MaxReplyChars + 1), 7, out why));
        Assert.Null(task2.Result);
        // unsolicited replies are strikes; five and the peer is not asked for a minute
        var flood = new TalkAsks();
        for (int i = 0; i < TalkAsks.Strikes; i++) flood.Reply(9, 1000 + i, "n", 0, "x", 100 + i * 0.1, out _);
        Assert.False(flood.MayAsk(9, 101));
        Assert.True(flood.MayAsk(9, 100 + TalkAsks.QuietSeconds + 5));
        Assert.True(flood.MayAsk(10, 101));
    }

    [Fact]
    public void ExpiredAsksEndWithNothing()
    {
        var asks = new TalkAsks();
        var (_, task) = asks.Ask(1, "n", 0, 0, 5);
        asks.Expire(6);
        Assert.Null(task.Result);
        Assert.Equal(0, asks.OpenCount);
        for (int i = 0; i < TalkAsks.MaxOpenPerPeer; i++) asks.Ask(1, "n", i, 10, 5);
        Assert.False(asks.MayAsk(1, 10));
    }

    [Fact]
    public void AReplyToACancelledAskIsDroppedAndIsNoStrike()
    {
        var asks = new TalkAsks();
        for (int i = 0; i < TalkAsks.Strikes + 1; i++)
        {
            var (id, _) = asks.Ask(7, "n", i, i, 10);
            asks.Cancel(id);                                                   // the player picked another answer
            Assert.False(asks.Reply(7, id, "n", i, "x", i, out _));
        }
        Assert.True(asks.MayAsk(7, TalkAsks.Strikes + 1));
    }

    // ---- the request as sent to a player's model -----------------------------------------------------------------

    [Trait("Reads", "Repo")]
    [Fact]
    public void ARequestSurvivesTheWireAndAHostileOneIsNotRun()
    {
        var c = Ctx(3, "hut");
        var req = TalkPrompt.Build(c, new TalkMemory(), []);
        var back = TalkWire.Decode(TalkWire.Encode(req))!;
        Assert.Equal(req.System, back.System);
        Assert.Equal(req.Messages, back.Messages);
        Assert.Equal(req.Schema, back.Schema);
        Assert.Equal(req.MaxTokens, back.MaxTokens);
        Assert.Equal((req.Temperature, req.PresencePenalty, req.TopP, req.TopK, req.MinP, req.Timeout), (back.Temperature, back.PresencePenalty, back.TopP, back.TopK, back.MinP, back.Timeout));
        Assert.Null(TalkWire.Decode(TalkWire.Encode(req with { TopP = null }))!.TopP);
        Assert.Null(TalkWire.Decode(""));
        Assert.Null(TalkWire.Decode("{}"));
        Assert.Null(TalkWire.Decode(new string('x', TalkWire.MaxChars + 1)));
        Assert.Null(TalkWire.Decode("{\"system\":\"s\",\"messages\":[{\"role\":\"system\",\"text\":\"x\"}]}"));
        Assert.Null(TalkWire.Decode("{\"system\":\"s\",\"messages\":[]}"));
        // the longest conversation there is still fits
        var t = new TalkTurn(new string('l', TalkLimits.LineChars), new string('q', TalkLimits.QuestionChars), ["a", "b", "c"]);
        var memory = new TalkMemory();
        for (int i = 0; i < TalkMemory.MaxExchanges; i++) memory.Add(new TalkExchange(new string('x', 500), new string('y', 500), new string('z', 500), Attitude.Curt, new string('w', 40)));
        var longest = TalkPrompt.Build(c, memory, Enumerable.Repeat(new TalkStep(t, new string('z', TalkLimits.OptionChars), Attitude.Curt), TalkLimits.MaxTurns - 1).ToList());
        Assert.NotNull(TalkWire.Decode(TalkWire.Encode(longest)));
        var big = TalkWire.Decode("{\"system\":\"s\",\"messages\":[{\"role\":\"user\",\"text\":\"x\"}],\"maxTokens\":900000,\"timeout\":9999}")!;
        Assert.Equal(TalkWire.MaxTokens, big.MaxTokens);
        Assert.Equal(TalkWire.MaxTimeout, big.Timeout);
    }

    // ---- the engine ---------------------------------------------------------------------------------------------

    private sealed class FakeModel : INpcModel
    {
        public Func<NpcRequest, int, string?> Reply = (_, _) => Good;
        public TimeSpan Delay = TimeSpan.Zero;
        public bool Up = true;
        /// <summary>The reply streams in two halves.</summary>
        public bool Halves;
        /// <summary>No reply before this: a model that is loading.</summary>
        public Task? Gate;
        public readonly List<NpcRequest> Requests = [];
        public int Cancelled;
        public bool Available => Up;

        public async Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default)
        {
            lock (Requests) Requests.Add(request);
            try { if (Gate != null) await Gate.WaitAsync(cancel); if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancel); }
            catch (OperationCanceledException) { Interlocked.Increment(ref Cancelled); return new NpcReply(NpcReplyState.Cancelled, ""); }
            string? text = Reply(request, Requests.Count);
            if (text == null) return new NpcReply(NpcReplyState.TimedOut, "");
            if (Halves) { onText?.Invoke(text[..(text.Length / 2)]); onText?.Invoke(text[(text.Length / 2)..]); }
            else onText?.Invoke(text);
            return new NpcReply(NpcReplyState.Ok, text);
        }

        public void Dispose() { }
    }

    private sealed class Rig : IDisposable
    {
        public readonly FakeModel? Server;
        public readonly Dictionary<long, Func<NpcRequest, string, int, string?>> Peers = new();
        public readonly List<TalkShown> Seen = [];
        public readonly System.Collections.Concurrent.ConcurrentQueue<long> Refused = new();
        public readonly Dictionary<long, double> Far = new();
        public NewsBook News = NewsBook.Empty;
        public readonly TalkEngine Engine;

        public Rig(FakeModel? server = null, double patience = 2, bool written = true, int parallel = 3)
        {
            Server = server;
            Engine = new TalkEngine(new TalkHost
            {
                Context = id => id.StartsWith("npc:") ? Ctx(ulong.Parse(id[4..]), "hut", null) : null,
                Distance = (peer, _) => Far.TryGetValue(peer, out double d) ? d : 2,
                Apart = (_, _) => 10,
                News = () => News,
                ServerModel = server,
                HasModel = p => Peers.ContainsKey(p),
                AskPeer = (peer, req, npc, turn, _, ct) => Task.FromResult(Peers[peer](req, npc, turn)),
                PeerRefused = Refused.Enqueue,
                NameOf = p => "P" + p,
                Written = written ? Written : TalkWritten.Empty,
                Patience = patience >= 1 ? Math.Max(patience, 20) : patience,   // a loaded machine (the whole suite beside it) must not turn a test into its fallback
                MinAnswerGap = 0,
                MaxParallel = parallel,
            });
            Engine.Shown += s => { lock (Seen) Seen.Add(s); };
        }

        public bool WaitFor(Func<bool> cond, double seconds = 30)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (!cond()) { if (DateTime.UtcNow > end) return false; Thread.Sleep(10); }
            return true;
        }

        public TalkShown Last(long peer = 1) { lock (Seen) return Seen.Last(s => s.Viewers.Contains(peer)); }
        public int Count(long peer = 1) { lock (Seen) return Seen.Count(s => s.Viewers.Contains(peer)); }

        public void Dispose() => Engine.Dispose();
    }

    private static string TurnJson(string tag) =>
        JsonSerializer.Serialize(new { line = $"{tag} line about my work.", question = $"{tag} question about it?", options = new[] { $"{tag} yes.", $"{tag} why?", $"{tag} no." } });

    [Trait("Reads", "Repo")]
    [Fact]
    public void WithNoModelAtAllAConversationRunsOnWrittenLines()
    {
        using var rig = new Rig();
        Assert.Equal(TalkOpen.Ok, rig.Engine.Open(1, "npc:5"));
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        var first = rig.Last();
        Assert.Equal(0, first.TurnNo);
        Assert.Equal(TalkBy.Written, first.Turn.By);
        var greeting = Ctx(5).Sheet.Greeting;
        Assert.StartsWith(greeting + "! ", first.Turn.Line);
        for (int t = 1; t <= 3; t++)
        {
            Assert.Equal(TalkAnswer.Ok, rig.Engine.Answer(1, "npc:5", t - 1, t % 3));
            Assert.True(rig.WaitFor(() => rig.Count() == t + 1), $"turn {t}");
            Assert.Equal(t, rig.Last().TurnNo);
            Assert.Equal(TalkBy.Written, rig.Last().Turn.By);
        }
        Assert.Equal(0, rig.Engine.Stats.Asked);
        Assert.Equal(0, rig.Engine.Stats.Fallback);
    }

    [Fact]
    public void TheConversationEndsAfterTheLastTurnAndTheNpcRemembers()
    {
        using var rig = new Rig();
        IReadOnlyList<long>? closed = null;
        rig.Engine.Closed += (_, who) => closed = who;
        rig.Engine.Open(1, "npc:5");
        for (int t = 0; t < TalkLimits.MaxTurns; t++)
        {
            Assert.True(rig.WaitFor(() => rig.Count() == t + 1), $"turn {t}");
            if (t < TalkLimits.MaxTurns - 1) Assert.False(rig.Last().Turn.Ends);
            if (t < TalkLimits.MaxTurns - 1) Assert.Equal(TalkAnswer.Ok, rig.Engine.Answer(1, "npc:5", t, 1));
        }
        Assert.True(rig.Last().Turn.Ends);
        Assert.Equal(TalkAnswer.Ended, rig.Engine.Answer(1, "npc:5", TalkLimits.MaxTurns - 1, 0));
        Assert.Equal([1L], closed);
        Assert.Equal(TalkAnswer.NoConversation, rig.Engine.Answer(1, "npc:5", 0, 0));
        // a second player meets an NPC that remembers: the beats used are not used again at once
        var used = rig.Engine.Memory.Of("npc:5", 0).Beats.ToList();
        Assert.True(used.Count >= 4);
        rig.Engine.Open(2, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count(2) == 1));
        Assert.DoesNotContain(rig.Last(2).Turn.Beat, used);
        Assert.NotEmpty(rig.Engine.Memory.Of("npc:5", 0).Exchanges);
    }

    [Fact]
    public void FirstAnswerWinsAndLateOrWrongTurnAnswersAreRefused()
    {
        // a model that takes a moment, so the next turn is not there yet when the second answer comes
        using var rig = new Rig(new FakeModel { Delay = TimeSpan.FromMilliseconds(400), Reply = (_, n) => TurnJson("T" + n) }, patience: 5);
        rig.Engine.Open(1, "npc:5");
        rig.Engine.Open(2, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count(1) == 1 && rig.Count(2) == 1));
        Assert.Equal(rig.Last(1).Turn, rig.Last(2).Turn);                  // both see the same turn
        Assert.Equal(TalkAnswer.WrongTurn, rig.Engine.Answer(1, "npc:5", 7, 0));
        Assert.Equal(TalkAnswer.BadChoice, rig.Engine.Answer(1, "npc:5", 0, 3));
        Assert.Equal(TalkAnswer.BadChoice, rig.Engine.Answer(1, "npc:5", 0, -1));
        Assert.Equal(TalkAnswer.NoConversation, rig.Engine.Answer(3, "npc:5", 0, 0));    // not in it
        Assert.Equal(TalkAnswer.NoConversation, rig.Engine.Answer(1, "npc:nobody", 0, 0));
        Assert.Equal(TalkAnswer.Ok, rig.Engine.Answer(2, "npc:5", 0, 1));
        Assert.Equal(TalkAnswer.Taken, rig.Engine.Answer(1, "npc:5", 0, 2));               // too late: the second one was first
        Assert.True(rig.WaitFor(() => rig.Count(1) == 2 && rig.Count(2) == 2));
        Assert.Equal(1, rig.Last(1).TurnNo);
        Assert.Equal(2, rig.Last(1).ChosenBy);
        Assert.Equal(rig.Last(2).Chose, rig.Last(1).Chose);
        // a stale answer to the turn before is refused too
        Assert.Equal(TalkAnswer.WrongTurn, rig.Engine.Answer(1, "npc:5", 0, 0));
    }

    [Fact]
    public void ABodyTooFarCannotOpenOrAnswer()
    {
        using var rig = new Rig();
        rig.Far[1] = 60;
        Assert.Equal(TalkOpen.TooFar, rig.Engine.Open(1, "npc:5"));
        Assert.Equal(TalkOpen.Unknown, rig.Engine.Open(1, "ghost"));
        rig.Far[1] = 2;
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        rig.Far[1] = 60;
        Assert.Equal(TalkAnswer.TooFar, rig.Engine.Answer(1, "npc:5", 0, 0));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void ARapidSecondAnswerIsRefused()
    {
        var host = new TalkHost { Context = id => Ctx(5), Distance = (_, _) => 2, Written = Written, MinAnswerGap = 60 };
        using var engine = new TalkEngine(host);
        var seen = new List<TalkShown>();
        engine.Shown += s => { lock (seen) seen.Add(s); };
        engine.Open(1, "npc:5");
        SpinWait.SpinUntil(() => { lock (seen) return seen.Count == 1; }, 30000);
        Assert.Equal(TalkAnswer.Ok, engine.Answer(1, "npc:5", 0, 0));
        SpinWait.SpinUntil(() => { lock (seen) return seen.Count == 2; }, 30000);
        Assert.Equal(TalkAnswer.TooFast, engine.Answer(1, "npc:5", 1, 0));
    }

    [Fact]
    public void ThePlayersOwnModelWritesFirstThenTheServersThenTheWrittenLines()
    {
        // the model of a turn is told by how long the history is: the example, then 1 message = the greeting, 3 = turn one, 5 = turn two
        var server = new FakeModel { Reply = (r, _) => r.Messages.Count >= TalkPrompt.ExampleMessages + 5 ? null : TurnJson("SERVER") };
        using var rig = new Rig(server);
        rig.Peers[1] = (_, _, turn) => turn == 0 ? TurnJson("PLAYER") : null;
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        Assert.Contains("PLAYER line", rig.Last().Turn.Line);
        Assert.Equal(TalkBy.PlayerModel, rig.Last().Turn.By);
        Assert.Equal(1, rig.Last().Writer);
        // the player's PC says nothing: the server's model writes the next one
        Assert.Equal(TalkAnswer.Ok, rig.Engine.Answer(1, "npc:5", 0, 0));
        Assert.True(rig.WaitFor(() => rig.Count() == 2));
        Assert.Contains("SERVER line", rig.Last().Turn.Line);
        Assert.Equal(TalkBy.ServerModel, rig.Last().Turn.By);
        // and neither: the written line
        Assert.Equal(TalkAnswer.Ok, rig.Engine.Answer(1, "npc:5", 1, 0));
        Assert.True(rig.WaitFor(() => rig.Count() == 3));
        Assert.Equal(TalkBy.Written, rig.Last().Turn.By);
    }

    [Fact]
    public void ALineFromAClientIsValidatedAndABadOneFallsBackAndStrikesThePeer()
    {
        using var rig = new Rig();
        rig.Peers[1] = (_, _, turn) => turn > 0 ? TurnJson("OK") : "{\"line\":\"[url=http://evil.example]free[/url]\",\"question\":\"Q?\",\"options\":[\"a.\",\"b.\",\"c.\"]}";
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        Assert.Equal(TalkBy.Written, rig.Last().Turn.By);
        Assert.DoesNotContain("[", rig.Last().Turn.Line);
        Assert.DoesNotContain("evil", rig.Last().Turn.Line);
        Assert.True(rig.Refused.Count == 2 && rig.Refused.All(p => p == 1));    // asked twice (the retry), refused twice, and again for each prepared reply
        Assert.True(rig.Engine.Stats.Rejected >= 2);
        Assert.Equal(1, rig.Engine.Stats.Fallback);
        // a good one from the same PC is taken
        Assert.Equal(TalkAnswer.Ok, rig.Engine.Answer(1, "npc:5", 0, 0));
        Assert.True(rig.WaitFor(() => rig.Count() == 2));
        Assert.Equal(TalkBy.PlayerModel, rig.Last().Turn.By);
    }

    [Fact]
    public void AnEchoFromAClientIsNeverShownAndIsNoStrike()
    {
        using var rig = new Rig();
        rig.Peers[1] = (_, _, _) => "{\"line\":\"I bake.\",\"question\":\"Bread?\",\"options\":[\"warm and friendly\",\"curious, asks for more\",\"curt, dry or in a hurry\"]}";
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        Assert.Equal(TalkBy.Written, rig.Last().Turn.By);
        Assert.True(rig.Engine.Stats.Reasons["an answer that repeats the instructions"] >= 2);   // asked twice, then again for the prepared replies
        Assert.Empty(rig.Refused);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void AMutedPlayersModelIsNotAsked()
    {
        int asked = 0;
        var host = new TalkHost
        {
            Context = id => Ctx(5), Distance = (_, _) => 2, Written = Written, HasModel = _ => true, IsMuted = _ => true,
            AskPeer = (_, _, _, _, _, _) => { asked++; return Task.FromResult<string?>(Good); },
        };
        using var engine = new TalkEngine(host);
        var seen = new List<TalkShown>();
        engine.Shown += s => { lock (seen) seen.Add(s); };
        engine.Open(1, "npc:5");
        SpinWait.SpinUntil(() => { lock (seen) return seen.Count == 1; }, 30000);
        Assert.Equal(0, asked);
        Assert.Equal(TalkBy.Written, seen[0].Turn.By);
    }

    [Fact]
    public void ALineFromTheLeadsModelIsUsedForEveryTurnWhileAnotherPlayerWatches()
    {
        using var rig = new Rig(patience: 20);
        int asked = 0;
        rig.Peers[1] = (_, _, turn) => { Interlocked.Increment(ref asked); return TurnJson("LEA" + turn); };
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count(1) == 1));
        rig.Engine.Open(2, "npc:5");                                       // Tom has no model and joins
        Assert.True(rig.WaitFor(() => rig.Count(2) == 1));
        for (int t = 1; t <= 3; t++)
        {
            Thread.Sleep(300);
            Assert.Equal(TalkAnswer.Ok, rig.Engine.Answer(1, "npc:5", t - 1, t % 3));
            Assert.True(rig.WaitFor(() => rig.Count(2) == t + 1), $"turn {t}");
            Assert.Equal(TalkBy.PlayerModel, rig.Last(2).Turn.By);
            Assert.Contains("LEA" + t, rig.Last(2).Turn.Line);
        }
    }

    [Fact]
    public void APasserByNearbyDoesNotTakeOverAConversationGoingOn()
    {
        using var rig = new Rig(patience: 3);
        rig.Peers[1] = (_, _, turn) => TurnJson("LEA" + turn);
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count(1) == 1));
        Thread.Sleep(300);
        rig.Engine.Answer(1, "npc:5", 0, 0);                 // the next turn is on its way: nothing is shown for a moment
        rig.Engine.Prepare(2, "npc:5");                      // someone with no model of his own walks past
        Assert.True(rig.WaitFor(() => rig.Count(1) == 2));
        Assert.Contains("LEA1", rig.Last(1).Turn.Line);
    }

    [Fact]
    public void TheQualityGateRefusesRepeatsAndAQuestionInsideTheLine()
    {
        var t = new TalkTurn("I turn cheeses all day.", "Which cheese do you like?", ["Aged.", "Creamy.", "Blue."]);
        Assert.Null(TalkQuality.Problem(t, ["Which tea?"], ["Something else."], ["Hard.", "Soft.", "Old."]));
        Assert.Equal("a line said before", TalkQuality.Problem(t, [], ["i turn cheeses all day."]));
        Assert.Equal("the same answers again", TalkQuality.Problem(t, [], [], ["aged.", "CREAMY.", "Other."]));
        Assert.Equal("a question inside the line", TalkQuality.Problem(t with { Line = "Do you like cheese?" }, []));
    }

    [Fact]
    public void ASlowModelGivesWayToTheWrittenLineAfterThePatience()
    {
        var server = new FakeModel { Delay = TimeSpan.FromSeconds(30) };
        using var rig = new Rig(server, patience: 0.3);
        var t0 = DateTime.UtcNow;
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        Assert.InRange((DateTime.UtcNow - t0).TotalSeconds, 0.25, 20);
        Assert.Equal(TalkBy.Written, rig.Last().Turn.By);
        Assert.True(rig.WaitFor(() => server.Cancelled >= 1), "the slow request was cancelled");
        Assert.Equal(1, rig.Engine.Stats.Fallback);
    }

    /// <summary>The greeting prepared for an NPC has been made. The engine tells nobody, so this looks inside.</summary>
    private static bool GreetingReady(TalkEngine engine, string npcId)
    {
        const System.Reflection.BindingFlags inside = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var sessions = (System.Collections.IDictionary)typeof(TalkEngine).GetField("_sessions", inside)!.GetValue(engine)!;
        lock (typeof(TalkEngine).GetField("_gate", inside)!.GetValue(engine)!)
            return sessions[npcId] is { } s && s.GetType().GetField("Greeting", inside)!.GetValue(s) is Task { IsCompletedSuccessfully: true };
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheGreetingIsPreparedWhenAPlayerIsNearAndIsThereAtOnceOnOpening()
    {
        var server = new FakeModel { Delay = TimeSpan.FromMilliseconds(150), Reply = (_, _) => TurnJson("PREP") };
        using var rig = new Rig(server, patience: 5);
        rig.Engine.Prepare(1, "npc:5");
        Assert.True(rig.WaitFor(() => GreetingReady(rig.Engine, "npc:5")), "the greeting is prepared");   // the player walks up and the model finishes
        Assert.Equal(0, rig.Count());                                       // nothing is said before the player talks
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.Count() == 1, "the prepared greeting is shown at once");   // before Open returns: no clock needed (#2789)
        Assert.Equal(TalkBy.ServerModel, rig.Last().Turn.By);
        lock (server.Requests) Assert.Single(server.Requests, r => r.Messages.Count == TalkPrompt.ExampleMessages + 1);   // no second request for the greeting
        Assert.StartsWith(Ctx(5).Sheet.Greeting + "! ", rig.Last().Turn.Line);                  // the greeting in front, in code
    }

    [Fact]
    public void RepliesToAllThreeAnswersArePreparedAndTheUnusedOnesAreCancelled()
    {
        var server = new FakeModel { Reply = (r, n) => TurnJson("R" + n) };
        using var rig = new Rig(server);
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        Assert.True(rig.WaitFor(() => server.Requests.Count == 4), $"greeting + 3 prepared replies, got {server.Requests.Count}");
        // the three differ in their last message: the picked answer
        var last = server.Requests.Skip(1).Select(r => r.Messages[^1].Text).ToList();
        Assert.Equal(3, last.Distinct().Count());
        foreach (string picked in new[] { "R1 yes.", "R1 why?", "R1 no." }) Assert.Single(last, t => t.Contains($"\"{picked}\""));
        // the prefix is shared by all four
        Assert.Single(server.Requests.Select(r => r.System).Distinct());
        int before = server.Requests.Count;
        Assert.Equal(TalkAnswer.Ok, rig.Engine.Answer(1, "npc:5", 0, 1));
        Assert.True(rig.WaitFor(() => rig.Count() == 2));
        Assert.Equal(TalkBy.ServerModel, rig.Last().Turn.By);
        Assert.True(rig.Last().Turn.Line.StartsWith("R"), rig.Last().Turn.Line);       // one of the prepared replies
        // the turn after it prepares its own three; the answer itself needed no request of its own
        Assert.True(rig.WaitFor(() => server.Requests.Count == before + 3));
    }

    [Fact]
    public void PreparedRepliesCancelWhenTheyAreNotChosen()
    {
        var server = new FakeModel { Delay = TimeSpan.FromMilliseconds(1500), Reply = (r, n) => TurnJson("R" + n) };
        using var rig = new Rig(server, patience: 10);
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1, 8));                // the greeting takes 1.5 s
        Assert.True(rig.WaitFor(() => server.Requests.Count == 4));         // three replies now in flight
        Assert.Equal(TalkAnswer.Ok, rig.Engine.Answer(1, "npc:5", 0, 2));
        Assert.True(rig.WaitFor(() => server.Cancelled == 2), $"the two unused replies stop ({server.Cancelled})");
        Assert.True(rig.WaitFor(() => rig.Count() == 2, 8));
    }

    [Fact]
    public void ThePrefetchIsLimitedByTheModelsRoom()
    {
        var server = new FakeModel { Delay = TimeSpan.FromMilliseconds(300) };
        using var rig = new Rig(server, patience: 10, parallel: 1);
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        Assert.True(rig.WaitFor(() => server.Requests.Count >= 2), "one reply is prepared");
        Thread.Sleep(100);                                                  // a third one would leave no other trace
        Assert.Equal(2, server.Requests.Count);                             // the greeting and only one reply on a small model
    }

    [Fact]
    public void LeavingEndsTheConversationAndAFreshGreetingFollows()
    {
        using var rig = new Rig();
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        rig.Engine.Answer(1, "npc:5", 0, 0);
        Assert.True(rig.WaitFor(() => rig.Count() == 2));
        rig.Engine.Leave(1, "npc:5");
        Assert.Null(rig.Engine.Current("npc:5"));
        Assert.Equal(TalkAnswer.NoConversation, rig.Engine.Answer(1, "npc:5", 1, 0));
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 3));
        Assert.Equal(0, rig.Last().TurnNo);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void ModelTextOfAnEarlierTurnIsNotAcceptedForALaterOne()
    {
        // a reply that arrives for a conversation that ended must not appear in the next one
        var gate = new TaskCompletionSource<string?>();
        var host = new TalkHost
        {
            Context = id => Ctx(5), Distance = (_, _) => 2, Written = Written, HasModel = _ => true, Patience = 0.3, MinAnswerGap = 0,
            AskPeer = (_, _, _, _, _, _) => gate.Task,
        };
        using var engine = new TalkEngine(host);
        var seen = new List<TalkShown>();
        engine.Shown += s => { lock (seen) seen.Add(s); };
        engine.Open(1, "npc:5");
        SpinWait.SpinUntil(() => { lock (seen) return seen.Count == 1; }, 30000);
        Assert.Equal(TalkBy.Written, seen[0].Turn.By);                       // the PC was too slow
        engine.Leave(1, "npc:5");
        gate.SetResult(TurnJson("LATE"));
        Thread.Sleep(200);
        lock (seen) Assert.Single(seen);
    }

    private const string Full = "The test desk says there was a thing near Sierre at 14:05, 3 of them.";

    private static NewsBook Book(NewsEntry e) => new([new NewsPack(NewsPack.Format, "VS", DateTime.UtcNow, [e])]);

    // the model's turns, numbered, so none repeats
    private static FakeModel Numbered() => new() { Reply = (_, n) => TurnJson("M" + n) };

    private static void Play(Rig rig, string id, params int[] answers)
    {
        int seen = rig.Count();
        rig.Engine.Open(1, id);
        Assert.True(rig.WaitFor(() => rig.Count() == seen + 1), "turn 0");
        for (int t = 0; t < answers.Length; t++)
        {
            Assert.Equal(TalkAnswer.Ok, rig.Engine.Answer(1, id, t, answers[t]));
            Assert.True(rig.WaitFor(() => rig.Count() == seen + t + 2), $"turn {t + 1}");
        }
    }

    private static string All(NpcRequest r) => r.System + string.Join('\n', r.Messages.Select(m => m.Text));

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheFirstAnswerGetsTheModelsReplyAndTheNewsFollowsTheSecond()
    {
        var c = Ctx(NewsySeed(), "hut");
        var server = Numbered();
        using var rig = new Rig(server) { News = Book(Item("t:1", NewsKind.Event, "near " + c.Sheet.Home, Full)) };
        Play(rig, "npc:" + NewsySeed(), 0, 2);
        var (first, remark) = (rig.Seen[1], rig.Seen[2]);
        Assert.Equal((TalkBy.ServerModel, ""), (first.Turn.By, first.Turn.Beat));
        Assert.Equal((TalkBy.ServerModel, "news-lead", ""), (remark.Turn.By, remark.Turn.Beat, remark.Reason));
        Assert.StartsWith("M", remark.Turn.Line);                                  // the model's answer, then the remark
        Assert.Contains("y the way", remark.Turn.Line.Replace("Oh, and", "By the way"));
        Assert.Equal("Did you hear about it?", remark.Turn.Question);
        Assert.Equal(1, remark.Turn.MoreAt);
        lock (server.Requests) Assert.Contains(server.Requests, r => r.Messages[^1].Text.EndsWith("in one short sentence. Reply with {\"line\": ...} only.") && r.Schema == TalkPrompt.LineSchema);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void WithNoModelTheNewsRemarkFollowsAWrittenReaction()
    {
        var c = Ctx(NewsySeed(), "hut");
        using var rig = new Rig { News = Book(Item("t:1", NewsKind.Event, "near " + c.Sheet.Home, Full)) };
        Play(rig, "npc:" + NewsySeed(), 0, 0);
        var remark = rig.Last();
        Assert.Equal((TalkBy.News, "news-lead", "no model"), (remark.Turn.By, remark.Turn.Beat, remark.Reason));
        var replies = Written.Beats.First(b => b.Id == rig.Seen[1].Turn.Beat).Replies;
        Assert.StartsWith(replies[0] + " ", remark.Turn.Line);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheCheckedLineComesOnlyOnRequestAndNoRequestEverHoldsIt()
    {
        var c = Ctx(NewsySeed(), "hut");
        var server = Numbered();
        using var rig = new Rig(server) { News = Book(Item("t:1", NewsKind.Event, "near " + c.Sheet.Home, Full)) };
        string id = "npc:" + NewsySeed();
        Play(rig, id, 0, 0, 1, 0, 0);
        Assert.Equal(Full, rig.Seen[3].Turn.Line);
        Assert.Equal((TalkBy.News, "news"), (rig.Seen[3].Turn.By, rig.Seen[3].Reason));
        Assert.StartsWith(TalkNews.AfterFull[0] + " M", rig.Seen[4].Turn.Line);       // the reaction, then the model goes on
        Assert.Equal(TalkBy.ServerModel, rig.Seen[4].Turn.By);
        Assert.Equal(TalkAnswer.Ended, rig.Engine.Answer(1, id, 5, 0));
        Assert.DoesNotContain(rig.Engine.Memory.Of(id, 0).Exchanges, e => e.Line.Contains("test desk"));
        // and a later visit, with what the NPC remembers quoted
        rig.Engine.Open(1, id);
        Assert.True(rig.WaitFor(() => rig.Count() == 7));
        lock (server.Requests)
            Assert.All(server.Requests, r => { Assert.DoesNotContain("test desk", All(r)); Assert.DoesNotContain("14:05", All(r)); });
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void ADeclinedRemarkGetsItsOwnAnswerAndNoFullLine()
    {
        var c = Ctx(NewsySeed(), "hut");
        var server = Numbered();
        using var rig = new Rig(server) { News = Book(Item("t:2", NewsKind.Road, "near " + c.Sheet.Home, "The test desk says the road is closed.")) };
        Play(rig, "npc:" + NewsySeed(), 0, 0, 2);
        Assert.StartsWith(TalkNews.AfterLead[2] + " M", rig.Last().Turn.Line);
        Assert.DoesNotContain("closed", string.Join(" ", rig.Seen.Select(s => s.Turn.Line)));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void NewsThatExpiredBeforeItWasAskedForIsNotSaid()
    {
        var c = Ctx(NewsySeed(), "hut");
        var entry = Item("t:3", NewsKind.Road, "near " + c.Sheet.Home, "The test desk says the road is closed.", expires: DateTime.UtcNow.AddSeconds(3));
        using var rig = new Rig { News = Book(entry) };
        string id = "npc:" + NewsySeed();
        Play(rig, id, 0, 0);
        Assert.Equal("news-lead", rig.Last().Turn.Beat);
        Assert.True(SpinWait.SpinUntil(() => DateTime.UtcNow > entry.Fact.Expires, 30000));
        rig.Engine.Answer(1, id, 2, 1);
        Assert.True(rig.WaitFor(() => rig.Count() == 4));
        Assert.StartsWith("I have forgotten the details", rig.Last().Turn.Line);
    }

    [Fact]
    public void TwoNpcsNearEachOtherDoNotBringUpTheSameItem()
    {
        var seeds = Enumerable.Range(1, 400).Select(i => (ulong)i).Where(TalkNews.Brings).Take(2).ToArray();
        using var rig = new Rig { News = Book(Item("t:4", NewsKind.Event, "in the Valais", "The test desk says there is a fair.")) };
        foreach (ulong s in seeds) rig.Engine.Open(10 + (long)s, "npc:" + s);
        Assert.True(rig.WaitFor(() => rig.Seen.Count == 2));
        foreach (ulong s in seeds) rig.Engine.Answer(10 + (long)s, "npc:" + s, 0, 0);
        Assert.True(rig.WaitFor(() => rig.Seen.Count == 4));
        foreach (ulong s in seeds) rig.Engine.Answer(10 + (long)s, "npc:" + s, 1, 0);
        Assert.True(rig.WaitFor(() => rig.Seen.Count == 6));
        Assert.Equal(1, rig.Seen.Count(s => s.Turn.Beat == "news-lead"));
    }

    // ---- hand-written parts around a model's line ---------------------------------------------------------------

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheModelSaysGoodbyeAndTheClosingAnswersStayWritten()
    {
        var server = Numbered();
        using var rig = new Rig(server);
        Play(rig, "npc:5", 0, 0, 0, 0, 0);
        var last = rig.Last().Turn;
        Assert.Equal((TalkBy.ServerModel, "close", true), (last.By, last.Beat, last.Ends));
        Assert.StartsWith("M", last.Line);
        var closer = Assert.Single(Written.Closers, x => x.Question == last.Question);
        Assert.Equal(closer.Options, last.Options);
        Assert.DoesNotContain(closer.Line, last.Line);
        lock (server.Requests) Assert.Contains(server.Requests, r => r.Messages[^1].Text.Contains("say goodbye") && r.Schema == TalkPrompt.LineSchema);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void WithoutTheModelTheGoodbyeIsTheWrittenOneAndSaysWhy()
    {
        var trace = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var server = new FakeModel { Reply = (r, n) => r.Messages[^1].Text.Contains("say goodbye") ? null : TurnJson("M" + n) };
        using var engine = new TalkEngine(new TalkHost { Context = _ => Ctx(5, "hut"), Distance = (_, _) => 2, Written = Written, ServerModel = server, MinAnswerGap = 0, Patience = 20, Trace = trace.Enqueue });
        var seen = new System.Collections.Concurrent.ConcurrentQueue<TalkShown>();
        engine.Shown += seen.Enqueue;
        engine.Open(1, "npc:5");
        for (int t = 0; t < TalkLimits.MaxTurns; t++)
        {
            Assert.True(SpinWait.SpinUntil(() => seen.Count == t + 1, 30000), $"turn {t}");
            if (t < TalkLimits.MaxTurns - 1) engine.Answer(1, "npc:5", t, 0);
        }
        var last = seen.Last();
        Assert.Equal((TalkBy.Written, "close", "late", true), (last.Turn.By, last.Turn.Beat, last.Reason, last.Turn.Ends));
        var published = trace.Where(l => l.StartsWith("published ")).ToList();
        Assert.Equal(TalkLimits.MaxTurns, published.Count);
        Assert.Contains($"turn=5 by=Written beat=close reason=late chose=\"{last.Chose}\" line=\"{last.Turn.Line}\"", published[^1]);
    }

    [Fact]
    public void ARefusedReplyIsTheReason()
    {
        using var rig = new Rig(new FakeModel { Reply = (_, _) => "{\"line\":\"Do you bake?\",\"question\":\"Bread?\",\"options\":[\"a.\",\"b.\",\"c.\"]}" });
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        Assert.Equal("refused: a question inside the line", rig.Last().Reason);
    }

    private static string Line(string line) => JsonSerializer.Serialize(new { line, question = "Bread?", options = new[] { "Yes.", "Why?", "No." } });

    [Trait("Reads", "Repo")]
    [Fact]
    public void AComposedLineKeepsAsManyWholeSentencesAsFit()
    {
        string s1 = "I have baked bread in this very village since I was a small child.";
        string s2 = "My mother taught me and she was taught by hers in the same old kitchen.";
        string s3 = "Nobody else here gets up early enough to see the old ovens being lit at all.";
        var server = new FakeModel { Reply = (_, _) => Line($"{s1} {s2} {s3}") };
        Assert.True($"{s1} {s2} {s3}".Length <= TalkLimits.LineChars);      // inside the limits on its own, 45 words, not with a greeting
        using var rig = new Rig(server);
        rig.Engine.Open(1, "npc:5");
        Assert.True(rig.WaitFor(() => rig.Count() == 1));
        Assert.Equal($"{Ctx(5).Sheet.Greeting}! {s1} {s2}", rig.Last().Turn.Line);
        Assert.Equal(TalkBy.ServerModel, rig.Last().Turn.By);
        // not even the first sentence fits: a refused reply
        using var none = new Rig(new FakeModel { Reply = (_, _) => Line(string.Join(' ', Enumerable.Repeat("go", TalkLimits.LineWords))) });
        none.Engine.Open(1, "npc:5");
        Assert.True(none.WaitFor(() => none.Count() == 1));
        Assert.Equal((TalkBy.Written, "refused: a line too long for what goes with it"), (none.Last().Turn.By, none.Last().Reason));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheStreamedWordsStartWithWhatGoesInFront()
    {
        var c = Ctx(NewsySeed(), "hut");
        var server = Numbered();
        server.Halves = true;
        using var rig = new Rig(server) { News = Book(Item("t:5", NewsKind.Event, "near " + c.Sheet.Home, Full)) };
        var partial = new System.Collections.Concurrent.ConcurrentQueue<(int Turn, string Line)>();
        rig.Engine.Partial += (_, turn, line) => partial.Enqueue((turn, line));
        Play(rig, "npc:" + NewsySeed(), 0, 0, 2);
        Assert.Contains(partial, p => p.Turn == 0);
        Assert.All(partial.Where(p => p.Turn == 0), p => Assert.StartsWith(c.Sheet.Greeting + "! M", p.Line));
        Assert.All(partial.Where(p => p.Turn == 3), p => Assert.Matches("^(" + string.Join('|', TalkNews.AfterLead.Where(x => x.Length > 0).Select(System.Text.RegularExpressions.Regex.Escape)) + ") M", p.Line));
        Assert.All(partial.Where(p => p.Turn is 1 or 2), p => Assert.StartsWith("M", p.Line));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void AWrittenStandInStaysOnTheModelsSubjectOrSaysThatItChanges()
    {
        int stayed = 0, changed = 0;
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var c = Ctx(seed, Kinds[(int)(seed % (ulong)Kinds.Length)], seed % 4 == 0 ? "snow" : null);
            foreach (int turn in new[] { 0, 3 })
            {
                var prev = new TalkTurn("Model line.", "Model question?", ["a.", "b.", "c."]) { By = TalkBy.ServerModel, Subject = TalkPrompt.SubjectOf(c, turn) };
                var next = Written.Next(c, new TalkMemory(), prev, (int)Attitude.Curious, seed);
                Assert.DoesNotContain("Fair question", next.Line);
                if (TalkWritten.About(Written.Beats.First(b => b.Id == next.Beat), c, prev.Subject)) stayed++;
                else
                {
                    Assert.True(next.Line.Contains("something else") || next.Line.Contains("another thing"), $"{prev.Subject}: {next.Line}");
                    changed++;
                }
                Assert.True(TalkValidator.Clean(next.Line, 420, 70, out string why) != null, $"{next.Line} ({why})");
            }
        }
        Assert.True(stayed > 100, $"{stayed} stayed, {changed} changed");
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheMemoryOfTheServerIsDroppedWhenNobodyIsNearForAFewMinutes()
    {
        double now = 0;
        var host = new TalkHost { Context = id => Ctx(5), Distance = (_, _) => 2, Written = Written, Now = () => now };
        using var engine = new TalkEngine(host);
        engine.Open(1, "npc:5");
        SpinWait.SpinUntil(() => engine.CurrentTurnNo("npc:5") == 0, 30000);
        engine.Answer(1, "npc:5", 0, 0);
        SpinWait.SpinUntil(() => engine.CurrentTurnNo("npc:5") == 1, 30000);
        Assert.True(engine.Memory.Has("npc:5"));
        engine.Leave(1, "npc:5");
        now = 100; engine.Tick([new TalkPlayer(1, 0, [("npc:5", 300)])]);          // somebody within 400 m: kept
        now = 100 + TalkMemoryBook.ForgetAfter - 10; engine.Tick([new TalkPlayer(1, 0, [])]);
        Assert.True(engine.Memory.Has("npc:5"));
        now = 100 + TalkMemoryBook.ForgetAfter + 20; engine.Tick([new TalkPlayer(1, 0, [])]);
        Assert.False(engine.Memory.Has("npc:5"));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void AtMostThreeNpcsAreWarmForOnePlayer()
    {
        var server = new FakeModel { Delay = TimeSpan.FromSeconds(30) };
        double now = 0;
        var host = new TalkHost { Context = id => Ctx(5), Distance = (_, _) => 2, Written = Written, Now = () => now, ServerModel = server, MaxParallel = 9 };
        using var engine = new TalkEngine(host);
        var near = Enumerable.Range(0, 6).Select(i => ("npc:" + (i + 1), 10.0 + i)).ToList();
        for (int i = 0; i < 8; i++) { now += 1; engine.Tick([new TalkPlayer(1, 0, near)]); }
        Assert.InRange(engine.Warm(1), 1, TalkPlanner.PerPlayer);
        Assert.True(SpinWait.SpinUntil(() => { lock (server.Requests) return server.Requests.Count >= 1; }, 30000));
        Thread.Sleep(100);
        lock (server.Requests) Assert.InRange(server.Requests.Count, 1, TalkPlanner.PerPlayer);
    }
}

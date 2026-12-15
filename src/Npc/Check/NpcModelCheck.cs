using System;
using System.Diagnostics;
using System.Text.Json;
using Godot;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Npc.Model;

namespace UnitSport.Npc.Check;

/// <summary>
/// <c>--npc-model-check [hold]</c> (#2377): one request to <see cref="NpcModelHost.Current"/> built from a drawn NPC sheet with the turn's
/// JSON schema, as the dialogue will ask it (#2345). Settings come from the command line (<c>--npc-model local --npc-llama-server P
/// --npc-model-file F</c>): a test run never reads the player's settings.json. With <c>hold</c> the game stays up afterwards, for
/// <c>tools/npc-local-check.sh</c> to end it. Not in the quick tier: it needs the model.
/// </summary>
public static class NpcModelCheck
{
    public static bool Requested => CmdArgs.Has("--npc-model-check");

    private const string Schema = """
        {"type":"object","additionalProperties":false,"required":["line","question","options"],"properties":{
        "line":{"type":"string"},"question":{"type":"string"},
        "options":{"type":"array","minItems":3,"maxItems":3,"items":{"type":"object","additionalProperties":false,"required":["text"],"properties":{"text":{"type":"string"}}}}}}
        """;

    private const string Rules = "You write dialogue for one non-player character in an open-world video game set in Switzerland. Stay in character, "
        + "short and natural, no emojis. Reply with one JSON object only: {line, question, options}. line: what the character says to the player, "
        + "at most 25 words. question: one short question for the player. options: exactly 3 answers the player can pick, at most 10 words each, each {text}.\n\n";

    public static int Run()
    {
        GD.Print($"[npc-model-check] game pid {OS.GetProcessId()}");
        GD.Print($"[npc-model-check] adapter '{RenderingServer.GetVideoAdapterName()}' type {RenderingServer.GetVideoAdapterType()} "
            + $"vendor '{RenderingServer.GetVideoAdapterVendor()}' renderer {RenderingServer.GetCurrentRenderingMethod()} driver {RenderingServer.GetCurrentRenderingDriverName()}");
        var place = NpcPlace.At(GlobalPos.FromLv95(PoiCatalogue.FixtureE, PoiCatalogue.FixtureN, 900), "VS", "fr", PoiCatalogue.Fixture());
        var sheet = NpcSheet.Draw(7, place, new NpcMoment(new DateOnly(2026, 6, 17), 9), NpcPeople.Tables);
        var request = new NpcRequest(Rules + sheet.ForPrompt(), [NpcMessage.User("The player walks up to you and says hello. Greet them in character.")])
            { Schema = Schema, Timeout = TimeSpan.FromMinutes(5) };
        var model = NpcModelHost.Current;
        var clock = Stopwatch.StartNew();
        var reply = model.Ask(request).GetAwaiter().GetResult();
        GD.Print($"[npc-model-check] {reply.State} in {clock.Elapsed.TotalSeconds:F1} s: {reply.Text} {reply.Error}");
        bool ok = reply.Ok && Valid(reply.Text);
        GD.Print(ok ? "[npc-model-check] RESULT: ok" : "[npc-model-check] RESULT: FAILED");
        if (CmdArgs.Value("--npc-model-check") == "hold")
        {
            GD.Print("[npc-model-check] holding");
            for (int i = 0; i < 3000; i++) OS.DelayMsec(200);   // ten minutes at most: the script ends the game
        }
        return ok ? 0 : 1;
    }

    private static bool Valid(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            return root.GetProperty("line").GetString()?.Length > 0 && root.GetProperty("options").GetArrayLength() == 3;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return false; }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnitSport.Adventure.Errands;

namespace UnitSport.Npc;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/sheets.md).

/// <summary>
/// NPCs that appear together (#2344): the group is drawn first (a family, colleagues, a club, the regulars at the Beiz) with what they
/// share, then each member's sheet starts from it. All share <see cref="Home"/>, <see cref="Language"/>, <see cref="Status"/> and
/// <see cref="Topic"/> (each member's first topic) and do the same thing (<see cref="NpcSheet.Activity"/>); a family its surname too, colleagues their job.
/// </summary>
public sealed record NpcGroup
{
    public const int MaxSize = 5;

    public ulong Seed { get; init; }
    /// <summary>The kind: "family", "colleagues"...</summary>
    public string Kind { get; init; } = "";
    /// <summary>As a prompt says it: "the Meiringen brass band".</summary>
    public string Label { get; init; } = "";
    public string Home { get; init; } = "";
    public string Language { get; init; } = "";
    public string Status { get; init; } = "";
    public string Topic { get; init; } = "";
    public IReadOnlyList<NpcSheet> Members { get; init; } = [];

    /// <summary>What a member's prompt says of the others: "You are with Reto (father, 48) and Lea (daughter, 17). Together you are a family."</summary>
    public string ForPrompt(NpcSheet member)
    {
        var others = Members.Where(m => m.Seed != member.Seed).Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.FirstName} ({m.Role}, {m.Age})"));
        // "the mother", but not "the colleague" among colleagues
        string part = Members.Count(m => m.Role == member.Role) == 1 ? $"; you are the {member.Role}" : "";
        return $"You are with {string.Join(" and ", others)}. Together you are {Label}{part}. You were talking about {Topic}.";
    }

    /// <summary>A group of <paramref name="size"/> (2 to <see cref="MaxSize"/>). The same seed, place, day and size give the same group.</summary>
    public static NpcGroup Draw(ulong seed, NpcPlace place, NpcMoment moment, int size, NpcTables tables)
    {
        size = Math.Clamp(size, 2, MaxSize);
        var tags = new HashSet<string>(place.Tags, StringComparer.Ordinal);
        string status = NpcSheet.DrawStatus(seed, place, tables, tags);
        tags.Add("status:" + status);
        var kind = NpcTables.ByWeight(tables.Groups.Where(g => size >= g.Size[0] && size <= g.Size[1] && NpcTables.Fits(g.If, g.Not, tags)),
            g => g.Weight, NpcTables.Roll(seed, "group")) ?? Friends;
        tags.Add("group:" + kind.Text);
        var (home, names) = NpcSheet.DrawHome(seed, place, tables, tags, status);
        string? job = kind.SameJob ? NpcSheet.DrawJob(seed, place, tables, tags, NpcSheet.AnyAge) : null;
        var label = NpcTables.Pick(kind.Labels, NpcTables.Roll(seed, "label"), tags, NpcSheet.AnyAge, place.Names);

        // the shared topic and activity are the day's; the topic is the group's own, else anybody's
        ulong day = NpcSheet.DaySeed(seed, moment);
        var today = new HashSet<string>(tags, StringComparer.Ordinal);
        today.UnionWith(moment.Tags());
        var topic = NpcTables.Pick(kind.Topics.Length > 0 ? kind.Topics : tables.Topics, NpcTables.Roll(day, "topic"), today, NpcSheet.AnyAge, place.Names);
        string about = topic == null ? "the weather" : NpcTables.Fill(topic.Text, place.Names)!;
        string activity = NpcSheet.DrawActivity(day, place, moment, tables, today, NpcSheet.AnyAge);

        var members = new List<NpcSheet>();
        for (int i = 0; i < size; i++)
        {
            var role = kind.Roles[Math.Min(i, kind.Roles.Length - 1)];
            members.Add(NpcSheet.Draw(ErrandHash.Mix(seed + (ulong)i + 1), place, moment, tables, new NpcGiven
            {
                Status = status, Home = home, Job = job, Female = role.Female, Age = (role.Age[0], role.Age[1]), Role = role.Text, Topic = about, Activity = activity,
                // a family's names are one family's, tourists come from one town; a club's members each have their own
                Names = kind.SameSurname || status == "tourist" ? names : null,
                Surname = kind.SameSurname && i > 0 ? members[0].Surname : null,
                Tags = ["group:" + kind.Text], Taken = members.ConvertAll(m => m.FirstName),
            }));
        }
        return new NpcGroup
        {
            Seed = seed, Kind = kind.Text, Label = label == null ? "a group of friends" : NpcTables.Fill(label.Text, place.Names)!,
            Home = home, Language = members[0].Language, Status = status, Topic = about, Members = members,
        };
    }

    private static readonly NpcGroupRow Friends = new() { Text = "friends", Roles = [new NpcRole { Text = "friend" }] };
}

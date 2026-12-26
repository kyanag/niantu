using System.Text.Json;
using Niantu.Content;
using Niantu.Core;

namespace Party;

/// <summary>One choice on a dialogue node (stage/flag preconditions are content).</summary>
public readonly record struct PartyChoice(string Label, int Next, int RequireStage, string? RequireFlag);

/// <summary>One dialogue node. Node-enter effects (quest give / complete / flag)
/// are data, not code; this is the ④ take on #3 dialogue + quest state.</summary>
public readonly record struct PartyDialogNode(
    string Id, string Speaker, string[] Lines, PartyChoice[] Choices,
    int Next, int QuestGive, int CompleteQuest, string? FlagSet);

public static class PartyContent
{
    public const string DialogJson = """
        {
          "rows": [
            {
              "id": "elder.root", "speaker": "ELDER",
              "lines": ["The ruins to the east stir again.", "Three guardians block the road."],
              "choices": [
                { "label": "ACCEPT QUEST", "next": 1, "requireStage": 0, "requireFlag": null },
                { "label": "TURN IN QUEST", "next": 2, "requireStage": 2, "requireFlag": null },
                { "label": "LEAVE", "next": -1, "requireStage": -1, "requireFlag": null }
              ],
              "next": -1, "questGive": 0, "completeQuest": 0, "flagSet": null
            },
            {
              "id": "elder.accept", "speaker": "ELDER",
              "lines": ["Take your party and clear them."],
              "choices": [], "next": -1, "questGive": 1, "completeQuest": 0, "flagSet": null
            },
            {
              "id": "elder.reward", "speaker": "ELDER",
              "lines": ["The road is open. Well fought!"],
              "choices": [], "next": -1, "questGive": 0, "completeQuest": 1, "flagSet": null
            },
            {
              "id": "scout.root", "speaker": "SCOUT",
              "lines": ["Your party follows in formation.", "I mapped the ruins ahead."],
              "choices": [
                { "label": "ASK ABOUT GUARD", "next": 4, "requireStage": 1, "requireFlag": null },
                { "label": "THANK YOU", "next": -1, "requireStage": -1, "requireFlag": null }
              ],
              "next": -1, "questGive": 0, "completeQuest": 0, "flagSet": null
            },
            {
              "id": "scout.guard", "speaker": "SCOUT",
              "lines": ["The iron guard hits hard.", "Strike between its pauses."],
              "choices": [], "next": -1, "questGive": 0, "completeQuest": 0, "flagSet": "scout.told"
            }
          ]
        }
        """;

    public static readonly ContentTable<PartyDialogNode> Nodes = ContentLoader.FromJson(
        DialogJson,
        row =>
        {
            row.Only("speaker", "lines", "choices", "next", "questGive", "completeQuest", "flagSet");
            var choices = new List<PartyChoice>();
            foreach (var choice in row.RequireRows("choices"))
            {
                choice.Only("label", "next", "requireStage", "requireFlag");
                choices.Add(new PartyChoice(
                    choice.RequireString("label"),
                    choice.RequireInt32("next"),
                    choice.RequireInt32("requireStage"),
                    choice.OptionalString("requireFlag")));
            }
            return new PartyDialogNode(
                row.RequireString("id"),
                row.RequireString("speaker"),
                row.RequireStringArray("lines").ToArray(),
                choices.ToArray(),
                row.RequireInt32("next"),
                row.RequireInt32("questGive"),
                row.RequireInt32("completeQuest"),
                row.OptionalString("flagSet"));
        },
        "<party:dialog>");
}

/// <summary>Quest state machine (stage 0 = not accepted, 1 = active, 2 = ready, 3 = completed).</summary>
public sealed class PartyQuestState
{
    public int Stage;
    public int Kills;
    public int Goal;

    public static readonly IResourceCodec<PartyQuestState> Codec = new QuestCodec();

    private sealed class QuestCodec : IResourceCodec<PartyQuestState>
    {
        public void Write(Utf8JsonWriter writer, PartyQuestState value)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.Stage);
            writer.WriteNumberValue(value.Kills);
            writer.WriteNumberValue(value.Goal);
            writer.WriteEndArray();
        }

        public PartyQuestState Read(JsonElement element)
        {
            var a = element.EnumerateArray().ToArray();
            return new PartyQuestState { Stage = a[0].GetInt32(), Kills = a[1].GetInt32(), Goal = a[2].GetInt32() };
        }
    }
}

/// <summary>Sorted string flag set (dialogue conditions); sorted order keeps snapshots canonical.</summary>
public sealed class PartyFlags
{
    public readonly List<string> Items = new();

    public bool Has(string flag) => Items.Contains(flag);

    public bool Add(string flag)
    {
        if (Items.Contains(flag)) return false;
        Items.Add(flag);
        Items.Sort(StringComparer.Ordinal);
        return true;
    }

    public static readonly IResourceCodec<PartyFlags> Codec = new FlagsCodec();

    private sealed class FlagsCodec : IResourceCodec<PartyFlags>
    {
        public void Write(Utf8JsonWriter writer, PartyFlags value)
        {
            writer.WriteStartArray();
            foreach (var item in value.Items)
                writer.WriteStringValue(item);
            writer.WriteEndArray();
        }

        public PartyFlags Read(JsonElement element)
        {
            var flags = new PartyFlags();
            foreach (var item in element.EnumerateArray())
                flags.Items.Add(item.GetString()!);
            return flags;
        }
    }
}

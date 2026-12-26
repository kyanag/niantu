using System.Text.Json;
using Niantu.Content;
using Niantu.Core;

namespace Arpg;

/// <summary>One generated room, in dungeon tile coordinates.</summary>
public readonly record struct ArpgRoom(int X, int Y, int W, int H);

/// <summary>Generated room layout (state, snapshotted as a resource so the
/// minimap projection reads it from state instead of regenerating).</summary>
public sealed class ArpgRoomGrid
{
    public readonly List<ArpgRoom> Rooms = new();

    public static readonly IResourceCodec<ArpgRoomGrid> Codec = new RoomGridCodec();

    private sealed class RoomGridCodec : IResourceCodec<ArpgRoomGrid>
    {
        public void Write(Utf8JsonWriter writer, ArpgRoomGrid value)
        {
            writer.WriteStartArray();
            foreach (var r in value.Rooms)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(r.X);
                writer.WriteNumberValue(r.Y);
                writer.WriteNumberValue(r.W);
                writer.WriteNumberValue(r.H);
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
        }

        public ArpgRoomGrid Read(JsonElement element)
        {
            var grid = new ArpgRoomGrid();
            foreach (var item in element.EnumerateArray())
            {
                var a = item.EnumerateArray().ToArray();
                grid.Rooms.Add(new ArpgRoom(a[0].GetInt32(), a[1].GetInt32(), a[2].GetInt32(), a[3].GetInt32()));
            }
            return grid;
        }
    }
}

/// <summary>One identified item in the inventory or equipped slot (id reference + rolled power).</summary>
public readonly record struct ArpgItem(int AffixId, int Power, int Rare);

public sealed class ArpgInventory
{
    public readonly List<ArpgItem> Items = new();

    public static readonly IResourceCodec<ArpgInventory> Codec = new InventoryCodec();

    private sealed class InventoryCodec : IResourceCodec<ArpgInventory>
    {
        public void Write(Utf8JsonWriter writer, ArpgInventory value)
        {
            writer.WriteStartArray();
            foreach (var item in value.Items)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(item.AffixId);
                writer.WriteNumberValue(item.Power);
                writer.WriteNumberValue(item.Rare);
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
        }

        public ArpgInventory Read(JsonElement element)
        {
            var inv = new ArpgInventory();
            foreach (var item in element.EnumerateArray())
            {
                var a = item.EnumerateArray().ToArray();
                inv.Items.Add(new ArpgItem(a[0].GetInt32(), a[1].GetInt32(), a[2].GetInt32()));
            }
            return inv;
        }
    }
}

public sealed class ArpgEquipped
{
    public ArpgItem Item;

    public static readonly IResourceCodec<ArpgEquipped> Codec = new EquippedCodec();

    private sealed class EquippedCodec : IResourceCodec<ArpgEquipped>
    {
        public void Write(Utf8JsonWriter writer, ArpgEquipped value)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.Item.AffixId);
            writer.WriteNumberValue(value.Item.Power);
            writer.WriteNumberValue(value.Item.Rare);
            writer.WriteEndArray();
        }

        public ArpgEquipped Read(JsonElement element)
        {
            var a = element.EnumerateArray().ToArray();
            return new ArpgEquipped { Item = new ArpgItem(a[0].GetInt32(), a[1].GetInt32(), a[2].GetInt32()) };
        }
    }
}

/// <summary>Affix content row (environment, loaded through Niantu.Content's loud
/// `{ rows: [...] }` contract; never part of snapshots or hashes).</summary>
public readonly record struct ArpgAffix(string Id, int Power, int Rare, string Label);

public static class ArpgContent
{
    public const string AffixTableJson = """
        {
          "rows": [
            { "id": "affix.might", "power": 1, "rare": 1, "label": "Might" },
            { "id": "affix.vigor", "power": 2, "rare": 1, "label": "Vigor" },
            { "id": "affix.ember", "power": 3, "rare": 2, "label": "Ember" },
            { "id": "affix.frost", "power": 4, "rare": 2, "label": "Frost" }
          ]
        }
        """;

    public static readonly ContentTable<ArpgAffix> Affixes = ContentLoader.FromJson(
        AffixTableJson,
        row => new ArpgAffix(
            row.RequireString("id"),
            row.RequireInt32("power"),
            row.RequireInt32("rare"),
            row.RequireString("label")),
        "<arpg:affixes>");

    /// <summary>Roll one affix index from the deterministic RNG stream.</summary>
    public static int RollAffixIndex(TickContext ctx)
    {
        var count = Affixes.Count;
        return ctx.RngInt(0, count);
    }

    public static ArpgAffix ByIndex(int index) => Affixes.Entries[index].Value;
}

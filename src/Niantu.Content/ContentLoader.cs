using System.Text.Json;

namespace Niantu.Content;

/// <summary>
/// Loads a content table from its JSON form. The engine owns the table shape
/// and the loud load contract -- <c>{ "rows": [ ... ] }</c>, each row an
/// object with a unique non-empty "id", file order preserved -- while row
/// shapes are game-owned: <paramref name="readRow"/> is a plain function from
/// one validated row to the game's row type. Every failure (bad JSON, wrong
/// root shape, rows missing, row not an object, missing/empty/duplicate id,
/// and anything the row reader rejects) throws
/// <see cref="InvalidDataException"/> with "{source}: {path}" context at load
/// time. Content is environment: it never enters snapshots or hashes.
/// </summary>
public static class ContentLoader
{
    /// <summary>Loads a table from a JSON string.</summary>
    public static ContentTable<T> FromJson<T>(string json, Func<ContentRow, T> readRow, string source = "<memory>")
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{source}: invalid JSON: {exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{source}: table root must be an object with a \"rows\" array");
            if (!root.TryGetProperty("rows", out var rows))
                throw new InvalidDataException($"{source}: missing required field 'rows'");
            if (rows.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"{source}: field 'rows' must be an array");

            var entries = new List<ContentEntry<T>>();
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            var index = 0;
            foreach (var element in rows.EnumerateArray())
            {
                var path = $"rows[{index}]";
                if (element.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"{source}: {path}: each row must be an object");

                var row = new ContentRow(element, source, path);
                var id = row.RequireString("id");
                if (id.Length == 0)
                    throw new InvalidDataException($"{source}: {path}: row id must not be empty");
                if (seen.TryGetValue(id, out var first))
                    throw new InvalidDataException(
                        $"{source}: {path}: duplicate row id '{id}' (already defined at rows[{first}])");

                seen.Add(id, index);
                entries.Add(new ContentEntry<T>(id, readRow(row)));
                index++;
            }

            return new ContentTable<T>(source, entries);
        }
    }

    /// <summary>Loads a table from a JSON file (content/&lt;name&gt;.json style paths).</summary>
    public static ContentTable<T> LoadFile<T>(string path, Func<ContentRow, T> readRow) =>
        FromJson(File.ReadAllText(path), readRow, path);
}

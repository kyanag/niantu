using System.Text.Json;

namespace Niantu.Content;

/// <summary>
/// One JSON object in a content table, with loud and located validation.
/// Accessors are pure reads over the row's JSON: a missing required field, a
/// wrong type or a field outside the declared set throws
/// <see cref="InvalidDataException"/> naming the source, the row path and the
/// field (e.g. "content/recipes.json: rows[3].ingredients[1]: field 'count'
/// must be a 32-bit integer"), so bad content fails the load at startup
/// instead of surprising anyone mid-run. Absent-or-null fields are the only
/// thing the Optional* accessors forgive -- a present field must have the
/// declared type. Integers must be integer-shaped JSON numbers ("3.0" is not
/// an integer here).
///
/// A row is only valid while the loader runs the game's row reader; readers
/// return their own row values, and <see cref="Raw"/> detaches a field as a
/// cloned <see cref="JsonElement"/> for open shapes.
/// </summary>
public readonly struct ContentRow
{
    private readonly JsonElement _element;
    private readonly string _source;
    private readonly string _path;

    internal ContentRow(JsonElement element, string source, string path)
    {
        _element = element;
        _source = source;
        _path = path;
    }

    /// <summary>The file (or label) this row was loaded from; error context.</summary>
    public string Source => _source;

    /// <summary>Where the row sits in its file ("rows[3].choices[1]"); error context.</summary>
    public string Path => _path;

    /// <summary>
    /// Declares this row's complete field set: anything else in the JSON is a
    /// typo and fails the load. The table's "id" is always allowed.
    /// </summary>
    public void Only(params string[] fields)
    {
        var allowed = new HashSet<string>(fields, StringComparer.Ordinal) { "id" };
        foreach (var property in _element.EnumerateObject())
        {
            if (allowed.Contains(property.Name)) continue;
            var known = string.Join(", ", allowed.OrderBy(name => name, StringComparer.Ordinal));
            throw Error($"unknown field '{property.Name}' (known: {known})");
        }
    }

    /// <summary>Required string field.</summary>
    public string RequireString(string name) => AsString(Required(name), name);

    /// <summary>String field, or null when absent (or JSON null).</summary>
    public string? OptionalString(string name) =>
        Field(name) is { } value ? AsString(value, name) : null;

    /// <summary>Required 32-bit integer field ("3.0" is rejected).</summary>
    public int RequireInt32(string name) => AsInt32(Required(name), name);

    /// <summary>32-bit integer field, or null when absent (or JSON null).</summary>
    public int? OptionalInt32(string name) =>
        Field(name) is { } value ? AsInt32(value, name) : null;

    /// <summary>Required float field (integer JSON numbers are accepted).</summary>
    public float RequireSingle(string name) => AsSingle(Required(name), name);

    /// <summary>Float field, or null when absent (or JSON null).</summary>
    public float? OptionalSingle(string name) =>
        Field(name) is { } value ? AsSingle(value, name) : null;

    /// <summary>Required boolean field.</summary>
    public bool RequireBoolean(string name) => AsBoolean(Required(name), name);

    /// <summary>Boolean field, or null when absent (or JSON null).</summary>
    public bool? OptionalBoolean(string name) =>
        Field(name) is { } value ? AsBoolean(value, name) : null;

    /// <summary>Required array-of-strings field (empty array is fine).</summary>
    public IReadOnlyList<string> RequireStringArray(string name) =>
        AsStringArray(Required(name), name);

    /// <summary>Array-of-strings field, or empty when absent (or JSON null).</summary>
    public IReadOnlyList<string> OptionalStringArray(string name) =>
        Field(name) is { } value ? AsStringArray(value, name) : Array.Empty<string>();

    /// <summary>Required nested object field.</summary>
    public ContentRow RequireRow(string name) => AsRow(Required(name), name);

    /// <summary>Nested object field, or null when absent (or JSON null).</summary>
    public ContentRow? OptionalRow(string name) =>
        Field(name) is { } value ? AsRow(value, name) : null;

    /// <summary>Required array-of-objects field (empty array is fine).</summary>
    public IReadOnlyList<ContentRow> RequireRows(string name) =>
        AsRows(Required(name), name);

    /// <summary>Array-of-objects field, or empty when absent (or JSON null).</summary>
    public IReadOnlyList<ContentRow> OptionalRows(string name) =>
        Field(name) is { } value ? AsRows(value, name) : Array.Empty<ContentRow>();

    /// <summary>
    /// Detaches a field as a cloned <see cref="JsonElement"/> for open shapes;
    /// the clone stays valid after the load (the row itself does not).
    /// </summary>
    public JsonElement Raw(string name) => Required(name).Clone();

    private JsonElement? Field(string name)
    {
        if (!_element.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.Null ? null : value;
    }

    private JsonElement Required(string name) =>
        Field(name) ?? throw Error($"missing required field '{name}'");

    private string AsString(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw Error($"field '{name}' must be a string");

    private int AsInt32(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : throw Error($"field '{name}' must be a 32-bit integer");

    private float AsSingle(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var number)
            ? number
            : throw Error($"field '{name}' must be a number");

    private bool AsBoolean(JsonElement value, string name) =>
        value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : throw Error($"field '{name}' must be a boolean");

    private IReadOnlyList<string> AsStringArray(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Array)
            throw Error($"field '{name}' must be an array of strings");
        var items = new List<string>();
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            items.Add(item.ValueKind == JsonValueKind.String
                ? item.GetString()!
                : throw Error($"field '{name}'[{index}] must be a string"));
            index++;
        }
        return items;
    }

    private ContentRow AsRow(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object
            ? new ContentRow(value, _source, $"{_path}.{name}")
            : throw Error($"field '{name}' must be an object");

    private IReadOnlyList<ContentRow> AsRows(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Array)
            throw Error($"field '{name}' must be an array of objects");
        var rows = new List<ContentRow>();
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            rows.Add(item.ValueKind == JsonValueKind.Object
                ? new ContentRow(item, _source, $"{_path}.{name}[{index}]")
                : throw Error($"field '{name}'[{index}] must be an object"));
            index++;
        }
        return rows;
    }

    private InvalidDataException Error(string message) =>
        new($"{_source}: {_path}: {message}");
}

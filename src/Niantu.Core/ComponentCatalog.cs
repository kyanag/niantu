using System.Text.Json;

namespace Niantu.Core;

[AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class)]
public sealed class ComponentAttribute : Attribute
{
    public ComponentAttribute(string name) => Name = name;
    public string Name { get; }
}

public sealed class FieldSchema
{
    public required string Name { get; init; }
    public required string Type { get; init; }
    /// <summary>Optional doc comment (from the component's XML docs).</summary>
    public string? Doc { get; init; }
}

public sealed class ComponentSchema
{
    public required string Name { get; init; }
    public required Type ClrType { get; init; }
    public required IReadOnlyList<FieldSchema> Fields { get; init; }
    internal Func<IComponentStore> CreateStore { get; init; } = null!;
}

public sealed class ResourceSchema
{
    public required string Name { get; init; }
    public required Type ClrType { get; init; }
}

/// <summary>The conventional debug name of an entity. Registered automatically.</summary>
[Component("Name")]
public struct Name
{
    public string Value;
}

internal interface IComponentStore
{
    string Name { get; }
    Type ComponentType { get; }
    bool Has(int id);
    bool Remove(int id);
    void Clear();
    JsonElement Serialize(int id);
    void DeserializeAndSet(int id, JsonElement element);
    bool TryGetField(int id, string fieldName, out object? field);
}

internal sealed class ComponentStore<T> : IComponentStore where T : struct
{
    private readonly IComponentCodec<T> _codec;

    private readonly Dictionary<int, T> _items = new();

    public ComponentStore(IComponentCodec<T> codec) => _codec = codec;

    public string Name => _codec.Name;
    public Type ComponentType => typeof(T);

    public bool Has(int id) => _items.ContainsKey(id);

    public void Set(int id, T value) => _items[id] = value;

    public bool TryGet(int id, out T value) => _items.TryGetValue(id, out value);

    public T Get(int id) =>
        _items.TryGetValue(id, out var value)
            ? value
            : throw new GameQueryException($"entity id {id} has no component '{Name}'");

    public bool Remove(int id) => _items.Remove(id);

    public void Clear() => _items.Clear();

    public JsonElement Serialize(int id) =>
        JsonCodec.Write(writer => _codec.Write(writer, _items[id]));

    public void DeserializeAndSet(int id, JsonElement element)
    {
        _items[id] = _codec.Read(element);
    }

    public bool TryGetField(int id, string fieldName, out object? field)
    {
        if (_items.TryGetValue(id, out var value)) return _codec.TryGetField(value, fieldName, out field);
        field = null;
        return false;
    }
}

/// <summary>
/// Declares which component structs exist and what fields they have.
/// Every component is registered with an <see cref="IComponentCodec{T}"/> that
/// carries the schema and the canonical snapshot codec; the runtime never
/// reflects over component types (see Niantu.CodeGen for the generated ones).
/// </summary>
public sealed class ComponentCatalog
{
    private readonly Dictionary<Type, ComponentSchema> _byType = new();
    private readonly Dictionary<string, ComponentSchema> _byName = new(StringComparer.Ordinal);
    private readonly List<ComponentSchema> _ordered = new();

    public ComponentCatalog() => Register(new NameCodec());

    public IReadOnlyList<ComponentSchema> Components => _ordered;

    public ComponentSchema Register<T>(IComponentCodec<T> codec) where T : struct
    {
        if (codec is null) throw new ArgumentNullException(nameof(codec));

        var type = typeof(T);
        if (_byType.ContainsKey(type))
            throw new InvalidOperationException($"component type '{type.Name}' is already registered");
        if (_byName.ContainsKey(codec.Name))
            throw new InvalidOperationException($"component name '{codec.Name}' is already registered");

        var schema = new ComponentSchema
        {
            Name = codec.Name,
            ClrType = type,
            Fields = codec.Fields,
            CreateStore = () => new ComponentStore<T>(codec)
        };

        _byType.Add(type, schema);
        _byName.Add(codec.Name, schema);
        _ordered.Add(schema);
        return schema;
    }

    public ComponentSchema? FindByName(string name) =>
        _byName.TryGetValue(name, out var schema) ? schema : null;

    internal ComponentSchema GetByType(Type type) =>
        _byType.TryGetValue(type, out var schema)
            ? schema
            : throw new GameQueryException($"component type '{type.Name}' is not registered");
}

/// <summary>Hand-written codec for Core's own <see cref="Name"/> component.</summary>
internal sealed class NameCodec : IComponentCodec<Name>
{
    private static readonly FieldSchema[] FieldSchemas =
    {
        new FieldSchema { Name = "Value", Type = "string", Doc = "The debug name of the entity." }
    };

    public string Name => "Name";

    public IReadOnlyList<FieldSchema> Fields => FieldSchemas;

    public void Write(Utf8JsonWriter writer, in Name value)
    {
        writer.WriteStartObject();
        if (value.Value is null) writer.WriteNull("Value");
        else writer.WriteString("Value", value.Value);
        writer.WriteEndObject();
    }

    public Name Read(JsonElement element) =>
        new Name
        {
            Value = element.TryGetProperty("Value", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()!
                : null!
        };

    public bool TryGetField(in Name value, string fieldName, out object? field)
    {
        if (fieldName == "Value")
        {
            field = value.Value;
            return true;
        }

        field = null;
        return false;
    }
}

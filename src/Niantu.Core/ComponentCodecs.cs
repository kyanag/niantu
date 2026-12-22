using System.Buffers;
using System.Text.Json;

namespace Niantu.Core;

/// <summary>
/// Canonical JSON codec and field access for one component struct. Codecs are
/// generated (Niantu.CodeGen) or hand-written (Core's own components); the
/// runtime never reflects over component types, which keeps snapshots
/// deterministic and NativeAOT-ready.
/// </summary>
public interface IComponentCodec<T> where T : struct
{
    /// <summary>Stable component name used by snapshots, queries and watch.</summary>
    string Name { get; }

    /// <summary>Fields in canonical (declaration) order.</summary>
    IReadOnlyList<FieldSchema> Fields { get; }

    /// <summary>Writes the canonical JSON form: an object with fields in canonical order.</summary>
    void Write(Utf8JsonWriter writer, in T value);

    /// <summary>Reads the canonical JSON form; missing fields keep their defaults.</summary>
    T Read(JsonElement element);

    /// <summary>Field access for query paths and watch expressions.</summary>
    bool TryGetField(in T value, string fieldName, out object? field);
}

/// <summary>Non-generic codec surface used by the stores and the snapshot pipeline.</summary>
internal interface IComponentCodec
{
    Type ComponentType { get; }
    string Name { get; }
    IReadOnlyList<FieldSchema> Fields { get; }
    void Write(Utf8JsonWriter writer, object boxed);
    object ReadBoxed(JsonElement element);
    bool TryGetField(object boxed, string fieldName, out object? field);
}

internal sealed class ComponentCodecBox<T> : IComponentCodec where T : struct
{
    private readonly IComponentCodec<T> _codec;

    public ComponentCodecBox(IComponentCodec<T> codec) => _codec = codec;

    public Type ComponentType => typeof(T);
    public string Name => _codec.Name;
    public IReadOnlyList<FieldSchema> Fields => _codec.Fields;

    public void Write(Utf8JsonWriter writer, object boxed) => _codec.Write(writer, (T)boxed);

    public object ReadBoxed(JsonElement element) => _codec.Read(element);

    public bool TryGetField(object boxed, string fieldName, out object? field) =>
        _codec.TryGetField((T)boxed, fieldName, out field);
}

/// <summary>Small helpers for building canonical JSON elements without reflection.</summary>
internal static class JsonCodec
{
    /// <summary>Runs a writer callback and returns the resulting JSON element.</summary>
    public static JsonElement Write(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            write(writer);
        }

        using var document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    /// <summary>Writes one JSON value with the same conventions as the canonical form.</summary>
    public static void WriteValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null: writer.WriteNullValue(); break;
            case string text: writer.WriteStringValue(text); break;
            case bool flag: writer.WriteBooleanValue(flag); break;
            case int number: writer.WriteNumberValue(number); break;
            case uint number: writer.WriteNumberValue(number); break;
            case long number: writer.WriteNumberValue(number); break;
            case ulong number: writer.WriteNumberValue(number); break;
            case float number: writer.WriteNumberValue(number); break;
            case double number: writer.WriteNumberValue(number); break;
            default:
                throw new GameQueryException(
                    $"value of type '{value.GetType().Name}' has no canonical JSON codec");
        }
    }
}

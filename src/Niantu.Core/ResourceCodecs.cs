using System.Text.Json;

namespace Niantu.Core;

/// <summary>
/// Canonical JSON codec for one resource value type. Resources may carry game
/// state beyond components; their snapshot form goes through a codec instead of
/// runtime reflection so snapshots stay deterministic and NativeAOT-ready.
/// </summary>
public interface IResourceCodec<T>
{
    void Write(Utf8JsonWriter writer, T value);
    T Read(JsonElement element);
}

internal interface IResourceCodec
{
    Type ValueType { get; }
    void Write(Utf8JsonWriter writer, object? value);
    object? Read(JsonElement element);
}

internal sealed class ResourceCodecBox<T> : IResourceCodec
{
    private readonly IResourceCodec<T> _codec;

    public ResourceCodecBox(IResourceCodec<T> codec) => _codec = codec;

    public Type ValueType => typeof(T);

    public void Write(Utf8JsonWriter writer, object? value) => _codec.Write(writer, (T)value!);

    public object? Read(JsonElement element) => _codec.Read(element);
}

/// <summary>Built-in codecs for the primitive resource types.</summary>
public static class ResourceCodecs
{
    private static readonly IReadOnlyDictionary<Type, object> BuiltIns = new Dictionary<Type, object>
    {
        [typeof(int)] = new PrimitiveCodec<int>((w, v) => w.WriteNumberValue(v), e => e.GetInt32()),
        [typeof(uint)] = new PrimitiveCodec<uint>((w, v) => w.WriteNumberValue(v), e => e.GetUInt32()),
        [typeof(long)] = new PrimitiveCodec<long>((w, v) => w.WriteNumberValue(v), e => e.GetInt64()),
        [typeof(ulong)] = new PrimitiveCodec<ulong>((w, v) => w.WriteNumberValue(v), e => e.GetUInt64()),
        [typeof(float)] = new PrimitiveCodec<float>((w, v) => w.WriteNumberValue(v), e => e.GetSingle()),
        [typeof(double)] = new PrimitiveCodec<double>((w, v) => w.WriteNumberValue(v), e => e.GetDouble()),
        [typeof(bool)] = new PrimitiveCodec<bool>((w, v) => w.WriteBooleanValue(v), e => e.GetBoolean()),
        [typeof(string)] = new PrimitiveCodec<string?>(
            (w, v) => { if (v is null) w.WriteNullValue(); else w.WriteStringValue(v); },
            e => e.ValueKind == JsonValueKind.Null ? null : e.GetString())
    };

    public static IResourceCodec<T>? TryGet<T>() =>
        BuiltIns.TryGetValue(typeof(T), out var codec) ? (IResourceCodec<T>)codec : null;

    private sealed class PrimitiveCodec<T> : IResourceCodec<T>
    {
        private readonly Action<Utf8JsonWriter, T> _write;
        private readonly Func<JsonElement, T> _read;

        public PrimitiveCodec(Action<Utf8JsonWriter, T> write, Func<JsonElement, T> read)
        {
            _write = write;
            _read = read;
        }

        public void Write(Utf8JsonWriter writer, T value) => _write(writer, value);

        public T Read(JsonElement element) => _read(element);
    }
}

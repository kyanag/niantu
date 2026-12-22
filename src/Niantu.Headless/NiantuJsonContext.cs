using System.Text.Json;
using System.Text.Json.Serialization;

namespace Niantu.Headless;

/// <summary>
/// Source-generated JSON metadata for the run artifact DTOs (input scripts and
/// replay files). Serialization goes through this context so the host builds
/// and publishes without runtime reflection (NativeAOT-ready).
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    IncludeFields = true)]
[JsonSerializable(typeof(InputScript))]
[JsonSerializable(typeof(InputEvent))]
[JsonSerializable(typeof(ReplayFile))]
public sealed partial class NiantuJsonContext : JsonSerializerContext
{
    public static NiantuJsonContext Compact { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IncludeFields = true,
        WriteIndented = false
    });

    public static NiantuJsonContext Indented { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IncludeFields = true,
        WriteIndented = true
    });
}

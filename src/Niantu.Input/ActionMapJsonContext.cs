using System.Text.Json;
using System.Text.Json.Serialization;

namespace Niantu.Input;

/// <summary>Source-generated JSON metadata for the action map file format.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    IncludeFields = true)]
[JsonSerializable(typeof(ActionMapBindingDto))]
internal sealed partial class ActionMapJsonContext : JsonSerializerContext
{
    public static ActionMapJsonContext Compact { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    });

    public static ActionMapJsonContext Indented { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    });
}

internal sealed class ActionMapBindingDto
{
    public Dictionary<string, string>? Bindings { get; set; }
    public Dictionary<string, string>? Buttons { get; set; }
    public Dictionary<string, string>? MouseButtons { get; set; }
    public Dictionary<string, string>? Wheels { get; set; }
    public Dictionary<string, string>? DoubleClicks { get; set; }
    public List<ActionMapChordDto>? Chords { get; set; }
    public List<ActionMapAxisDto>? Axes { get; set; }
    public List<ActionMapTouchDto>? Touches { get; set; }
    public List<ActionMapSwipeDto>? Swipes { get; set; }
    public List<ActionMapAnalogDto>? Analogs { get; set; }
}

internal sealed class ActionMapChordDto
{
    public string? Key { get; set; }
    public string? Action { get; set; }
    public List<string>? Modifiers { get; set; }
}

internal sealed class ActionMapAxisDto
{
    public string? Axis { get; set; }
    public string? Negative { get; set; }
    public string? Positive { get; set; }
    public float Threshold { get; set; } = 0.5f;
    public float Release { get; set; } = 0.4f;
}

internal sealed class ActionMapTouchDto
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string? Action { get; set; }
}

internal sealed class ActionMapSwipeDto
{
    public string? Direction { get; set; }
    public string? Action { get; set; }
    public int MinDistance { get; set; } = 24;
}

internal sealed class ActionMapAnalogDto
{
    public string? Channel { get; set; }
    public string? Axis { get; set; }
    public string? Range { get; set; } = "signed";
    public bool Invert { get; set; }
    public float Deadzone { get; set; } = 0.08f;
}

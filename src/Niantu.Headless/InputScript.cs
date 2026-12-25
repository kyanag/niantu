using System.Text.Json;
using System.Text.Json.Serialization;
using Niantu.Core;

namespace Niantu.Headless;

public sealed class InputEvent
{
    public int Tick { get; set; }
    public string Action { get; set; } = string.Empty;
    public bool Down { get; set; }
    /// <summary>Input slot (0 = shared keyboard/mouse/touch, 1..7 = gamepads).
    /// Omitted from JSON when 0, so single-player scripts keep their exact bytes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Player { get; set; }

    /// <summary>
    /// Key-repeat marker: the action state does not change, the event only
    /// lands the per-tick echo edge (hold-to-repeat UIs). Omitted when false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Echo { get; set; }
}

/// <summary>One pointer state change (logical viewport pixels).</summary>
public sealed class InputPointerEvent
{
    public int Tick { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public bool Down { get; set; }
}

/// <summary>One quantized analog channel change (0..255).</summary>
public sealed class InputAnalogEvent
{
    public int Tick { get; set; }
    public string Channel { get; set; } = string.Empty;
    public byte Value { get; set; }
    /// <summary>Input slot (0 = shared, 1..7 = gamepads). Omitted when 0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Player { get; set; }
}

/// <summary>One touch point change (press/motion/lift), logical viewport pixels.</summary>
public sealed class InputTouchEvent
{
    public int Tick { get; set; }
    public int Id { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public byte Pressure { get; set; }
    /// <summary>False lifts the point (X/Y/Pressure are ignored).</summary>
    public bool Down { get; set; }
}

/// <summary>One action strength change (0..255): an analog-driven action's press magnitude while held.</summary>
public sealed class InputStrengthEvent
{
    public int Tick { get; set; }
    public string Action { get; set; } = string.Empty;
    public byte Value { get; set; }
    /// <summary>Input slot (0 = shared, 1..7 = gamepads). Omitted when 0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Player { get; set; }
}

/// <summary>One mouse motion delta for one tick (logical pixels, mouse-look input).</summary>
public sealed class InputRelativeEvent
{
    public int Tick { get; set; }
    public int Dx { get; set; }
    public int Dy { get; set; }
}

/// <summary>One text composition commit for one tick (IME included), for name and chat entry.</summary>
public sealed class InputTextEvent
{
    public int Tick { get; set; }
    public string Text { get; set; } = string.Empty;
}

/// <summary>
/// Action-level inputs keyed by absolute tick. This is both the replay log
/// and the hand-written script format used to drive tests.
/// </summary>
public sealed class InputScript
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public List<InputEvent> Events { get; set; } = new();
    public List<InputPointerEvent> PointerEvents { get; set; } = new();
    public List<InputAnalogEvent> AnalogEvents { get; set; } = new();
    public List<InputTouchEvent> TouchEvents { get; set; } = new();
    public List<InputStrengthEvent> StrengthEvents { get; set; } = new();
    public List<InputRelativeEvent> RelativeEvents { get; set; } = new();
    public List<InputTextEvent> TextEvents { get; set; } = new();

    public static InputScript Load(string path) =>
        FromJson(File.ReadAllText(path), path);

    public static InputScript FromJson(string json, string source = "<memory>")
    {
        var script = JsonSerializer.Deserialize(json, NiantuJsonContext.Compact.InputScript)
            ?? throw new InvalidDataException($"{source}: input script JSON is empty");
        script.Validate(source);
        return script;
    }

    public string ToJson(bool indented = false)
    {
        return JsonSerializer.Serialize(
            this,
            (indented ? NiantuJsonContext.Indented : NiantuJsonContext.Compact).InputScript);
    }

    public InputScript UpToTick(int tick)
    {
        var copy = new InputScript();
        foreach (var item in Events)
        {
            if (item.Tick <= tick)
            {
                copy.Events.Add(new InputEvent { Tick = item.Tick, Action = item.Action, Down = item.Down, Player = item.Player, Echo = item.Echo });
            }
        }
        foreach (var item in PointerEvents)
        {
            if (item.Tick <= tick)
            {
                copy.PointerEvents.Add(new InputPointerEvent { Tick = item.Tick, X = item.X, Y = item.Y, Down = item.Down });
            }
        }
        foreach (var item in AnalogEvents)
        {
            if (item.Tick <= tick)
            {
                copy.AnalogEvents.Add(new InputAnalogEvent { Tick = item.Tick, Channel = item.Channel, Value = item.Value, Player = item.Player });
            }
        }
        foreach (var item in StrengthEvents)
        {
            if (item.Tick <= tick)
            {
                copy.StrengthEvents.Add(new InputStrengthEvent { Tick = item.Tick, Action = item.Action, Value = item.Value, Player = item.Player });
            }
        }
        foreach (var item in RelativeEvents)
        {
            if (item.Tick <= tick)
            {
                copy.RelativeEvents.Add(new InputRelativeEvent { Tick = item.Tick, Dx = item.Dx, Dy = item.Dy });
            }
        }
        foreach (var item in TextEvents)
        {
            if (item.Tick <= tick)
            {
                copy.TextEvents.Add(new InputTextEvent { Tick = item.Tick, Text = item.Text });
            }
        }
        foreach (var item in TouchEvents)
        {
            if (item.Tick <= tick)
            {
                copy.TouchEvents.Add(new InputTouchEvent
                {
                    Tick = item.Tick, Id = item.Id, X = item.X, Y = item.Y, Pressure = item.Pressure, Down = item.Down
                });
            }
        }
        return copy;
    }

    /// <summary>Applies events of one tick in file order (actions, pointer, analogs, touches).
    /// Opens the tick's press edges (see <see cref="InputState.Pressed"/>).</summary>
    public void Apply(InputState state, int tick)
    {
        state.BeginTick();
        foreach (var item in Events)
        {
            if (item.Tick != tick) continue;
            if (item.Echo) state.MarkEcho(item.Player, item.Action);
            else state.Set(item.Player, item.Action, item.Down);
        }
        foreach (var item in PointerEvents)
        {
            if (item.Tick == tick) state.SetPointer(item.X, item.Y, item.Down);
        }
        foreach (var item in AnalogEvents)
        {
            if (item.Tick == tick) state.SetAnalog(item.Player, item.Channel, item.Value);
        }
        foreach (var item in StrengthEvents)
        {
            if (item.Tick == tick) state.SetStrength(item.Player, item.Action, item.Value);
        }
        foreach (var item in RelativeEvents)
        {
            if (item.Tick == tick) state.AddRelative(item.Dx, item.Dy);
        }
        foreach (var item in TextEvents)
        {
            if (item.Tick == tick) state.AppendText(item.Text);
        }
        foreach (var item in TouchEvents)
        {
            if (item.Tick != tick) continue;
            if (item.Down) state.SetTouch(item.Id, item.X, item.Y, item.Pressure);
            else state.ClearTouch(item.Id);
        }
    }

    public void Validate(string source = "input")
    {
        for (var i = 0; i < Events.Count; i++)
        {
            var item = Events[i];
            if (item is null)
                throw new InvalidDataException($"{source}: events[{i}] is null");
            if (item.Tick < 1)
                throw new InvalidDataException($"{source}: events[{i}].tick must be >= 1 (got {item.Tick})");
            if (string.IsNullOrWhiteSpace(item.Action))
                throw new InvalidDataException($"{source}: events[{i}].action is required");
            if (item.Player < 0 || item.Player >= InputState.MaxPlayers)
                throw new InvalidDataException($"{source}: events[{i}].player must be in 0..{InputState.MaxPlayers - 1} (got {item.Player})");
        }
        for (var i = 0; i < PointerEvents.Count; i++)
        {
            var item = PointerEvents[i];
            if (item is null)
                throw new InvalidDataException($"{source}: pointerEvents[{i}] is null");
            if (item.Tick < 1)
                throw new InvalidDataException($"{source}: pointerEvents[{i}].tick must be >= 1 (got {item.Tick})");
        }
        for (var i = 0; i < StrengthEvents.Count; i++)
        {
            var item = StrengthEvents[i];
            if (item is null)
                throw new InvalidDataException($"{source}: strengthEvents[{i}] is null");
            if (item.Tick < 1)
                throw new InvalidDataException($"{source}: strengthEvents[{i}].tick must be >= 1 (got {item.Tick})");
            if (string.IsNullOrWhiteSpace(item.Action))
                throw new InvalidDataException($"{source}: strengthEvents[{i}].action is required");
            if (item.Player < 0 || item.Player >= InputState.MaxPlayers)
                throw new InvalidDataException($"{source}: strengthEvents[{i}].player must be in 0..{InputState.MaxPlayers - 1} (got {item.Player})");
        }
        for (var i = 0; i < RelativeEvents.Count; i++)
        {
            var item = RelativeEvents[i];
            if (item is null)
                throw new InvalidDataException($"{source}: relativeEvents[{i}] is null");
            if (item.Tick < 1)
                throw new InvalidDataException($"{source}: relativeEvents[{i}].tick must be >= 1 (got {item.Tick})");
        }
        for (var i = 0; i < TextEvents.Count; i++)
        {
            var item = TextEvents[i];
            if (item is null)
                throw new InvalidDataException($"{source}: textEvents[{i}] is null");
            if (item.Tick < 1)
                throw new InvalidDataException($"{source}: textEvents[{i}].tick must be >= 1 (got {item.Tick})");
            if (item.Text is null)
                throw new InvalidDataException($"{source}: textEvents[{i}].text is required");
        }
        for (var i = 0; i < AnalogEvents.Count; i++)
        {
            var item = AnalogEvents[i];
            if (item is null)
                throw new InvalidDataException($"{source}: analogEvents[{i}] is null");
            if (item.Tick < 1)
                throw new InvalidDataException($"{source}: analogEvents[{i}].tick must be >= 1 (got {item.Tick})");
            if (string.IsNullOrWhiteSpace(item.Channel))
                throw new InvalidDataException($"{source}: analogEvents[{i}].channel is required");
            if (item.Player < 0 || item.Player >= InputState.MaxPlayers)
                throw new InvalidDataException($"{source}: analogEvents[{i}].player must be in 0..{InputState.MaxPlayers - 1} (got {item.Player})");
        }
        for (var i = 0; i < TouchEvents.Count; i++)
        {
            var item = TouchEvents[i];
            if (item is null)
                throw new InvalidDataException($"{source}: touchEvents[{i}] is null");
            if (item.Tick < 1)
                throw new InvalidDataException($"{source}: touchEvents[{i}].tick must be >= 1 (got {item.Tick})");
            if (item.Id < 0)
                throw new InvalidDataException($"{source}: touchEvents[{i}].id must be >= 0 (got {item.Id})");
        }
    }
}

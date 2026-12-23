using System.Buffers;
using System.Text;
using System.Text.Json;
using Niantu.Abstractions;
using Niantu.Core;
using Niantu.Games;
using Niantu.Headless;

namespace Niantu.Debug;

/// <summary>
/// JSON-RPC 2.0 (newline-delimited over stdio or TCP) debug protocol with an
/// MCP tool layer on top. Native methods are <c>debug/*</c>; MCP clients speak
/// <c>initialize</c> / <c>tools/list</c> / <c>tools/call</c>, where every tool
/// maps onto a debug method. Multiple sessions live in one protocol instance;
/// every call accepts an optional <c>sessionId</c> (default: the current
/// session, set by the latest start/restore).
///
/// Application errors use JSON-RPC error code -32000 with a stable code in
/// <c>error.data.code</c>; protocol errors use the standard JSON-RPC codes.
/// </summary>
public sealed class DebugProtocol
{
    public const string McpProtocolVersion = "2025-06-18";
    public const string ServerName = "niantu-debug";

    private static readonly string[] KnownMcpVersions = { "2025-06-18", "2025-03-26", "2024-11-05" };

    /// <summary>Answers the standard no_session errors when every session is closed.</summary>
    private static readonly DebugSession Detached = new();

    private readonly Dictionary<string, DebugSession> _sessions = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private string? _current;
    private int _nextId = 1;

    /// <summary>Host texture assets copied onto every session this protocol creates.</summary>
    public TextureStore? Textures { get; set; }

    /// <summary>Host atlas fonts copied onto every session this protocol creates.</summary>
    public FontStore? Fonts { get; set; }

    public DebugProtocol() => _current = NewSession();

    /// <summary>
    /// Handles one request line and returns the response line, or null for
    /// notifications (which get no response). Thread-safe: TCP clients share
    /// one session registry, so two tools can attach to the same session.
    /// </summary>
    public string? HandleLine(string line)
    {
        lock (_gate)
        {
            return HandleLineUnsafe(line);
        }
    }

    private string? HandleLineUnsafe(string line)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException exception)
        {
            return ErrorLine(null, -32700, $"parse error: {exception.Message}", "invalid_json");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return ErrorLine(null, -32600, "request must be a JSON object", "invalid_request");

            JsonElement? id = root.TryGetProperty("id", out var idElement) ? idElement.Clone() : null;

            if (!root.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
                return id is null ? null : ErrorLine(id, -32600, "missing method", "invalid_request");

            var method = methodElement.GetString()!;
            JsonElement? parameters = root.TryGetProperty("params", out var paramsElement) ? paramsElement.Clone() : null;

            try
            {
                var result = Dispatch(method, parameters);
                return id is null ? null : ResultLine(id, result);
            }
            catch (DebugException exception)
            {
                return id is null ? null : ErrorLine(id, exception.RpcCode, exception.Message, exception.Code);
            }
            catch (Exception exception)
            {
                return id is null ? null : ErrorLine(id, -32000, exception.Message, "runtime_error");
            }
        }
    }

    private object? Dispatch(string method, JsonElement? parameters) => method switch
    {
        "ping" => new Dictionary<string, object?>(),
        "initialize" => McpInitialize(parameters),
        "notifications/initialized" => null,
        "tools/list" => McpToolsList(),
        "tools/call" => McpToolsCall(parameters),

        "debug/start" => Start(parameters),
        "debug/state" => Session(parameters).State(),
        "debug/describe" => Session(parameters).Describe(),
        "debug/step" => Session(parameters).Step(OptionalInt(parameters, "ticks") ?? 1),
        "debug/continue" => Session(parameters).Continue(
            OptionalInt(parameters, "untilTick"),
            OptionalString(parameters, "stopWhen"),
            OptionalString(parameters, "stopOnEvent"),
            OptionalString(parameters, "stopOnEventSource")),
        "debug/query" => Query(parameters),
        "debug/watch" => Session(parameters).AddWatch(RequireString(parameters, "expression")),
        "debug/unwatch" => Session(parameters).RemoveWatch(RequireString(parameters, "expression")),
        "debug/watches" => Session(parameters).Watches(),
        "debug/events" => Session(parameters).Events(
            OptionalInt(parameters, "limit"),
            OptionalString(parameters, "type"),
            OptionalString(parameters, "source")),
        "debug/explain" => Session(parameters).Explain(RequireInt(parameters, "eventId")),
        "debug/why-died" => Session(parameters).WhyDied(OptionalString(parameters, "target") ?? "player"),
        "debug/why-not-visible" => Session(parameters).WhyNotVisible(RequireString(parameters, "entity")),
        "debug/what-at" => Session(parameters).WhatAt(RequireInt(parameters, "x"), RequireInt(parameters, "y")),
        "debug/frame-stats" => Session(parameters).FrameStats(),
        "debug/snapshot" => Session(parameters).Snapshot(),
        "debug/restore" => Restore(parameters),
        "debug/replay" => DebugSession.VerifyReplay(ReadReplayFile(parameters)),
        "debug/replay-batch" => ReplayBatch(parameters),
        "debug/frame-diff" => FrameDiff(parameters),
        "debug/crash-bundle" => CrashBundle(parameters),
        "debug/sessions" => Sessions(),
        "debug/close" => Close(parameters),

        _ => throw new DebugException("method_not_found", $"unknown method '{method}'", -32601)
    };

    // ---- session registry ----

    private DebugSession Session(JsonElement? parameters)
    {
        if (TryGetSessionId(parameters, out var id))
        {
            if (!_sessions.TryGetValue(id, out var session))
                throw new DebugException("unknown_session", $"session '{id}' does not exist", -32001);
            return session;
        }

        return _current is not null ? _sessions[_current] : Detached;
    }

    private DebugSession GetOrCreateSession(JsonElement? parameters, out string id)
    {
        var game = ReadGame(parameters);
        if (TryGetSessionId(parameters, out id))
        {
            if (!_sessions.TryGetValue(id, out var session) || IsGameMismatch(session, game))
            {
                session = new DebugSession(game) { Textures = Textures, Fonts = Fonts };
                _sessions[id] = session;
            }
            return session;
        }

        id = _current ?? NewSession(game);
        var current = _sessions[id];
        if (IsGameMismatch(current, game))
        {
            // A game binding on start/restore rebinds an existing session:
            // silently keeping the old game would run the wrong simulation.
            current = new DebugSession(game) { Textures = Textures, Fonts = Fonts };
            _sessions[id] = current;
        }
        return current;
    }

    private static bool IsGameMismatch(DebugSession session, IGame? game) =>
        game is not null && session.GameId != game.Id;

    /// <summary>Optional per-session game binding ("gameId"); null selects the default.</summary>
    private static IGame? ReadGame(JsonElement? parameters)
    {
        if (parameters is not { } p) return null;
        if (!p.TryGetProperty("gameId", out var element) || element.ValueKind != JsonValueKind.String) return null;
        var gameId = element.GetString();
        if (string.IsNullOrEmpty(gameId)) return null;
        return GameCatalog.TryFind(gameId, out var game)
            ? game
            : throw new DebugException(
                "invalid_params",
                $"unknown game '{gameId}'; built-in games: {string.Join(", ", GameCatalog.All.Select(g => g.Id))}",
                -32602);
    }

    private static bool TryGetSessionId(JsonElement? parameters, out string id)
    {
        id = string.Empty;
        if (parameters is not { } p) return false;
        if (!p.TryGetProperty("sessionId", out var element) || element.ValueKind != JsonValueKind.String) return false;
        id = element.GetString()!;
        return id.Length > 0;
    }

    private string NewSession(IGame? game = null)
    {
        var id = "s" + _nextId++;
        _sessions[id] = new DebugSession(game) { Textures = Textures, Fonts = Fonts };
        return id;
    }

    private Dictionary<string, object?> Start(JsonElement? parameters)
    {
        var session = GetOrCreateSession(parameters, out var id);
        _current = id;
        var result = session.Start(OptionalUlong(parameters, "seed") ?? 0UL, ReadInputScript(parameters));
        result["sessionId"] = id;
        return result;
    }

    private Dictionary<string, object?> Restore(JsonElement? parameters)
    {
        var session = GetOrCreateSession(parameters, out var id);
        _current = id;
        var result = session.Restore(ReadSnapshot(parameters), ReadInputScript(parameters));
        result["sessionId"] = id;
        return result;
    }

    private Dictionary<string, object?> Sessions()
    {
        var list = new List<object?>();
        foreach (var pair in _sessions)
        {
            list.Add(new Dictionary<string, object?>
            {
                ["sessionId"] = pair.Key,
                ["current"] = pair.Key == _current,
                ["state"] = pair.Value.State()
            });
        }
        return new Dictionary<string, object?> { ["sessions"] = list };
    }

    private Dictionary<string, object?> Close(JsonElement? parameters)
    {
        var id = TryGetSessionId(parameters, out var explicitId) ? explicitId : _current;
        if (id is null)
            throw new DebugException("no_session", "no active session to close", -32000);
        if (!_sessions.Remove(id))
            throw new DebugException("unknown_session", $"session '{id}' does not exist", -32001);

        if (_current == id) _current = _sessions.Count > 0 ? _sessions.Keys.Last() : null;
        return new Dictionary<string, object?> { ["ok"] = true, ["closed"] = id };
    }

    /// <summary>Standard runtime-error response line for transport loops.</summary>
    public static string RuntimeErrorLine(Exception exception) =>
        ErrorLine(null, -32000, exception.Message, "runtime_error");

    private Dictionary<string, object?> CrashBundle(JsonElement? parameters)
    {
        var path = OptionalString(parameters, "path");
        var bundle = Session(parameters).CrashBundle();
        if (path is null) return bundle;

        CrashBundleBuilder.Write(path, bundle);
        return new Dictionary<string, object?>
        {
            ["written"] = path,
            ["state"] = bundle["state"]
        };
    }

    /// <summary>Single query (path) or batch query (paths) in one request.</summary>
    private object? Query(JsonElement? parameters)
    {
        var session = Session(parameters);
        if (parameters is { } p && p.TryGetProperty("paths", out var paths) && paths.ValueKind == JsonValueKind.Array)
        {
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var item in paths.EnumerateArray())
            {
                var path = item.GetString()!;
                values[path] = session.Query(path)["value"];
            }
            return new Dictionary<string, object?> { ["values"] = values };
        }

        return session.Query(RequireString(parameters, "path"));
    }

    // ---- MCP layer ----

    private Dictionary<string, object?> McpInitialize(JsonElement? parameters)
    {
        var requested = OptionalString(parameters, "protocolVersion");
        var version = requested is not null && Array.IndexOf(KnownMcpVersions, requested) >= 0
            ? requested
            : McpProtocolVersion;

        return new Dictionary<string, object?>
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new Dictionary<string, object?>
            {
                ["tools"] = new Dictionary<string, object?> { ["listChanged"] = false }
            },
            ["serverInfo"] = new Dictionary<string, object?>
            {
                ["name"] = ServerName,
                ["version"] = CrashBundleBuilder.EngineVersion
            }
        };
    }

    private Dictionary<string, object?> McpToolsList() => new()
    {
        ["tools"] = Tools
            .Select(tool => (object?)new Dictionary<string, object?>
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["inputSchema"] = tool.InputSchema
            })
            .ToList()
    };

    /// <summary>
    /// MCP tool errors are results (isError), not protocol errors: the agent
    /// should read the message and correct its next call.
    /// </summary>
    private Dictionary<string, object?> McpToolsCall(JsonElement? parameters)
    {
        var name = RequireString(parameters, "name");
        JsonElement? arguments = parameters is { } p && p.TryGetProperty("arguments", out var args)
            ? args.Clone()
            : null;

        try
        {
            var result = Dispatch(ToolToMethod(name), arguments);
            return McpContent(result, isError: false);
        }
        catch (DebugException exception)
        {
            var error = new Dictionary<string, object?>
            {
                ["ok"] = false,
                ["error"] = new Dictionary<string, object?>
                {
                    ["code"] = exception.Code,
                    ["message"] = exception.Message
                }
            };
            return McpContent(error, isError: true);
        }
    }

    private static Dictionary<string, object?> McpContent(object? result, bool isError) => new()
    {
        ["content"] = new List<object?>
        {
            new Dictionary<string, object?>
            {
                ["type"] = "text",
                ["text"] = JsonOutput.WriteValue(result)
            }
        },
        ["isError"] = isError
    };

    private static string ToolToMethod(string name) => name switch
    {
        "describe" => "debug/describe",
        "start" => "debug/start",
        "state" => "debug/state",
        "step" => "debug/step",
        "continue" => "debug/continue",
        "query" => "debug/query",
        "watch" => "debug/watch",
        "unwatch" => "debug/unwatch",
        "watches" => "debug/watches",
        "events" => "debug/events",
        "explain" => "debug/explain",
        "why_died" => "debug/why-died",
        "why_not_visible" => "debug/why-not-visible",
        "what_at" => "debug/what-at",
        "snapshot" => "debug/snapshot",
        "restore" => "debug/restore",
        "replay" => "debug/replay",
        "replay_batch" => "debug/replay-batch",
        "frame_diff" => "debug/frame-diff",
        "crash_bundle" => "debug/crash-bundle",
        _ => throw new DebugException("unknown_tool", $"unknown tool '{name}'", -32602)
    };

    // ---- parameter helpers ----

    private static string? OptionalString(JsonElement? parameters, string name) =>
        parameters is { } p && p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string RequireString(JsonElement? parameters, string name) =>
        OptionalString(parameters, name)
        ?? throw new DebugException("invalid_params", $"missing required string parameter '{name}'", -32602);

    private static int? OptionalInt(JsonElement? parameters, string name) =>
        parameters is { } p && p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : null;

    private static int RequireInt(JsonElement? parameters, string name) =>
        OptionalInt(parameters, name)
        ?? throw new DebugException("invalid_params", $"missing required number parameter '{name}'", -32602);

    private static ulong? OptionalUlong(JsonElement? parameters, string name) =>
        parameters is { } p && p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetUInt64()
            : null;

    private static InputScript ReadInputScript(JsonElement? parameters)
    {
        if (parameters is not { } p || !p.TryGetProperty("inputs", out var inputs) || inputs.ValueKind != JsonValueKind.Array)
            return new InputScript();

        var script = new InputScript();
        foreach (var item in inputs.EnumerateArray())
        {
            script.Events.Add(new InputEvent
            {
                Tick = item.GetProperty("tick").GetInt32(),
                Action = item.GetProperty("action").GetString()!,
                Down = item.GetProperty("down").GetBoolean()
            });
        }

        try
        {
            script.Validate("inputs");
        }
        catch (InvalidDataException exception)
        {
            throw new DebugException("invalid_input", exception.Message, -32602);
        }
        return script;
    }

    private static WorldSnapshot ReadSnapshot(JsonElement? parameters)
    {
        if (parameters is not { } p || !p.TryGetProperty("snapshot", out var snapshot))
            throw new DebugException("invalid_params", "missing required parameter 'snapshot' (snapshot JSON)", -32602);

        var json = snapshot.ValueKind == JsonValueKind.String
            ? snapshot.GetString()!
            : snapshot.GetRawText();
        try
        {
            return SnapshotSerializer.FromJson(json);
        }
        catch (InvalidDataException exception)
        {
            throw new DebugException("invalid_snapshot", exception.Message, -32602);
        }
    }

    private static ReplayFile ReadReplayFile(JsonElement? parameters)
    {
        var path = RequireString(parameters, "path");
        return ReadReplayFileAtPath(path);
    }

    private static ReplayFile ReadReplayFileAtPath(string path)
    {
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new DebugException("io_error", $"cannot read replay '{path}': {exception.Message}");
        }

        try
        {
            return ReplayFile.FromJson(json, path);
        }
        catch (InvalidDataException exception)
        {
            throw new DebugException("invalid_replay", exception.Message, -32602);
        }
    }

    private static Dictionary<string, object?> ReplayBatch(JsonElement? parameters)
    {
        if (parameters is not { } p ||
            !p.TryGetProperty("files", out var files) ||
            files.ValueKind != JsonValueKind.Array ||
            files.GetArrayLength() == 0 ||
            files.GetArrayLength() > 64)
        {
            throw new DebugException(
                "invalid_params",
                "replay-batch needs 'files': an array of 1..64 replay JSON paths",
                -32602);
        }

        var replays = new List<KeyValuePair<string, ReplayFile>>();
        foreach (var entry in files.EnumerateArray())
        {
            var path = entry.ValueKind == JsonValueKind.String ? entry.GetString() : null;
            if (string.IsNullOrEmpty(path))
                throw new DebugException("invalid_params", "'files' entries must be replay paths", -32602);
            replays.Add(new KeyValuePair<string, ReplayFile>(path, ReadReplayFileAtPath(path)));
        }

        return DebugSession.VerifyReplayBatch(replays);
    }

    private Dictionary<string, object?> FrameDiff(JsonElement? parameters)
    {
        var session = Session(parameters);
        return session.FrameDiff(ReadSnapshot(parameters, "a"), ReadSnapshot(parameters, "b"));
    }

    private static WorldSnapshot? ReadSnapshot(JsonElement? parameters, string name) =>
        parameters is { } p &&
        p.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Object
            ? SnapshotSerializer.FromJson(value.GetRawText())
            : null;

    // ---- wire format ----

    private static string ResultLine(JsonElement? id, object? result)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, JsonOutput.WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            WriteId(writer, id);
            writer.WritePropertyName("result");
            JsonOutput.WriteValue(writer, result);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string ErrorLine(JsonElement? id, int code, string message, string appCode)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, JsonOutput.WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            WriteId(writer, id);
            writer.WriteStartObject("error");
            writer.WriteNumber("code", code);
            writer.WriteString("message", message);
            writer.WriteStartObject("data");
            writer.WriteString("code", appCode);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteId(Utf8JsonWriter writer, JsonElement? id)
    {
        writer.WritePropertyName("id");
        if (id is null) writer.WriteNullValue();
        else id.Value.WriteTo(writer);
    }

    // ---- MCP tool registry ----

    private sealed record Tool(string Name, string Description, Dictionary<string, object?> InputSchema);

    private static Dictionary<string, object?> Schema(Dictionary<string, object?> properties, params string[] required)
    {
        // Every tool can be routed to a named session (multi-session servers).
        properties["sessionId"] = new Dictionary<string, object?>
        {
            ["type"] = "string",
            ["description"] = "Target session id (optional; defaults to the current session)."
        };
        return new Dictionary<string, object?>
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = required.Select(name => (object?)name).ToList()
        };
    }

    private static Dictionary<string, object?> StringProperty(string description) => new()
    {
        ["type"] = "string",
        ["description"] = description
    };

    private static Dictionary<string, object?> IntProperty(string description) => new()
    {
        ["type"] = "integer",
        ["description"] = description
    };

    private static readonly IReadOnlyList<Tool> Tools = new[]
    {
        new Tool("describe", "Schema discovery: components, fields, resources, systems and actions.", Schema(new())),
        new Tool("start", "Starts a fresh simulation session (discards any previous session).",
            Schema(new() { ["seed"] = IntProperty("RNG seed (default 0).") })),
        new Tool("state", "Current session summary (tick, hash, hp, score) without stepping.", Schema(new())),
        new Tool("step", "Advances the simulation by a fixed number of ticks (default 1).",
            Schema(new() { ["ticks"] = IntProperty("How many ticks to advance (default 1).") })),
        new Tool("continue", "Runs until a watch expression holds, an event fires, or untilTick is reached.",
            Schema(new()
            {
                ["untilTick"] = IntProperty("Absolute tick to stop at (inclusive)."),
                ["stopWhen"] = StringProperty("Watch expression, terms joined with &&, e.g. 'player.Health.Hp<=0 && player.Position.X>0'."),
                ["stopOnEvent"] = StringProperty("Event breakpoint: stop after the first tick emitting this event type, e.g. 'died'."),
                ["stopOnEventSource"] = StringProperty("Optional source filter for stopOnEvent, e.g. 'player'.")
            })),
        new Tool("query", "Reads state values by path: entity.Component.field or a scalar resource name. One path or a batch.",
            Schema(new()
            {
                ["path"] = StringProperty("entity.Component.field, or a resource name such as 'score' (case-sensitive)."),
                ["paths"] = new Dictionary<string, object?>
                {
                    ["type"] = "array",
                    ["description"] = "Batch mode: several paths in one request."
                }
            })),
        new Tool("watch", "Registers a tick-boundary watch expression used by continue.",
            Schema(new() { ["expression"] = StringProperty("entity.Component.field <op> number.") }, "expression")),
        new Tool("unwatch", "Removes a registered watch expression.",
            Schema(new() { ["expression"] = StringProperty("The exact expression text to remove.") }, "expression")),
        new Tool("watches", "Lists registered watch expressions.", Schema(new())),
        new Tool("events", "Recent simulation events (causal graph nodes), oldest first after filtering.",
            Schema(new()
            {
                ["limit"] = IntProperty("Max events to return (default 50, newest kept)."),
                ["type"] = StringProperty("Filter by event type, e.g. 'damage'."),
                ["source"] = StringProperty("Filter by source entity name, e.g. 'player'.")
            })),
        new Tool("explain", "Causal chain (root cause first) for one event id.",
            Schema(new() { ["eventId"] = IntProperty("Event id to explain.") }, "eventId")),
        new Tool("why_died", "Causal chain for the latest death of an entity (default player).",
            Schema(new() { ["target"] = StringProperty("Entity name (default 'player').") })),
        new Tool("why_not_visible", "Explains why an entity is not drawn (visibility reason code).",
            Schema(new() { ["entity"] = StringProperty("Entity name, e.g. 'ghost'.") }, "entity")),
        new Tool("what_at", "Which entity occupies a logical pixel (software reference renderer).",
            Schema(new() { ["x"] = IntProperty("Logical x."), ["y"] = IntProperty("Logical y.") }, "x", "y")),
        new Tool("frame_stats", "Frame diagnostics: draw calls, commands, submit time and the frame hash.",
            Schema(new())),
        new Tool("snapshot", "Full canonical snapshot JSON plus hash for the current state.", Schema(new())),
        new Tool("restore", "Restores a session from canonical snapshot JSON and continues from its tick.",
            Schema(new()
            {
                ["snapshot"] = StringProperty("Canonical snapshot JSON (string or object)."),
                ["inputs"] = new Dictionary<string, object?>
                {
                    ["type"] = "array",
                    ["description"] = "Optional input events: [{tick, action, down}]."
                }
            }, "snapshot")),
        new Tool("replay", "Replays a replay file in a fresh session and verifies its final hash.",
            Schema(new() { ["path"] = StringProperty("Path to a replay JSON file.") }, "path")),
        new Tool("replay_batch", "Verifies many replay files at once (per-file hash verification, input order).",
            Schema(new()
            {
                ["files"] = new Dictionary<string, object?>
                {
                    ["type"] = "array",
                    ["items"] = new Dictionary<string, object?> { ["type"] = "string" },
                    ["description"] = "Replay JSON paths (1..64)."
                }
            }, "files")),
        new Tool("frame_diff", "Renders two snapshots (default: the current state) through the reference renderer and reports the changed pixels.",
            Schema(new()
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["type"] = "object",
                    ["description"] = "First snapshot JSON (default: the current session state)."
                },
                ["b"] = new Dictionary<string, object?>
                {
                    ["type"] = "object",
                    ["description"] = "Second snapshot JSON (default: the current session state)."
                }
            })),
        new Tool("crash_bundle", "Writes a crash bundle (snapshot + inputs + events + version info).",
            Schema(new() { ["path"] = StringProperty("Optional output file path; without it the bundle is returned inline.") }))
    };
}

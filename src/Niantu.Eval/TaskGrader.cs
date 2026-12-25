using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Niantu.Debug;
using Niantu.Games;
using Niantu.Headless;

namespace Niantu.Eval;

/// <summary>
/// Grades evaluation tasks against the current build.
///
/// Answer tasks compare a submitted answer with the expected value (the
/// grader also computes the ground truth for diagnostics). Behaviour tasks
/// run the game and assert on the result — so "fix the bug, then re-run the
/// eval" is the whole workflow: a green suite means the fix landed and the
/// determinism checks still hold. Session tasks grade a submitted debugging
/// transcript (a JSON array of { "method": ..., "result": ... } calls):
/// which tools were used, in which order, within which call budget.
/// </summary>
public static class TaskGrader
{
    /// <summary>
    /// Task bank health report -- keeps the bank discriminative:
    /// stability (per-task pass rate across repeated grading; a flaky task
    /// measures the machine, not the agent), check liveness (event checks that
    /// measure nothing are almost always a broken filter), and near-duplicate
    /// tasks (same run shape and check kinds).
    /// </summary>
    public static Dictionary<string, object?> Diagnose(
        IReadOnlyList<TaskSpec> tasks,
        IReadOnlyDictionary<string, JsonElement?>? answers = null,
        int runs = 3)
    {
        if (runs < 1)
            throw new ArgumentOutOfRangeException(nameof(runs), "runs must be >= 1");

        // Stability: grade the bank repeatedly, record every task's outcomes.
        var outcomes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        Dictionary<string, object?>? firstReport = null;
        for (var run = 0; run < runs; run++)
        {
            var report = Grade(tasks, answers);
            firstReport ??= report;
            foreach (var entry in (List<object?>)report["results"]!)
            {
                var result = (Dictionary<string, object?>)entry!;
                var id = (string)result["id"]!;
                if (!outcomes.TryGetValue(id, out var statuses)) outcomes[id] = statuses = new List<string>();
                statuses.Add((string)result["status"]!);
            }
        }

        var flaky = new List<object?>();
        foreach (var id in outcomes.Keys.OrderBy(id => id, StringComparer.Ordinal))
        {
            var passed = outcomes[id].Count(status => status == "passed");
            if (passed > 0 && passed < runs)
            {
                flaky.Add(new Dictionary<string, object?>
                {
                    ["id"] = id,
                    ["passRate"] = Math.Round((double)passed / runs, 3)
                });
            }
        }

        // Check liveness: an events check measuring zero usually means the
        // filter matches nothing, not that the run emitted nothing.
        var liveness = new List<object?>();
        foreach (var entry in (List<object?>)firstReport!["results"]!)
        {
            var result = (Dictionary<string, object?>)entry!;
            if (!result.TryGetValue("checks", out var rawChecks) || rawChecks is null) continue;
            foreach (var checkEntry in (List<object?>)rawChecks)
            {
                var check = (Dictionary<string, object?>)checkEntry!;
                if ((string)check["type"]! != "events") continue;
                if (check["actual"] is JsonElement actual && actual.ValueKind == JsonValueKind.Number &&
                    actual.GetInt32() == 0)
                {
                    liveness.Add(new Dictionary<string, object?>
                    {
                        ["id"] = result["id"],
                        ["check"] = "events",
                        ["issue"] = "measures 0 events; verify the eventType filter or the run"
                    });
                }
            }
        }

        // Key integrity: an answer key that disagrees with the recomputed
        // ground truth is a broken task, not a broken agent. Grading follows
        // the ground truth, so this is a bank health signal.
        var keyMismatches = new List<object?>();
        foreach (var entry in (List<object?>)firstReport!["results"]!)
        {
            var result = (Dictionary<string, object?>)entry!;
            if (result.TryGetValue("keyMismatch", out var mismatch) && mismatch is bool bad && bad)
            {
                keyMismatches.Add(new Dictionary<string, object?>
                {
                    ["id"] = result["id"],
                    ["expected"] = result.TryGetValue("expected", out var keyed) ? keyed : null,
                    ["groundTruth"] = result.TryGetValue("groundTruth", out var truth) ? truth : null
                });
            }
        }

        // Near duplicates: same run shape and identical check definitions
        // (same measured quantity and expectation -- indistinguishable tasks).
        var signatures = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var task in tasks)
        {
            var inputShape = task.Inputs is null ? "-" : task.Inputs.Events.Count.ToString(CultureInfo.InvariantCulture);
            var checkShape = string.Join(",", task.Checks.Select(check =>
                string.Concat(check.GetRawText().Where(c => !char.IsWhiteSpace(c)))));
            var signature = string.Join("|",
                task.Kind,
                task.Game,
                task.Seed.ToString(CultureInfo.InvariantCulture),
                task.UntilTick?.ToString(CultureInfo.InvariantCulture) ?? "-",
                task.StopWhen ?? "-",
                task.Scenario is null ? "-" : "scenario",
                inputShape,
                checkShape);
            if (!signatures.TryGetValue(signature, out var ids)) signatures[signature] = ids = new List<string>();
            ids.Add(task.Id);
        }
        var duplicates = signatures.Values
            .Where(ids => ids.Count > 1)
            .Select(ids => (object?)ids.OrderBy(id => id, StringComparer.Ordinal).ToList())
            .ToList();

        var categories = new Dictionary<string, int>(StringComparer.Ordinal);
        var checkTypes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var task in tasks)
        {
            categories[task.Kind] = categories.TryGetValue(task.Kind, out var count) ? count + 1 : 1;
            foreach (var check in task.Checks)
            {
                var type = check.GetProperty("type").GetString()!;
                checkTypes[type] = checkTypes.TryGetValue(type, out var typeCount) ? typeCount + 1 : 1;
            }
        }

        return new Dictionary<string, object?>
        {
            ["ok"] = flaky.Count == 0 && liveness.Count == 0 && duplicates.Count == 0 && keyMismatches.Count == 0,
            ["runs"] = runs,
            ["tasks"] = tasks.Count,
            ["categories"] = categories,
            ["checkTypes"] = SortedCopy(checkTypes),
            ["flaky"] = flaky,
            ["liveness"] = liveness,
            ["keyMismatches"] = keyMismatches,
            ["duplicates"] = duplicates
        };
    }

    private static Dictionary<string, int> SortedCopy(Dictionary<string, int> counts)
    {
        var copy = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in counts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            copy[pair.Key] = pair.Value;
        return copy;
    }

    /// <summary>Answer file format: { "answers": { "task-id": value } }.</summary>
    public static Dictionary<string, JsonElement?> LoadAnswers(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var answers = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
        if (document.RootElement.TryGetProperty("answers", out var entries) && entries.ValueKind == JsonValueKind.Object)
        {
            foreach (var pair in entries.EnumerateObject())
            {
                answers[pair.Name] = pair.Value.Clone();
            }
        }
        return answers;
    }

    /// <summary>
    /// Replays a session transcript through the live debug protocol and
    /// compares every claimed result against what the call really returns.
    /// Claimed fields the method does not report are ignored (embellishment
    /// tolerance), but every reported field must agree with the real run —
    /// so a fabricated transcript cannot pass by asserting a made-up answer.
    /// </summary>
    public static (bool Verified, List<object?> Mismatches) VerifyTranscript(JsonElement transcript)
    {
        var protocol = new DebugProtocol();
        var mismatches = new List<object?>();
        var index = 0;
        foreach (var entry in transcript.EnumerateArray())
        {
            index++;
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("method", out var method) ||
                method.ValueKind != JsonValueKind.String)
            {
                mismatches.Add(new Dictionary<string, object?>
                {
                    ["call"] = index,
                    ["issue"] = "entry without a method"
                });
                continue;
            }

            var name = method.GetString()!;
            var parameters = entry.TryGetProperty("params", out var raw) ? raw.GetRawText() : "{}";
            var line = protocol.HandleLine(
                "{\"jsonrpc\":\"2.0\",\"id\":" +
                index.ToString(CultureInfo.InvariantCulture) +
                ",\"method\":\"" + name + "\",\"params\":" + parameters + "}");

            if (line is null)
            {
                mismatches.Add(new Dictionary<string, object?>
                {
                    ["call"] = index,
                    ["method"] = name,
                    ["issue"] = "no response"
                });
                continue;
            }

            using var response = JsonDocument.Parse(line);
            if (response.RootElement.TryGetProperty("error", out var error))
            {
                mismatches.Add(new Dictionary<string, object?>
                {
                    ["call"] = index,
                    ["method"] = name,
                    ["issue"] = "protocol error: " +
                        (error.TryGetProperty("message", out var message) ? message.GetString() : "unknown")
                });
                continue;
            }

            if (!entry.TryGetProperty("result", out var claimed) || claimed.ValueKind != JsonValueKind.Object)
                continue;

            var actual = response.RootElement.GetProperty("result");
            foreach (var field in claimed.EnumerateObject())
            {
                if (!actual.TryGetProperty(field.Name, out var realValue)) continue;
                if (JsonNode.DeepEquals(
                        JsonNode.Parse(field.Value.GetRawText()),
                        JsonNode.Parse(realValue.GetRawText())))
                    continue;
                mismatches.Add(new Dictionary<string, object?>
                {
                    ["call"] = index,
                    ["method"] = name,
                    ["field"] = field.Name,
                    ["claimed"] = field.Value.GetRawText(),
                    ["actual"] = realValue.GetRawText()
                });
            }
        }

        return (mismatches.Count == 0, mismatches);
    }

    public static Dictionary<string, object?> Grade(
        IReadOnlyList<TaskSpec> tasks,
        IReadOnlyDictionary<string, JsonElement?>? answers = null)
    {
        var results = new List<object?>();
        var passed = 0;
        var failed = 0;
        var unanswered = 0;
        var errors = 0;

        foreach (var task in tasks)
        {
            var result = GradeOne(task, answers, ref passed, ref failed, ref unanswered, ref errors);
            results.Add(result);
        }

        return new Dictionary<string, object?>
        {
            ["ok"] = failed == 0 && unanswered == 0 && errors == 0,
            ["total"] = tasks.Count,
            ["passed"] = passed,
            ["failed"] = failed,
            ["unanswered"] = unanswered,
            ["errors"] = errors,
            ["results"] = results
        };
    }

    private static Dictionary<string, object?> GradeOne(
        TaskSpec task,
        IReadOnlyDictionary<string, JsonElement?>? answers,
        ref int passed,
        ref int failed,
        ref int unanswered,
        ref int errors)
    {
        var result = new Dictionary<string, object?>
        {
            ["id"] = task.Id,
            ["kind"] = task.Kind,
            ["source"] = task.Source
        };

        try
        {
            if (task.Kind == "answer")
            {
                var check = task.Checks[0];
                var expected = RequireExpect(check, task);

                // Ground truth is diagnostic feedback for submitted answers
                // only: showing it for unanswered tasks would leak the key.
                // Grading follows the recomputed ground truth, never the
                // static key — a wrong key must not fail a correct answer
                // (it did in the 2026-12 discrimination run).
                var measured = Element(RunCheck(RunSession(task), check, task));
                var keyOk = ValuesEqual(expected, measured);

                if (answers is null || !answers.TryGetValue(task.Id, out var answer) || answer is null)
                {
                    result["status"] = "unanswered";
                    if (!keyOk) result["keyMismatch"] = true;
                    unanswered++;
                    return result;
                }

                result["expected"] = expected;
                result["groundTruth"] = measured;
                result["actual"] = answer;
                if (!keyOk) result["keyMismatch"] = true;
                if (ValuesEqual(measured, answer.Value))
                {
                    result["status"] = "passed";
                    passed++;
                }
                else
                {
                    result["status"] = "failed";
                    failed++;
                }
                return result;
            }

            if (task.Kind == "session")
            {
                if (answers is null || !answers.TryGetValue(task.Id, out var answer) || answer is null)
                {
                    result["status"] = "unanswered";
                    unanswered++;
                    return result;
                }

                if (answer.Value.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException(
                        $"{task.Source}: session task '{task.Id}' expects a transcript array " +
                        "of {\"method\": ..., \"result\": ...} entries");

                var (transcriptVerified, mismatches) = VerifyTranscript(answer.Value);
                var allPassed = transcriptVerified;
                var checks = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "transcript-verify",
                        ["expected"] = true,
                        ["actual"] = transcriptVerified,
                        ["ok"] = transcriptVerified,
                        ["mismatches"] = mismatches
                    }
                };
                foreach (var check in task.Checks)
                {
                    var expected = RequireExpect(check, task);
                    var actual = RunTranscriptCheck(answer.Value, check, task);
                    var ok = ValuesEqual(expected, actual);
                    if (!ok) allPassed = false;
                    checks.Add(new Dictionary<string, object?>
                    {
                        ["type"] = check.GetProperty("type").GetString(),
                        ["expected"] = expected,
                        ["actual"] = actual,
                        ["ok"] = ok
                    });
                }

                result["checks"] = checks;
                result["status"] = allPassed ? "passed" : "failed";
                if (allPassed) passed++;
                else failed++;
                return result;
            }

            var run = RunSession(task);
            var behaviourPassed = true;
            var behaviourChecks = new List<object?>();
            foreach (var check in task.Checks)
            {
                var expected = RequireExpect(check, task);
                // Op checks (throughput/duration/frame-stats/...) also report
                // raw measurements next to their pass/fail verdict -- the
                // measured value plus, where it helps, the split (frame-budget
                // reports tickMs/submitMs) -- so a perf task doubles as a
                // benchmark record (examples/scale-stress's baseline table
                // reads these numbers).
                var report = new Dictionary<string, object?>();
                var actual = RunCheck(run, check, task, report);
                var ok = ValuesEqual(expected, actual);
                if (!ok) behaviourPassed = false;
                var entry = new Dictionary<string, object?>
                {
                    ["type"] = check.GetProperty("type").GetString(),
                    ["expected"] = expected,
                    ["actual"] = actual,
                    ["ok"] = ok
                };
                if (check.TryGetProperty("field", out var field) && field.ValueKind == JsonValueKind.String)
                    entry["field"] = field.GetString();
                foreach (var pair in report)
                    entry[pair.Key] = pair.Value;
                behaviourChecks.Add(entry);
            }

            result["checks"] = behaviourChecks;
            result["status"] = behaviourPassed ? "passed" : "failed";
            if (behaviourPassed) passed++;
            else failed++;
            return result;
        }
        catch (Exception exception)
        {
            result["status"] = "error";
            result["message"] = exception.Message;
            errors++;
            return result;
        }
    }

    private static SessionRun RunSession(TaskSpec task)
    {
        var session = new DebugSession(GameCatalog.Find(task.Game));
        if (task.Scenario is not null) session.Restore(task.Scenario.Snapshot, task.Inputs);
        else session.Start(task.Seed, task.Inputs);
        var startTick = session.Tick;

        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        if (task.UntilTick is not null || task.StopWhen is not null)
            session.Continue(task.UntilTick, task.StopWhen);
        var elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;

        return new SessionRun(session, elapsedMs, session.Tick - startTick);
    }

    /// <summary>One graded run: the session plus its wall-clock cost.</summary>
    private sealed record SessionRun(DebugSession Session, double ElapsedMs, int TicksExecuted);

    /// <summary>Computes one check's actual value at the task's stop state.</summary>
    private static JsonElement RunCheck(
        SessionRun run, JsonElement check, TaskSpec task, Dictionary<string, object?>? report = null)
    {
        var session = run.Session;
        var type = RequireString(check, "type", task);
        switch (type)
        {
            case "watch-stop":
                return Element(session.State()["tick"]);

            case "query":
                return Element(session.Query(RequireString(check, "path", task))["value"]);

            case "event-chain":
            {
                var target = OptionalString(check, "target") ?? "player";
                var types = session.WhyDied(target).Select(e => (object?)e["type"]).ToList();
                return Element(types);
            }

            case "events":
            {
                var filter = OptionalString(check, "eventType");
                var source = OptionalString(check, "source");
                // Explicit unbounded limit: the debug surface defaults to a
                // bounded 50 rows, and a count must never be silently capped
                // (caught by examples/scale-stress's 400-event check).
                return Element(session.Events(limit: int.MaxValue, filter, source).Count);
            }

            case "visibility":
            {
                var why = session.WhyNotVisible(RequireString(check, "entity", task));
                return Element((bool)why["drawn"]! ? "drawn" : why["code"]);
            }

            case "pixel":
            {
                var hit = session.WhatAt(
                    RequireInt(check, "x", task),
                    RequireInt(check, "y", task));
                return Element(hit["entityName"]);
            }

            case "final-hash":
                return Element(session.State()["hash"]);

            case "state":
            {
                var value = Convert.ToDouble(
                    session.Query(RequireString(check, "path", task))["value"],
                    CultureInfo.InvariantCulture);
                report?["measured"] = value;
                return Element(CompareOp(RequireString(check, "op", task), value, check.GetProperty("value").GetDouble(), task));
            }

            case "duration":
                report?["measured"] = run.ElapsedMs;
                return Element(CompareOp(
                    RequireString(check, "op", task),
                    run.ElapsedMs,
                    check.GetProperty("value").GetDouble(),
                    task));

            case "throughput":
            {
                var ticksPerSecond = run.ElapsedMs <= 0.0
                    ? double.PositiveInfinity
                    : run.TicksExecuted * 1000.0 / run.ElapsedMs;
                report?["measured"] = ticksPerSecond;
                return Element(CompareOp(
                    RequireString(check, "op", task),
                    ticksPerSecond,
                    check.GetProperty("value").GetDouble(),
                    task));
            }

            case "frame-budget":
            {
                // The 60fps per-frame contract (design §9-28): one tick + one
                // frame submit per frame. Average tick from the run wall clock
                // plus the reference frame's submit = the "combined per frame"
                // tools/scale-bench.ps1 puts against the 16.6ms line. The
                // tickMs/submitMs split rides along so a budget failure points
                // at the regressed half.
                var tickMs = run.TicksExecuted <= 0 ? 0.0 : run.ElapsedMs / run.TicksExecuted;
                var submitMs = Convert.ToDouble(
                    run.Session.FrameStats()["submitMs"], CultureInfo.InvariantCulture);
                report?["tickMs"] = Math.Round(tickMs, 3);
                report?["submitMs"] = submitMs;
                var combined = Math.Round(tickMs + submitMs, 3);
                report?["measured"] = combined;
                return Element(CompareOp(
                    RequireString(check, "op", task),
                    combined,
                    check.GetProperty("value").GetDouble(),
                    task));
            }

            case "event-budget":
            {
                var filter = OptionalString(check, "eventType");
                var source = OptionalString(check, "source");
                var count = session.Events(limit: int.MaxValue, filter, source).Count;
                report?["measured"] = count;
                return Element(CompareOp(
                    RequireString(check, "op", task),
                    count,
                    check.GetProperty("value").GetDouble(),
                    task));
            }

            case "frame-stats":
            {
                var field = RequireString(check, "field", task);
                var stats = session.FrameStats();
                if (!stats.TryGetValue(field, out var raw) || raw is null)
                    throw new InvalidDataException($"{task.Source}: frame-stats has no field '{field}'");
                var value = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                report?["measured"] = value;
                return Element(CompareOp(
                    RequireString(check, "op", task),
                    value,
                    check.GetProperty("value").GetDouble(),
                    task));
            }

            case "replay":
            {
                var path = Resolve(task, RequireString(check, "path", task));
                var replay = ReplayFile.FromJson(File.ReadAllText(path), path);
                return Element((bool)DebugSession.VerifyReplay(replay)["hashMatches"]!);
            }

            default:
                throw new InvalidDataException($"{task.Source}: unknown check type '{type}'");
        }
    }

    /// <summary>Grades one check against a submitted debugging transcript.</summary>
    private static JsonElement RunTranscriptCheck(JsonElement transcript, JsonElement check, TaskSpec task)
    {
        var type = RequireString(check, "type", task);
        var methods = new List<string>();
        var results = new List<JsonElement?>();
        foreach (var entry in transcript.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("method", out var method) ||
                method.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"{task.Source}: transcript entries need a string 'method'");

            methods.Add(NormaliseMethod(method.GetString()!));
            results.Add(entry.TryGetProperty("result", out var payload) ? payload.Clone() : null);
        }

        switch (type)
        {
            case "used-methods":
            {
                var used = new HashSet<string>(methods, StringComparer.Ordinal);
                foreach (var item in check.GetProperty("methods").EnumerateArray())
                {
                    if (!used.Contains(NormaliseMethod(item.GetString()!))) return Element(false);
                }
                return Element(true);
            }

            case "call-order":
            {
                var sequence = check.GetProperty("sequence").EnumerateArray()
                    .Select(item => NormaliseMethod(item.GetString()!))
                    .ToList();
                var index = 0;
                foreach (var method in methods)
                {
                    if (index < sequence.Count && method == sequence[index]) index++;
                }
                return Element(index == sequence.Count);
            }

            case "call-budget":
                return Element(CompareOp(
                    RequireString(check, "op", task),
                    methods.Count,
                    check.GetProperty("value").GetDouble(),
                    task));

            case "last-result":
            {
                var wanted = NormaliseMethod(RequireString(check, "method", task));
                var field = OptionalString(check, "field") ?? "value";
                for (var i = methods.Count - 1; i >= 0; i--)
                {
                    if (methods[i] != wanted || results[i] is null) continue;
                    var payload = results[i]!.Value;
                    if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(field, out var value))
                        throw new InvalidDataException(
                            $"{task.Source}: last '{wanted}' result has no '{field}' field");
                    return value.Clone();
                }

                // No such call at all: fail the check gracefully (null never
                // equals a meaningful expect) instead of erroring the task.
                return Element(null);
            }

            default:
                throw new InvalidDataException($"{task.Source}: unknown session check type '{type}'");
        }
    }

    /// <summary>
    /// Forgiving method naming: transcripts log either JSON-RPC methods
    /// ("debug/why-died") or MCP tool names ("why_died"); both compare equal.
    /// </summary>
    private static string NormaliseMethod(string method)
    {
        var normalised = method.Trim().ToLowerInvariant().Replace('/', '-').Replace('_', '-');
        if (!normalised.StartsWith("debug-", StringComparison.Ordinal) &&
            normalised is not ("initialize" or "tools-list" or "tools-call" or "ping"))
        {
            normalised = "debug-" + normalised;
        }
        return normalised;
    }

    private static bool CompareOp(string op, double value, double threshold, TaskSpec task) => op switch
    {
        "<" => value < threshold,
        "<=" => value <= threshold,
        ">" => value > threshold,
        ">=" => value >= threshold,
        "==" => Math.Abs(value - threshold) < 1e-6,
        "!=" => Math.Abs(value - threshold) >= 1e-6,
        _ => throw new InvalidDataException($"{task.Source}: unknown comparison op '{op}'")
    };

    private static JsonElement RequireExpect(JsonElement check, TaskSpec task) =>
        check.TryGetProperty("expect", out var expect)
            ? expect.Clone()
            : throw new InvalidDataException($"{task.Source}: check '{check.GetProperty("type").GetString()}' needs 'expect'");

    private static bool ValuesEqual(JsonElement expected, JsonElement actual)
    {
        if (expected.ValueKind == JsonValueKind.Number && actual.ValueKind == JsonValueKind.Number)
            return Math.Abs(expected.GetDouble() - actual.GetDouble()) < 1e-6;

        if (expected.ValueKind == JsonValueKind.Array && actual.ValueKind == JsonValueKind.Array)
        {
            if (expected.GetArrayLength() != actual.GetArrayLength()) return false;
            var index = 0;
            foreach (var item in expected.EnumerateArray())
            {
                if (!ValuesEqual(item, actual[index++])) return false;
            }
            return true;
        }

        return expected.ValueKind == actual.ValueKind &&
               string.Equals(expected.GetRawText(), actual.GetRawText(), StringComparison.Ordinal);
    }

    private static JsonElement Element(object? value) =>
        JsonDocument.Parse(JsonOutput.WriteValue(value)).RootElement.Clone();

    private static string Resolve(TaskSpec task, string relative) =>
        TaskSpec.ResolvePath(task.Source, relative);

    private static string RequireString(JsonElement check, string name, TaskSpec task) =>
        OptionalString(check, name)
        ?? throw new InvalidDataException($"{task.Source}: check needs '{name}'");

    private static string? OptionalString(JsonElement check, string name) =>
        check.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int RequireInt(JsonElement check, string name, TaskSpec task) =>
        check.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : throw new InvalidDataException($"{task.Source}: check needs number '{name}'");
}

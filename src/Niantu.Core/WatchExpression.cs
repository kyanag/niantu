using System.Globalization;

namespace Niantu.Core;

/// <summary>
/// A tiny, deliberately non-Turing-complete watch/break condition:
/// `entity.Component.field &lt;op&gt; number`, e.g. `player.Health.Hp &lt;= 0`,
/// a scalar resource comparison (`score &gt;= 1`), optionally joined with `&&`
/// (`player.Health.Hp &lt;= 0 &amp;&amp; score &gt; 0`).
/// This is what lets an agent stop at the interesting tick without adding prints.
/// </summary>
public sealed class WatchExpression
{
    private readonly Term[] _terms;

    private WatchExpression(string text, Term[] terms)
    {
        Text = text;
        _terms = terms;
    }

    public string Text { get; }

    /// <summary>The individual comparison terms of the conjunction.</summary>
    public IReadOnlyList<string> Terms => _terms.Select(term => term.Text).ToArray();

    public static WatchExpression Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException("watch expression is empty");

        var trimmed = text.Trim();
        var parts = trimmed.Split("&&", StringSplitOptions.None);
        var terms = new Term[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            terms[i] = ParseTerm(parts[i], trimmed);
        }

        return new WatchExpression(trimmed, terms);
    }

    public bool Evaluate(World world)
    {
        foreach (var term in _terms)
        {
            if (!term.Evaluate(world)) return false;
        }
        return true;
    }

    private static Term ParseTerm(string part, string full)
    {
        var trimmed = part.Trim();
        var opIndex = -1;
        var op = string.Empty;

        for (var i = 0; i < trimmed.Length; i++)
        {
            if (i + 1 < trimmed.Length && trimmed[i + 1] == '=' &&
                trimmed[i] is '<' or '>' or '=' or '!')
            {
                op = trimmed.Substring(i, 2);
                opIndex = i;
                break;
            }

            if (trimmed[i] is '<' or '>')
            {
                op = trimmed[i].ToString();
                opIndex = i;
                break;
            }
        }

        if (trimmed.Length == 0 || opIndex <= 0)
            throw Invalid(full);

        var left = trimmed[..opIndex].Trim();
        var right = trimmed[(opIndex + op.Length)..].Trim();
        if (!double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw Invalid(full);

        // One segment = scalar resource comparison ("score >= 1");
        // three segments = entity field comparison ("player.Health.Hp <= 0").
        var parts = left.Split('.');
        if (parts.Length == 1 && parts[0].Trim().Length > 0)
            return new Term(trimmed, parts[0].Trim(), null, null, op, value);
        if (parts.Length != 3 || parts.Any(string.IsNullOrWhiteSpace))
            throw Invalid(full);

        return new Term(trimmed, parts[0], parts[1], parts[2], op, value);
    }

    private static FormatException Invalid(string text) =>
        new($"invalid watch expression '{text}'; expected entity.Component.field <op> number " +
            "or a scalar resource comparison (score >= 1), optionally joined with && " +
            "(ops: < <= > >= == !=), example: player.Health.Hp <= 0");

    private sealed class Term
    {
        private readonly string _entity;
        private readonly string? _component;
        private readonly string? _field;
        private readonly string _op;
        private readonly double _value;

        public Term(string text, string entity, string? component, string? field, string op, double value)
        {
            Text = text;
            _entity = entity;
            _component = component;
            _field = field;
            _op = op;
            _value = value;
        }

        public string Text { get; }

        public bool Evaluate(World world)
        {
            object? raw;
            if (_component is null)
            {
                // Resource term: an unknown or complex resource reads as "not
                // met", mirroring the missing-entity behaviour.
                try
                {
                    raw = world.GetPathValue(_entity);
                }
                catch (GameQueryException)
                {
                    return false;
                }
            }
            else
            {
                var entity = world.FindByName(_entity);
                if (entity.IsNone || !world.HasComponent(entity, _component)) return false;
                raw = world.GetField(entity, _component, _field!);
            }

            if (raw is null) return false;

            double actual;
            if (raw is bool boolean)
            {
                actual = boolean ? 1 : 0;
            }
            else
            {
                try
                {
                    actual = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                }
                catch (Exception exception) when (exception is InvalidCastException or FormatException)
                {
                    var target = _component is null ? _entity : $"{_entity}.{_component}.{_field}";
                    throw new GameQueryException($"watch field '{target}' is not numeric");
                }
            }

            return _op switch
            {
                "<" => actual < _value,
                "<=" => actual <= _value,
                ">" => actual > _value,
                ">=" => actual >= _value,
                "==" => Math.Abs(actual - _value) <= 1e-9,
                "!=" => Math.Abs(actual - _value) > 1e-9,
                _ => false
            };
        }
    }
}

// SPDX-License-Identifier: MPL-2.0

using System.Text;
using Interlace.Modules;

namespace Interlace.UI;

public sealed class FormCall
{
    internal FormCall(object[] arguments) => Arguments = Array.AsReadOnly(arguments);
    public IReadOnlyList<object> Arguments { get; }
}

public sealed record AcceptedResult(IReadOnlyList<object> Arguments, object Value);
public sealed record FormCompletion(bool Accepted, bool Stale, string? Diagnosis);

/// <summary>One binding per view. Only the most recent call may replace its accepted result.</summary>
public sealed class FormBinding
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly Lock gate = new();
    private readonly FormDescription form;
    private FormCall? pending;
    private AcceptedResult? accepted;

    public FormBinding(FormDescription description)
    {
        ArgumentNullException.ThrowIfNull(description);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in description.Parameters)
            if (string.IsNullOrWhiteSpace(field.Name) || !names.Add(field.Name))
                throw new InvalidDataException("Give each parameter a distinct name.");
        if (description.Languages.Length < 2 ||
            description.Languages.Any(string.IsNullOrWhiteSpace) ||
            description.Languages.Distinct(StringComparer.Ordinal).Count() != description.Languages.Length ||
            !double.IsFinite(description.Tolerance) || description.Tolerance < 0)
            throw new InvalidDataException("Use distinct implementations and a finite, nonnegative tolerance.");

        form = description with
        {
            Parameters = description.Parameters.Select(p => p with { Choices = p.Choices?.ToArray() }).ToArray(),
            Languages = description.Languages.ToArray()
        };
    }

    public AcceptedResult? LastAccepted
    {
        get { lock (gate) return accepted; }
    }

    /// <summary>Call when an edit makes the pending result obsolete.</summary>
    public void Invalidate()
    {
        lock (gate) pending = null;
    }

    public FormCall Begin(IReadOnlyDictionary<string, object> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        lock (gate)
        {
            pending = null;
            var named = new Dictionary<string, object>(inputs, StringComparer.Ordinal);
            if (named.Count != form.Parameters.Length)
                throw new InvalidDataException("Supply exactly one input for each parameter.");
            object[] arguments = new object[form.Parameters.Length];
            for (int i = 0; i < arguments.Length; i++)
            {
                var field = form.Parameters[i];
                if (!named.TryGetValue(field.Name, out var value) || !Matches(field.Type, value))
                    throw new InvalidDataException("Check the parameter names and input types.");
                if (value is string text)
                {
                    if (Utf8.GetByteCount(text) > 4096)
                        throw new InvalidDataException("Use at most 4096 UTF-8 bytes per input.");
                    if (field.Choices is { } choices && !choices.Contains(text, StringComparer.Ordinal))
                        throw new InvalidDataException("Choose one of the listed values.");
                    if (field.Control == "line" && text.AsSpan().IndexOfAny("\r\n\u0085\u2028\u2029") >= 0)
                        throw new InvalidDataException("Enter a single line of text.");
                }
                arguments[i] = value;
            }
            return pending = new FormCall(arguments);
        }
    }

    public FormCompletion Complete(FormCall call, IReadOnlyDictionary<string, object> answers)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(answers);
        lock (gate)
        {
            if (call != pending) return new(false, true, null);
            pending = null;
            var named = new Dictionary<string, object>(answers, StringComparer.Ordinal);
            if (named.Count != form.Languages.Length)
                throw new InvalidDataException("Supply one answer from every implementation.");
            var values = new List<(string Name, object Value)>(named.Count);
            foreach (string language in form.Languages)
            {
                if (!named.TryGetValue(language, out var value) || !Matches(form.Result, value))
                    throw new InvalidDataException("Check the language labels and result types.");
                values.Add((language, value));
            }

            string? diagnosis = Agreement.Disagreement(values, form.Tolerance);
            if (diagnosis is not null) return new(false, false, diagnosis);
            accepted = new AcceptedResult(call.Arguments, values[0].Value);
            return new(true, false, null);
        }
    }

    private static bool Matches(string type, object value)
    {
        if (type == "number") return value is double number && double.IsFinite(number);
        if (type == "flag") return value is bool;
        if (type != "text" || value is not string text) return false;
        try { _ = Utf8.GetByteCount(text); }
        catch (EncoderFallbackException) { return false; }
        return true;
    }
}

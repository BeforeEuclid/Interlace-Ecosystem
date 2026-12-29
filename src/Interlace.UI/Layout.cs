// SPDX-License-Identifier: MPL-2.0

using System.Text;
using System.Text.Json;
using Interlace.Modules;

namespace Interlace.UI;

public sealed record FieldDescription(string Name, string Type, string? Label = null, string? Hint = null,
    string? Unit = null, string? Control = null, string[]? Choices = null, int? Span = null);

public sealed record FormDescription(string Name, FieldDescription[] Parameters, string Result, string[] Languages,
    double Tolerance, string? Title = null, string? Action = null, string? Output = null, string? Hint = null,
    string[]? Order = null, int? Columns = null);

public sealed record WorkbenchDescription(string Name, FormDescription[] Functions)
{
    public const int MaximumBytes = 256 * 1024;

    public static WorkbenchDescription Create(Module module, Stream? layout = null) => Create(module, layout, out _);

    public static WorkbenchDescription Create(Module module, Stream? layout, out JsonElement documentRoot)
    {
        ArgumentNullException.ThrowIfNull(module);
        documentRoot = default;
        var agreements = module.Functions.Where(f => f.Tolerance.HasValue).ToArray();
        if (agreements.Length == 0)
            throw new InvalidDataException("The workbench needs at least one agree function.");
        if (layout is null) return new(module.Name, agreements.Select(Describe).ToArray());

        byte[] bytes = new byte[MaximumBytes + 1];
        int count = layout.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (count > MaximumBytes) throw new InvalidDataException("Use a layout up to 256 KiB.");
        int start = bytes.AsSpan(0, count).StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        try
        {
            using var document = JsonDocument.Parse(bytes.AsMemory(start, count - start),
                new JsonDocumentOptions { MaxDepth = 6, AllowDuplicateProperties = false });
            var root = document.RootElement;
            CheckFields(root, "title", "forms");
            string title = Optional(root, "title", 96) ?? module.Name;
            if (!root.TryGetProperty("forms", out var forms) || forms.ValueKind != JsonValueKind.Array ||
                forms.GetArrayLength() == 0)
                throw new InvalidDataException("Provide a forms array with at least one agree function.");

            var remaining = agreements.ToDictionary(f => f.Name, StringComparer.Ordinal);
            var result = new List<FormDescription>();
            foreach (var form in forms.EnumerateArray())
            {
                CheckFields(form, "function", "title", "action", "output", "hint", "inputs", "order", "columns");
                string? name = Optional(form, "function", 48);
                if (name is null || !remaining.Remove(name, out var function))
                    throw new InvalidDataException("Each form must name a different agree function in the module.");
                result.Add(Customize(Describe(function), form));
            }
            documentRoot = root.Clone();
            return new(title, result.ToArray());
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or DecoderFallbackException)
        {
            throw new InvalidDataException("Check the layout JSON, duplicate fields and UTF-8 text.");
        }
    }

    private static FormDescription Describe(Function function) => new(function.Name,
        function.Parameters.Select(p => new FieldDescription(p.Name, p.Type.ToString().ToLowerInvariant())).ToArray(),
        function.Result.ToString().ToLowerInvariant(),
        function.Implementations.Select(i => Agreement.Name(i.Language)).ToArray(),
        function.Tolerance!.Value);

    private static FormDescription Customize(FormDescription form, JsonElement layout)
    {
        string[]? order = null;
        if (layout.TryGetProperty("order", out var names))
        {
            if (names.ValueKind != JsonValueKind.Array || names.GetArrayLength() != form.Parameters.Length)
                throw new InvalidDataException("List every parameter exactly once in the form order.");
            var requiredNames = form.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            order = names.EnumerateArray().Select(name => Text(name, "parameter name", 48)).ToArray();
            if (!requiredNames.SetEquals(order))
                throw new InvalidDataException("List every parameter exactly once in the form order.");
        }

        if (layout.TryGetProperty("inputs", out var inputs))
        {
            if (inputs.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Use an array for the form inputs.");

            // A layout can change the controls, but argument order comes from the declaration.
            var remaining = form.Parameters.Select((p, index) => (p.Name, index))
                .ToDictionary(p => p.Name, p => p.index, StringComparer.Ordinal);
            foreach (var input in inputs.EnumerateArray())
            {
                CheckFields(input, "parameter", "label", "hint", "unit", "control", "choices", "span");
                string? name = Optional(input, "parameter", 48);
                if (name is null || !remaining.Remove(name, out int index))
                    throw new InvalidDataException("Each input must name a distinct parameter of this function.");
                form.Parameters[index] = Customize(form.Parameters[index], input);
            }
        }

        return form with
        {
            Title = Optional(layout, "title", 96),
            Action = Optional(layout, "action", 48),
            Output = Optional(layout, "output", 96),
            Hint = Optional(layout, "hint", 256),
            Order = order,
            Columns = Width(layout, "columns")
        };
    }

    private static FieldDescription Customize(FieldDescription field, JsonElement input)
    {
        string? control = Optional(input, "control", 8);
        bool valid = control switch
        {
            null => true,
            "line" or "choice" or "text" => field.Type == "text",
            "toggle" or "flag" => field.Type == "flag",
            "number" => field.Type == "number",
            _ => false
        };
        if (!valid) throw new InvalidDataException("Choose a control that matches the parameter type.");
        string? unit = Optional(input, "unit", 24);
        if (unit is not null && field.Type != "number")
            throw new InvalidDataException("Only number inputs can have a unit.");

        string[]? choices = null;
        if (control == "choice")
        {
            if (!input.TryGetProperty("choices", out var values) || values.ValueKind != JsonValueKind.Array ||
                values.GetArrayLength() is < 1 or > 64)
                throw new InvalidDataException("Supply an array of 1 to 64 choices.");
            choices = values.EnumerateArray().Select(value => Text(value, "choice", 128)).ToArray();
            if (choices.Distinct(StringComparer.Ordinal).Count() != choices.Length)
                throw new InvalidDataException("Each choice must be unique.");
        }
        else if (input.TryGetProperty("choices", out _))
            throw new InvalidDataException("Only a choice control can have choices.");

        return field with
        {
            Label = Optional(input, "label", 96),
            Hint = Optional(input, "hint", 256),
            Control = control,
            Unit = unit,
            Choices = choices,
            Span = Width(input, "span")
        };
    }

    private static int? Width(JsonElement item, string key)
    {
        if (!item.TryGetProperty(key, out var value)) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int width) || width is not (1 or 2))
            throw new InvalidDataException($"Use 1 or 2 for {key}.");
        return width;
    }

    private static void CheckFields(JsonElement item, params string[] allowed)
    {
        if (item.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Use JSON objects for the layout, forms and inputs.");
        foreach (var property in item.EnumerateObject())
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                throw new InvalidDataException("Remove unknown fields from the layout.");
    }

    private static string? Optional(JsonElement item, string key, int limit) =>
        item.TryGetProperty(key, out var value) ? Text(value, key, limit) : null;

    private static string Text(JsonElement value, string key, int limit)
    {
        string? text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException($"Use nonblank text for {key}.");
        int length = 0;
        foreach (var rune in text.EnumerateRunes())
            if (++length > limit || Rune.IsControl(rune) || rune.Value is 0x2028 or 0x2029)
                throw new InvalidDataException($"Keep {key} on one line with at most {limit} characters and no control characters.");
        return text;
    }
}

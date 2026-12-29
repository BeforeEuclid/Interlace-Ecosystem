// SPDX-License-Identifier: MPL-2.0

using System.Globalization;
using System.Text;
using System.Text.Json;
using Interlace.Modules;

namespace Interlace.Cli;

internal sealed record VerificationCase(Function Function, object[] Arguments, object? Expected);

internal static class Verification
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static int Run(Module module, Stream input, bool showValues)
    {
        var cases = ReadCases(module, input);
        var results = cases.Select(_ => new List<(string Name, object Value)>()).ToArray();
        int executions = 0;
        foreach (var language in Enum.GetValues<Language>())
        {
            int[] indices = Enumerable.Range(0, cases.Count)
                .Where(i => cases[i].Function.Implementations.Any(body => body.Language == language)).ToArray();
            if (indices.Length == 0) continue;

            string source = Runners.Emit(module, language, indices.Select(i => cases[i]).ToArray());
            using var output = new StringReader(Toolchain.Run(language, source));
            foreach (int i in indices)
            {
                object value = Decode(output.ReadLine(), cases[i].Function.Result, language, i + 1);
                results[i].Add((Name(language), value));
                executions++;
            }
            if (output.ReadLine() is not null)
                throw new InvalidDataException($"{Name(language)} wrote extra output. Reserve stdout for verification.");
        }

        int failed = 0;
        for (int i = 0; i < cases.Count; i++)
        {
            var test = cases[i];
            var values = results[i];
            if (test.Expected is { } expected) values.Add(("expected", expected));
            bool pass = Agree(values, test.Function.Tolerance!.Value);
            if (!pass) failed++;
            if (pass && !showValues) continue;
            string line = $"{(pass ? "PASS" : "FAIL")} case {i + 1}  {test.Function.Name}";
            if (showValues)
            {
                string valuesText = string.Join("  ", values.Select(v => $"{v.Name}={Display(v.Value)}"));
                line += $"({string.Join(", ", test.Arguments.Select(Display))})  {valuesText}";
            }
            else
                line += "  disagreement. Use --show-values to inspect locally.";
            Console.WriteLine(line);
        }
        Console.WriteLine($"{cases.Count - failed}/{cases.Count} cases passed. {executions} implementation calls.");
        return failed == 0 ? 0 : 1;
    }

    // A pair of results can disagree even when each lies within tolerance of the first.
    private static bool Agree(List<(string Name, object Value)> values, double tolerance)
    {
        if (values[0].Value is not double first)
            return values.All(v => v.Value.Equals(values[0].Value));

        double low = first, high = first;
        foreach (var (_, value) in values)
        {
            low = Math.Min(low, (double)value);
            high = Math.Max(high, (double)value);
        }
        double span = high - low;
        if (span != tolerance) return span < tolerance;
        // Recover the sign of any rounding at the inclusive boundary.
        double larger = Math.Max(high, -low);
        double smaller = Math.Min(high, -low);
        return smaller <= span - larger;
    }

    private static string Display(object value) => value switch
    {
        string text => "\"" + JsonEncodedText.Encode(text).ToString() + "\"",
        bool flag => flag ? "true" : "false",
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        _ => throw new InvalidDataException("Unknown verification value.")
    };

    private static string Name(Language language) => language switch
    {
        Language.CSharp => "C#",
        Language.Cpp => "C++",
        _ => "Rust"
    };

    private static object Decode(string? line, ValueKind kind, Language language, int index)
    {
        if (line is "F0" or "F1" && kind == ValueKind.Flag) return line == "F1";
        if (kind == ValueKind.Number && line is { Length: 17 } && line[0] == 'N' &&
            ulong.TryParse(line.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong bits))
        {
            double value = BitConverter.UInt64BitsToDouble(bits);
            if (!double.IsFinite(value))
                throw new InvalidDataException($"{Name(language)} returned a non-finite number at case {index}.");
            return value;
        }
        if (kind == ValueKind.Text && line is ['T', ..])
        {
            try { return Utf8.GetString(Convert.FromHexString(line.AsSpan(1))); }
            catch (Exception ex) when (ex is FormatException or DecoderFallbackException) { }
        }
        throw new InvalidDataException($"{Name(language)} returned missing or invalid output at case {index}.");
    }

    internal static IReadOnlyList<VerificationCase> ReadCases(Module module, Stream input)
    {
        long length = input.Length;
        if (length > 1024 * 1024) throw new InvalidDataException("Use a cases file up to 1 MiB.");
        var agreements = module.Functions.Where(f => f.Tolerance.HasValue).ToDictionary(f => f.Name);
        if (agreements.Count == 0) throw new InvalidDataException("Verification needs at least one agree function.");
        var remaining = agreements.Keys.ToHashSet();
        var cases = new List<VerificationCase>();
        try
        {
            byte[] data = new byte[length];
            input.ReadExactly(data);
            if (input.ReadByte() >= 0) throw new InvalidDataException("The cases file grew while it was being read.");
            int start = data.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            using var document = JsonDocument.Parse(data.AsMemory(start), new JsonDocumentOptions { MaxDepth = 3, AllowDuplicateProperties = false });
            var array = document.RootElement;
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() is < 1 or > 2048)
                throw new InvalidDataException("Provide a JSON array of 1 to 2048 cases.");
            foreach (var row in array.EnumerateArray())
            {
                int index = cases.Count + 1;
                if (row.ValueKind != JsonValueKind.Object ||
                    row.EnumerateObject().Any(p => p.Name is not ("function" or "args" or "expected")) ||
                    !row.TryGetProperty("function", out var name) || name.ValueKind != JsonValueKind.String ||
                    !agreements.TryGetValue(name.GetString()!, out var function) ||
                    !row.TryGetProperty("args", out var args) || args.ValueKind != JsonValueKind.Array ||
                    args.GetArrayLength() != function.Parameters.Count)
                    throw new InvalidDataException($"Check the agreement name, arguments and fields in case {index}.");

                object[] arguments = args.EnumerateArray()
                    .Select((value, i) => ReadValue(value, function.Parameters[i].Type, index)).ToArray();
                object? expected = row.TryGetProperty("expected", out var answer)
                    ? ReadValue(answer, function.Result, index) : null;
                cases.Add(new VerificationCase(function, arguments, expected));
                remaining.Remove(function.Name);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("Check the JSON structure, duplicate fields and Unicode in the cases file.");
        }
        if (remaining.Count != 0) throw new InvalidDataException($"Missing cases for {remaining.First()}.");
        return cases;
    }

    private static object ReadValue(JsonElement value, ValueKind kind, int index)
    {
        switch (kind)
        {
            case ValueKind.Flag when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                return value.GetBoolean();
            case ValueKind.Text when value.ValueKind == JsonValueKind.String:
                string text = value.GetString()!;
                if (Utf8.GetByteCount(text) <= 4096) return text;
                throw new InvalidDataException($"Text exceeds 4096 UTF-8 bytes in case {index}.");
            case ValueKind.Number when value.ValueKind == JsonValueKind.Number &&
                                       value.TryGetDouble(out double number) && double.IsFinite(number):
                if (number == 0)
                {
                    string raw = value.GetRawText();
                    int exponent = raw.AsSpan().IndexOfAny('e', 'E');
                    if (raw.AsSpan(0, exponent < 0 ? raw.Length : exponent).IndexOfAnyInRange('1', '9') >= 0)
                        throw new InvalidDataException($"Number underflows in case {index}.");
                }
                return number;
        }
        throw new InvalidDataException($"Expected a valid {kind} value in case {index}.");
    }
}

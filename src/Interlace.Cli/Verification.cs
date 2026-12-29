// SPDX-License-Identifier: MPL-2.0

using System.Globalization;
using System.Text;
using System.Text.Json;
using Interlace.Modules;

namespace Interlace.Cli;

internal sealed record VerificationCase(Function Function, object[] Arguments, object? Expected,
    int? Seed = null, string? Change = null);

internal static class Verification
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static int Run(Module module, Stream input, VerificationOptions options, Module? baseline)
    {
        var seeds = ReadCases(module, input);
        var cases = seeds;
        if (options.Budget > 0)
        {
            if (seeds.Count == 2048) throw new InvalidDataException("Leave room for exploration in the 2048-case limit.");
            cases = Exploration.Expand(seeds, Math.Min(options.Budget, 2048 - seeds.Count));
            Console.WriteLine($"Exploring {cases.Count - seeds.Count} extra cases from {seeds.Count} supplied cases.");
            if (options.SaveCases is { } path) Results.SaveCases(path, cases);
        }
        var results = cases.Select(_ => new List<(string Name, object Value)>()).ToArray();
        int[]? previousCounts = null;
        if (baseline is not null)
        {
            Console.WriteLine($"Comparing v{baseline.Version} with v{module.Version}.");
            Evaluate(baseline, cases, results, true);
            previousCounts = results.Select(values => values.Count).ToArray();
        }
        Evaluate(module, cases, results, baseline is not null);
        int executions = results.Sum(row => row.Count);

        var report = options.Report is null ? null : new List<ResultRow>(cases.Count);
        int failed = 0;
        for (int i = 0; i < cases.Count; i++)
        {
            var test = cases[i];
            var values = results[i];
            if (test.Expected is { } expected) values.Add(("expected", expected));
            double tolerance = test.Function.Tolerance!.Value;
            string? diagnosis = Disagreement(values, tolerance);
            if (diagnosis is not null && baseline is not null && test.Expected is null &&
                SharedChange(values, previousCounts![i]))
                diagnosis = $"All implementations changed their answer from v{baseline.Version} to v{module.Version}.";
            bool pass = diagnosis is null;
            if (!pass) failed++;
            if (pass && !options.ShowValues && report is null) continue;
            string? arguments = options.ShowValues ? string.Join(", ", test.Arguments.Select(Display)) : null;
            report?.Add(new ResultRow(i + 1, test.Function.Name, test.Seed, test.Change, pass,
                options.ShowValues ? $"[{arguments}]" : null,
                values.Select(v => new Answer(v.Name, options.ShowValues ? Display(v.Value) : null)).ToArray(),
                diagnosis, options.ShowValues && test.Function.Result == ValueKind.Number ? Display(tolerance) : null));
            if (pass && !options.ShowValues) continue;
            string line = $"{(pass ? "PASS" : "FAIL")} case {i + 1}  {test.Function.Name}";
            if (options.ShowValues)
            {
                string valuesText = string.Join("  ", values.Select(v => $"{v.Name}={Display(v.Value)}"));
                line += $"({arguments})  {valuesText}";
            }
            else line += $"  {diagnosis} Use --show-values to inspect locally.";
            if (test.Seed is { } seed) line += $"  From case {seed}, {test.Change}.";
            Console.WriteLine(line);
        }
        Console.WriteLine($"{cases.Count - failed}/{cases.Count} cases passed. {executions} implementation calls.");
        if (report is not null)
            Results.WriteReport(options.Report!, new RunSummary(options.ShowValues, executions, report));
        return failed == 0 ? 0 : 1;
    }

    private static void Evaluate(Module module, IReadOnlyList<VerificationCase> cases,
        List<(string Name, object Value)>[] results, bool labelVersion)
    {
        foreach (var language in Enum.GetValues<Language>())
        {
            // An older module may lack a function or language added in the update.
            var targets = module.Functions.Where(f =>
                f.Implementations.Any(body => body.Language == language)).Select(f => f.Name).ToHashSet();
            int[] indices = Enumerable.Range(0, cases.Count)
                .Where(i => targets.Contains(cases[i].Function.Name)).ToArray();
            if (indices.Length == 0) continue;

            string label = labelVersion ? $"{Name(language)} v{module.Version}" : Name(language);
            try
            {
                string source = Runners.Emit(module, language, indices.Select(i => cases[i]).ToArray());
                using var output = new StringReader(Toolchain.Run(language, source));
                foreach (int i in indices)
                {
                    object value = Decode(output.ReadLine(), cases[i].Function.Result, language, i + 1);
                    results[i].Add((label, value));
                }
                if (output.ReadLine() is not null)
                    throw new InvalidDataException($"{Name(language)} wrote extra output. Reserve stdout for verification.");
            }
            catch (InvalidDataException ex) when (labelVersion)
            {
                throw new InvalidDataException($"Module v{module.Version} failed. {ex.Message}", ex);
            }
        }
    }

    private static bool SharedChange(List<(string Name, object Value)> values, int split)
    {
        return split > 0 && values.Count == 2 * split &&
            values.Take(split).All(v => v.Value.Equals(values[0].Value)) &&
            values.Skip(split).All(v => v.Value.Equals(values[split].Value));
    }

    internal static string? Disagreement(List<(string Name, object Value)> values, double tolerance)
    {
        // Two answers can each match the first one and still disagree with each other.
        List<string>? differences = null;
        for (int i = 0; i < values.Count; i++)
        for (int j = i + 1; j < values.Count; j++)
        {
            var a = values[i];
            var b = values[j];
            bool same = a.Value is double x && b.Value is double y
                ? Within(x, y, tolerance) : a.Value.Equals(b.Value);
            if (!same) (differences ??= []).Add($"{a.Name} vs {b.Name}");
        }
        if (differences is null) return null;
        string reason = values[0].Value is double ? "Outside tolerance" : "Different answers";
        return $"{reason} ({string.Join(", ", differences)}).";
    }

    private static bool Within(double x, double y, double tolerance)
    {
        double high = Math.Max(x, y), low = Math.Min(x, y);
        double span = high - low;
        if (span != tolerance) return span < tolerance;
        // Recover the sign of any rounding at the inclusive boundary.
        double larger = Math.Max(high, -low);
        double smaller = Math.Min(high, -low);
        return smaller <= span - larger;
    }

    internal static string Display(object value) => value switch
    {
        string text => "\"" + JsonEncodedText.Encode(text).ToString() + "\"",
        bool flag => flag ? "true" : "false",
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        _ => throw new InvalidDataException("Unknown verification value.")
    };

    internal static string Name(Language language) => language switch
    {
        Language.CSharp => "C#",
        Language.Cpp => "C++",
        _ => "Rust"
    };

    internal static object Decode(string? line, ValueKind kind, Language language, int index)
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
                var test = ReadCase(agreements, row, index);
                cases.Add(test);
                remaining.Remove(test.Function.Name);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("Check the JSON structure, duplicate fields and Unicode in the cases file.");
        }
        if (remaining.Count != 0) throw new InvalidDataException($"Missing cases for {remaining.First()}.");
        return cases;
    }

    internal static VerificationCase ReadCase(IReadOnlyDictionary<string, Function> agreements, JsonElement row, int index)
    {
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
        return new VerificationCase(function, arguments, expected);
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

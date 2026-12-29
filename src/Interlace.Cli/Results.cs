// SPDX-License-Identifier: MPL-2.0

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Interlace.Cli;

internal sealed record Answer(string Language, string? Value);
internal sealed record ResultRow(int Id, string Name, int? Seed, string? Change, bool Passed, string? InputJson,
    Answer[] Results, string? Diagnosis, string? Tolerance);
internal sealed record RunSummary(bool Revealed, int Calls, List<ResultRow> Rows);

[JsonSerializable(typeof(RunSummary))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class ReportJson : JsonSerializerContext;

internal static class Results
{
    internal static void WriteReport(string path, RunSummary summary)
    {
        const string marker = "__INTERLACE_DATA__";
        using var resource = typeof(Results).Assembly.GetManifestResourceStream("Interlace.Results.html")
            ?? throw new InvalidDataException("The report template is missing.");
        using var reader = new StreamReader(resource);
        string template = reader.ReadToEnd();
        int offset = template.IndexOf(marker, StringComparison.Ordinal);
        if (offset < 0) throw new InvalidDataException("The report template is incomplete.");

        Program.WriteNew(path, ".html", stream =>
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(template[..offset]));
            // The default encoder escapes HTML delimiters inside the JSON script element.
            JsonSerializer.Serialize(stream, summary, ReportJson.Default.RunSummary);
            stream.Write(System.Text.Encoding.UTF8.GetBytes(template[(offset + marker.Length)..]));
        });
    }

    internal static void SaveCases(string path, IReadOnlyList<VerificationCase> cases)
    {
        Program.WriteNew(path, ".json", stream =>
        {
            using var writer = new Utf8JsonWriter(stream);
            writer.WriteStartArray();
            foreach (var test in cases)
            {
                writer.WriteStartObject();
                writer.WriteString("function", test.Function.Name);
                writer.WriteStartArray("args");
                foreach (object value in test.Arguments) WriteValue(writer, value);
                writer.WriteEndArray();
                if (test.Expected is { } expected)
                {
                    writer.WritePropertyName("expected");
                    WriteValue(writer, expected);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.Flush();
            if (stream.Length > 1024 * 1024)
                throw new InvalidDataException("Replay exceeds 1 MiB. Use fewer cases or a smaller exploration budget.");
        });
    }

    private static void WriteValue(Utf8JsonWriter writer, object value)
    {
        switch (value)
        {
            case double number: writer.WriteNumberValue(number); break;
            case bool flag: writer.WriteBooleanValue(flag); break;
            case string text: writer.WriteStringValue(text); break;
            default: throw new InvalidDataException("Unknown case value.");
        }
    }
}

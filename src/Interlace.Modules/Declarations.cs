// SPDX-License-Identifier: MPL-2.0

using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Interlace.Modules;

public enum Language { CSharp, Cpp, Rust }
public enum ValueKind { Number, Text, Flag }

public sealed record Parameter(string Name, ValueKind Type);
public sealed record Implementation(Language Language, [property: JsonIgnore] string Body)
{
    public override string ToString() => Language.ToString();
}
public sealed record Function(
    string Name,
    IReadOnlyList<Parameter> Parameters,
    ValueKind Result,
    IReadOnlyList<Implementation> Implementations,
    double? Tolerance);

public static partial class Declarations
{
    public static IReadOnlyList<Function> Parse(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
            throw new InvalidDataException("Line 1: Expected a declaration.");
        return new Parser(source).ReadModule();
    }

    public static bool IsName(string? name) =>
        name is { Length: > 0 and <= 48 } && !char.IsAsciiDigit(name[0]) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    [GeneratedRegex(@"^(?<form>fn|agree)\s+(?<name>\w+)\s*\((?<parameters>[^()]*)\)\s*->\s*" +
                    @"(?<result>\w+)(?:\s+(?<clause>in|within)\s+(?<argument>\S+))?$")]
    private static partial Regex Header();

    private static Language? LanguageOf(ReadOnlySpan<char> token)
    {
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        if (token.Equals("csharp", comparison) || token.Equals("c#", comparison))
            return Language.CSharp;
        if (token.Equals("cpp", comparison) || token.Equals("c++", comparison))
            return Language.Cpp;
        return token.Equals("rust", comparison) ? Language.Rust : null;
    }

    private sealed class Parser(string source)
    {
        private int offset;
        private int line;

        private InvalidDataException Error(string message) => new($"Line {line}: {message}");

        public IReadOnlyList<Function> ReadModule()
        {
            var functions = new List<Function>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            while (offset < source.Length)
            {
                var header = ReadLine();
                if (header.Length == 0)
                    continue;
                if (functions.Count == 1024)
                    throw Error("A module can contain at most 1024 functions.");

                var match = Header().Match(header.ToString());
                if (!match.Success)
                    throw Error("Expected a function declaration.");
                var fields = match.Groups;
                var name = fields["name"].Value;
                if (!IsName(name) || name is "number" or "text" or "true" or "false" or "not" or "and" or "or")
                    throw Error("Invalid or reserved function name.");
                if (!names.Add(name))
                    throw Error("Duplicate function name.");

                var parameters = ReadParameters(fields["parameters"].Value);
                var result = Kind(fields["result"].Value);
                var clause = fields["clause"].Value;
                var argument = fields["argument"].Value;
                Language? language = null;
                double? tolerance = null;
                if (fields["form"].Value == "fn")
                {
                    if (clause != "in")
                        throw Error("Expected a language after 'in'.");
                    language = LanguageOf(argument) ?? throw Error("Unknown language.");
                }
                else
                {
                    tolerance = clause switch
                    {
                        "" => 0,
                        "within" when result == ValueKind.Number => ReadTolerance(argument),
                        "within" => throw Error("Only numeric agreements accept a tolerance."),
                        _ => throw Error("Put each language on a separate line.")
                    };
                }
                functions.Add(new Function(name, parameters, result, ReadBodies(language), tolerance));
            }
            if (functions.Count == 0)
                throw Error("Expected a declaration.");
            return functions.AsReadOnly();
        }

        private ValueKind Kind(string token) => token switch
        {
            "number" => ValueKind.Number,
            "text" => ValueKind.Text,
            "flag" => ValueKind.Flag,
            _ => throw Error("Unknown value type.")
        };

        private IReadOnlyList<Parameter> ReadParameters(string list)
        {
            if (string.IsNullOrWhiteSpace(list))
                return [];

            var parameters = new List<Parameter>();
            foreach (var range in list.AsSpan().Split(','))
            {
                if (parameters.Count == 32)
                    throw Error("A function can have at most 32 parameters.");
                var item = list[range];
                int colon = item.IndexOf(':');
                if (colon < 0)
                    throw Error("Expected a parameter name and type.");
                var name = item[..colon].Trim();
                if (!IsName(name) || parameters.Any(p => p.Name == name))
                    throw Error("Invalid or duplicate parameter name.");
                parameters.Add(new Parameter(name, Kind(item[(colon + 1)..].Trim())));
            }
            return parameters.AsReadOnly();
        }

        private double ReadTolerance(string token)
        {
            if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                !double.IsFinite(value) || value < 0)
                throw Error("Expected a finite, nonnegative tolerance.");

            // A nonzero bound must not silently turn into exact agreement.
            int exponent = token.AsSpan().IndexOfAny('e', 'E');
            var mantissa = exponent < 0 ? token.AsSpan() : token.AsSpan(0, exponent);
            if (value == 0 && mantissa.IndexOfAnyInRange('1', '9') >= 0)
                throw Error("Tolerance is too small.");
            return value;
        }

        private IReadOnlyList<Implementation> ReadBodies(Language? single)
        {
            var bodies = new List<Implementation>();
            var current = single;
            int start = offset;
            while (offset < source.Length)
            {
                int stop = offset;
                var token = ReadLine();
                var next = single is null ? LanguageOf(token) : null;
                if (token is not "end" && next is null)
                {
                    if (current is null && token.Length != 0)
                        throw Error("Expected a language marker.");
                    continue;
                }

                if (current is Language language)
                {
                    var body = source[start..stop];
                    if (string.IsNullOrWhiteSpace(body))
                        throw Error("Expected a nonempty body.");
                    bodies.Add(new Implementation(language, body));
                }
                if (token is "end")
                {
                    if (single is null && bodies.Count < 2)
                        throw Error("An agreement requires at least two languages.");
                    return bodies.AsReadOnly();
                }
                if (bodies.Any(b => b.Language == next))
                    throw Error("Duplicate language.");
                current = next;
                start = offset;
            }
            throw Error("Missing 'end'.");
        }

        // Keep source offsets so native bodies retain their original line endings.
        private ReadOnlySpan<char> ReadLine()
        {
            line++;
            var rest = source.AsSpan(offset);
            int end = rest.IndexOfAny('\r', '\n');
            var raw = end < 0 ? rest : rest[..end];
            if (raw.Contains('\0'))
                throw Error("Null characters are not allowed.");
            offset += raw.Length;
            if (offset < source.Length && source[offset] == '\r')
                offset++;
            if (offset < source.Length && source[offset] == '\n')
                offset++;
            int comment = raw.IndexOf("//");
            return (comment < 0 ? raw : raw[..comment]).Trim();
        }
    }
}

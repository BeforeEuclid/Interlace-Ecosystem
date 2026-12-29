// SPDX-License-Identifier: MPL-2.0

using System.Text;
using Interlace.Modules;

namespace Interlace.Cli;

internal static class Runners
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static string Emit(Module module, Language language, IReadOnlyList<VerificationCase> cases)
    {
        string exports = SourceEmitter.Emit(module, language);
        var calls = new StringBuilder();
        string indent = language == Language.CSharp ? "        " : "    ";
        foreach (var test in cases)
        {
            string arguments = string.Join(", ", test.Arguments.Select(value => Argument(value, language)));
            calls.Append(indent).Append(Statement(test.Function, arguments, language)).Append('\n');
        }
        return Runner(exports, language, calls);
    }

    internal static string EmitInteractive(Module module, Language language)
    {
        string exports = SourceEmitter.Emit(module, language);
        // Buffer the request first. C++ can evaluate function arguments in any order.
        var calls = new StringBuilder().AppendLine(language switch
        {
            Language.CSharp => """
                        var lines = new System.Collections.Generic.List<string>();
                        while (Console.ReadLine() is string line) lines.Add(line);
                """,
            Language.Cpp => """
                    std::vector<std::string> lines;
                    for (std::string line; std::getline(std::cin, line); ) lines.push_back(line);
                    [[maybe_unused]] auto read_text = [](const std::string& line) {
                        std::string value;
                        for (std::size_t i = 1; i < line.size(); i += 2)
                            value.push_back(static_cast<char>(std::stoul(line.substr(i, 2), nullptr, 16)));
                        return value;
                    };
                """,
            Language.Rust => """
                    use std::io::BufRead;
                    let lines: Vec<String> = std::io::stdin().lock().lines().map(Result::unwrap).collect();
                    let _read_text = |line: &str| {
                        let bytes = (1..line.len()).step_by(2)
                            .map(|i| u8::from_str_radix(&line[i..i + 2], 16).unwrap()).collect();
                        String::from_utf8(bytes).unwrap()
                    };
                """,
            _ => throw new InvalidDataException("Unknown implementation language.")
        });

        foreach (var function in module.Functions)
        {
            if (function.Tolerance is null || !function.Implementations.Any(body => body.Language == language))
                continue;

            string arguments = string.Join(", ",
                function.Parameters.Select((p, i) => ReadArgument(p.Type, i + 1, language)));
            string statement = Statement(function, arguments, language);
            string match = $"== {function.Parameters.Count + 1} && lines[0] == \"{function.Name}\"";
            calls.AppendLine(language switch
            {
                Language.CSharp => $"        if (lines.Count {match}) {{ {statement} return; }}",
                Language.Cpp => $"    if (lines.size() {match}) {{ {statement} return 0; }}",
                Language.Rust => $"    if lines.len() {match} {{ {statement} return; }}",
                _ => throw new InvalidDataException("Unknown implementation language.")
            });
        }

        calls.AppendLine(language switch
        {
            Language.CSharp => "        Environment.ExitCode = 1;",
            Language.Cpp => "    return 1;",
            Language.Rust => "    std::process::exit(1);",
            _ => throw new InvalidDataException("Unknown implementation language.")
        });
        string source = Runner(exports, language, calls);
        return language == Language.Cpp ? "#include <iostream>\n#include <vector>\n" + source : source;
    }

    private static string ReadArgument(ValueKind kind, int index, Language language)
    {
        string line = $"lines[{index}]";
        return (kind, language) switch
        {
            (ValueKind.Flag, _) => $"{line} == \"F1\"",
            (ValueKind.Number, Language.CSharp) => $"BitConverter.UInt64BitsToDouble(Convert.ToUInt64({line}[1..], 16))",
            (ValueKind.Number, Language.Cpp) => $"from_bits(std::stoull({line}.substr(1), nullptr, 16))",
            (ValueKind.Number, Language.Rust) => $"f64::from_bits(u64::from_str_radix(&{line}[1..], 16).unwrap())",
            (ValueKind.Text, Language.CSharp) => $"Utf8.GetString(Convert.FromHexString({line}.AsSpan(1)))",
            (ValueKind.Text, Language.Cpp) => $"read_text({line})",
            (ValueKind.Text, Language.Rust) => $"_read_text(&{line})",
            _ => throw new InvalidDataException("Unknown input type or language.")
        };
    }

    private static string Statement(Function function, string arguments, Language language)
    {
        string call = $"{function.Name}({arguments})";
        return language switch
        {
            Language.CSharp => $"Write(InterlaceExports.{call});",
            Language.Cpp => $"write_result(interlace_exports::{call});",
            Language.Rust => function.Result switch
            {
                ValueKind.Number => $"println!(\"N{{:016X}}\", exports::{call}.to_bits());",
                ValueKind.Text => $"write_text(exports::{call});",
                ValueKind.Flag => $"println!(\"F{{}}\", u8::from(exports::{call}));",
                _ => throw new InvalidDataException("Unknown result type.")
            },
            _ => throw new InvalidDataException("Unknown implementation language.")
        };
    }

    private static string Runner(string exports, Language language, StringBuilder calls) => language switch
    {
        Language.CSharp => CSharp(exports, calls),
        Language.Cpp => Cpp(exports, calls),
        Language.Rust => Rust(exports, calls),
        _ => throw new InvalidDataException("Unknown implementation language.")
    };

    private static string Argument(object value, Language language)
    {
        if (value is bool flag)
            return flag ? "true" : "false";
        if (value is double number)
        {
            ulong bits = BitConverter.DoubleToUInt64Bits(number);
            return language switch
            {
                Language.CSharp => $"BitConverter.UInt64BitsToDouble(0x{bits:X16}UL)",
                Language.Cpp => $"from_bits(0x{bits:X16}ULL)",
                Language.Rust => $"f64::from_bits(0x{bits:X16})",
                _ => throw new InvalidDataException("Unknown implementation language.")
            };
        }

        byte[] bytes = Utf8.GetBytes((string)value);
        if (language == Language.CSharp)
            return $"Utf8.GetString(Convert.FromHexString(\"{Convert.ToHexString(bytes)}\"))";

        var literal = new StringBuilder();
        for (int i = 0; i < bytes.Length; i++)
        {
            // Split long escaped strings below the compiler's per-literal limit.
            if (language == Language.Cpp && i > 0 && i % 1024 == 0)
                literal.Append("\"\n        \"");
            literal.Append($"\\x{bytes[i]:X2}");
        }
        return language == Language.Cpp
            ? $"std::string(\"{literal}\", {bytes.Length})"
            : $"String::from_utf8(b\"{literal}\".to_vec()).unwrap()";
    }

    private static string CSharp(string exports, StringBuilder calls) => $$"""
        {{exports}}
        internal static class InterlaceRunner
        {
            private static readonly System.Text.UTF8Encoding Utf8 = new(false, true);

            private static void Write(double value) =>
                Console.WriteLine($"N{BitConverter.DoubleToUInt64Bits(value):X16}");

            private static void Write(string value) =>
                Console.WriteLine("T" + Convert.ToHexString(Utf8.GetBytes(value)));

            private static void Write(bool value) => Console.WriteLine(value ? "F1" : "F0");

            public static void Main()
            {
        {{calls}}    }
        }
        """;

    private static string Cpp(string exports, StringBuilder calls)
    {
        const string headerGuard = "#pragma once\n";
        if (exports.StartsWith(headerGuard, StringComparison.Ordinal))
            exports = exports[headerGuard.Length..];

        return $$"""
            #include <algorithm>
            #include <cmath>
            #include <cstdint>
            #include <cstdio>
            #include <cstring>
            {{exports}}
            static_assert(sizeof(double) == sizeof(std::uint64_t));

            double from_bits(std::uint64_t bits) {
                double value;
                std::memcpy(&value, &bits, sizeof(value));
                return value;
            }

            void write_result(double value) {
                std::uint64_t bits;
                std::memcpy(&bits, &value, sizeof(bits));
                std::printf("N%016llX\n", static_cast<unsigned long long>(bits));
            }

            void write_result(const std::string& value) {
                std::putchar('T');
                for (unsigned char byte : value)
                    std::printf("%02X", static_cast<unsigned>(byte));
                std::putchar('\n');
            }

            void write_result(bool value) {
                std::puts(value ? "F1" : "F0");
            }

            int main() {
            {{calls}}}
            """;
    }

    private static string Rust(string exports, StringBuilder calls) => $$"""
        mod exports {
        {{exports}}}

        pub fn write_text(value: String) {
            print!("T");
            for byte in value.bytes() {
                print!("{byte:02X}");
            }
            println!();
        }

        fn main() {
        {{calls}}}
        """;
}

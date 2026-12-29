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
        foreach (var test in cases)
        {
            string arguments = string.Join(", ", test.Arguments.Select(value => Argument(value, language)));
            string call = $"{test.Function.Name}({arguments})";
            string statement = language switch
            {
                Language.CSharp => $"        Write(InterlaceExports.{call});",
                Language.Cpp => $"    write_result(interlace_exports::{call});",
                Language.Rust => test.Function.Result switch
                {
                    ValueKind.Number => $"    println!(\"N{{:016X}}\", exports::{call}.to_bits());",
                    ValueKind.Text => $"    write_text(exports::{call});",
                    ValueKind.Flag => $"    println!(\"F{{}}\", u8::from(exports::{call}));",
                    _ => throw new InvalidDataException("Unknown result type.")
                },
                _ => throw new InvalidDataException("Unknown implementation language.")
            };
            calls.Append(statement).Append('\n');
        }

        return language switch
        {
            Language.CSharp => CSharp(exports, calls),
            Language.Cpp => Cpp(exports, calls),
            Language.Rust => Rust(exports, calls),
            _ => throw new InvalidDataException("Unknown implementation language.")
        };
    }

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

// SPDX-License-Identifier: MPL-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Interlace.Modules;

public static class SourceEmitter
{
    /// <summary>Wraps the selected bodies as source. It does not compile, run or compare them.</summary>
    public static string Emit(Module module, Language language)
    {
        ArgumentNullException.ThrowIfNull(module);
        var functions = new List<(string Signature, string Body)>();
        foreach (var function in module.Functions)
        {
            var implementation = function.Implementations.FirstOrDefault(i => i.Language == language);
            if (implementation is not null)
                functions.Add((Signature(function, language), implementation.Body));
        }
        if (functions.Count == 0)
            throw new InvalidDataException($"The module has no {language} implementation.");

        var source = new StringBuilder();
        if (language == Language.CSharp)
            source.Append("using System;\n\npublic static class InterlaceExports\n{\n");
        else if (language == Language.Cpp)
        {
            source.Append("#pragma once\n#include <string>\n\nnamespace interlace_exports {\n");
            // A body may call another export declared later in the module.
            foreach (var function in functions)
                source.Append("    ").Append(function.Signature).Append(";\n");
            source.Append('\n');
        }

        string indent = language == Language.Rust ? "" : "    ";
        string openingBrace = language == Language.CSharp ? "\n    {\n" : " {\n";
        for (int i = 0; i < functions.Count; i++)
        {
            if (i > 0)
                source.Append('\n');
            var (signature, body) = functions[i];
            source.Append(indent).Append(signature).Append(openingBrace);
            // Reindenting native code can change multiline string literals.
            source.Append(body);
            if (!body.EndsWith('\n'))
                source.Append('\n');
            source.Append(indent).Append("}\n");
        }
        if (language != Language.Rust)
            source.Append("}\n");
        return source.ToString();
    }

    private static string Signature(Function function, Language language)
    {
        CheckName(function.Name, language);
        if (language == Language.CSharp && function.Name == "InterlaceExports")
            throw new InvalidDataException("A method cannot have the name of its enclosing class InterlaceExports.");

        string ParameterDeclaration(Parameter parameter)
        {
            CheckName(parameter.Name, language);
            string type = TypeName(parameter.Type, language);
            return language == Language.Rust ? $"{parameter.Name}: {type}" : $"{type} {parameter.Name}";
        }

        string parameters = string.Join(", ", function.Parameters.Select(ParameterDeclaration));
        string result = TypeName(function.Result, language);
        return language switch
        {
            Language.CSharp => $"public static {result} {function.Name}({parameters})",
            Language.Cpp => $"inline {result} {function.Name}({parameters})",
            Language.Rust => $"pub fn {function.Name}({parameters}) -> {result}",
            _ => throw new InvalidDataException("Unknown implementation language.")
        };
    }

    private static string TypeName(ValueKind kind, Language language) => kind switch
    {
        ValueKind.Flag => "bool",
        ValueKind.Number => language == Language.Rust ? "f64" : "double",
        ValueKind.Text when language == Language.CSharp => "string",
        ValueKind.Text when language == Language.Cpp => "std::string",
        ValueKind.Text when language == Language.Rust => "String",
        _ => throw new InvalidDataException("Unknown value type.")
    };

    private static void CheckName(string name, Language language)
    {
        bool reserved = language switch
        {
            Language.CSharp => CSharpKeywords.Contains(name) || name.Contains("__", StringComparison.Ordinal),
            Language.Cpp => CppKeywords.Contains(name) || name.Contains("__", StringComparison.Ordinal) ||
                            name is ['_', >= 'A' and <= 'Z', ..],
            Language.Rust => RustKeywords.Contains(name),
            _ => throw new InvalidDataException("Unknown implementation language.")
        };
        if (reserved)
            throw new InvalidDataException($"A function or parameter name is reserved in {language}.");
    }

    private static HashSet<string> Keywords(string words) =>
        new(words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    private static readonly HashSet<string> CSharpKeywords = Keywords("""
        abstract as base bool break byte case catch char checked class const continue decimal default
        delegate do double else enum event explicit extern false finally fixed float for foreach goto
        if implicit in int interface internal is lock long namespace new null object operator out override
        params private protected public readonly ref return sbyte sealed short sizeof stackalloc static
        string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual
        void volatile while
        """);

    private static readonly HashSet<string> CppKeywords = Keywords("""
        alignas alignof and and_eq asm auto bitand bitor bool break case catch char char8_t char16_t
        char32_t class compl concept const consteval constexpr constinit const_cast continue co_await
        co_return co_yield decltype default delete do double dynamic_cast else enum explicit export extern
        false float for friend goto if inline int long mutable namespace new noexcept not not_eq nullptr
        operator or or_eq private protected public register reinterpret_cast requires return short signed
        sizeof static static_assert static_cast struct switch template this thread_local throw true try
        typedef typeid typename union unsigned using virtual void volatile wchar_t while xor xor_eq
        """);

    private static readonly HashSet<string> RustKeywords = Keywords("""
        _ as break const continue crate else enum extern false fn for if impl in let loop match mod move
        mut pub ref return self Self static struct super trait true type unsafe use where while async
        await dyn abstract become box do final gen macro override priv try typeof unsized virtual yield
        """);
}

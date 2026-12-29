// SPDX-License-Identifier: MPL-2.0

using System.Globalization;
using System.Text;
using System.Text.Json;
using Interlace.Modules;

namespace Interlace.Cli;

internal static class Program
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const string Help = """
        interlace pack <name> <version> <source.interlace> <output.imodule>
        interlace inspect <file.imodule>
        interlace check <current.imodule> <candidate.imodule>
        interlace emit <file.imodule> <csharp|cpp|rust> <output.cs|output.hpp|output.rs>
        interlace verify <file.interlace|file.imodule> <cases.json> --trust-code [--show-values]

        Output files must be new. Module files contain the source of every implementation.
        Only verify compiles and runs code. Run it only on code you trust. It is not sandboxed.
        """;

    public static int Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["--version"]:
                    Console.WriteLine("interlace 0.2.0");
                    break;
                case ["verify", var file, var tests, "--trust-code", ..] when
                    args.Length == 4 || args is [_, _, _, _, "--show-values"]:
                    var subject = Path.GetExtension(file).Equals(".interlace", StringComparison.OrdinalIgnoreCase)
                        ? Module.Create("Verification", 1, ReadSource(file)) : Load(file);
                    using (var inputCases = Open(tests, ".json"))
                        return Verification.Run(subject, inputCases, args.Length == 5);
                case ["verify", ..]:
                    Console.Error.WriteLine("Use verify <module> <cases.json> --trust-code [--show-values].");
                    Console.Error.WriteLine("Verification compiles and runs all selected implementations with your account's permissions.");
                    return 2;
                case ["--help" or "-h"]:
                    Console.WriteLine(Help);
                    break;
                case ["pack", var name, var version, var source, var output]:
                    if (!int.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                        throw new InvalidDataException("Use a positive integer version.");
                    var module = Module.Create(name, number, ReadSource(source));
                    WriteNew(output, ".imodule", module.Write);
                    break;
                case ["inspect", var path]:
                    Describe(Load(path));
                    break;
                case ["check", var current, var next]:
                    Load(current).CheckUpdate(Load(next));
                    Console.WriteLine("Compatible module declarations.");
                    break;
                case ["emit", var input, var target, var destination]:
                    var (language, extension) = target switch
                    {
                        "csharp" => (Language.CSharp, ".cs"),
                        "cpp" => (Language.Cpp, ".hpp"),
                        "rust" => (Language.Rust, ".rs"),
                        _ => throw new InvalidDataException("Choose csharp, cpp or rust.")
                    };
                    var code = SourceEmitter.Emit(Load(input), language);
                    WriteNew(destination, extension, stream => stream.Write(Utf8.GetBytes(code)));
                    break;
                default:
                    Console.Error.WriteLine(Help);
                    return 2;
            }
            return 0;
        }
        catch (InvalidDataException ex) { Console.Error.WriteLine(ex.Message); }
        catch (DecoderFallbackException) { Console.Error.WriteLine("Use UTF-8 source."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine("Check the input file, directory permissions and whether the destination already exists.");
        }
        return 1;
    }

    private static void Describe(Module module)
    {
        var description = new ModuleDescription(module.Name, module.Version, module.Sha256,
            module.Functions.Select(f => new FunctionDescription(f.Name,
                f.Parameters.Select(p => new ParameterDescription(p.Name, p.Type.ToString())).ToArray(),
                f.Result.ToString(), f.Tolerance, f.Implementations.Select(i => i.Language.ToString()).ToArray())).ToArray());
        Console.WriteLine(JsonSerializer.Serialize(description, CliJson.Default.ModuleDescription));
    }

    private static FileStream Open(string path, string extension)
    {
        CheckExtension(path, extension);
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("Choose a regular input file.");
        return File.OpenRead(path);
    }

    private static Module Load(string path)
    {
        using var stream = Open(path, ".imodule");
        return Module.Read(stream);
    }

    private static string ReadSource(string path)
    {
        using var stream = Open(path, ".interlace");
        if (stream.Length > Module.MaximumBytes) throw new InvalidDataException("Source exceeds 12 MiB.");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        int start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        return Utf8.GetString(bytes, start, bytes.Length - start);
    }

    private static void CheckExtension(string path, string extension)
    {
        if (!Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(path).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException($"Choose a file ending in {extension}.");
    }

    private static void WriteNew(string path, string extension, Action<Stream> write)
    {
        CheckExtension(path, extension);
        string destination = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
        bool created = false;
        try
        {
            using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                write(output);
                output.Flush(true);
            }
            File.Move(temporary, destination, overwrite: false);
            created = false;
        }
        finally
        {
            if (created) File.Delete(temporary);
        }
    }
}

internal sealed record ModuleDescription(string Name, int Version, string Sha256, FunctionDescription[] Functions);
internal sealed record FunctionDescription(string Name, ParameterDescription[] Parameters, string Result, double? Tolerance, string[] Languages);
internal sealed record ParameterDescription(string Name, string Type);

[System.Text.Json.Serialization.JsonSerializable(typeof(ModuleDescription))]
internal partial class CliJson : System.Text.Json.Serialization.JsonSerializerContext;

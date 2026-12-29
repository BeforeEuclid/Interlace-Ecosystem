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
        interlace ui <file.interlace|file.imodule> --trust-code [--layout <file.json>]
        interlace design <file.interlace|file.imodule> [--layout <file.json>] [--trust-code]
        interlace verify <file.interlace|file.imodule> <cases.json> --trust-code
            [--explore <1..512>] [--save-cases <new.json>] [--baseline <earlier.imodule>]
            [--report <new.html>] [--show-values]

        Output files must be new. Module files contain the source of every implementation.
        design edits layouts without running code. Add --trust-code to run the preview.
        --trust-code allows code to run with your permissions. There is no sandbox.
        Keep local addresses private. Press Ctrl+C to stop ui or design.
        --explore tries additional inputs. Use only on functions safe to call with new inputs.
        --save-cases requires --explore and writes the actual inputs and supplied answers.
        --baseline runs both versions of a packed module. Review both before you trust them.
        --show-values includes inputs and answers in the console and HTML.
        """;

    public static int Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["--version"]:
                    Console.WriteLine("interlace 0.4.0");
                    break;
                case ["design", var file, .. var flags] when DesignOptions.Parse(flags) is { } design:
                    return Workbench.Run(ReadSubject(file), design.Layout, design.Trusted, designer: true);
                case ["ui", var file, "--trust-code", .. var extra] when extra is [] or ["--layout", _]:
                    return Workbench.Run(ReadSubject(file), extra.Length == 0 ? null : extra[1], trusted: true, designer: false);
                case ["verify", var file, var tests, "--trust-code", .. var flags]
                    when VerificationOptions.Parse(flags) is { } options:
                    if (options.Report is { } report) CheckNewFile(report, ".html");
                    if (options.SaveCases is { } cases) CheckNewFile(cases, ".json");
                    var subject = ReadSubject(file);
                    Module? baseline = null;
                    if (options.Baseline is { } previous)
                    {
                        CheckExtension(file, ".imodule");
                        baseline = Load(previous);
                        baseline.CheckUpdate(subject);
                        var compared = subject.Functions.Where(f => f.Tolerance.HasValue).Select(f => f.Name);
                        if (!compared.Intersect(baseline.Functions.Select(f => f.Name)).Any())
                            throw new InvalidDataException("There are no shared functions to compare against the earlier module.");
                    }
                    using (var inputCases = Open(tests, ".json"))
                        return Verification.Run(subject, inputCases, options, baseline);
                case ["verify", ..]:
                    Console.Error.WriteLine(Help);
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

    internal static FileStream Open(string path, string extension)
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

    private static Module ReadSubject(string path) =>
        Path.GetExtension(path).Equals(".interlace", StringComparison.OrdinalIgnoreCase)
            ? Module.Create("Workspace", 1, ReadSource(path)) : Load(path);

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

    private static void CheckNewFile(string path, string extension)
    {
        CheckExtension(path, extension);
        string fullPath = Path.GetFullPath(path);
        if (Path.Exists(fullPath) || !Directory.Exists(Path.GetDirectoryName(fullPath)))
            throw new InvalidDataException("Choose a new output file in an existing directory.");
    }

    internal static void WriteNew(string path, string extension, Action<Stream> write)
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

internal sealed record VerificationOptions(int Budget, bool ShowValues, string? Report, string? SaveCases, string? Baseline)
{
    internal static VerificationOptions? Parse(string[] flags)
    {
        int budget = 0;
        bool showValues = false;
        string? report = null, saveCases = null, baseline = null;
        for (int i = 0; i < flags.Length; i++)
        {
            string? next = i + 1 < flags.Length && !flags[i + 1].StartsWith("--", StringComparison.Ordinal)
                ? flags[i + 1] : null;
            switch (flags[i])
            {
                case "--show-values" when !showValues:
                    showValues = true;
                    break;
                case "--explore" when budget == 0 && int.TryParse(next, NumberStyles.None,
                    CultureInfo.InvariantCulture, out budget) && budget is >= 1 and <= 512:
                    i++;
                    break;
                case "--report" when report is null && next is not null:
                    report = next;
                    i++;
                    break;
                case "--save-cases" when saveCases is null && next is not null:
                    saveCases = next;
                    i++;
                    break;
                case "--baseline" when baseline is null && next is not null:
                    baseline = next;
                    i++;
                    break;
                default:
                    return null;
            }
        }
        return saveCases is not null && budget == 0 ? null : new(budget, showValues, report, saveCases, baseline);
    }
}

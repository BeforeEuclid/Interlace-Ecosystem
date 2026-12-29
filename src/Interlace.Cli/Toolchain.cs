// SPDX-License-Identifier: MPL-2.0

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Interlace.Modules;

namespace Interlace.Cli;

internal static class Toolchain
{
    private const int OutputLimit = 4 * 1024 * 1024;
    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <OutputType>Exe</OutputType>
            <StartupObject>InterlaceRunner</StartupObject>
            <UseAppHost>false</UseAppHost>
            <UseSharedCompilation>false</UseSharedCompilation>
            <NuGetAudit>false</NuGetAudit>
            <RestoreConfigFile>$(MSBuildProjectDirectory)/NuGet.Config</RestoreConfigFile>
          </PropertyGroup>
        </Project>
        """;

    internal static string Run(Language language, string source)
    {
        using var runner = Build(language, source);
        return runner.Invoke();
    }

    internal sealed class Runner(DirectoryInfo directory, Language language, string tool, params string[] arguments) : IDisposable
    {
        internal string Invoke(string? input = null, CancellationToken stop = default)
        {
            try
            {
                CheckDirectory(directory);
                return Execute(directory.FullName, language, false, tool, input, stop, arguments);
            }
            catch (Exception ex) when (ToolError(ex))
            {
                throw Unavailable(language, ex);
            }
        }

        public void Dispose() => CleanUp(directory);
    }

    private static bool ToolError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException;

    private static InvalidDataException Unavailable(Language language, Exception ex) =>
        new($"Could not verify {language} ({ex.GetType().Name} {ex.HResult:X8}). Check the toolchain and temporary directory permissions.");

    internal static Runner Build(Language language, string source, CancellationToken stop = default)
    {
        try
        {
            var directory = Directory.CreateTempSubdirectory("interlace-");
            try
            {
                CheckDirectory(directory);
                return BuildRunner(language, source, directory, stop);
            }
            catch
            {
                CleanUp(directory);
                throw;
            }
        }
        catch (Exception ex) when (ToolError(ex))
        {
            throw Unavailable(language, ex);
        }
    }

    // Windows compiler helpers can release their last file shortly after the compiler exits.
    private static void CleanUp(DirectoryInfo directory)
    {
        for (int attempt = 0; ; attempt++)
        {
            directory.Refresh();
            if (!directory.Exists) return;
            CheckDirectory(directory);
            try
            {
                directory.Delete(recursive: true);
                return;
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && attempt < 6 &&
                                       ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(25 << attempt);
            }
        }
    }

    private static void CheckDirectory(DirectoryInfo directory)
    {
        directory.Refresh();
        if (!directory.Exists || (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Verification needs a regular temporary directory.");
    }

    private static Runner BuildRunner(Language language, string source, DirectoryInfo folder, CancellationToken stop)
    {
        string directory = folder.FullName;
        void Write(string name, string contents) => File.WriteAllText(Path.Combine(directory, name), contents);
        void Compile(string tool, params string[] arguments) => Execute(directory, language, true, tool, null, stop, arguments);

        string runner = OperatingSystem.IsWindows() ? "runner.exe" : "runner";
        switch (language)
        {
            case Language.CSharp:
                string dotnet = Find("dotnet") ?? throw new InvalidDataException("Put the .NET 10 SDK on PATH.");
                Write("Runner.cs", source);
                Write("Runner.csproj", Project);
                Write("global.json", """{"sdk":{"version":"10.0.100","rollForward":"latestFeature"}}""");
                Write("NuGet.Config", "<configuration><packageSources><clear /></packageSources></configuration>");
                Compile(dotnet, "msbuild", "Runner.csproj", "-restore", "-nologo", "-verbosity:quiet",
                    "-noAutoResponse", "-nodeReuse:false", "-p:ImportDirectoryBuildProps=false",
                    "-p:ImportDirectoryBuildTargets=false", "-p:ImportDirectoryPackagesProps=false");
                return new Runner(folder, language, dotnet, "bin/Debug/net10.0/Runner.dll");
            case Language.Cpp:
                Write("runner.cpp", source);
                string compiler = CppCompiler();
                if (Path.GetFileName(compiler).Equals("cl.exe", StringComparison.OrdinalIgnoreCase))
                    Compile(compiler, "/nologo", "/std:c++17", "/EHsc", "/utf-8", "runner.cpp", "/Fe:runner.exe");
                else
                    Compile(compiler, "-std=c++17", "runner.cpp", "-o", runner);
                break;
            case Language.Rust:
                Write("runner.rs", source);
                string rustc = Find("rustc") ?? throw new InvalidDataException("Put rustc with Rust 2021 support on PATH.");
                Compile(rustc, "--edition=2021", "runner.rs", "-o", runner);
                break;
            default:
                throw new InvalidDataException("Unknown implementation language.");
        }
        return new Runner(folder, language, Path.Combine(directory, runner));
    }

    private static string CppCompiler()
    {
        if (Environment.GetEnvironmentVariable("CXX") is { Length: > 0 } compiler)
        {
            if (!Path.IsPathFullyQualified(compiler) || !File.Exists(compiler) ||
                (OperatingSystem.IsWindows() && !compiler.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Set CXX to the absolute path of a C++17 compiler without arguments.");
            return compiler;
        }
        return (OperatingSystem.IsWindows() ? Find("cl") : null) ?? Find("clang++") ?? Find("g++")
            ?? throw new InvalidDataException("Use a Developer Command Prompt or put clang++ or g++ on PATH.");
    }

    // Ignore relative and empty PATH entries, including for tools the compiler invokes.
    private static readonly string[] SearchPath = (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator).Where(Path.IsPathFullyQualified).ToArray();

    private static string? Find(string name)
    {
        string file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        return SearchPath.Select(folder => Path.Combine(folder, file)).FirstOrDefault(File.Exists);
    }

    private static void SetEnvironment(ProcessStartInfo start, Language language, bool compiling)
    {
        var env = start.Environment;
        env.Clear();
        void Keep(string name)
        {
            if (Environment.GetEnvironmentVariable(name) is string value) env[name] = value;
        }

        Keep("SystemRoot");
        Keep("WINDIR");
        env["PATH"] = string.Join(Path.PathSeparator, SearchPath);
        foreach (string name in new[] { "TEMP", "TMP", "TMPDIR", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA" })
            env[name] = start.WorkingDirectory;
        if (!compiling) return;

        if (language == Language.CSharp)
        {
            Keep("ProgramFiles");
            Keep("ProgramFiles(x86)");
            Keep("ProgramData");
            Keep("ProgramW6432");
            env["DOTNET_CLI_HOME"] = start.WorkingDirectory;
            env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            env["DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"] = "1";
            env["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false";
            env["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "0";
            env["DOTNET_NOLOGO"] = "1";
            return;
        }

        Keep("INCLUDE");
        Keep("LIB");
        Keep("LIBPATH");
        env["VSCMD_SKIP_SENDTELEMETRY"] = "1";
        if (language == Language.Rust)
        {
            env["RUSTUP_HOME"] = Environment.GetEnvironmentVariable("RUSTUP_HOME")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".rustup");
            env["RUSTUP_AUTO_INSTALL"] = "0";
            Keep("RUSTUP_TOOLCHAIN");
        }
    }

    private static string Execute(string directory, Language language, bool compiling, string tool, string? input,
        CancellationToken stop, params string[] arguments)
    {
        var start = new ProcessStartInfo(tool)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        SetEnvironment(start, language, compiling);
        string stage = compiling ? $"{language} compiler" : $"{language} runner";
        stop.ThrowIfCancellationRequested();
        using var child = Process.Start(start) ?? throw new InvalidDataException($"Could not start the {stage}.");
        int seconds = compiling ? 60 : 10;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(TimeSpan.FromSeconds(seconds));
        var stdout = ReadOutput(child.StandardOutput.BaseStream, deadline);
        var stderr = ReadOutput(child.StandardError.BaseStream, deadline);
        var stdin = SendInput(child.StandardInput.BaseStream, input);
        try
        {
            Task.WhenAll(child.WaitForExitAsync(), stdin, stdout, stderr).WaitAsync(deadline.Token).GetAwaiter().GetResult();
            deadline.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            if (!child.HasExited)
            {
                try { child.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (child.HasExited) { }
                catch (Exception ex) when (ex is AggregateException or Win32Exception or NotSupportedException)
                {
                    throw new InvalidDataException($"Could not stop the entire {stage} process tree.", ex);
                }
                if (!child.WaitForExit(5000))
                    throw new InvalidDataException($"The {stage} did not stop within five seconds.");
            }
            stop.ThrowIfCancellationRequested();
            throw new InvalidDataException($"The {stage} exceeded {seconds} seconds or 4 MiB of output.");
        }

        // Compiler diagnostics can contain entire lines of the module.
        if (child.ExitCode != 0)
        {
            if (!compiling) throw new InvalidDataException($"The {stage} failed (exit {child.ExitCode}).");
            throw new InvalidDataException($"The {stage} failed (exit {child.ExitCode}). Check the emitted source and local toolchain.");
        }
        if (compiling) return "";
        var bytes = stdout.Result.Span;
        if (bytes.ContainsAnyInRange((byte)128, byte.MaxValue))
            throw new InvalidDataException($"The {stage} wrote non-ASCII output.");
        return Encoding.ASCII.GetString(bytes);
    }

    private static async Task SendInput(Stream stream, string? input)
    {
        using (stream)
            if (input is not null) await stream.WriteAsync(Encoding.ASCII.GetBytes(input));
    }

    private static async Task<ReadOnlyMemory<byte>> ReadOutput(Stream stream, CancellationTokenSource deadline)
    {
        byte[] buffer = new byte[8192];
        int length = 0;
        while (true)
        {
            int count = await stream.ReadAsync(buffer.AsMemory(length));
            if (count == 0) return buffer.AsMemory(0, length);
            length += count;
            if (length > OutputLimit)
            {
                deadline.Cancel();
                return default;
            }
            if (length == buffer.Length) Array.Resize(ref buffer, Math.Min(OutputLimit + 1, length * 2));
        }
    }
}

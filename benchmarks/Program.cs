// SPDX-License-Identifier: MPL-2.0

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Interlace.Modules;

const int BatchSize = 10_000;
const int WarmupBatches = 2;
const int Samples = 9;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string path = Path.Combine(AppContext.BaseDirectory, "threshold.interlace");
string source = File.ReadAllText(path, new UTF8Encoding(false, true));
byte[] packed = Pack(source);
var module = Read(packed);
if (module.Name != "Threshold" || module.Version != 1 || module.Source != source || module.Functions.Count != 3)
    throw new InvalidDataException("The threshold module did not round-trip.");

Language[] targets = [Language.CSharp, Language.Cpp, Language.Rust];
foreach (var target in targets)
{
    string output = SourceEmitter.Emit(module, target);
    foreach (var function in module.Functions)
    {
        var implementation = function.Implementations.SingleOrDefault(i => i.Language == target);
        if (implementation is null) continue;
        if (!output.Contains(function.Name + "(", StringComparison.Ordinal) ||
            !output.Contains(implementation.Body, StringComparison.Ordinal))
            throw new InvalidDataException($"Missing {target} implementation for {function.Name}.");
    }
}

Console.WriteLine($"SDK {AppContext.GetData("Interlace.SdkVersion")} ({AppContext.GetData("Interlace.Configuration")})");
Console.WriteLine($"{RuntimeInformation.FrameworkDescription} on {RuntimeInformation.OSDescription} " +
    $"({RuntimeInformation.OSArchitecture}, {RuntimeInformation.ProcessArchitecture} process)");
Console.WriteLine($"Threshold v1, {Encoding.UTF8.GetByteCount(source)} source bytes, {packed.Length} packed bytes");
Console.WriteLine($"Module SHA-256 {module.Sha256}");
Console.WriteLine($"{WarmupBatches} warm-up batches, {Samples} measured batches, {BatchSize} operations per batch");
Console.WriteLine();
Console.WriteLine("| Operation | Median ops/s | Min ops/s | Max ops/s | Median B/op |");
Console.WriteLine("| --- | ---: | ---: | ---: | ---: |");
Measure("Pack", () => Pack(source));
Measure("Read", () => Read(packed));
foreach (var target in targets)
    Measure($"Emit {target}", () => SourceEmitter.Emit(module, target));

static byte[] Pack(string source)
{
    using var stream = new MemoryStream();
    Module.Create("Threshold", 1, source).Write(stream);
    return stream.ToArray();
}

static Module Read(byte[] packed)
{
    using var stream = new MemoryStream(packed, writable: false);
    return Module.Read(stream);
}

static void Measure(string label, Func<object> operation)
{
    var rates = new double[Samples];
    var allocations = new double[Samples];
    for (int batch = -WarmupBatches; batch < Samples; batch++)
    {
        object? result = null;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < BatchSize; i++)
            result = operation();
        TimeSpan elapsed = Stopwatch.GetElapsedTime(start);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(result);

        if (batch < 0) continue;
        rates[batch] = BatchSize / elapsed.TotalSeconds;
        allocations[batch] = (double)bytes / BatchSize;
    }

    Array.Sort(rates);
    Array.Sort(allocations);
    Console.WriteLine($"| {label} | {rates[Samples / 2]:F0} | {rates[0]:F0} | {rates[^1]:F0} | {allocations[Samples / 2]:F1} |");
}

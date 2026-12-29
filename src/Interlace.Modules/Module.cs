// SPDX-License-Identifier: MPL-2.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Interlace.Modules;

public sealed partial class Module
{
    public const int MaximumBytes = 12 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly ModuleJson Format = new(new JsonSerializerOptions
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 2
    });

    private sealed record Envelope(string Name, int Version, string Source, string Sha256);

    [JsonSerializable(typeof(Envelope))]
    private partial class ModuleJson : JsonSerializerContext;

    public string Name { get; }
    public int Version { get; }
    [JsonIgnore] public string Source { get; }
    public string Sha256 { get; }
    [JsonIgnore] public IReadOnlyList<Function> Functions { get; }

    private Module(Envelope data)
    {
        if (JsonSerializer.SerializeToUtf8Bytes(data, Format.Envelope).Length > MaximumBytes)
            throw new InvalidDataException("The encoded module exceeds 12 MiB.");
        Name = data.Name;
        Version = data.Version;
        Source = data.Source;
        Sha256 = data.Sha256;
        Functions = Declarations.Parse(data.Source);
    }

    public static Module Create(string name, int version, string source) => new(Describe(name, version, source));

    private static Envelope Describe(string name, int version, string source)
    {
        if (!Declarations.IsName(name)) throw new InvalidDataException("Invalid module name.");
        if (version <= 0) throw new InvalidDataException("The version must be a positive integer.");
        if (string.IsNullOrWhiteSpace(source) || source.Contains('\0'))
            throw new InvalidDataException("Provide nonempty source without null characters.");
        try
        {
            if (Utf8.GetByteCount(source) > MaximumBytes) throw new InvalidDataException("Source exceeds 12 MiB.");
            // Keep original body line endings. Only the two separators are fixed.
            var header = FormattableString.Invariant($"{name}\n{version}\n");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(Utf8.GetBytes(header));
            hash.AppendData(Utf8.GetBytes(source));
            return new Envelope(name, version, source, Convert.ToHexString(hash.GetHashAndReset()));
        }
        catch (EncoderFallbackException) { throw new InvalidDataException("Source must be valid Unicode."); }
    }

    public static Module Read(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var buffer = new MemoryStream();
        Span<byte> chunk = stackalloc byte[8192];
        int count;
        while ((count = input.Read(chunk)) != 0)
        {
            if (buffer.Length + count > MaximumBytes) throw new InvalidDataException("Module exceeds 12 MiB.");
            buffer.Write(chunk[..count]);
        }
        Envelope data;
        try
        {
            var bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
            data = JsonSerializer.Deserialize(bytes, Format.Envelope)
                ?? throw new InvalidDataException("Missing module.");
        }
        catch (JsonException) { throw new InvalidDataException("Invalid module JSON. Check the four required fields."); }
        var expected = Describe(data.Name, data.Version, data.Source);
        if (!string.Equals(data.Sha256, expected.Sha256, StringComparison.Ordinal))
            throw new InvalidDataException("Module checksum mismatch.");
        return new Module(expected);
    }

    public void Write(Stream output)
    {
        ArgumentNullException.ThrowIfNull(output);
        JsonSerializer.Serialize(output, new Envelope(Name, Version, Source, Sha256), Format.Envelope);
    }

    public void CheckUpdate(Module next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (Name != next.Name || Version >= next.Version)
            throw new InvalidDataException("Choose a newer version of the same module.");
        var candidates = next.Functions.ToDictionary(f => f.Name, StringComparer.Ordinal);
        foreach (var current in Functions)
        {
            if (!candidates.TryGetValue(current.Name, out var replacement) ||
                current.Result != replacement.Result || !current.Parameters.SequenceEqual(replacement.Parameters))
                throw new InvalidDataException("The update removes or changes an existing signature.");
            if (current.Implementations.Any(i => !replacement.Implementations.Any(r => r.Language == i.Language)))
                throw new InvalidDataException("The update removes an existing language target.");
            if (current.Tolerance is double limit &&
                (replacement.Tolerance is not double tolerance || tolerance > limit))
                throw new InvalidDataException("The update weakens an existing agreement.");
        }
    }
}

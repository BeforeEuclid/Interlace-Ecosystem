// SPDX-License-Identifier: MPL-2.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Interlace.Modules;
using Interlace.UI;

namespace Interlace.Cli;

internal sealed record DesignOptions(string? Layout, bool Trusted)
{
    internal static DesignOptions? Parse(string[] flags) => flags switch
    {
        [] => new(null, false),
        ["--trust-code"] => new(null, true),
        ["--layout", var file] when IsPath(file) => new(file, false),
        ["--layout", var file, "--trust-code"] when IsPath(file) => new(file, true),
        ["--trust-code", "--layout", var file] when IsPath(file) => new(file, true),
        _ => null
    };

    private static bool IsPath(string value) => value.Length > 0 && !value.StartsWith("--", StringComparison.Ordinal);
}

internal sealed record DesignPage(WorkbenchDescription Catalog, JsonElement Layout, bool Trusted);
internal sealed record LayoutUpdate(WorkbenchDescription Schema, string Revision);

[JsonSerializable(typeof(DesignPage))]
[JsonSerializable(typeof(LayoutUpdate))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class DesignJson : JsonSerializerContext;

internal sealed class Designer
{
    private readonly Module module;
    private readonly WorkbenchDescription catalog;
    private readonly bool trusted;
    private JsonElement layout;
    internal string? Revision { get; private set; }

    internal Designer(Module module, JsonElement document, bool trusted)
    {
        this.module = module;
        this.trusted = trusted;
        catalog = WorkbenchDescription.Create(module, null);
        layout = document.ValueKind == JsonValueKind.Undefined ? DefaultLayout(catalog) : document;
    }

    internal byte[] Render()
    {
        string json = JsonSerializer.Serialize(new DesignPage(catalog, layout, trusted), DesignJson.Default.DesignPage);
        return LocalPage.Render("Designer", "__INTERLACE_DESIGN__", json);
    }

    internal LayoutUpdate Apply(byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        var schema = WorkbenchDescription.Create(module, stream, out var next);
        // Keep a delayed preview from executing with the controls of a newer layout.
        string revision = Convert.ToHexString(SHA256.HashData(data));
        layout = next;
        Revision = revision;
        return new LayoutUpdate(schema, revision);
    }

    private static JsonElement DefaultLayout(WorkbenchDescription catalog)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("title", catalog.Name);
            writer.WriteStartArray("forms");
            foreach (var form in catalog.Functions)
            {
                writer.WriteStartObject();
                writer.WriteString("function", form.Name);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        stream.Position = 0;
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }
}

internal static class LocalPage
{
    internal static byte[] Render(string name, string marker, string json)
    {
        using var source = typeof(LocalPage).Assembly.GetManifestResourceStream($"Interlace.{name}.html")
            ?? throw new InvalidDataException("The page template is missing.");
        using var reader = new StreamReader(source);
        string page = reader.ReadToEnd();
        if (!page.Contains(marker, StringComparison.Ordinal))
            throw new InvalidDataException("The page template is incomplete.");
        return Encoding.UTF8.GetBytes(page.Replace(marker, json, StringComparison.Ordinal));
    }
}

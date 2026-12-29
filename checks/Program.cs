// SPDX-License-Identifier: MPL-2.0

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Interlace.Modules;

const string EchoBody = "    value // caf\u00e9\r\n";
const string Echo = "fn echo(value: text) -> text in rust\r\n" + EchoBody + "end\r\n";
const string Digest = "5A73CBB61395E7F577655A56A03855B707F02F3E34E27EDEF986BB6B8F108DF7";
const string CsBody = "    bool accepted = flagged;\n    return accepted;\n";
const string CppBody = "    const bool ready = flagged;\n    return ready;\n";
const string RustBody = "    let verdict = flagged;\n    verdict\n";
const string Allowed = "agree allowed(flagged: flag) -> flag\ncsharp\n" + CsBody +
    "cpp\n" + CppBody + "rust\n" + RustBody + "end\n";
const string Combined = Echo + Allowed;
const int MaxBytes = 12 * 1024 * 1024;
int passed = 0, failed = 0;

var wire = $$"""{"Name":"labels","Version":17,"Source":"{{JsonEncodedText.Encode(Echo)}}","Sha256":"{{Digest}}"}""";
Check("known UTF-8 digest", () => Make(Echo).Sha256 == Digest);
Check("independent envelope", () => Read(wire) is { Name: "labels", Version: 17, Source: Echo, Sha256: Digest });
Check("metadata omits native code", () =>
{
    using var metadata = JsonDocument.Parse(JsonSerializer.Serialize(Make(Combined)));
    return metadata.RootElement.EnumerateObject().Select(field => field.Name)
        .Order().SequenceEqual(["Name", "Sha256", "Version"]);
});
Check("implementation logs omit source", () =>
{
    var implementation = Make(Allowed).Functions.Single().Implementations.First();
    return implementation.ToString() == "CSharp" &&
        !JsonSerializer.Serialize(implementation).Contains("accepted");
});
Check("write and reopen", () =>
{
    var original = Make(Combined);
    using var stream = new MemoryStream();
    original.Write(stream);
    stream.Position = 0;
    var copy = Module.Read(stream);
    return stream.CanRead && copy.Source == Combined && copy.Sha256 == original.Sha256 &&
        copy.Functions is [
            { Name: "echo", Parameters: [{ Name: "value", Type: ValueKind.Text }], Result: ValueKind.Text,
              Tolerance: null, Implementations: [{ Language: Language.Rust, Body: EchoBody }] },
            { Name: "allowed", Result: ValueKind.Flag, Tolerance: 0, Implementations: [
                { Language: Language.CSharp, Body: CsBody },
                { Language: Language.Cpp, Body: CppBody },
                { Language: Language.Rust, Body: RustBody }] }];
});

Reject("changed name", () => Read(wire.Replace("labels", "books")));
Reject("changed version", () => Read(wire.Replace(":17,", ":18,")));
Reject("changed source", () => Read(wire.Replace("echo", "repeat")));
Reject("lowercase digest", () => Read(wire.Replace(Digest, Digest.ToLowerInvariant())));
Reject("missing digest", () => Read(wire[..wire.LastIndexOf(',')] + "}"));
Reject("extra field", () => Read(wire.Insert(1, "\"Extra\":0,")));
Reject("duplicate field", () => Read(wire.Insert(1, "\"Name\":\"labels\",")));
Reject("escaped duplicate field", () => Read(wire.Insert(1, "\"N\\u0061me\":\"labels\",")));
Reject("null source", () => Read(wire.Replace($"\"{JsonEncodedText.Encode(Echo)}\"", "null")));
Reject("quoted version", () => Read(wire.Replace(":17,", ":\"17\",")));
Reject("overflowing version", () => Read(wire.Replace(":17,", ":2147483648,")));
Reject("truncated envelope", () => Read(wire[..^1]));
Reject("two envelopes", () => Read(wire + wire));
Reject("invalid UTF-8", () =>
{
    // A decoder that repairs damaged bytes would accept this digest.
    var repaired = Make(Echo.Replace("caf", "ca\ufffd"));
    var bytes = Encoding.UTF8.GetBytes(wire.Replace(Digest, repaired.Sha256));
    bytes[wire.IndexOf("caf", StringComparison.Ordinal) + 2] = 0xff;
    using var stream = new MemoryStream(bytes);
    Module.Read(stream);
});
Check("maximum envelope", () => Read(wire.PadRight(MaxBytes)).Sha256 == Digest);
Reject("oversized envelope", () => Read(wire.PadRight(MaxBytes + 1)));
Reject("oversized source", () => Make(Echo.PadRight(MaxBytes + 1)));

var longest = new string('a', 48);
Check("maximum identifier", () => Make(Echo.Replace("echo", longest), name: longest).Functions[0].Name == longest);
Reject("long module name", () => Make(Echo, name: longest + "x"));
Reject("path in name", () => Make(Echo, name: "../labels"));
Reject("zero version", () => Make(Echo, 0));
Reject("negative version", () => Make(Echo, -1));
Reject("long function name", () => Make(Echo.Replace("echo", longest + "x")));
Reject("non-ASCII name", () => Make(Echo.Replace("echo", "\u00e9cho")));
Reject("digit first", () => Make(Echo.Replace("echo", "1echo")));
Reject("reserved name", () => Make(Echo.Replace("echo", "and")));
Check("32 parameters", () => Make(Parameters(32)).Functions[0].Parameters.Count == 32);
Reject("33 parameters", () => Make(Parameters(33)));
Check("1024 functions", () => Make(Functions(1024)).Functions.Count == 1024);
Reject("1025 functions", () => Make(Functions(1025)));
Reject("empty source", () => Make(""));
Reject("embedded null", () => Make(Echo.Replace("caf", "caf\0")));
Reject("unpaired surrogate", () => Make(Echo.Replace("caf", "caf\ud800")));
Reject("duplicate declaration", () => Make(Echo + Echo));
Reject("duplicate parameter", () => Make(Echo.Replace("value: text", "value: text, value: flag")));
Reject("unknown type", () => Make(Echo.Replace("text", "string")));
Reject("unknown language", () => Make(Echo.Replace("rust", "other")));
Reject("empty body", () => Make(Echo.Replace(EchoBody, "  \r\n")));
Reject("missing end", () => Make(Echo.Replace("end", "")));
Reject("single agreement body", () => Make(Allowed.Replace("cpp\n" + CppBody + "rust\n" + RustBody, "")));
Reject("duplicate language", () => Make(Allowed.Replace("cpp\n", "c#\n")));
Reject("flag tolerance", () => Make(Allowed.Replace("-> flag", "-> flag within 0.1")));
foreach (string bound in new[] { "-1", "NaN", "Infinity", "1e999", "1e-999", "0,1" })
    Reject($"invalid tolerance {bound}", () => Make(Passthrough(bound)));

Update("add declaration", Echo, Combined, true);
Update("remove declaration", Combined, Echo, false);
Update("change result", Echo, Echo.Replace("-> text", "-> flag"), false);
Update("change parameter", Echo, Echo.Replace(": text", ": flag"), false);
Update("rename parameter", Echo, Echo.Replace("value", "item"), false);
Update("remove only target", Echo, "fn echo(value: text) -> text in csharp\n    return value;\nend", false);
Update("add another target", Echo, "agree echo(value: text) -> text\nrust\n    value\ncsharp\n    return value;\nend", true);
Update("drop language", Allowed, Allowed.Replace("cpp\n" + CppBody, ""), false);
Update("drop agreement", Allowed, "fn allowed(flagged: flag) -> flag in rust\n    flagged\nend", false);
Update("tighten tolerance", Passthrough("0.1"), Passthrough("0.01"), true);
Update("loosen tolerance", Passthrough("0.1"), Passthrough("0.2"), false);
Update("same version", Echo, Echo, false, version: 17);
Update("older version", Echo, Echo, false, version: 16);
Update("changed module name", Echo, Echo, false, name: "Labels");

Emit(Language.CSharp, "public static bool allowed(bool flagged)", "accepted", "ready", "verdict");
Emit(Language.Cpp, "inline bool allowed(bool flagged)", "ready", "accepted", "verdict");
Emit(Language.Rust, "pub fn allowed(flagged: bool) -> bool", "verdict", "accepted", "ready");
Reject("no matching implementation", () => SourceEmitter.Emit(Make(Echo), Language.Cpp));
Reject("unknown target", () => SourceEmitter.Emit(Make(Echo), (Language)99));
Reject("reserved target name", () => SourceEmitter.Emit(Make(Echo.Replace("echo", "self")), Language.Rust));

UiChecks.Run(Check);
Console.WriteLine($"{passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

static Module Make(string source, int version = 17, string name = "labels") => Module.Create(name, version, source);

static Module Read(string json)
{
    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
    return Module.Read(stream);
}

static string Parameters(int count) => Echo.Replace("value: text",
    string.Join(", ", Enumerable.Range(0, count).Select(i => $"p{i}: text"))).Replace(EchoBody, "    p0\r\n");

static string Functions(int count) => string.Concat(Enumerable.Range(0, count).Select(i => Echo.Replace("echo", $"echo{i}")));

static string Passthrough(string bound) =>
    $"agree keep(value: number) -> number within {bound}\ncsharp\n    return value;\nrust\n    value\nend\n";

void Update(string title, string before, string after, bool allowed, int version = 18, string name = "labels")
{
    Check(title, () =>
    {
        var previous = Make(before);
        var next = Make(after, version, name);
        return Refused(() => previous.CheckUpdate(next)) == !allowed;
    });
}

void Emit(Language language, string signature, string expected, string other, string third)
{
    Check($"only {language} implementations", () =>
    {
        string output = SourceEmitter.Emit(Make(Combined), language);
        return output.Contains(signature) && output.Contains(expected) &&
            !output.Contains(other) && !output.Contains(third) &&
            (language == Language.Rust
                ? output.Contains("pub fn echo(value: String) -> String") && output.Contains("caf\u00e9")
                : !output.Contains("echo") && !output.Contains("caf\u00e9"));
    });
}

static bool Refused(Action action)
{
    try { action(); }
    catch (InvalidDataException) { return true; }
    return false;
}

void Reject(string title, Action action) => Check(title, () => Refused(action));

void Check(string title, Func<bool> test)
{
    try
    {
        if (test())
        {
            passed++;
            return;
        }
    }
    catch (Exception error)
    {
        title += $" ({error.GetType().Name})";
    }
    Console.Error.WriteLine($"Failed {title}");
    failed++;
}

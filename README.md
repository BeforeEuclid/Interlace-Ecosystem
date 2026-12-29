# The Interlace Ecosystem

**Interlace Modules** lets you keep C#, C++ and Rust implementations of a function under one declaration. Pack them together, check an update for breaking changes, then export the source each project needs.

We’re adding support for more programming languages and building compatibility layers so you can bring existing code into Interlace.

[Join the GenesisY Discord](https://discord.gg/YnmGYpyz5D) · **GenesisY - Extreme Solids**, formerly Create Station

## Try it

Use the .NET 10 SDK from the repository root. The library and command-line tool have no external package dependencies. Run the checks with `dotnet run --project checks`.

Save this as `labels.interlace` in UTF-8. The function keeps a label when it is enabled and clears it otherwise.

```interlace
agree choose(label: text, enabled: flag) -> text
csharp
    return enabled ? label : "";
cpp
    return enabled ? label : std::string{};
rust
    if enabled { label } else { String::new() }
end
```

```sh
dotnet run --project src/Interlace.Cli -- pack Labels 1 labels.interlace labels.imodule
dotnet run --project src/Interlace.Cli -- inspect labels.imodule
dotnet run --project src/Interlace.Cli -- emit labels.imodule csharp Labels.cs
dotnet run --project src/Interlace.Cli -- emit labels.imodule cpp labels.hpp
dotnet run --project src/Interlace.Cli -- emit labels.imodule rust labels.rs
```

Each output needs a new filename. Review the files, then compile them in your own projects. Call `InterlaceExports.choose` in C#, `interlace_exports::choose` in C++ or `choose` in Rust. Each C# file defines the same class, so give it a separate namespace or project when combining modules.

To check a revision, edit the source and pack it with a higher version.

```sh
dotnet run --project src/Interlace.Cli -- pack Labels 2 labels.interlace labels-v2.imodule
dotnet run --project src/Interlace.Cli -- check labels.imodule labels-v2.imodule
```

`check` requires the same module name and preserves existing function names, ordered parameter names and types, results and language targets. An update can add functions and tighten an agreement. The tool checks declarations only. Your compiler and tests must verify the code and compare the results.

## Write a module

- For one implementation, start with a line like `fn echo(value: text) -> text in rust`, put the body on the following lines and finish with `end`.
- For `agree`, supply two or three distinct languages. Put each language marker on its own line. A numeric result can specify a finite nonnegative tolerance with `within`. The default is zero.
- Standalone `end` and agreement language markers are delimiters, even inside multiline native code. Each body needs nonblank text. The reader treats native code as text.
- Use ASCII letters, digits and underscores in names. Start with a letter or underscore and keep names within 48 characters. Choose names legal in every target language.
- This format accepts up to 1,024 functions per module and 32 parameters per function. Source and encoded modules must each fit in 12 MiB. JSON escaping can increase the size.

| Interlace | C# | C++ | Rust |
| --- | --- | --- | --- |
| `text` | `string` | `std::string` | `String` |
| `flag` | `bool` | `bool` | `bool` |
| `number` | `double` | `double` | `f64` |

## Use the library

Reference [Interlace.Modules](src/Interlace.Modules/Interlace.Modules.csproj) from a .NET 10 project. The emitter includes only functions with a body in the requested language.

```csharp
using System.IO;
using Interlace.Modules;

using var input = File.OpenRead("labels.imodule");
var module = Module.Read(input);
var rust = SourceEmitter.Emit(module, Language.Rust);
```

`Module.Create`, `Write` and `CheckUpdate` provide the same operations as the CLI. An `.imodule` is a UTF-8 JSON object with exactly four fields, `Name`, `Version`, `Source` and `Sha256`. The checksum is uppercase hexadecimal SHA-256 over the UTF-8 bytes of the name, a line feed, the positive decimal version, a line feed and the source with its original line endings.

## Before sharing

**An .imodule contains every implementation in plain text.** Keep private modules and exports outside public repositories. The checksum detects accidental changes. Anyone can recompute it. Review unfamiliar source before building it. The CLI reads and writes files locally and never runs the bodies. Use `inspect` to see declarations without printing the bodies. Review names before posting them in Discord.

## License

The files in this toolkit use the [Mozilla Public License 2.0](LICENSE). The Interlace editor, runtime and private applications are separate and are not included. See [Mozilla’s licensing FAQ](https://www.mozilla.org/en-US/MPL/2.0/FAQ/) for guidance on distributing changes and using these files in a larger project.

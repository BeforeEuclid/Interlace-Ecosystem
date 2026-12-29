![Interlace Modules for C#, C++ and Rust](docs/brand/interlace.svg)

# Three languages. One declaration. One source of truth.

A player needs ten mushrooms. C# and C++ unlock the reward at ten. Rust waits for eleven. All three functions have the same signature.

**Interlace Modules** runs the same cases through each implementation and shows exactly where they disagree. Write the declaration once, keep the native bodies together and export each one as source.

[Download v0.2.0 for Windows x64](https://github.com/BeforeEuclid/Interlace-Ecosystem/raw/refs/heads/downloads/Interlace-0.2.0-win-x64.zip) · [Benchmarks](benchmarks/README.md) · [Roadmap](ROADMAP.md) · [Contribute](CONTRIBUTING.md)

![Changing just the Rust comparison from greater than or equal to greater than breaks case 2. Restoring it gives 7 of 7 passing cases.](docs/demo.svg)

## One-minute start

The Windows ZIP is unsigned. Compare `Get-FileHash .\Interlace-0.2.0-win-x64.zip` with the [published SHA-256](https://github.com/BeforeEuclid/Interlace-Ecosystem/blob/downloads/SHA256SUMS). Then extract the ZIP and open PowerShell in the extracted folder.

```powershell
.\interlace.exe --version
.\interlace.exe pack Threshold 1 examples\threshold.interlace threshold.imodule
.\interlace.exe inspect threshold.imodule
```

This lists the three functions, their argument types and language targets. Packaging and inspecting work without a compiler. Use a fresh output name each time.

## Catch the off-by-one

Read [the implementations](examples/threshold.interlace) and [the seven test cases](examples/cases.json) first. **Only verify code you trust.** The `--trust-code` flag allows compilation and execution with your account’s permissions. There is no sandbox.

For this example, put the .NET 10 SDK, a C++17 compiler and `rustc` with Rust 2021 support on your path. On Windows, use x64 Developer PowerShell for Visual Studio with the C++ tools installed.

```powershell
.\interlace.exe verify examples\threshold.interlace examples\cases.json --trust-code --show-values
```

Or run from the repository root with the same tools installed.

```sh
dotnet run --project src/Interlace.Cli -- verify examples/threshold.interlace examples/cases.json --trust-code --show-values
```

You should see `7/7 cases passed. 21 implementation calls.` In the Rust body of `ready`, change `count >= minimum` to `count > minimum` and rerun the command. The declaration stays compatible. The result changes at ten.

```text
FAIL case 2  ready(10, 10)  C#=true  C++=true  Rust=false  expected=true
6/7 cases passed. 21 implementation calls.
```

Restore `>=` and run again. The test passes. [See how to write your own cases](docs/verification.md).

## How it works

![Pack source into a versioned module, inspect declarations, check updates, export native bodies and verify trusted implementations](docs/architecture.svg)

| Command | What it tells you |
| --- | --- |
| `pack` | Can Interlace read the declarations and package the source? |
| `inspect` | Which functions and languages does a module declare? |
| `check` | Would an update break an existing declaration? |
| `verify` | Do the implementations agree on the inputs you supplied? |
| `emit` | What source can you take into your own build? |

We’re working on additional programming languages and compatibility layers. [Explore the roadmap](ROADMAP.md) or [try two examples inspired by GenesisY and Mush-Isle](docs/showcase.md).

[Join the GenesisY Discord](https://discord.gg/YnmGYpyz5D) · **GenesisY – Extreme Solids**, formerly Create Station

## Pack and export your own function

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

`check` requires the same module name and preserves existing function names, ordered parameter names and types, results and language targets. An update can add functions and tighten an agreement. Run `verify` on the new module with your original cases to check behavior too.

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

**An .imodule contains every implementation in plain text.** Keep private modules and exports outside public repositories. The checksum detects accidental changes. Anyone can recompute it. Review unfamiliar source before building it. Only `verify` runs the bodies. Omit `--show-values` to keep inputs and results out of the CLI report. Use `inspect` to see declarations without printing the bodies. Review names before posting them in Discord.

## License

The files in this toolkit use the [Mozilla Public License 2.0](LICENSE). The Interlace editor, runtime and private applications are separate and are not included. See [Mozilla’s licensing FAQ](https://www.mozilla.org/en-US/MPL/2.0/FAQ/) for guidance on distributing changes and using these files in a larger project.

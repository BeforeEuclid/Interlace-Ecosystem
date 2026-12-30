![Interlace Modules for C#, C++ and Rust](docs/brand/interlace.svg)

# Test the same function in three languages

With **Interlace Modules**, you write a function’s declaration once and keep the C#, C++ and Rust implementations together. Run the same tests against all three, then export the source your project needs.

A quest asks for ten mushrooms. Why does the player have to pick eleven?

![At ten mushrooms, C# and C++ return true. Removing the equals sign in Rust makes it return false. Adding it back gives seven passing cases.](docs/demo.svg)

Here we took the `=` out of `>=` in Rust. At nine and eleven mushrooms, all three versions still agree. Try ten and you catch the bug.

[Download v0.4.0 for Windows x64](https://github.com/BeforeEuclid/Interlace-Ecosystem/raw/refs/heads/downloads/Interlace-0.4.0-win-x64.zip) · [Benchmarks](benchmarks/README.md) · [Roadmap](ROADMAP.md) · [Contribute](CONTRIBUTING.md)

## Design a form without running the code

On Windows x64, [check the ZIP and extract it](#one-minute-start). Open PowerShell in the extracted folder and start the [visual designer](docs/designer.md). You can edit forms without installing an SDK or compilers.

```powershell
.\interlace.exe design examples\threshold.interlace --layout examples\inventory.json
```

To run from source instead, use the .NET 10 SDK in the repository root.

```sh
dotnet run --project src/Interlace.Cli -- design examples/threshold.interlace --layout examples/inventory.json
```

Open the local address in the terminal. Try dragging **Order size** above **In stock**. Switch between **Desktop** and **Phone** to see how the fields fit. Choose **Download JSON** to keep the layout. The function still receives `count` first.

The designer uses [Interlace.UI](docs/designer.md#use-the-binding-in-your-app). You can use the same .NET library in your own interface to validate inputs and keep a delayed result from replacing a newer one.

## Try your function in a form

Give Interlace Workbench an `agree` declaration and it builds a form with a field for each argument. Change an input, run the implementations and compare their answers side by side.

Review [the example](examples/threshold.interlace) first. **Run only code you trust.** It runs on your computer with your permissions. Set up the [local compilers](docs/verification.md#tools-and-results) and run this from the repository root.

```sh
dotnet run --project src/Interlace.Cli -- ui examples/threshold.interlace --trust-code
```

Open the address in the terminal on the same computer. Select `ready`, enter `10` for both inputs and press **Run**. When the answers agree, Workbench keeps the result and the inputs that produced it. If a later run fails, **Use these inputs** restores the last accepted inputs.

The first run builds the local runners. Later runs reuse them until you stop the session. Keep the address private. Press **Ctrl+C** in the terminal to finish. [Use your own module](docs/verification.md#workbench).

You can also [design the form](docs/verification.md#design-a-form) in a separate JSON file. This version uses the same functions to check an order and preview its packing label.

```sh
dotnet run --project src/Interlace.Cli -- ui examples/threshold.interlace --trust-code --layout examples/inventory.json
```

## One-minute start

The Windows x64 ZIP contains an unsigned, self-contained executable. In PowerShell, compare `Get-FileHash .\Interlace-0.4.0-win-x64.zip` with the [published SHA-256](https://github.com/BeforeEuclid/Interlace-Ecosystem/blob/downloads/SHA256SUMS). Then extract the ZIP and open PowerShell in the extracted folder.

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

The example passes all seven cases. To reproduce the bug, open `examples/threshold.interlace`. In the Rust body of `ready`, change `count >= minimum` to `count > minimum` and run the same command again.

```text
FAIL case 2  ready(10, 10)  C#=true  C++=true  Rust=false  expected=true
6/7 cases passed. 21 implementation calls.
```

Put the `=` back and run it again. You should see `7/7 cases passed. 21 implementation calls.` [Write your own cases](docs/verification.md).

## What if you forgot to test ten?

Interlace can try nearby inputs to find a case that makes the implementations disagree. The Windows ZIP includes this feature.

For a quick experiment, save a copy of `examples/cases.json` as `six.json` in the repository root and remove the line with `[10, 10]`. Repeat the Rust edit above. From the repository root, run these commands on the reviewed example.

```sh
dotnet run --project src/Interlace.Cli -- verify examples/threshold.interlace six.json --trust-code
dotnet run --project src/Interlace.Cli -- verify examples/threshold.interlace six.json --trust-code --explore 1 --save-cases seven.json --report results.html --show-values
```

The first run passes. The second tries setting `count` equal to `minimum`. Open `results.html` in a browser to see the original input beside the one that failed. Restore the Rust `=`, then replay the saved cases.

```sh
dotnet run --project src/Interlace.Cli -- verify examples/threshold.interlace seven.json --trust-code
```

Only explore functions that can safely handle new inputs. Saved cases contain the actual values. Omit `--show-values` to keep those values out of the console and HTML.

If all three languages picked up the same mistake, [compare against an earlier version](docs/verification.md#compare-two-versions) to find where the answers changed.

## How it works

![Pack a source file into a versioned module. Verify either file. Inspect a module, compare versions with check, or emit source for one language.](docs/architecture.svg)

Use `check` when you want to know whether an update changes a declaration in a way that breaks callers. The missing `=` slips through because the function still takes two numbers and returns a flag. Use `verify` to catch that change in behavior.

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

**An .imodule contains every implementation in plain text.** Keep private modules and exports outside public repositories. The checksum detects accidental changes. Anyone can recompute it. Review unfamiliar source before building it. The `--trust-code` option enables execution in `verify`, `ui` and `design`. Workbench shows the inputs and results locally. Omit `--show-values` to keep them out of verification reports. Use `inspect` to see declarations without printing the bodies. Review names, labels and choices before sharing layouts.

## License

The files in this toolkit use the [Mozilla Public License 2.0](LICENSE). The Interlace editor, runtime and private applications are separate and are not included. See [Mozilla’s licensing FAQ](https://www.mozilla.org/en-US/MPL/2.0/FAQ/) for guidance on distributing changes and using these files in a larger project.

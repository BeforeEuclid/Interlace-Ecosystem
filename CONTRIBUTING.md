# Contributing to Interlace

A small example that reproduces a bug is a useful first contribution. You can also pick a [starter task](ROADMAP.md#first-contributions) or [open an issue](https://github.com/BeforeEuclid/Interlace-Ecosystem/issues/new/choose).

## Keep examples public

An `.imodule` includes every implementation in plain text. Write a small example from scratch. Leave out private code, project names, customer data, local paths, credentials and screenshots of private applications. Review logs before sharing them.

## Try a change

1. Fork the repository and make a branch for one change.
2. From the repository root, use the .NET 10 SDK to run the checks and see the CLI options.

   ```sh
   dotnet run --project checks
   dotnet run --project src/Interlace.Cli -- --help
   ```

3. Start with the [README](README.md). Look in [Interlace.Modules](src/Interlace.Modules) for parsing, update checks and source output, or [Interlace.Cli](src/Interlace.Cli) for commands.
4. For a bug fix, add a case that fails before the fix. Run the checks again after your change. For a guide, try each command with fresh output paths.

**Use `--trust-code` only after reviewing the implementations.** It allows `verify`, `ui` and `design` to compile and run code on your machine. Treat examples from issues and pull requests as untrusted.

For changes to verification or Workbench, review [the verification checks](checks/Verify.ps1), [the exploration checks](checks/Explore.ps1) and [the local Workbench checks](checks/Workbench.ps1). Run them in PowerShell 7.4 or later with all [three toolchains](docs/verification.md#tools-and-results) available.

```powershell
dotnet build src/Interlace.Cli -c Release
./checks/Verify.ps1 -Cli ./src/Interlace.Cli/bin/Release/net10.0/interlace.dll
./checks/Explore.ps1 -Cli ./src/Interlace.Cli/bin/Release/net10.0/interlace.dll
./checks/Workbench.ps1 -Cli ./src/Interlace.Cli/bin/Release/net10.0/interlace.dll
./checks/Designer.ps1 -Cli ./src/Interlace.Cli/bin/Release/net10.0/interlace.dll
```

For a native Windows x64 build, use the x64 developer shell and the .NET 10 Native AOT prerequisites. Supply a local feed containing the SDK's runtime and compiler packs. The repository disables external package feeds by default.

```powershell
dotnet publish src/Interlace.Cli -c Release -r win-x64 -p:PublishAot=true -p:StripSymbols=true --source "$env:LOCAL_DOTNET_FEED" -o ./publish
./checks/Verify.ps1 -Cli ./publish/interlace.exe
./checks/Explore.ps1 -Cli ./publish/interlace.exe
./checks/Workbench.ps1 -Cli ./publish/interlace.exe
./checks/Designer.ps1 -Cli ./publish/interlace.exe
```

## Check the interface

Run the same checks on each operating system you support. Record the OS, browser, compiler versions and any checks you skipped.

1. Follow the [Workbench guide](docs/verification.md#workbench) with the automatic form and the inventory layout. Try keyboard-only navigation, 200% zoom, a narrow window and high contrast.
2. Enter 9 and 10 for `remaining`. Check that the answer is 1. Type `1e-500` into the first input. Verify that the earlier answer stays tied to its original inputs and that you can restore them.
3. In a local copy of the example, remove the equals sign from the Rust comparison. Restart Workbench. Run `ready` at 11 and 10, then at 10 and 10. Look for the earlier accepted answer and all three current answers.
4. Follow the [exploration exercise](README.md#what-if-you-forgot-to-test-ten). In the report, pick the answer you independently expect. Download the regression file and run it against the broken and corrected copies. Only the corrected copy should pass.

5. In [Designer](docs/designer.md), change the field order using only the keyboard, switch preview widths, undo and redo. Download and reopen the layout. With execution disabled, check that no form runs. With the trusted example, enter 9 in stock and 10 for the order size. The shortfall should still be 1 after you reverse the fields.

## Send a pull request

Describe the problem, the change and the checks you ran. Mention any targets you could not test. Include just the relevant files and check the diff for private material. The repository ignores new paths by default. For a new file, add just its path to [the allowlist](.gitignore). Keep existing license notices intact. See the [MPL 2.0 license](LICENSE).

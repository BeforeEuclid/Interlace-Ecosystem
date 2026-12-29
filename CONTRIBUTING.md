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

**Use `--trust-code` with `verify` only after reviewing the implementations.** It compiles and runs code on your machine. Treat examples from issues and pull requests as untrusted.

For changes to verification, review [the test inputs](checks/Verify.ps1), then run the integration checks in PowerShell 7.4 or later with all [three toolchains](docs/verification.md#tools-and-results) available.

```powershell
dotnet build src/Interlace.Cli -c Release
./checks/Verify.ps1 -Cli ./src/Interlace.Cli/bin/Release/net10.0/interlace.dll
```

For a native Windows x64 build, use the x64 developer shell and the .NET 10 Native AOT prerequisites. Supply a local feed containing the SDK's runtime and compiler packs. The repository disables external package feeds by default.

```powershell
dotnet publish src/Interlace.Cli -c Release -r win-x64 -p:PublishAot=true -p:StripSymbols=true --source "$env:LOCAL_DOTNET_FEED" -o ./publish
./checks/Verify.ps1 -Cli ./publish/interlace.exe
```

## Send a pull request

Describe the problem, the change and the checks you ran. Mention any targets you could not test. Include just the relevant files and check the diff for private material. The repository ignores new paths by default. For a new file, add just its path to [the allowlist](.gitignore). Keep existing license notices intact. See the [MPL 2.0 license](LICENSE).

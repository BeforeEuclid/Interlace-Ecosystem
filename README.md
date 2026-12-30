# Interlace CLI for Windows x64

[Download Interlace 0.4.0](https://github.com/BeforeEuclid/Interlace-Ecosystem/raw/refs/heads/downloads/Interlace-0.4.0-win-x64.zip) · [Source](https://github.com/BeforeEuclid/Interlace-Ecosystem/tree/v0.4.0) · [SHA-256](SHA256SUMS)

The unsigned ZIP includes the native CLI, an inventory example, seven test cases, instructions and license notices. Check the ZIP in PowerShell before extracting it.

```powershell
Get-FileHash .\Interlace-0.4.0-win-x64.zip -Algorithm SHA256
```

Compare the result with [SHA256SUMS](SHA256SUMS). Extract the ZIP, open PowerShell in the extracted folder and run these commands.

```powershell
.\interlace.exe --version
.\interlace.exe design examples\threshold.interlace --layout examples\inventory.json
```

Open the local address printed in PowerShell. You can edit the form without any compilers. Type `stop` in PowerShell to end the session.

To compile and run implementations, see [the verification guide](https://github.com/BeforeEuclid/Interlace-Ecosystem/blob/v0.4.0/docs/verification.md). Review every implementation before using `--trust-code`. It runs code with your permissions.

## Earlier version

[Download Interlace 0.2.0](https://github.com/BeforeEuclid/Interlace-Ecosystem/raw/refs/heads/downloads/Interlace-0.2.0-win-x64.zip) · [Source](https://github.com/BeforeEuclid/Interlace-Ecosystem/tree/v0.2.0)

# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.4

param([Parameter(Mandatory)][string]$Cli)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$command = (Get-Item -LiteralPath $Cli).FullName
$prefix = @()
if ([IO.Path]::GetExtension($command) -eq '.dll') {
    $prefix = @($command)
    $command = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
}

function Assert-CliResult {
    param([string]$Name, [int]$Code, [string[]]$Arguments, [string[]]$Required, [string[]]$Forbidden)

    $output = (& $command @prefix @Arguments 2>&1) -join [Environment]::NewLine
    if ($LASTEXITCODE -ne $Code) {
        throw "$Name expected exit $Code, got $LASTEXITCODE. $output"
    }
    foreach ($part in $Required) {
        if (-not $output.Contains($part)) { throw "$Name missing '$part'. $output" }
    }
    foreach ($part in $Forbidden) {
        if ($output.Contains($part)) { throw "$Name reported a value that should be hidden." }
    }
    Write-Output "PASS $Name"
}

$folder = [IO.Directory]::CreateTempSubdirectory('interlace-checks-')
try {
    if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Expected a regular directory.' }
    $source = Join-Path $folder.FullName 'sample.interlace'
    $module = Join-Path $folder.FullName 'sample.imodule'
    $cases = Join-Path $folder.FullName 'cases.json'
    $verify = @('verify', $source, $cases, '--trust-code')

    [IO.File]::WriteAllText($source, @'
agree _label(value: text, visible: flag) -> text
csharp
    return visible ? value : "";
cpp
    return visible ? value : std::string{};
rust
    if visible { value } else { String::new() }
end
agree main(value: flag) -> flag
csharp
    return !value;
rust
    !value
end
agree mirror(x: number) -> number within 1
csharp
    return 0.0;
cpp
    return -x;
rust
    x
end
agree bound(x: number) -> number within 1
cpp
    return x;
rust
    1.0
end
agree echo(x: number) -> number
csharp
    return x;
cpp
    return x;
rust
    x
end
agree extremes(low: number, high: number) -> number within 1.7976931348623155e308
cpp
    return low;
rust
    high
end
'@)
    # The last case rounds up to the tolerance. Both endpoints are negative.
    [IO.File]::WriteAllText($cases, @'
[
  {"function":"_label","args":["雪\u0000🦀\r\n\"",true],"expected":"雪\u0000🦀\r\n\""},
  {"function":"main","args":[false],"expected":true},
  {"function":"mirror","args":[0.5]},
  {"function":"bound","args":[0]},
  {"function":"echo","args":[1.0000000000000002],"expected":1.0000000000000002},
  {"function":"main","args":[true]},
  {"function":"_label","args":["hidden",false],"expected":""},
  {"function":"echo","args":[5e-324],"expected":5e-324},
  {"function":"extremes","args":[-1.7976931348623157e308,-2.9937604643020797e292]}
]
'@)
    Assert-CliResult 'Explicit trust' 2 @('verify', $source, $cases) '--trust-code' 'cases passed'
    Assert-CliResult 'Mixed agreements' 0 ($verify + '--show-values') @(
        '9/9 cases passed. 23 implementation calls.', 'PASS case 1  _label', '\u0000',
        'C#=true  Rust=true  expected=true', 'C++=0  Rust=1', 'Rust=1.0000000000000002'
    )

    Assert-CliResult 'Pack' 0 @('pack', 'Sample', '1', $source, $module)
    Assert-CliResult 'Inspect' 0 @('inspect', $module) @(
        '"Name":"Sample"', '"Type":"Text"', '"Languages":["CSharp","Cpp","Rust"]'
    ) @('"Source"', '"Body"', 'return visible')
    # The extremes in case 3 disagree. The span in case 4 rounds down to the tolerance.
    [IO.File]::WriteAllText($cases, @'
[
  {"function":"_label","args":["test-input",true],"expected":"test-expected"},
  {"function":"main","args":[true],"expected":false},
  {"function":"mirror","args":[1]},
  {"function":"bound","args":[-5e-324]},
  {"function":"echo","args":[1.0000000000000002],"expected":1},
  {"function":"extremes","args":[-1.7976931348623157e308,1.7976931348623157e308]}
]
'@)
    Assert-CliResult 'Packed disagreements' 1 @('verify', $module, $cases, '--trust-code') @(
        'FAIL case 1  _label', 'FAIL case 3  mirror', 'FAIL case 4  bound', 'FAIL case 5  echo',
        'FAIL case 6  extremes', '1/6 cases passed. 15 implementation calls.'
    ) @('test-input', 'test-expected', 'C#=', 'C++=', 'Rust=', 'FAIL case 2')

    [IO.File]::WriteAllText($cases, '[{"function":"main","args":[true]}]')
    Assert-CliResult 'Missing coverage' 1 $verify 'Missing cases for'
    [IO.File]::WriteAllText($cases, '[{"function":"main","args":[true],"args":[false]}]')
    Assert-CliResult 'Duplicate fields' 1 $verify 'duplicate fields'
    [IO.File]::WriteAllText($cases, '[{')
    Assert-CliResult 'Malformed JSON' 1 $verify 'JSON structure'
    [IO.File]::WriteAllText($cases, '[{"function":"main","args":[1]}]')
    Assert-CliResult 'Argument type' 1 $verify 'Expected a valid Flag'
    [IO.File]::WriteAllText($cases, '[{"function":"echo","args":[1e-500]}]')
    Assert-CliResult 'Underflow' 1 $verify 'Number underflows'

    [IO.File]::WriteAllText($cases, '[{"function":"probe","args":[]}]')
    [IO.File]::WriteAllText($source, @'
agree probe() -> number
cpp
    return std::nan("");
rust
    0.0
end
'@)
    Assert-CliResult 'Non-finite result' 1 $verify 'C++ returned a non-finite number at case 1'
    [IO.File]::WriteAllText($source, @'
agree probe() -> flag
cpp
    std::puts("F1");
    return true;
rust
    true
end
'@)
    Assert-CliResult 'Extra stdout' 1 $verify 'C++ wrote extra output'
    [IO.File]::WriteAllText($source, @'
agree probe() -> flag
cpp
    #error C1234 confidential_marker
    return true;
rust
    true
end
'@)
    Assert-CliResult 'Compiler privacy' 1 $verify 'Cpp compiler failed' @('C1234', 'confidential_marker', $folder.FullName)
}
finally {
    $folder.Refresh()
    if ($folder.Exists -and -not ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        $folder.Delete($true)
    }
}

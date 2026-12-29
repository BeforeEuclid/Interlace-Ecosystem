# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.4

param([Parameter(Mandatory)][string]$Cli)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/LocalSession.ps1"
$start = New-LocalSessionStartInfo $Cli

$folder = [IO.Directory]::CreateTempSubdirectory('interlace-ui-')
$server = $client = $null
try {
    if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Expected a regular directory.' }
    $source = Join-Path $folder.FullName 'threshold.interlace'
    [IO.File]::WriteAllText($source, @'
agree ready(count: number, minimum: number) -> flag
csharp
    return count >= minimum;
cpp
    const bool internal_cpp_value = count >= minimum;
    return internal_cpp_value;
rust
    let internal_rust_value = count > minimum;
    internal_rust_value
end

agree caption(enabled: flag, label: text, suffix: text) -> text
csharp
    return enabled ? label + suffix : "";
cpp
    return enabled ? label + suffix : std::string{};
rust
    if enabled { label + &suffix } else { String::new() }
end

agree measure(x: number) -> number
csharp
    return x;
cpp
    return x;
rust
    x
end
'@)
    $start.WorkingDirectory = $folder.FullName
    $start.ArgumentList.Add('ui')
    $start.ArgumentList.Add($source)
    $server = [Diagnostics.Process]::Start($start)
    if (-not $server.WaitForExit(10000) -or $server.ExitCode -ne 2) { throw 'Expected explicit trust before startup.' }
    $server.Dispose()
    $server = $null
    $start.ArgumentList.Add('--trust-code')
    $server = [Diagnostics.Process]::Start($start)
    $root = Read-SessionUrl $server
    $authority = $root.GetLeftPart([UriPartial]::Authority)

    $client = New-LocalHttpClient

    $page = Invoke-WorkbenchRequest 'Form' 200 -Route '.'
    if ($page -notmatch '<form\b' -or $page -notmatch 'ready' -or
        $page -match '<(?:script|link|img|iframe)\b[^>]*(?:src|href)\s*=\s*["''](?:https?:)?//') {
        throw 'Expected a self-contained form for the sample function.'
    }
    Write-Output 'PASS Explicit trust and source-free form'

    $boundary = '{"function":"ready","args":[10,10]}'
    Invoke-WorkbenchRequest 'Wrong session' 404 $boundary -Route '/other-session/run'
    Invoke-WorkbenchRequest 'Missing origin' 403 $boundary -Origin ''
    Invoke-WorkbenchRequest 'Wrong origin' 403 $boundary -Origin 'http://127.0.0.1:1'
    Invoke-WorkbenchRequest 'Missing header' 403 $boundary -Header ''
    Invoke-WorkbenchRequest 'Wrong header' 403 $boundary -Header 'other'
    Invoke-WorkbenchRequest 'Unknown function' 400 '{"function":"unknown","args":[10,10]}'
    Invoke-WorkbenchRequest 'Missing argument' 400 '{"function":"ready","args":[10]}'
    Invoke-WorkbenchRequest 'Wrong type' 400 '{"function":"ready","args":[true,10]}'
    Invoke-WorkbenchRequest 'Duplicate' 400 '{"function":"ready","args":[10,10],"args":[11,11]}'
    Invoke-WorkbenchRequest 'Underflow' 400 '{"function":"measure","args":[1e-500]}'
    Invoke-WorkbenchRequest 'Unrequested expectation' 400 '{"function":"ready","args":[10,10],"expected":false}'
    Invoke-WorkbenchRequest 'Malformed JSON' 400 '{'
    Write-Output 'PASS Session, origin, header and input validation'

    $agreement = Invoke-WorkbenchRequest 'Agreement' 200 '{"function":"ready","args":[11,10]}'
    $difference = Invoke-WorkbenchRequest 'Disagreement' 200 $boundary
    foreach ($run in $agreement, $difference) {
        $answers = @{}
        foreach ($answer in $run.answers) {
            if ($answer.value -isnot [string]) { throw 'Expected formatted answer strings.' }
            $answers[$answer.language] = $answer.value
        }
        if ($run.passed -isnot [bool] -or $run.answers.Count -ne 3 -or $answers['C++'] -cne 'true' -or
            $answers['C#'] -cne 'true' -or
            $answers['Rust'] -cne $run.passed.ToString().ToLowerInvariant()) { throw 'Incorrect language answers.' }
    }
    if (-not $agreement.passed -or $null -ne $agreement.diagnosis -or $difference.passed -or -not $difference.diagnosis) {
        throw 'Expected agreement at eleven and a diagnosed difference at ten.'
    }
    Write-Output 'PASS Agreement and boundary disagreement'

    foreach ($number in '-0', '5E-324', '1.7976931348623157E+308') {
        $numeric = Invoke-WorkbenchRequest 'Numeric' 200 ('{"function":"measure","args":[' + $number + ']}')
        if (-not $numeric.passed -or $numeric.answers.Count -ne 3 -or
            @($numeric.answers | Where-Object { $_.value -cne $number }).Count) {
            throw 'A floating-point value changed across language boundaries.'
        }
    }
    $text = "雪`0`n<test>" + ('a' * 4084)
    $body = @{ function = 'caption'; args = @($true, $text, '🦀') } | ConvertTo-Json -Compress
    $caption = Invoke-WorkbenchRequest 'Text' 200 $body
    if (-not $caption.passed -or $caption.answers.Count -ne 3) { throw 'Text agreement failed.' }
    foreach ($answer in $caption.answers) {
        if (($answer.value | ConvertFrom-Json) -cne ($text + '🦀')) { throw 'UTF-8 text changed during the run.' }
    }
    $long = @{ function = 'caption'; args = @($true, ('a' * 4097), '') } | ConvertTo-Json -Compress
    Invoke-WorkbenchRequest 'Text limit' 400 $long
    Write-Output 'PASS Mixed inputs, Unicode, signed zero, subnormal and largest finite value'

    Stop-Workbench
    $server.Dispose()
    $server = $null
    $layout = Join-Path $folder.FullName 'layout.json'
    $start.ArgumentList.Add('--layout')
    $start.ArgumentList.Add($layout)
    $design = @'
{"title":"Caption tools","forms":[
  {"function":"caption","title":"Make a label","action":"Preview","output":"Caption","inputs":[
    {"parameter":"enabled","label":"Visible","control":"toggle"},
    {"parameter":"label","label":"Style","control":"choice","choices":["a","b"]}
  ]}
]}
'@
    $invalid = @{
        'Unknown field' = $design.Replace('"forms":', '"extra":true,"forms":')
        'Duplicate field' = $design.Replace('"forms":', '"title":"Again","forms":')
        'Unknown parameter' = $design.Replace('"parameter":"label"', '"parameter":"missing"')
        'Mismatched control' = $design.Replace('"toggle"', '"text"')
    }
    foreach ($name in $invalid.Keys) {
        [IO.File]::WriteAllText($layout, $invalid[$name])
        $server = [Diagnostics.Process]::Start($start)
        if (-not $server.WaitForExit(10000) -or $server.ExitCode -ne 1 -or
            $server.StandardOutput.ReadToEnd().Contains('http://')) { throw "$name should fail before startup." }
        $server.Dispose()
        $server = $null
    }
    Write-Output 'PASS Rejected invalid layouts at startup'

    [IO.File]::WriteAllText($layout, $design)
    $server = [Diagnostics.Process]::Start($start)
    $root = Read-SessionUrl $server
    $authority = $root.GetLeftPart([UriPartial]::Authority)
    $page = Invoke-WorkbenchRequest 'Custom form' 200 -Route '.'
    $data = [regex]::Match($page, '(?s)<script type="application/json" id="data">(.*?)</script>')
    if (-not $data.Success) { throw 'Missing workbench layout data.' }
    $catalog = $data.Groups[1].Value | ConvertFrom-Json
    $form = $catalog.functions[0]
    $toggle, $choice, $suffix = $form.parameters
    if ($catalog.name -cne 'Caption tools' -or $catalog.functions.Count -ne 1 -or
        $form.name -cne 'caption' -or $form.title -cne 'Make a label' -or $form.action -cne 'Preview' -or
        $toggle.name -cne 'enabled' -or $toggle.control -cne 'toggle' -or $toggle.label -cne 'Visible' -or
        $choice.name -cne 'label' -or $choice.control -cne 'choice' -or $choice.label -cne 'Style' -or
        ($choice.choices -join ',') -cne 'a,b' -or $suffix.name -cne 'suffix') { throw 'Incorrect layout data.' }
    Invoke-WorkbenchRequest 'Omitted function' 400 $boundary
    Invoke-WorkbenchRequest 'Unlisted choice' 400 '{"function":"caption","args":[true,"c","!"]}'
    $result = Invoke-WorkbenchRequest 'Listed choice' 200 '{"function":"caption","args":[true,"b","!"]}'
    if (-not $result.passed -or $result.answers.Count -ne 3 -or
        @($result.answers | Where-Object { $_.value -cne '"b!"' }).Count) { throw 'Incorrect choice result.' }
    Write-Output 'PASS Custom form and server-side choice validation'
}
finally {
    if ($client) { $client.Dispose() }
    try { Stop-Workbench }
    finally {
        if ($server) { $server.Dispose() }
        $folder.Refresh()
        if ($folder.Exists -and -not ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            $folder.Delete($true)
        }
    }
}

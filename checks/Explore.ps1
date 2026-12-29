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
    param([string]$Name, [int]$Code, [string[]]$Arguments, [string]$Required,
          [StringComparison]$Comparison = 'Ordinal')

    $output = (& $command @prefix @Arguments 2>&1) -join [Environment]::NewLine
    if ($Arguments -notcontains '--show-values' -and $output.Contains('sample-marker')) {
        throw "$Name printed a hidden value."
    }
    if ($LASTEXITCODE -ne $Code) { throw "$Name expected exit $Code, got $LASTEXITCODE. $output" }
    if ($Required -and -not $output.Contains($Required, $Comparison)) { throw "$Name missing '$Required'. $output" }
}

function Read-Report {
    param([string]$Path, [bool]$Revealed, [int]$CallsPerCase = 2)

    $html = [IO.File]::ReadAllText($Path)
    if ($html.Contains('</script><p>') -or (-not $Revealed -and $html.Contains('sample-marker'))) {
        throw 'The report included raw HTML or a hidden value.'
    }
    $match = [regex]::Match($html, '(?s)<script type="application/json" id="data">(.*?)</script>')
    if (-not $match.Success) { throw 'Missing report data.' }
    $data = $match.Groups[1].Value | ConvertFrom-Json
    if ($data.revealed -ne $Revealed -or $data.calls -ne $CallsPerCase * $data.rows.Count) {
        throw 'Incorrect visibility or implementation call count.'
    }
    return $data
}

$folder = [IO.Directory]::CreateTempSubdirectory('interlace-explore-')
try {
    if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Expected a regular directory.' }
    $source = Join-Path $folder.FullName 'reward.interlace'
    $cases = Join-Path $folder.FullName 'seeds.json'
    $expanded = Join-Path $folder.FullName 'expanded.json'
    $report = Join-Path $folder.FullName 'hidden.html'
    $replay = Join-Path $folder.FullName 'replay.html'
    $verify = @('verify', $source, $cases, '--trust-code')

    $program = @'
agree reward(count: number, minimum: number, label: text) -> text
cpp
    return count >= minimum ? label : std::string{};
rust
    if count > minimum { label } else { String::new() }
end
'@
    [IO.File]::WriteAllText($source, $program)
    $label = '</script><p>sample-marker</p>'
    $seeds = @(
        @{ function = 'reward'; args = @(9, 10, $label) }
        @{ function = 'reward'; args = @(11, 10, $label); expected = $label }
    )
    [IO.File]::WriteAllText($cases, (ConvertTo-Json -InputObject $seeds -Depth 4))

    Assert-CliResult 'Explicit trust' 2 @('verify', $source, $cases, '--explore', '1', '--report', $report)
    Assert-CliResult 'Saving needs exploration' 2 ($verify + @('--save-cases', $expanded))
    foreach ($invalid in '0', '513') {
        Assert-CliResult "Invalid budget $invalid" 2 ($verify + @('--explore', $invalid))
    }
    if ([IO.File]::Exists($report) -or [IO.File]::Exists($expanded)) { throw 'Invalid options wrote files.' }
    $full = Join-Path $folder.FullName 'full.json'
    [IO.File]::WriteAllText($full, (ConvertTo-Json -InputObject ($seeds * 1024) -Depth 4 -Compress))
    Assert-CliResult 'Full input' 1 @('verify', $source, $full, '--trust-code', '--explore', '1') '2048-case limit'
    Write-Output 'PASS Consent and case limits'

    Assert-CliResult 'Explore' 1 ($verify + @('--explore', '16', '--report', $report, '--save-cases', $expanded)) 'C++ vs Rust'
    $hidden = Read-Report $report $false
    $saved = [IO.File]::ReadAllText($expanded) | ConvertFrom-Json -AsHashtable
    if ($saved.Count -notin (3..18) -or $saved.Count -ne $hidden.rows.Count) { throw 'Incorrect saved case count.' }
    if ($saved[0].Contains('expected') -or $saved[1].expected -cne $label) { throw 'Seed expectations changed.' }
    $found = $false
    foreach ($i in 0..($saved.Count - 1)) {
        $item = $saved[$i]
        $row = $hidden.rows[$i]
        if ($item.function -cne 'reward' -or $row.name -cne 'reward' -or $row.id -ne $i + 1) {
            throw 'Saved cases and report rows do not correspond.'
        }
        if ($null -ne $row.inputJson -or @($row.results | Where-Object { $null -ne $_.value }).Count) {
            throw 'The default report exposed inputs or answers.'
        }
        if ($i -lt 2) {
            if (-not $row.passed -or $null -ne $row.seed -or ($item.args -join '|') -cne ($seeds[$i].args -join '|')) {
                throw 'Original inputs changed or failed.'
            }
        }
        else {
            if ($item.Contains('expected') -or $row.seed -notin 1, 2 -or -not $row.change) {
                throw 'Generated cases require provenance and no expected answer.'
            }
            if (-not $row.passed -and $item.args[0] -eq 10 -and $item.args[1] -eq 10) { $found = $true }
        }
    }
    if (-not $found) { throw 'Exploration missed the disagreement at ten.' }
    Write-Output 'PASS Discovered boundary, saved cases and hidden values'

    $runSaved = @('verify', $source, $expanded, '--trust-code')
    Assert-CliResult 'Replay' 1 ($runSaved + @('--show-values', '--report', $replay))
    $shown = Read-Report $replay $true
    if ($shown.rows.Count -ne $saved.Count -or $shown.rows[1].inputJson -notlike '*sample-marker*' -or
        $shown.rows[1].results[0].value -notlike '*sample-marker*') { throw 'Missing replay data.' }
    foreach ($row in $shown.rows) {
        if ($row.passed -ne $hidden.rows[$row.id - 1].passed -or $null -ne $row.seed) {
            throw 'Replay changed a result or treated a saved case as generated.'
        }
    }
    [IO.File]::WriteAllText($source, $program.Replace('count > minimum', 'count >= minimum'))
    Assert-CliResult 'Corrected replay' 0 $runSaved "$($saved.Count)/$($saved.Count) cases passed."
    Write-Output 'PASS Replayed the failure and verified the fix'

    # The UTF-8 seeds fit in 1 MiB. Escaping each character as six ASCII bytes doubles the text size.
    $unicodeCases = Join-Path $folder.FullName 'unicode.json'
    $unicodeRow = '{"function":"reward","args":[9,10,"' + ('雪' * 1024) + '"]}'
    [IO.File]::WriteAllText($unicodeCases, '[' + (@($unicodeRow) * 180 -join ',') + ']')
    $destination = $folder.CreateSubdirectory('oversize')
    $oversize = Join-Path $destination.FullName 'replay.json'
    $saveUnicode = @('verify', $source, $unicodeCases, '--trust-code', '--explore', '1', '--save-cases', $oversize)
    Assert-CliResult 'Oversized replay' 1 $saveUnicode 'Replay exceeds 1 MiB'
    if ([IO.Directory]::GetFileSystemEntries($destination.FullName).Length -ne 0) {
        throw 'Oversized replay left a partial output or temporary file.'
    }
    Write-Output 'PASS Rejected an oversized Unicode replay without leaving files'

    # Both v2 bodies agree with each other, even at the missing boundary.
    $earlier = Join-Path $folder.FullName 'reward-v1.imodule'
    $candidate = Join-Path $folder.FullName 'reward-v2.imodule'
    Assert-CliResult 'Pack corrected version' 0 @('pack', 'Reward', '1', $source, $earlier)
    [IO.File]::WriteAllText($source, $program.Replace('count >= minimum', 'count > minimum'))
    Assert-CliResult 'Pack shared regression' 0 @('pack', 'Reward', '2', $source, $candidate)
    $seeds[1].Remove('expected')
    [IO.File]::WriteAllText($cases, (ConvertTo-Json -InputObject $seeds -Depth 4))

    Assert-CliResult 'Baseline requires consent' 2 @('verify', $candidate, $cases, '--baseline', $earlier)
    Assert-CliResult 'Reject older candidate' 1 @('verify', $earlier, $cases, '--trust-code', '--baseline', $candidate)
    $runCandidate = @('verify', $candidate, $cases, '--trust-code', '--explore', '1')
    Assert-CliResult 'Candidate alone' 0 $runCandidate '3/3 cases passed.'
    $single = Join-Path $folder.FullName 'single-v1.imodule'
    $singleSource = @'
fn reward(count: number, minimum: number, label: text) -> text in cpp
    return count >= minimum ? label : std::string{};
end
'@
    [IO.File]::WriteAllText($source, $singleSource)
    Assert-CliResult 'Pack single implementation' 0 @('pack', 'Reward', '1', $source, $single)

    foreach ($baseline in $earlier, $single) {
        $calls = if ($baseline -eq $single) { 3 } else { 4 }
        $comparison = Join-Path $folder.FullName "comparison-$calls.html"
        $compare = $runCandidate + @('--baseline', $baseline, '--show-values', '--report', $comparison)
        Assert-CliResult 'Compare versions' 1 $compare '2/3 cases passed.'
        $versions = Read-Report $comparison $true $calls
        $boundary = $versions.rows[2]
        if ($versions.rows.Count -ne 3 -or $boundary.passed -or $null -eq $boundary.seed -or
            -not $boundary.inputJson.StartsWith('[10, 10, ') -or $boundary.results.Count -ne $calls) {
            throw 'The baseline did not catch the shared regression at ten.'
        }
        $answers = @{}
        foreach ($answer in $boundary.results) { $answers[$answer.language] = $answer.value }
        if ($answers['C++ v1'] -notlike '*sample-marker*' -or
            ($calls -eq 4 -and $answers['Rust v1'] -notlike '*sample-marker*') -or
            $answers['C++ v2'] -cne '""' -or $answers['Rust v2'] -cne '""') {
            throw 'Incorrect answers across versions.'
        }
    }
    Write-Output 'PASS Both fn and agree baselines caught the shared regression'

    $unrelated = Join-Path $folder.FullName 'unrelated.imodule'
    $otherCases = Join-Path $folder.FullName 'unrelated.json'
    $added = $program.Replace('agree reward', 'agree other')
    [IO.File]::WriteAllText($source, $singleSource + [Environment]::NewLine + $added)
    [IO.File]::WriteAllText($otherCases, '[{"function":"other","args":[9,10,"example"]}]')
    Assert-CliResult 'Pack unrelated agreement' 0 @('pack', 'Reward', '2', $source, $unrelated)
    $noOverlap = @('verify', $unrelated, $otherCases, '--trust-code', '--baseline', $single)
    Assert-CliResult 'No common agreement' 1 $noOverlap 'no shared' 'OrdinalIgnoreCase'
    Write-Output 'PASS Rejected a baseline with no shared test function'

    [IO.File]::WriteAllText($report, 'keep')
    [IO.File]::WriteAllText($expanded, 'keep')
    Assert-CliResult 'Existing report' 1 ($verify + @('--report', $report)) 'new output file'
    Assert-CliResult 'Existing cases' 1 ($verify + @('--explore', '1', '--save-cases', $expanded)) 'new output file'
    if ([IO.File]::ReadAllText($report) -cne 'keep' -or [IO.File]::ReadAllText($expanded) -cne 'keep') {
        throw 'Verification overwrote a file.'
    }
    Write-Output 'PASS Existing outputs preserved'

    $numericCases = Join-Path $folder.FullName 'numbers.json'
    $numericReport = Join-Path $folder.FullName 'numbers.html'
    [IO.File]::WriteAllText($source, @'
agree classify(x: number) -> number
cpp
    return std::copysign(x == 0.0 ? 1.0 : 2.0, x);
rust
    let magnitude: f64 = if x == 0.0 { 1.0 } else { 2.0 };
    magnitude.copysign(x)
end
'@)
    [IO.File]::WriteAllText($cases, '[{"function":"classify","args":[0]}]')
    Assert-CliResult 'Explore around zero' 0 ($verify + @('--explore', '3', '--save-cases', $numericCases)) '4/4 cases passed.'
    $runNumbers = @('verify', $source, $numericCases, '--trust-code', '--show-values', '--report', $numericReport)
    Assert-CliResult 'Replay around zero' 0 $runNumbers '4/4 cases passed.'

    # Read the verifier's display strings. Parsing JSON numbers in PowerShell can lose the sign of zero.
    $answers = @{ '[0]' = '1'; '[-0]' = '-1'; '[5E-324]' = '2'; '[-5E-324]' = '-2' }
    $numbers = Read-Report $numericReport $true
    foreach ($row in $numbers.rows) {
        $expected = $answers[$row.inputJson]
        if ($null -eq $expected -or $row.results.Count -ne 2 -or
            $row.results[0].value -cne $expected -or $row.results[1].value -cne $expected) {
            throw "Unexpected input or classification after replay at $($row.inputJson)."
        }
        $answers.Remove($row.inputJson)
    }
    if ($answers.Count) { throw 'Replay omitted a signed zero or subnormal.' }
    Write-Output 'PASS Replayed both signs of zero and the neighboring subnormals'
}
finally {
    $folder.Refresh()
    if ($folder.Exists -and -not ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        $folder.Delete($true)
    }
}

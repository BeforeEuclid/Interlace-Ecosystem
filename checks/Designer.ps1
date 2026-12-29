# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.4

param([Parameter(Mandatory)][string]$Cli)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/LocalSession.ps1"

function Read-DesignerPage {
    $page = Invoke-WorkbenchRequest 'Designer' 200 -Route '.'
    $data = [regex]::Match($page, '(?s)<script type="application/json" id="data">(.*?)</script>')
    if (-not $data.Success) { throw 'Missing designer data.' }
    try { return ($data.Groups[1].Value | ConvertFrom-Json) }
    catch { throw 'The embedded designer data was not valid JSON.' }
}

function Assert-LayoutRejected {
    param([string]$Name, [string]$Body)

    $result = Invoke-WorkbenchRequest $Name 400 $Body -Route layout -Header layout -ReadError
    if (($result.PSObject.Properties.Name -join ',') -cne 'error' -or
        [string]::IsNullOrWhiteSpace($result.error) -or $result.error.Contains('sample-marker')) {
        throw "$Name expected a private validation error."
    }
}

$folder = [IO.Directory]::CreateTempSubdirectory('interlace-design-')
$client = $null
try {
    if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Expected a regular directory.' }
    $source = Join-Path $folder.FullName 'sample.interlace'
    $saved = Join-Path $folder.FullName 'saved layout.json'
    [IO.File]::WriteAllText($source, @'
agree difference(first: number, second: number) -> number
cpp
    const double internal_cpp_value = first - second;
    return internal_cpp_value;
rust
    let internal_rust_value = first - second;
    internal_rust_value
end
agree echo(value: text) -> text
cpp
    return value;
rust
    value
end
'@)
    $layout = @'
{"title":"Price & tax","forms":[
  {"function":"difference","title":"Discount","action":"Calculate","columns":2,
   "order":["second","first"],"inputs":[
     {"parameter":"second","label":"Sale price","span":2},
     {"parameter":"first","label":"List price","span":1}
   ]}
]}
'@
    $run = '{"function":"difference","args":[9,4]}'
    $expected = $layout | ConvertFrom-Json | ConvertTo-Json -Depth 8 -Compress
    $client = New-LocalHttpClient
    foreach ($mode in 'blank', 'reopen', 'trusted', 'trust-first') {
        $start = New-LocalSessionStartInfo $Cli
        $start.WorkingDirectory = $folder.FullName
        $start.ArgumentList.Add('design')
        $start.ArgumentList.Add($source)
        if ($mode -eq 'trust-first') { $start.ArgumentList.Add('--trust-code') }
        if ($mode -ne 'blank') {
            $start.ArgumentList.Add('--layout')
            $start.ArgumentList.Add($saved)
        }
        if ($mode -eq 'trusted') { $start.ArgumentList.Add('--trust-code') }

        $server = [Diagnostics.Process]::Start($start)
        try {
            $root = Read-SessionUrl $server
            $authority = $root.GetLeftPart([UriPartial]::Authority)
            $page = Read-DesignerPage
            if ($page.trusted -isnot [bool] -or $page.trusted -ne ($mode -in 'trusted', 'trust-first') -or
                ($page.catalog.functions.name -join ',') -cne 'difference,echo') {
                throw 'Startup changed trust or omitted catalog entries.'
            }

            if ($mode -eq 'blank') {
                if ($page.layout.title -cne $page.catalog.name -or
                    ($page.layout.forms.function -join ',') -cne 'difference,echo') { throw 'Incomplete default layout.' }
                $headers = $null
                $preview = Invoke-WorkbenchRequest 'Preview' 200 -Route preview -Headers ([ref]$headers)
                if ($preview -notmatch '<form\b' -or $headers -notmatch "(?im)^Content-Security-Policy:.*frame-ancestors 'self'\s*(;|$)") {
                    throw 'The preview should allow framing only by its own origin.'
                }
                Invoke-WorkbenchRequest 'Wrong session' 404 $layout -Route '/other-session/layout' -Header layout
                Invoke-WorkbenchRequest 'Missing origin' 403 $layout -Route layout -Header layout -Origin ''
                Invoke-WorkbenchRequest 'Other origin' 403 $layout -Route layout -Header layout -Origin 'http://127.0.0.1:1'
                Invoke-WorkbenchRequest 'Missing header' 403 $layout -Route layout -Header ''
                Invoke-WorkbenchRequest 'Wrong header' 403 $layout -Route layout -Header run
                Assert-LayoutRejected 'Duplicate field' ($layout.Replace('"forms":', '"title":"sample-marker","forms":'))
                Assert-LayoutRejected 'Unknown field' ($layout.Replace('"forms":', '"sample-marker":true,"forms":'))
                Assert-LayoutRejected 'Repeated input' ($layout.Replace('["second","first"]', '["first","first"]'))
                Assert-LayoutRejected 'Missing input' ($layout.Replace('["second","first"]', '["second"]'))
                Assert-LayoutRejected 'Unknown input' ($layout.Replace('["second","first"]', '["sample-marker","first"]'))
                Assert-LayoutRejected 'Invalid columns' ($layout.Replace('"columns":2', '"columns":3'))
                Assert-LayoutRejected 'Invalid span' ($layout.Replace('"span":1', '"span":0'))
                Write-Output 'PASS Default catalog, preview isolation and layout validation'
            }
            else {
                $actual = $page.layout | ConvertTo-Json -Depth 8 -Compress
                if ($actual -cne $expected) { throw 'Reopening changed the saved layout.' }
                if ($mode -eq 'trust-first') {
                    Write-Output 'PASS Reopened layout with both option orders'
                    continue
                }
            }

            $accepted = Invoke-WorkbenchRequest 'Apply layout' 200 $layout -Route layout -Header layout
            $form = $accepted.schema.functions[0]
            if ($accepted.revision -isnot [string] -or -not $accepted.revision -or
                $accepted.schema.functions.Count -ne 1 -or $form.name -cne 'difference' -or $form.columns -ne 2 -or
                ($form.order -join ',') -cne 'second,first' -or ($form.parameters.name -join ',') -cne 'first,second' -or
                ($form.parameters.span -join ',') -cne '1,2') { throw 'Layout changed the declared argument order or widths.' }

            if (-not $page.trusted) {
                Invoke-WorkbenchRequest 'Preview without trust' 403 $run -Revision $accepted.revision
                if ($mode -eq 'blank') {
                    $export = (Read-DesignerPage).layout | ConvertTo-Json -Depth 8 -Compress
                    if ($export -cne $expected) { throw 'The applied layout did not survive a page reload.' }
                    [IO.File]::WriteAllText($saved, $export)
                }
                Write-Output "PASS No execution in $mode design session"
                continue
            }

            $changed = $layout.Replace('Calculate', 'Recalculate')
            $latest = Invoke-WorkbenchRequest 'Edit layout' 200 $changed -Route layout -Header layout
            if (-not $latest.revision -or $latest.revision -ceq $accepted.revision) { throw 'Edit did not advance the revision.' }
            Assert-LayoutRejected 'Invalid edit' ($changed.Replace('"span":2', '"span":5'))
            Invoke-WorkbenchRequest 'Missing revision' 409 $run
            Invoke-WorkbenchRequest 'Stale revision' 409 $run -Revision $accepted.revision
            Invoke-WorkbenchRequest 'Omitted function' 400 '{"function":"echo","args":["text"]}' -Revision $latest.revision
            $result = Invoke-WorkbenchRequest 'Run latest layout' 200 $run -Revision $latest.revision
            if (-not $result.passed -or $result.answers.Count -ne 2 -or
                @($result.answers | Where-Object { $_.value -cne '5' }).Count) {
                throw 'Reordering the display changed the calculation.'
            }
            Write-Output 'PASS Only the latest valid layout can run, with arguments in declaration order'
        }
        finally {
            try { Stop-Workbench }
            finally { $server.Dispose() }
        }
    }
    if ([IO.File]::ReadAllText($saved) -cne $expected) { throw 'The designer overwrote the supplied layout.' }
}
finally {
    if ($client) { $client.Dispose() }
    $folder.Refresh()
    if ($folder.Exists -and -not ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        $folder.Delete($true)
    }
}

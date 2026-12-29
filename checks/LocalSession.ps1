# SPDX-License-Identifier: MPL-2.0
#requires -Version 7.4

using namespace System.Net.Http

function New-LocalSessionStartInfo {
    param([string]$Cli)

    $command = (Get-Item -LiteralPath $Cli).FullName
    $start = [Diagnostics.ProcessStartInfo]::new($command)
    if ([IO.Path]::GetExtension($command) -eq '.dll') {
        $start.FileName = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
        $start.ArgumentList.Add($command)
    }
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    return $start
}

function New-LocalHttpClient {
    $handler = [HttpClientHandler]::new()
    $handler.UseProxy = $false
    $handler.AllowAutoRedirect = $false
    $handler.UseCookies = $false
    $client = [HttpClient]::new($handler)
    $client.Timeout = [TimeSpan]::FromSeconds(150)
    $client.MaxResponseContentBufferSize = 2MB
    return $client
}

function Read-SessionUrl {
    param([Diagnostics.Process]$Process)

    $deadline = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(15))
    try {
        while ($null -ne ($line = $Process.StandardOutput.ReadLineAsync().WaitAsync($deadline.Token).GetAwaiter().GetResult())) {
            if ($line -cmatch '^http://127\.0\.0\.1:([1-9][0-9]{0,4})/[A-Za-z0-9_-]+/$' -and [int]$Matches[1] -le 65535) {
                return [uri]$line
            }
        }
    }
    catch { throw 'Failed to read the local session URL.' }
    finally { $deadline.Dispose() }
    throw 'The workbench stopped before reporting a loopback URL.'
}

function Stop-Workbench {
    if (-not $server -or $server.HasExited) { return }
    try { $server.StandardInput.WriteLine('stop') }
    catch [IO.IOException] { }
    if (-not $server.WaitForExit(10000)) {
        $server.Kill($true)
        [void]$server.WaitForExit(5000)
        throw 'The workbench did not stop gracefully.'
    }
}

function Invoke-WorkbenchRequest {
    param([string]$Name, [int]$Status, [string]$Body, [string]$Route = 'run',
          [string]$Origin = $authority, [string]$Header = 'run',
          [string]$Revision, [ref]$Headers, [switch]$ReadError)

    $target = [uri]::new($root, $Route)
    if ($server.HasExited -or $target.GetLeftPart([UriPartial]::Authority) -cne $authority) {
        throw 'The request must target the running local workbench.'
    }
    $method = if ($Body) { [HttpMethod]::Post } else { [HttpMethod]::Get }
    $request = [HttpRequestMessage]::new($method, $target)
    $response = $null
    try {
        if ($Body) {
            $request.Content = [StringContent]::new($Body, [Text.Encoding]::UTF8, 'application/json')
            if ($Origin) { $request.Headers.Add('Origin', $Origin) }
            if ($Header) { $request.Headers.Add('X-Interlace-Request', $Header) }
            if ($Revision) { $request.Headers.Add('X-Interlace-Revision', $Revision) }
        }
        try {
            $response = $client.SendAsync($request).GetAwaiter().GetResult()
            $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        }
        catch { throw "$Name request failed." }
        if ([int]$response.StatusCode -ne $Status) { throw "$Name expected HTTP $Status, got $([int]$response.StatusCode)." }
        if ($text -match 'internal_cpp_value|internal_rust_value' -or $text.Contains($folder.FullName)) {
            throw "$Name exposed source or a local path."
        }
        if ($Headers) { $Headers.Value = $response.Headers.ToString() }
        if ($Status -ne 200 -and -not $ReadError) { return }
        if (-not $Body) { return $text }
        if ($response.Content.Headers.ContentType.MediaType -ne 'application/json') { throw "$Name expected JSON." }
        try { return ($text | ConvertFrom-Json) }
        catch { throw "$Name returned invalid JSON." }
    }
    finally {
        if ($response) { $response.Dispose() }
        $request.Dispose()
    }
}

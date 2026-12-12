function Test-PublishedFiles {
    param(
        [string] $Program, [string] $Installer, [string] $Version, [string] $Legacy,
        [string] $Pack, [string] $SourceRoot, [string] $Scratch
    )
    $zip = (Get-Command 7z.exe -ErrorAction Stop).Source
    $probe = Join-Path $Scratch 'probe'
    $project = Join-Path $SourceRoot 'windows\ReleaseProbe\ReleaseProbe.csproj'
    & dotnet build $project -c Release -o $probe | Out-Host
    if ($LASTEXITCODE) { throw 'Failed to build release probe.' }
    $report = Join-Path $Scratch 'report.json'
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = $Program
    $start.UseShellExecute = $false
    $start.EnvironmentVariables['DOTNET_STARTUP_HOOKS'] = Join-Path $probe 'ReleaseProbe.dll'
    $start.EnvironmentVariables['R3E_PROBE_ROOT'] = $SourceRoot
    $start.EnvironmentVariables['R3E_PROBE_VERSION'] = $Version
    $start.EnvironmentVariables['R3E_PROBE_LEGACY'] = $Legacy
    $start.EnvironmentVariables['R3E_PROBE_PACK'] = $Pack
    $start.EnvironmentVariables['R3E_PROBE_REPORT'] = $report
    $process = [Diagnostics.Process]::Start($start)
    try {
        if (-not $process.WaitForExit(60000)) {
            $process.Kill()
            throw 'Release probe timed out.'
        }
        if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $report)) {
            if (Test-Path -LiteralPath "$report.error") { throw (Get-Content -LiteralPath "$report.error" -Raw) }
            throw "Release probe failed ($($process.ExitCode))."
        }
    } finally { $process.Dispose() }
    $result = Get-Content -Raw -LiteralPath $report | ConvertFrom-Json
    $unpacked = Join-Path $Scratch 'unpacked'
    & $zip x -y "-o$unpacked" $Installer | Out-Null
    if ($LASTEXITCODE) { throw 'Cannot extract NSIS installer.' }
    $inner = @(Get-ChildItem -LiteralPath $unpacked -Recurse -File -Filter 'R3E-ZH-Tool.exe')
    if ($inner.Count -ne 1 -or (Get-FileHash -LiteralPath $inner[0].FullName).Hash -ne $result.sha256 -or
        (Get-FileHash -LiteralPath $Program).Hash -ne $result.sha256) {
        throw 'Installer payload and verified EXE must match.'
    }
    $result | Add-Member -NotePropertyName setupSha256 -NotePropertyValue ((Get-FileHash -LiteralPath $Installer).Hash.ToLowerInvariant())
    return $result
}

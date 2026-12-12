[CmdletBinding()]
param([Parameter(Mandatory)][string] $OutputDirectory)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($env:OS -ne 'Windows_NT') { throw 'This integration check requires Windows.' }

$output = (Resolve-Path -LiteralPath $OutputDirectory).ProviderPath
$exe = Join-Path $output 'R3E-ZH-Tool.exe'
$sums = Join-Path $output 'SHA256SUMS.txt'
$signature = Join-Path $output 'SHA256SUMS.sig'
$csv = Join-Path $output 'zh-translations.csv'
if ((Get-Content -LiteralPath $sums -TotalCount 1) -cnotmatch '^# R3E release (v\d+\.\d+\.\d+)$') {
    throw 'Invalid release header.'
}
$tag = $Matches[1]
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
if ([IO.File]::ReadAllBytes($csv).Length -ne 7 -or [IO.File]::ReadAllText($csv) -cne "key,zh`n") {
    throw 'Expected the legacy compatibility marker.'
}

function Test-Upgrade([string] $Case) {
    $folder = Join-Path $root $Case
    $app = Join-Path $folder 'app'
    [void] [IO.Directory]::CreateDirectory($app)
    $helper = Join-Path $folder 'helper.exe'
    $target = Join-Path $app 'R3E-ZH-Tool.exe'
    $userCsv = Join-Path $app 'zh-translations.csv'
    [IO.File]::WriteAllText($target, 'old executable placeholder')
    [IO.File]::WriteAllText($userCsv, "key,zh`nuser,custom`n")
    $before = (Get-FileHash -LiteralPath $userCsv).Hash
    Copy-Item -LiteralPath $exe -Destination $helper
    Copy-Item -LiteralPath $sums,$signature -Destination $folder

    $mode = '--update-helper'
    $last = $hash
    switch ($Case) {
        'native' {
            $mode = '--native-update'
            $source = Join-Path $folder 'payload.exe'
        }
        'legacy-hash' { $source = Join-Path $app '.r3e-update-test.exe' }
        'legacy-csv' {
            $source = Join-Path $app 'R3E-ZH-Tool.new.exe'
            $last = Join-Path $app 'zh-translations.new.csv'
            Copy-Item -LiteralPath $csv -Destination $last
        }
    }
    Copy-Item -LiteralPath $exe -Destination $source

    # Use an already-exited process as the old instance. Never pass a user's PID.
    $prior = Start-Process -FilePath $env:ComSpec -ArgumentList '/d /c exit 0' -WindowStyle Hidden -Wait -PassThru
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = $helper
    $start.WorkingDirectory = $folder
    $start.UseShellExecute = $false
    $start.Arguments = '{0} {1} "{2}" "{3}" "{4}"' -f $mode,$prior.Id,$target,$source,$last
    $prior.Dispose()
    $start.EnvironmentVariables['DOTNET_STARTUP_HOOKS'] = Join-Path $root 'probe\UpgradeProbe.dll'
    $start.EnvironmentVariables['R3E_UPGRADE_CASE'] = $folder
    $start.EnvironmentVariables['R3E_UPGRADE_TAG'] = $tag
    $failure = Join-Path $folder 'error.txt'
    $report = Join-Path $folder 'restarted'
    $process = [Diagnostics.Process]::Start($start)
    try {
        if (-not $process.WaitForExit(60000)) {
            $process.Kill()
            $process.WaitForExit()
            throw "$Case helper timed out."
        }
        $timer = [Diagnostics.Stopwatch]::StartNew()
        while ($process.ExitCode -eq 0 -and -not (Test-Path -LiteralPath $report) -and
               -not (Test-Path -LiteralPath $failure) -and $timer.Elapsed.TotalSeconds -lt 30) {
            Start-Sleep -Milliseconds 100
        }
        if (Test-Path -LiteralPath $failure) { throw [IO.File]::ReadAllText($failure) }
        if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $report)) {
            throw "$Case failed to restart (helper exit $($process.ExitCode))."
        }
        $child = Get-Process -Id ([int][IO.File]::ReadAllText($report)) -ErrorAction SilentlyContinue
        if ($child -and -not $child.WaitForExit(10000)) { throw "$Case probe did not exit." }
    } finally { $process.Dispose() }

    if ((Get-FileHash -LiteralPath $target).Hash -ne $hash -or
        (Get-FileHash -LiteralPath $userCsv).Hash -ne $before) {
        throw "$Case did not replace the executable or modified the user CSV."
    }
    if ($Case -ne 'native' -and (Test-Path -LiteralPath $source)) { throw "$Case left a staged EXE." }
    if ($Case -eq 'legacy-csv' -and (Test-Path -LiteralPath $last)) { throw "$Case left a staged CSV." }
    Write-Host "PASS $Case $tag signed executable replaced and relaunched, user CSV intact."
}

$root = Join-Path ([IO.Path]::GetTempPath()) ("upgrade checks " + [guid]::NewGuid().ToString('N'))
[void] [IO.Directory]::CreateDirectory($root)
try {
    $project = Join-Path (Split-Path -Parent $PSScriptRoot) 'UpgradeProbe\UpgradeProbe.csproj'
    & dotnet build $project -c Release -p:NuGetAudit=false -o (Join-Path $root 'probe') --artifacts-path (Join-Path $root 'artifacts')
    if ($LASTEXITCODE) { throw 'Failed to build upgrade probe.' }
    Test-Upgrade 'native'
    Test-Upgrade 'legacy-hash'
    Test-Upgrade 'legacy-csv'
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}

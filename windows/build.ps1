[CmdletBinding()]
param(
    [string] $TranslationPackDir,
    [string] $ReleaseVersion,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'

function Test-LegacyPythonUpgrade([version] $TargetVersion) {
    $firstCompatibleVersion = [version] '0.4.0'
    $compatibleReleaseCount = 8
    $publishedVersions = [System.Collections.Generic.HashSet[version]]::new()
    $headers = @{
        Accept = 'application/vnd.github+json'
        'User-Agent' = 'R3E-ZH-Tool-build'
    }
    for ($page = 1; ; $page++) {
        $url = "https://api.github.com/repos/BBin17/r3e-zh-tool/releases?per_page=100&page=$page"
        $releases = Invoke-RestMethod -Uri $url -Headers $headers -TimeoutSec 20
        if ($releases -isnot [array]) { throw 'GitHub did not return a release list.' }
        foreach ($release in $releases) {
            if ($release.draft -or $release.prerelease -or -not $release.published_at -or
                $release.tag_name -cnotmatch '^v(?<version>[0-9]+\.[0-9]+\.[0-9]+)$') { continue }
            $tagVersion = $null
            if ([version]::TryParse($Matches.version, [ref] $tagVersion) -and
                $tagVersion -ge $firstCompatibleVersion -and $tagVersion -lt $TargetVersion) {
                [void] $publishedVersions.Add($tagVersion)
                if ($publishedVersions.Count -ge $compatibleReleaseCount) { return $false }
            }
        }
        if ($releases.Count -lt 100) { return $true }
    }
}

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $PSScriptRoot 'R3eZh\R3eZh.csproj'
$properties = @()
$official = $ReleaseVersion -ne ''
if ($TranslationPackDir) {
    $TranslationPackDir = (Resolve-Path -LiteralPath $TranslationPackDir).ProviderPath
    foreach ($resource in 'zh-translations.r3ezh', 'release-signing.pub') {
        if (-not (Test-Path -LiteralPath (Join-Path $TranslationPackDir $resource) -PathType Leaf)) {
            throw "Missing release resource: $resource"
        }
    }
    $properties += "-p:TranslationPackDir=$TranslationPackDir"
}
if ($official) {
    if ($ReleaseVersion -notmatch '^\d+\.\d+\.\d+$' -or [version] $ReleaseVersion -lt [version] '0.4.0') {
        throw 'ReleaseVersion must be a stable version of 0.4.0 or later.'
    }
    if (-not $TranslationPackDir) { throw 'An official build requires the signed translation pack and public key.' }
    $legacyUpgrade = (Test-LegacyPythonUpgrade ([version] $ReleaseVersion)).ToString().ToLowerInvariant()
    $properties += '-p:NativeOfficial=true', "-p:Version=$ReleaseVersion", "-p:LegacyPythonUpgrade=$legacyUpgrade"
    Write-Host "Legacy Python updater compatibility: $legacyUpgrade"
}
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $root $(if ($official) { 'dist\wpf-release' } else { 'dist\wpf-preview' })
}
[void] (New-Item -ItemType Directory -Path $OutputDirectory -Force)
$OutputDirectory = (Resolve-Path -LiteralPath $OutputDirectory).ProviderPath
$buildRoot = Join-Path ([IO.Path]::GetTempPath()) ('r3e-wpf-build-' + [guid]::NewGuid().ToString('N'))
$appPublish = Join-Path $buildRoot 'app'
$makensis = (Get-Command makensis.exe -ErrorAction SilentlyContinue).Source
if (-not $makensis) {
    $makensis = Join-Path ${env:ProgramFiles(x86)} 'NSIS\makensis.exe'
    if (-not (Test-Path -LiteralPath $makensis -PathType Leaf)) { throw 'Install NSIS 3 or add makensis.exe to PATH.' }
}
$installerScript = Join-Path $PSScriptRoot 'Installer.nsi'
$appIcon = Join-Path $root 'app.ico'
$installerName = if ($official) { 'R3E-ZH-Tool-Setup.exe' } else { 'R3E-ZH-Tool-WPF-Preview-Setup.exe' }
$installId = if ($official) { 'R3E-ZH-Tool' } else { 'R3E-ZH-Tool-Native-Preview' }
$productVersion = if ($official) { $ReleaseVersion } else {
    $projectXml = [xml] (Get-Content -Raw -LiteralPath $project)
    $projectXml.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
}
$common = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true', '-p:DebugType=None', '-p:DebugSymbols=false')
try {
    & dotnet @common @properties -o $appPublish
    if ($LASTEXITCODE) { throw "Program build failed ($LASTEXITCODE)." }
    $program = Join-Path $appPublish 'R3E-ZH-Tool.exe'
    $installer = Join-Path $buildRoot $installerName
    $extraSize = [math]::Ceiling((Get-Item -LiteralPath $program).Length / 1KB)
    & $makensis '/V2' "/DINSTALL_ID=$installId" "/DPRODUCT_VERSION=$productVersion" `
        "/DOUTPUT_FILE=$installer" "/DAPP_ICON=$appIcon" "/DPAYLOAD_FILE=$program" `
        "/DEXTRA_SIZE_KB=$extraSize" $installerScript
    if ($LASTEXITCODE) { throw "NSIS installer build failed ($LASTEXITCODE)." }
    Copy-Item -LiteralPath $program -Destination (Join-Path $OutputDirectory 'R3E-ZH-Tool.exe') -Force
    Copy-Item -LiteralPath $installer -Destination (Join-Path $OutputDirectory $installerName) -Force
    if ($official) {
        # Dual-file Python updaters require this header even though translations are embedded.
        $marker = Join-Path $OutputDirectory 'zh-translations.csv'
        $header = [Text.Encoding]::ASCII.GetBytes("key,zh`n")
        if (Test-Path -LiteralPath $marker) {
            if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($marker)) -ne [Convert]::ToBase64String($header)) {
                throw 'Output contains a non-marker CSV. Use a clean release directory.'
            }
        }
        if ($legacyUpgrade -eq 'true') { [IO.File]::WriteAllBytes($marker, $header) }
        elseif (Test-Path -LiteralPath $marker) { Remove-Item -LiteralPath $marker }
    }
    Get-Item -LiteralPath (Join-Path $OutputDirectory 'R3E-ZH-Tool.exe'), (Join-Path $OutputDirectory $installerName)
}
finally {
    if (Test-Path -LiteralPath $buildRoot) { Remove-Item -LiteralPath $buildRoot -Recurse -Force }
}

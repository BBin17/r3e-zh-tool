[CmdletBinding()]
param([string] $CopyFrom, [switch] $Window)
$ErrorActionPreference = 'Stop'

function Invoke-DotnetCheck {
    & dotnet @args
    if ($LASTEXITCODE) { throw "dotnet $args failed ($LASTEXITCODE)" }
}

if ($CopyFrom) { $CopyFrom = (Resolve-Path -LiteralPath $CopyFrom).ProviderPath }
Push-Location $PSScriptRoot
try {
    Invoke-DotnetCheck build R3eZh.slnx -c Release
    & .\Tests\CheckCompatibility.ps1
    Invoke-DotnetCheck ReleaseTool\bin\Release\net10.0\ReleaseTool.dll self-test
    Invoke-DotnetCheck TranslationTool\bin\Release\net10.0\TranslationTool.dll self-test
    $tests = 'Tests\bin\Release\net10.0-windows\LocalizationChecks.dll'
    if ($CopyFrom) { Invoke-DotnetCheck $tests --copy-from $CopyFrom }
    else { Invoke-DotnetCheck $tests }
    if ($Window) { Invoke-DotnetCheck $tests --window }
}
finally { Pop-Location }

# Keep the REST stub local even when another test dot-sources this script.
& {
    $ErrorActionPreference = 'Stop'
    Set-StrictMode -Version Latest
    . (Join-Path (Split-Path -Parent $PSScriptRoot) 'Compatibility.ps1')

    function New-Release([string] $Tag, [switch] $Draft, [switch] $Prerelease, [switch] $Unpublished) {
        [pscustomobject] @{
            tag_name = $Tag
            draft = $Draft.IsPresent
            prerelease = $Prerelease.IsPresent
            published_at = if ($Unpublished) { $null } else { '2026-01-01T00:00:00Z' }
        }
    }

    function Invoke-RestMethod([string] $Uri, $Headers, [int] $TimeoutSec) {
        $fixture.Page++
        if ($fixture.Page -gt $fixture.ExpectedPages -or
            $Uri -notlike "*/releases?per_page=100&page=$($fixture.Page)") {
            throw "Unexpected release request $Uri"
        }
        # Preserve JSON array semantics even for empty and single-item pages.
        $rows = @($fixture.Releases | Select-Object -Skip (($fixture.Page - 1) * 100) -First 100)
        return ,$rows
    }

    function Assert-Compatibility([string] $Name, [version] $Target, [object[]] $Releases,
                                  [bool] $Expected, [int] $Pages = 1) {
        $fixture = @{ Releases = $Releases; Page = 0; ExpectedPages = $Pages }
        $actual = Test-LegacyPythonUpgrade $Target
        if ($actual -isnot [bool] -or $actual -ne $Expected -or $fixture.Page -ne $Pages) {
            throw "$Name expected $Expected in $Pages page(s), got $actual in $($fixture.Page)"
        }
        Write-Host "PASS $Name"
    }

    $seven = @(0..6 | ForEach-Object { New-Release "v0.4.$_" })
    $eight = $seven + (New-Release 'v0.4.7')
    Assert-Compatibility 'first release' '0.4.0' @() $true
    Assert-Compatibility 'eighth release' '0.4.7' $seven $true
    Assert-Compatibility 'ninth release' '0.4.8' $eight $false
    Assert-Compatibility 'rebuild eighth after later releases' '0.4.7' ($eight + (New-Release 'v0.5.0')) $true

    $excluded = @(
        New-Release 'v0.3.99'
        New-Release 'v0.4.7' -Draft
        New-Release 'v0.4.8' -Prerelease
        New-Release 'v0.4.9' -Unpublished
        New-Release 'v0.4.10-rc.1'
        New-Release 'v0.4.6'
    )
    Assert-Compatibility 'ignore drafts, prereleases, missing dates, malformed and duplicate tags' '0.6.0' ($seven + $excluded) $true
    $skipped = $seven + (New-Release 'v0.5.20')
    Assert-Compatibility 'count published versions across gaps' '0.6.0' $skipped $false

    $fullPage = $seven + (@(New-Release 'v0.3.99') * 93)
    Assert-Compatibility 'empty final page' '0.6.0' $fullPage $true 2
    Assert-Compatibility 'eighth prior release on page two' '0.6.0' ($fullPage + (New-Release 'v0.5.20')) $false 2
}

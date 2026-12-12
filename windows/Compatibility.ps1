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

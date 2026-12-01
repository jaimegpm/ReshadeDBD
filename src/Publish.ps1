[CmdletBinding()]
param([string]$Repository)

$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $sourceRepository = gh repo view --json nameWithOwner --jq '.nameWithOwner'
    if ($LASTEXITCODE -ne 0) { throw 'Sign in to GitHub CLI and configure the source repository.' }
    if (!$Repository) { $Repository = $sourceRepository }

    $build = Join-Path (Get-Location) 'build'
    $manifest = Join-Path $build 'releases.win.json'
    $release = (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).Assets | Where-Object Type -eq 'Full' | Select-Object -First 1
    if ($release.PackageId -ne 'ReshadeDBD.Desktop' -or $release.Version -notmatch '^\d+\.\d+\.\d+$' -or
        $release.FileName -ne "ReshadeDBD.Desktop-$($release.Version)-full.nupkg") { throw 'Invalid release manifest.' }
    $package = Join-Path $build $release.FileName
    $setup = Join-Path $build 'ReshadeDBD.Desktop-win-Setup.exe'
    if ((Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ne $release.SHA256) { throw 'The package checksum does not match the manifest.' }
    if (!(Get-AuthenticodeSignature -LiteralPath $setup).SignerCertificate) { throw 'The setup file needs a publisher signature.' }
    $tag = "v$($release.Version)"
    $target = @()
    if ($Repository -eq $sourceRepository) {
        $commit = git rev-parse HEAD
        if ($LASTEXITCODE -ne 0) { throw 'The source commit is unavailable.' }
        $target = @('--target', $commit)
    }
    & gh release create $tag $setup $package $manifest --repo $Repository @target --title "ReshadeDBD $($release.Version)" --notes 'Windows x64 setup and automatic update package.' --draft
    if ($LASTEXITCODE -ne 0) { throw 'Unable to create the release draft.' }
    & gh release edit $tag --repo $Repository --draft=false --latest
    if ($LASTEXITCODE -ne 0) { throw 'The uploaded draft still needs to be published.' }
}
finally {
    Pop-Location
}

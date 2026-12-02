[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $url = ([xml](Get-Content -Raw (Join-Path $PSScriptRoot 'Directory.Build.props'))).Project.PropertyGroup.RepositoryUrl
    $Repository = ([uri]$url).AbsolutePath.Trim('/')

    $build = Join-Path (Get-Location) 'build'
    $manifest = Join-Path $build 'releases.win.json'
    $release = (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).Assets | Where-Object Type -eq 'Full' | Select-Object -First 1
    if ($release.PackageId -ne 'ReshadeDBD.Desktop' -or $release.Version -notmatch '^\d+\.\d+\.\d+$' -or
        $release.FileName -ne "ReshadeDBD.Desktop-$($release.Version)-full.nupkg") { throw 'Invalid release manifest.' }
    $package = Join-Path $build $release.FileName
    $setup = Join-Path $build 'ReshadeDBD.Desktop-win-Setup.exe'
    $wizard = Join-Path $build 'ReshadeDBDInstaller.exe'
    if ((Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ne $release.SHA256) { throw 'The package checksum does not match the manifest.' }
    $publisher = (Get-AuthenticodeSignature -LiteralPath $setup).SignerCertificate
    if (!$publisher -or (Get-AuthenticodeSignature -LiteralPath $wizard).SignerCertificate.Thumbprint -ne $publisher.Thumbprint) { throw 'Both installers must have the same publisher signature.' }
    $tag = "v$($release.Version)"
    $commit = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'The source commit is unavailable.' }
    & gh release create $tag $wizard $setup $package $manifest --repo $Repository --target $commit --title "ReshadeDBD $($release.Version)" --notes 'Install on Windows with ReshadeDBDInstaller.exe. Existing installations can update from the library or Settings.' --draft
    if ($LASTEXITCODE -ne 0) { throw 'Unable to create the release draft.' }
    $assets = (gh release view $tag --repo $Repository --json assets | ConvertFrom-Json).assets
    foreach ($file in @($wizard,$setup,$package,$manifest)) {
        $remote = $assets | Where-Object name -eq (Split-Path -Leaf $file)
        if (!$remote -or $remote.digest -ne ('sha256:' + (Get-FileHash -LiteralPath $file).Hash)) { throw "The draft asset does not match $file." }
    }
    & gh release edit $tag --repo $Repository --draft=false --latest
    if ($LASTEXITCODE -ne 0) { throw 'The uploaded draft still needs to be published.' }
}
finally {
    Pop-Location
}

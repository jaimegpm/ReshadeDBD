[CmdletBinding()]
param(
    [string]$CertificateThumbprint,
    [switch]$Install
)
$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$build = Join-Path $repository 'build'
$work = Join-Path $env:LOCALAPPDATA ('ReshadeDBD.Dev\releases\' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $work 'publish'
$packages = Join-Path $work 'packages'
$version = ([xml](Get-Content -Raw (Join-Path $PSScriptRoot 'Directory.Build.props'))).Project.PropertyGroup.Version
$id = 'ReshadeDBD.Desktop'
$setup = "$id-win-Setup.exe"
$wizard = 'ReshadeDBDInstaller.exe'

function Invoke-Checked {
    param([string]$Program, [string[]]$Arguments)
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program exited with code $LASTEXITCODE." }
}

Push-Location $PSScriptRoot
try {
    Invoke-Checked dotnet @('tool','restore')
    Invoke-Checked dotnet @('run','--project','Checks/Checks.csproj','-c','Release')
    Invoke-Checked dotnet @('publish','ReshadeDBD/ReshadeDBD.csproj','-c','Release','-r','win-x64','--self-contained','true',
        '-p:PublishReadyToRun=false','-p:DebugType=None','-p:DebugSymbols=false','-o',$publish)
    # Ship the OCR runtime dependencies beside the application for clean Windows installations.
    $crt = [Environment]::SystemDirectory
    $locator = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $locator) {
        $vs = & $locator -latest -prerelease -products '*' -property installationPath
        if ($vs) {
            $redist = Get-ChildItem (Join-Path $vs 'VC\Redist\MSVC\*\x64\Microsoft.VC*.CRT') -Directory -ErrorAction SilentlyContinue |
                Sort-Object { [version]$_.Parent.Parent.Name } -Descending | Select-Object -First 1
            if ($redist) { $crt = $redist.FullName }
        }
    }
    foreach ($dll in @('msvcp140.dll','vcruntime140.dll','vcruntime140_1.dll')) {
        $source = Join-Path $crt $dll
        if (!(Test-Path -LiteralPath $source)) { throw 'Install the Microsoft Visual C++ x64 Redistributable before packaging.' }
        $signature = Get-AuthenticodeSignature -LiteralPath $source
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') { throw "Invalid Microsoft runtime signature on $dll." }
        Copy-Item -LiteralPath $source -Destination (Join-Path $publish $dll) -Force
    }
    $ocrConsole = Join-Path $publish 'tesseract.exe'
    if (Test-Path -LiteralPath $ocrConsole) { Remove-Item -LiteralPath $ocrConsole }
    if (!$CertificateThumbprint) {
        $subject = 'CN=ReshadeDBD Development'
        $certificate = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
            Where-Object { $_.Subject -eq $subject -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) } |
            Sort-Object NotAfter -Descending | Select-Object -First 1
        if (!$certificate) {
            $certificate = New-SelfSignedCertificate -Subject $subject -Type CodeSigningCert -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddYears(3)
        }
        $CertificateThumbprint = $certificate.Thumbprint
    }
    if ($CertificateThumbprint -notmatch '^[a-fA-F0-9]{40}$') { throw 'Invalid signing certificate thumbprint.' }
    $signing = "/fd SHA256 /sha1 $CertificateThumbprint"
    Invoke-Checked dotnet @('tool','run','vpk','--','pack','--packId',$id,'--packVersion',$version,'--packTitle','ReshadeDBD','--packAuthors','ReshadeDBD',
        '--packDir',$publish,'--outputDir',$packages,'--runtime','win-x64','--mainExe','ReshadeDBD.exe','--noPortable','--delta','None',
        '--shortcuts','StartMenuRoot','--icon',(Join-Path $PSScriptRoot 'ReshadeDBD\Theme\Brand\ReshadeDBD.ico'),'--splashProgressColor','#3a83f7','--signParams',$signing,'--signExclude','\.dll$')
    $installer = Join-Path $packages $setup
    $bootstrap = Join-Path $packages $wizard
    & (Join-Path $PSScriptRoot 'Installer\Build.ps1') -Work $work -Output $bootstrap -Version $version -Thumbprint $CertificateThumbprint
    foreach ($signed in @($installer,$bootstrap)) {
        if ((Get-AuthenticodeSignature -LiteralPath $signed).SignerCertificate.Thumbprint -ne $CertificateThumbprint) { throw 'An installer signature does not match the requested publisher.' }
    }
    New-Item -ItemType Directory -Force -Path $build | Out-Null
    $package = "$id-$version-full.nupkg"
    $manifest = Join-Path $build 'releases.win.json'
    $previousPackage = $null
    if (Test-Path -LiteralPath $manifest) {
        $prior = (Get-Content -Raw -LiteralPath $manifest | ConvertFrom-Json).Assets | Where-Object Type -eq 'Full' | Select-Object -First 1
        if ($prior -and $prior.Version -ne $version -and $prior.Version -match '^\d+\.\d+\.\d+$' -and $prior.FileName -eq "$id-$($prior.Version)-full.nupkg") {
            $rollback = Join-Path $env:LOCALAPPDATA "ReshadeDBD.Dev\rollback\$($prior.Version)"
            New-Item -ItemType Directory -Force -Path $rollback | Out-Null
            foreach ($artifact in @($setup, $prior.FileName, 'releases.win.json')) {
                Copy-Item -LiteralPath (Join-Path $build $artifact) -Destination (Join-Path $rollback $artifact) -Force
            }
            if (Test-Path -LiteralPath (Join-Path $build $wizard)) { Copy-Item -LiteralPath (Join-Path $build $wizard) -Destination $rollback -Force }
            $previousPackage = Join-Path $build $prior.FileName
        }
    }
    foreach ($artifact in @($setup,$wizard,$package,'releases.win.json')) {
        Copy-Item -LiteralPath (Join-Path $packages $artifact) -Destination (Join-Path $build $artifact) -Force
    }
    if ($previousPackage) { Remove-Item -LiteralPath $previousPackage }
    if ($Install) {
        $location = (Get-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$id" -ErrorAction SilentlyContinue).InstallLocation
        if (!$location) { $location = Join-Path $env:LOCALAPPDATA $id }
        $installed = Join-Path $location 'current\ReshadeDBD.exe'
        & (Join-Path $work 'download\ReleaseDownload.exe') install $location (Join-Path $build $setup)
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $installed)) { throw 'Windows setup did not complete.' }
        $actual = (Get-Item -LiteralPath $installed).VersionInfo.ProductVersion -split '[+]'
        if ($actual[0] -ne $version) { throw "Expected $version, found $($actual[0])." }
        Start-Process -FilePath $installed
    }
    Write-Output "ReshadeDBD $version is available in $build."
}
finally {
    Pop-Location
    $releaseRoot = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'ReshadeDBD.Dev\releases')) + '\'
    if ([IO.Path]::GetFullPath($work).StartsWith($releaseRoot,[StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $work)) {
        Remove-Item -LiteralPath $work -Recurse
    }
}

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Work,
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Thumbprint
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$brand = Join-Path $root 'ReshadeDBD\Theme\Brand'
$helper = Join-Path $Work 'download'
$tools = Join-Path $env:LOCALAPPDATA 'ReshadeDBD.Dev\tools'
$compiler = Join-Path $tools 'nsis-3.13\makensis.exe'

if (!(Test-Path -LiteralPath $compiler)) {
    $archive = Join-Path $Work 'nsis-3.13.zip'
    & curl.exe -fsSL --retry 2 -o $archive 'https://downloads.sourceforge.net/project/nsis/NSIS%203/3.13/nsis-3.13.zip'
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash $archive).Hash -ne 'BA63DFFC4410EE89193E1CB5A41989991BD77C61068DA17E3156D136B7B0B3D8') {
        throw 'Unable to verify the NSIS compiler download.'
    }
    [IO.Directory]::CreateDirectory($tools) | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $tools)
}

& dotnet publish (Join-Path $PSScriptRoot 'Download\Download.csproj') -c Release -o $helper -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Unable to build the installer download helper.' }
Add-Type -AssemblyName System.Drawing
$mark = [Drawing.Image]::FromFile((Join-Path $brand 'Emblem.png'))
function Write-WizardImage([string]$Name, [int]$Width, [int]$Height, [int]$Size, [Drawing.Color]$Background) {
    $bitmap = [Drawing.Bitmap]::new($Width, $Height, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $canvas = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $canvas.Clear($Background)
        $canvas.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $canvas.DrawImage($mark, [int](($Width - $Size) / 2), [int](($Height - $Size) / 2), $Size, $Size)
        $bitmap.Save((Join-Path $Work $Name), [Drawing.Imaging.ImageFormat]::Bmp)
    }
    finally { $canvas.Dispose(); $bitmap.Dispose() }
}
try {
    Write-WizardImage 'header.bmp' 150 57 53 ([Drawing.Color]::White)
    Write-WizardImage 'finish.bmp' 164 314 128 ([Drawing.Color]::FromArgb(24, 26, 30))
}
finally { $mark.Dispose() }

& $compiler /V2 "/DOUTPUT=$Output" "/DVERSION=$Version" "/DBRAND_ICON=$brand\ReshadeDBD.ico" "/DHEADER_BITMAP=$Work\header.bmp" "/DFINISH_BITMAP=$Work\finish.bmp" "/DHELPER=$helper\ReleaseDownload.exe" (Join-Path $PSScriptRoot 'Installer.nsi')
if ($LASTEXITCODE -ne 0) { throw 'Unable to build the Windows wizard.' }
$kits = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots').KitsRoot10
$sign = Get-ChildItem (Join-Path $kits 'bin\*\x64\signtool.exe') | Where-Object { $_.Directory.Parent.Name -as [version] } |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if (!$sign) { throw 'Install the Windows SDK signing tools to sign the installer.' }
& $sign.FullName sign /fd SHA256 /sha1 $Thumbprint $Output
if ($LASTEXITCODE -ne 0) { throw 'Unable to sign the Windows wizard.' }

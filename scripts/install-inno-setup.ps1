# Installs a fixed, hash-verified Inno Setup on a CI runner and returns the path to ISCC.exe.
# To update: change the version and copy the SHA-256 shown on https://github.com/jrsoftware/issrc/releases
[CmdletBinding()]
param([string]$InstallDir = (Join-Path ([IO.Path]::GetTempPath()) 'FrameShift-InnoSetup'))

$ErrorActionPreference = 'Stop'
$version = '6.7.4'
$sha256 = 'a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c'

$iscc = Join-Path $InstallDir 'ISCC.exe'
if (!(Test-Path -LiteralPath $iscc)) {
    $setup = Join-Path ([IO.Path]::GetTempPath()) "innosetup-$version.exe"
    $url = "https://github.com/jrsoftware/issrc/releases/download/is-$($version.Replace('.', '_'))/innosetup-$version.exe"
    Invoke-WebRequest -Uri $url -OutFile $setup -UseBasicParsing
    $actual = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
    if ($actual -ne $sha256) { throw "Inno Setup $version hash mismatch: expected $sha256, got $actual." }

    $process = Start-Process -FilePath $setup -Wait -PassThru -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CURRENTUSER', '/NOICONS', "/DIR=`"$InstallDir`""
    if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $iscc)) { throw "Inno Setup install failed (code $($process.ExitCode))." }
}
$iscc

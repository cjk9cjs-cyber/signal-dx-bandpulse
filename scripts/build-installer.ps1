$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
Set-Location $root
& (Join-Path $PSScriptRoot 'build-windows.ps1')
$csproj = Get-Content (Join-Path $root 'src\BandPulse.App\BandPulse.App.csproj') -Raw
if ($csproj -notmatch '<Version>([^<]+)</Version>') { throw 'Version was not found in BandPulse.App.csproj.' }
$version = $Matches[1].Trim()
$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:LocalAppData\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 was not found.' }
& $iscc "/DMyAppVersion=$version" (Join-Path $root 'installer\BandPulse.iss')
$setup = Join-Path $root "artifacts\installer\BandPulse-$version-Setup.exe"
if (-not (Test-Path $setup)) { throw "Expected installer $setup" }
$hash = (Get-FileHash -Algorithm SHA256 $setup).Hash.ToLowerInvariant()
$sums = Join-Path $root 'artifacts\installer\SHA256SUMS.txt'
"$hash  BandPulse-$version-Setup.exe" | Set-Content -Path $sums -Encoding ascii
Write-Host "Installer $setup"
Write-Host "SHA256 $hash"

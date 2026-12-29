$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
Set-Location $root
$out = Join-Path $root 'artifacts\publish\linux-x64'
dotnet publish (Join-Path $root 'src\BandPulse.App\BandPulse.App.csproj') -c Release -r linux-x64 --self-contained true -o $out
Write-Host "Published $out"

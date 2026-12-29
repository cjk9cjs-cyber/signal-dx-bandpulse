#Requires -Version 5.1
<#
.SYNOPSIS
  Convert docs/HOWTO.md into docs/BandPulse-HOWTO.pdf with Edge headless print.

.EXAMPLE
  .\scripts\build-howto-pdf.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$md = Join-Path $root 'docs\HOWTO.md'
$pdf = Join-Path $root 'docs\BandPulse-HOWTO.pdf'
$html = Join-Path $env:TEMP ("BandPulse-HOWTO-{0}.html" -f [guid]::NewGuid().ToString('N'))

if (-not (Test-Path -LiteralPath $md)) {
    throw "Missing $md"
}

$edge = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
    "${env:ProgramFiles}\Microsoft\Edge\Application\msedge.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) {
    throw "Microsoft Edge not found (needed for headless PDF print)."
}

function Convert-Inline([string]$text) {
    $encoded = [System.Net.WebUtility]::HtmlEncode($text)
    $encoded = [regex]::Replace($encoded, '\*\*(.+?)\*\*', '<strong>$1</strong>')
    $encoded = [regex]::Replace($encoded, '`([^`]+)`', '<code>$1</code>')
    return $encoded
}

$lines = Get-Content -LiteralPath $md -Encoding UTF8
$body = New-Object System.Text.StringBuilder
$inList = $false
$inTable = $false
foreach ($line in $lines) {
    if ($line -match '^\|') {
        if ($inList) { [void]$body.AppendLine('</ul>'); $inList = $false }
        $cells = $line.Trim('|').Split('|') | ForEach-Object { $_.Trim() }
        if (($cells | Where-Object { $_ -notmatch '^:?-+:?$' }).Count -eq 0) { continue }
        if (-not $inTable) {
            [void]$body.AppendLine('<table>')
            $inTable = $true
            [void]$body.AppendLine('<tr>' + (($cells | ForEach-Object { '<th>' + (Convert-Inline $_) + '</th>' }) -join '') + '</tr>')
        }
        else {
            [void]$body.AppendLine('<tr>' + (($cells | ForEach-Object { '<td>' + (Convert-Inline $_) + '</td>' }) -join '') + '</tr>')
        }
        continue
    }
    if ($inTable) { [void]$body.AppendLine('</table>'); $inTable = $false }

    if ($line -match '^### (.+)$') {
        if ($inList) { [void]$body.AppendLine('</ul>'); $inList = $false }
        [void]$body.AppendLine('<h3>' + (Convert-Inline $Matches[1]) + '</h3>')
    }
    elseif ($line -match '^## (.+)$') {
        if ($inList) { [void]$body.AppendLine('</ul>'); $inList = $false }
        [void]$body.AppendLine('<h2>' + (Convert-Inline $Matches[1]) + '</h2>')
    }
    elseif ($line -match '^# (.+)$') {
        if ($inList) { [void]$body.AppendLine('</ul>'); $inList = $false }
        [void]$body.AppendLine('<h1>' + (Convert-Inline $Matches[1]) + '</h1>')
    }
    elseif ($line -match '^\s*[-*] (.+)$' -or $line -match '^\s*\d+\. (.+)$') {
        if (-not $inList) { [void]$body.AppendLine('<ul>'); $inList = $true }
        $item = if ($line -match '^\s*(?:[-*]|\d+\.) (.+)$') { $Matches[1] } else { $line }
        [void]$body.AppendLine('<li>' + (Convert-Inline $item) + '</li>')
    }
    elseif ([string]::IsNullOrWhiteSpace($line)) {
        if ($inList) { [void]$body.AppendLine('</ul>'); $inList = $false }
    }
    else {
        if ($inList) { [void]$body.AppendLine('</ul>'); $inList = $false }
        [void]$body.AppendLine('<p>' + (Convert-Inline $line) + '</p>')
    }
}
if ($inList) { [void]$body.AppendLine('</ul>') }
if ($inTable) { [void]$body.AppendLine('</table>') }

$doc = @"
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8"/>
<title>Signal DX BandPulse — How to use</title>
<style>
  @page { margin: 18mm 16mm; }
  body {
    font-family: "Segoe UI", Calibri, Arial, sans-serif;
    font-size: 11pt;
    line-height: 1.45;
    color: #1a1a1a;
    max-width: 900px;
    margin: 0 auto;
  }
  h1 { font-size: 22pt; color: #0b5cab; border-bottom: 2px solid #0b5cab; padding-bottom: 6px; }
  h2 { font-size: 16pt; color: #0b5cab; margin-top: 1.4em; }
  h3 { font-size: 13pt; color: #244; margin-top: 1.1em; }
  code { font-family: Consolas, "Courier New", monospace; font-size: 9.5pt; }
  table { border-collapse: collapse; width: 100%; margin: 0.8em 0; font-size: 10pt; }
  th, td { border: 1px solid #ccc; padding: 6px 8px; text-align: left; vertical-align: top; }
  th { background: #e8eef5; }
</style>
</head>
<body>
$($body.ToString())
</body>
</html>
"@

$utf8 = New-Object System.Text.UTF8Encoding $false
[System.IO.File]::WriteAllText($html, $doc, $utf8)

$htmlUri = ([Uri]$html).AbsoluteUri
if (Test-Path -LiteralPath $pdf) {
    Remove-Item -LiteralPath $pdf -Force
}

Write-Host "Printing PDF with Edge…"
& $edge --headless --disable-gpu --no-pdf-header-footer --print-to-pdf="$pdf" $htmlUri

$deadline = (Get-Date).AddSeconds(20)
do {
    if ((Test-Path -LiteralPath $pdf) -and (Get-Item -LiteralPath $pdf).Length -ge 1000) { break }
    Start-Sleep -Milliseconds 400
} while ((Get-Date) -lt $deadline)

Remove-Item -LiteralPath $html -Force -ErrorAction SilentlyContinue

if (-not (Test-Path -LiteralPath $pdf) -or (Get-Item -LiteralPath $pdf).Length -lt 1000) {
    throw "PDF was not created at $pdf"
}

Write-Host "Wrote $pdf ($([math]::Round((Get-Item -LiteralPath $pdf).Length / 1KB, 1)) KB)"
return $pdf

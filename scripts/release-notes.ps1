# Prints the notes for one version from CHANGELOG.md. Fails when there are none, so that no release goes out without them.
param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$text = Get-Content "$PSScriptRoot/../CHANGELOG.md" -Raw -Encoding utf8
$match = [regex]::Match($text, "(?ms)^## $([regex]::Escape($Version))\b[^\n]*\n(.*?)(?=^## |\z)")
$notes = $match.Groups[1].Value.Trim()
if (-not $notes) { throw "CHANGELOG.md has no notes for version $Version." }
$notes

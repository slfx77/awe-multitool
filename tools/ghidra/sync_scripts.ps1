# Copies every Ghidra post-script under tools/ghidra/*/scripts/ into the user's ghidra_scripts
# directory, where analyzeHeadless -postScript looks for them. run_import.ps1 calls this before
# importing; run it by hand after editing a .java script so the next headless run sees the change.
$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$dest = Join-Path $env:USERPROFILE "ghidra_scripts"
New-Item -ItemType Directory -Force -Path $dest | Out-Null

$sources = Get-ChildItem -Path $scriptDir -Recurse -Filter *.java |
    Where-Object { $_.FullName -like "*\scripts\*" }

foreach ($src in $sources) {
    Copy-Item -Path $src.FullName -Destination $dest -Force
    Write-Host "synced $($src.Name)"
}

if (-not $sources) {
    Write-Host "no post-scripts found under $scriptDir"
}

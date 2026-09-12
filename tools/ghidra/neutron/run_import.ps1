# Convenience wrapper: imports the Jimmy Neutron binaries into the Neutron project through the
# generalised tools/ghidra/run_import.ps1. New work should call that script directly with its own
# -Project / -Build / -Target; this only preserves the familiar Jimmy-specific entry point.
param(
    [switch]$ExeOnly,
    [switch]$DllOnly,
    [switch]$Pristine
)

$ErrorActionPreference = "Stop"

if ($ExeOnly -and $DllOnly) {
    throw "Use only one of -ExeOnly or -DllOnly."
}

$build = "Jimmy Neutron Boy Genius (2001-10-2, PC - Final)"

$targets = @()
if (-not $DllOnly) { $targets += "Neutron.exe", "NeutronSW.exe" }
if (-not $ExeOnly) { $targets += "OMT2.dll" }

$runImport = Join-Path (Split-Path -Parent $PSScriptRoot) "run_import.ps1"
& $runImport -Project Neutron -Build $build -Target $targets -Pristine:$Pristine

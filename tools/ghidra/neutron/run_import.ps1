param(
    [switch]$ExeOnly,
    [switch]$DllOnly,
    [switch]$Pristine,
    [switch]$SkipScriptSync
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir "..\..\..")).Path
$outputDir = Join-Path $scriptDir "output"
$projectDir = Join-Path $outputDir "ghidra_project"
$projectName = "Neutron"
$syncScript = Join-Path $scriptDir "sync_scripts.ps1"

$gameDir = Join-Path $repoRoot "Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1"
$backupDir = Join-Path $repoRoot "Sample\Backups"

$ghidraHome = if ($env:GHIDRA_HOME) { $env:GHIDRA_HOME } else { "C:\tools\ghidra_12.0.2_PUBLIC" }
$analyzeHeadless = Join-Path $ghidraHome "support\analyzeHeadless.bat"

if (-not (Test-Path $analyzeHeadless)) {
    throw "analyzeHeadless.bat not found at '$analyzeHeadless'. Set GHIDRA_HOME to your Ghidra installation."
}

if ($ExeOnly -and $DllOnly) {
    throw "Use only one of -ExeOnly or -DllOnly."
}

if (-not $SkipScriptSync -and (Test-Path $syncScript)) {
    & $syncScript
}

# The shipped executables carry the disc-check patch (docs/re/cd-check.md). -Pristine
# imports Sample/Backups/*.orig instead, so decompiled output matches the original
# instruction bytes. The DLL is identical either way and is always taken from the game
# directory unless a backup exists.
function Resolve-Target([string]$name) {
    if ($Pristine) {
        $orig = Join-Path $backupDir ($name + ".orig")
        if (Test-Path $orig) { return (Resolve-Path $orig).Path }
    }
    $inGame = Join-Path $gameDir $name
    if (-not (Test-Path $inGame)) {
        throw "'$name' not found at '$inGame'. The game corpus must be present under Sample/."
    }
    return (Resolve-Path $inGame).Path
}

$targets = @()

if (-not $DllOnly) {
    $targets += @{ Name = "Neutron.exe";   Path = (Resolve-Target "Neutron.exe") }
    $targets += @{ Name = "NeutronSW.exe"; Path = (Resolve-Target "NeutronSW.exe") }
}

if (-not $ExeOnly) {
    $targets += @{ Name = "OMT2.dll"; Path = (Resolve-Target "OMT2.dll") }
}

New-Item -ItemType Directory -Force -Path $outputDir, $projectDir | Out-Null

Write-Host "=============================================="
Write-Host "Jimmy Neutron - Ghidra headless import"
Write-Host "=============================================="
Write-Host "Ghidra:  $ghidraHome"
Write-Host "Project: $projectDir"
Write-Host "Source:  $(if ($Pristine) { 'Sample/Backups (pristine)' } else { 'Sample/Builds (as installed)' })"
Write-Host ""

foreach ($target in $targets) {
    $logPath = Join-Path $outputDir ("import_" + $target.Name + ".log")
    $stdoutPath = $logPath + ".stdout"
    $stderrPath = $logPath + ".stderr"

    Write-Host "Importing and analyzing $($target.Name)..."
    Write-Host "Input: $($target.Path)"
    Write-Host "Log:   $logPath"
    Write-Host ""

    # analyzeHeadless.bat misbehaves when started directly from PowerShell, so go
    # through cmd.exe /c call and let the batch file set up its own environment.
    $cmdCommand = "call `"$analyzeHeadless`" `"$projectDir`" `"$projectName`" -import `"$($target.Path)`" -overwrite -analysisTimeoutPerFile 1800"
    $cmdArgs = @("/c", $cmdCommand)

    $process = Start-Process `
        -FilePath "cmd.exe" `
        -ArgumentList $cmdArgs `
        -Wait `
        -PassThru `
        -NoNewWindow `
        -RedirectStandardOutput $stdoutPath `
        -RedirectStandardError $stderrPath

    @(
        if (Test-Path $stdoutPath) { Get-Content $stdoutPath }
        if (Test-Path $stderrPath) { Get-Content $stderrPath }
    ) | Set-Content $logPath

    if (Test-Path $logPath) {
        Get-Content $logPath
    }

    Remove-Item $stdoutPath, $stderrPath -ErrorAction SilentlyContinue

    if ($process.ExitCode -ne 0) {
        throw "Ghidra import failed for $($target.Name). See $logPath."
    }

    Write-Host ""
}

Write-Host "Done."
Write-Host "Open the project in Ghidra:"
Write-Host "  $projectDir\$projectName.gpr"

# Headless Ghidra import + analysis for any AWE engine binary.
#
# Reverse-engineering for interoperability: the AWE Multitool reads these 20-year-old games'
# proprietary asset formats, and the decompiled engine is the reference for record layouts the
# files themselves do not state. Analysis is read-only; nothing here modifies a game binary.
#
#   .\run_import.ps1 -Project Neutron -Build "The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)" -Target Neutron2.exe
#   .\run_import.ps1 -Project Gen3    -Build "The SpongeBob SquarePants Movie (2004-9-3, PC - Final)" -Target sb4.exe
#
# Targets from different builds go into one project by calling this once per build with the same
# -Project; Ghidra locks the .gpr, so same-project imports must run in sequence, not in parallel.
param(
    [Parameter(Mandatory = $true)][string]$Project,
    [Parameter(Mandatory = $true)][string]$Build,
    [Parameter(Mandatory = $true)][string[]]$Target,
    [string]$ProjectDir,
    [switch]$Pristine,
    [switch]$SkipScriptSync
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir "..\..")).Path
$syncScript = Join-Path $scriptDir "sync_scripts.ps1"

if (-not $ProjectDir) {
    $ProjectDir = Join-Path $scriptDir (Join-Path $Project.ToLowerInvariant() "output\ghidra_project")
}
$outputDir = Split-Path -Parent $ProjectDir

$gameDir = Join-Path $repoRoot "Sample\Builds\$Build\DATA1"
$backupDir = Join-Path $repoRoot "Sample\Backups"

$ghidraHome = if ($env:GHIDRA_HOME) { $env:GHIDRA_HOME } else { "C:\tools\ghidra_12.0.2_PUBLIC" }
$analyzeHeadless = Join-Path $ghidraHome "support\analyzeHeadless.bat"

if (-not (Test-Path $analyzeHeadless)) {
    throw "analyzeHeadless.bat not found at '$analyzeHeadless'. Set GHIDRA_HOME to your Ghidra installation."
}
if (-not (Test-Path $gameDir)) {
    throw "Build payload not found at '$gameDir'. The staged corpus must be present under Sample/."
}

if (-not $SkipScriptSync -and (Test-Path $syncScript)) {
    & $syncScript
}

# The shipped executables may carry the disc-check patch (docs/re/cd-check.md). -Pristine imports
# Sample/Backups/<name>.orig instead, so decompiled output reflects the original instruction bytes.
function Resolve-Target([string]$name) {
    if ($Pristine) {
        $orig = Join-Path $backupDir ($name + ".orig")
        if (Test-Path $orig) { return (Resolve-Path $orig).Path }
    }
    $inGame = Join-Path $gameDir $name
    if (-not (Test-Path $inGame)) {
        throw "'$name' not found at '$inGame'."
    }
    return (Resolve-Path $inGame).Path
}

New-Item -ItemType Directory -Force -Path $ProjectDir | Out-Null

Write-Host "=============================================="
Write-Host "AWE - Ghidra headless import"
Write-Host "=============================================="
Write-Host "Ghidra:  $ghidraHome"
Write-Host "Project: $ProjectDir ($Project)"
Write-Host "Build:   $Build"
Write-Host "Source:  $(if ($Pristine) { 'Sample/Backups (pristine)' } else { 'Sample/Builds (as installed)' })"
Write-Host ""

foreach ($name in $Target) {
    $path = Resolve-Target $name

    # analyzeHeadless.bat parses its arguments through cmd `if` blocks that break on the spaces and
    # parentheses in a build directory name ("(2004-9-3, PC - Final)" -> ") was unexpected"). Stage
    # the binary in a paren-free temp directory under its real filename, so the imported program
    # keeps the name later -process runs expect, and import from there.
    $stageDir = Join-Path $env:TEMP ("awe_ghidra_" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
    $staged = Join-Path $stageDir $name
    Copy-Item -LiteralPath $path -Destination $staged -Force

    $logPath = Join-Path $outputDir ("import_" + $name + ".log")
    $stdoutPath = $logPath + ".stdout"
    $stderrPath = $logPath + ".stderr"

    Write-Host "Importing and analyzing $name..."
    Write-Host "Input: $path"
    Write-Host "Log:   $logPath"
    Write-Host ""

    # analyzeHeadless.bat misbehaves when started directly from PowerShell, so it runs through
    # cmd.exe and sets up its own environment. The invocation is written to a temporary .cmd file
    # rather than passed as a /c string: the build paths contain spaces and parentheses, and cmd
    # reading a quoted line from a file treats them literally, where Start-Process re-quoting an
    # argument array mangles the parens into grouping operators ("was unexpected at this time").
    $runner = Join-Path $env:TEMP ("ghidra_run_" + [guid]::NewGuid().ToString('N') + ".cmd")
    Set-Content -Path $runner -Encoding ASCII -Value @(
        "@echo off",
        "call `"$analyzeHeadless`" `"$ProjectDir`" `"$Project`" -import `"$staged`" -overwrite -analysisTimeoutPerFile 1800"
    )

    $process = Start-Process `
        -FilePath "cmd.exe" `
        -ArgumentList @("/c", "`"$runner`"") `
        -Wait -PassThru -NoNewWindow `
        -RedirectStandardOutput $stdoutPath `
        -RedirectStandardError $stderrPath

    Remove-Item $runner -ErrorAction SilentlyContinue
    Remove-Item $stageDir -Recurse -Force -ErrorAction SilentlyContinue

    @(
        if (Test-Path $stdoutPath) { Get-Content $stdoutPath }
        if (Test-Path $stderrPath) { Get-Content $stderrPath }
    ) | Set-Content $logPath
    Remove-Item $stdoutPath, $stderrPath -ErrorAction SilentlyContinue

    if (Test-Path $logPath) {
        Get-Content $logPath
    }

    if ($process.ExitCode -ne 0) {
        throw "Ghidra import failed for $name. See $logPath."
    }
    Write-Host ""
}

Write-Host "Done. Open the project:"
Write-Host "  $ProjectDir\$Project.gpr"

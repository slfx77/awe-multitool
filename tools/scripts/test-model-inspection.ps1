<#
.SYNOPSIS
Runs model-inspection regressions under the portable application's JSON runtime policy.
.DESCRIPTION
Uses the already-built application's runtime configuration so reflection-enabled
test-host defaults cannot hide failures in inspection metadata. Build the portable
application and tests first. No source, output payload or runtime configuration is
modified; the maintained Shared build coordinator owns admission and exclusion.
.PARAMETER Configuration
The existing application and test build configuration, normally Release.
#>
[CmdletBinding()]
param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskRuntimeConfig = Join-Path $taskRoot "src/AweMultitool/bin/$Configuration/net10.0/AweMultitool.runtimeconfig.json"
$taskTestAssembly = Join-Path $taskRoot "tests/AweMultitool.Tests/bin/$Configuration/net10.0/AweMultitool.Tests.dll"
Import-Module (Join-Path $taskRoot 'shared/Multitool.Shared/tools/scripts/Multitool.Build.psm1') -Force
$taskLease = $null
try {
    $taskLease = Enter-MultitoolBuildSlot -RepoRoot $taskRoot -MinFreeGB 4 -TimeoutSeconds 120
    foreach ($taskPath in @($taskRuntimeConfig, $taskTestAssembly)) {
        if (-not (Test-Path -LiteralPath $taskPath -PathType Leaf)) {
            throw "Build the portable application and tests before running inspection regressions: $taskPath"
        }
    }
    $taskConfig = Get-Content -LiteralPath $taskRuntimeConfig -Raw | ConvertFrom-Json
    if ($taskConfig.runtimeOptions.configProperties.'System.Text.Json.JsonSerializer.IsReflectionEnabledByDefault' -cne $false) {
        throw 'The portable application must disable implicit JSON reflection for this regression run.'
    }
    $taskFilters = @(
        '*Gr2TextureInspectionTests*', '*Gr2MaterialInspectionTests*',
        '*Gr2InspectionPreparationTests*', '*Gr2ModelInspectionTests*', '*Gr2JointNameMetadataTests*',
        '*ModelDumpCommandTests*', '*ModelDumpWorkflowTests*', '*ModelSourceDumpJobTests*'
    )
    & dotnet exec --runtimeconfig $taskRuntimeConfig $taskTestAssembly --explicit off --parallel none --filter-class @taskFilters
    $taskExit = $LASTEXITCODE
} finally {
    if ($null -ne $taskLease) { Exit-MultitoolBuildSlot -Lease $taskLease }
}
exit $taskExit

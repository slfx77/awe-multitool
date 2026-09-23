param(
    [string]$Executable = (Join-Path $PSScriptRoot '../../src/AweMultitool/bin/Release/net10.0-windows10.0.26100.0/win-x64/AweMultitool.exe'),
    [string]$Folder
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$exePath = (Resolve-Path -LiteralPath $Executable).Path
$launch = @{ FilePath = $exePath; PassThru = $true; WindowStyle = 'Hidden' }
if ($Folder) {
    $folderPath = (Resolve-Path -LiteralPath $Folder).Path
    if (-not (Test-Path -LiteralPath $folderPath -PathType Container)) { throw 'Folder must be a directory.' }
    $launch.ArgumentList = '"' + $folderPath + '"'
}
$process = Start-Process @launch
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        Start-Sleep -Milliseconds 200
        $process.Refresh()
        if ($process.HasExited) { throw "GUI exited during startup: $($process.ExitCode)" }
    } until ($process.MainWindowHandle -ne 0 -or [DateTime]::UtcNow -ge $deadline)
    if ($process.MainWindowHandle -eq 0) { throw 'No GUI window appeared.' }
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    function Find-ById([string]$id) {
        $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
        return $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    }
    function Invoke-Button($button) {
        if ($null -eq $button) { throw 'Expected button was absent.' }
        $invoke = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $invoke.Invoke()
        Start-Sleep -Milliseconds 250
    }
    function Find-ButtonByName([string]$name) {
        $condition = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $name),
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Button))
        return $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    }
    do {
        $open = Find-ById 'Explore.OpenFolder'
        if ($null -ne $open) { break }
        Start-Sleep -Milliseconds 200
    } until ([DateTime]::UtcNow -ge $deadline)
    if ($null -eq $open) { throw 'Shared source header was absent.' }
    foreach ($view in @('maps', 'assets', 'data', 'assets', 'maps', 'data')) {
        $button = Find-ById "Explore.$view"
        Invoke-Button $button
        if ($button.Current.IsEnabled) { throw "The $view view did not become selected." }
        Write-Output "Selected Explore.$view"
    }
    Invoke-Button (Find-ById 'Explore.assets')
    Invoke-Button (Find-ButtonByName 'Meshes')
    Invoke-Button (Find-ById 'Explore.data')
    Invoke-Button (Find-ById 'Explore.assets')
    $meshes = Find-ButtonByName 'Meshes'
    if ($null -eq $meshes -or $meshes.Current.IsEnabled) { throw 'Assets did not retain the Meshes pane.' }
    Write-Output 'Assets retained Meshes after navigating away and back.'
    Invoke-Button (Find-ButtonByName 'Audio')
    Invoke-Button (Find-ButtonByName 'Textures')
    Invoke-Button (Find-ById 'Explore.maps')
    Invoke-Button (Find-ButtonByName '2D scenes')
    Invoke-Button (Find-ButtonByName 'Walk grids')
    Invoke-Button (Find-ById 'Explore.data')
    Write-Output 'Visited all seven native panes.'
    $sourceButtons = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $open.Current.Name))
    if ($sourceButtons.Count -ne 1) { throw "Expected one source picker, found $($sourceButtons.Count)." }
    if ($Folder) {
        $refresh = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, 'Refresh'))
        if ($null -eq $refresh -or -not $refresh.Current.IsEnabled) { throw 'Startup folder was not published.' }
        Invoke-Button $refresh
        Write-Output 'Startup folder opened and refreshed.'
    }
    $errors = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)) | Where-Object { $_.Current.Name -like 'Error:*' }
    if ($errors) { throw ($errors | ForEach-Object { $_.Current.Name } | Out-String) }
    Write-Output 'Explore startup/navigation smoke passed.'
}
finally {
    $process.Refresh()
    if (-not $process.HasExited) {
        $null = $process.CloseMainWindow()
        if (-not $process.WaitForExit(5000)) { Stop-Process -Id $process.Id -Force }
    }
    $process.Dispose()
}

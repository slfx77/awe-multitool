param(
    [Parameter(Mandatory)][string]$Folder,
    [string]$Scene = 'BM_Front',
    [string]$Executable = (Join-Path $PSScriptRoot '../../src/AweMultitool/bin/Release/net10.0-windows10.0.26100.0/win-x64/AweMultitool.exe'),
    [string]$Screenshot
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$exePath = (Resolve-Path -LiteralPath $Executable).Path
$folderPath = (Resolve-Path -LiteralPath $Folder).Path
$process = Start-Process -FilePath $exePath -ArgumentList ('"' + $folderPath + '"') -WindowStyle Hidden -PassThru
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        Start-Sleep -Milliseconds 200
        $process.Refresh()
        if ($process.HasExited) { throw "GUI exited: $($process.ExitCode)" }
    } until ($process.MainWindowHandle -ne 0 -or [DateTime]::UtcNow -ge $deadline)
    if ($process.MainWindowHandle -eq 0) { throw 'No GUI window appeared.' }
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    function Find-Id([string]$id) {
        return $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id))
    }
    function Find-Name($parent, [string]$name) {
        return $parent.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $name))
    }
    function Invoke-Control($control) {
        if ($null -eq $control) { throw 'Expected control is absent.' }
        $control.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 150
    }
    function Select-Control($control) {
        while ($null -ne $control) {
            if ($control.GetCurrentPropertyValue([System.Windows.Automation.AutomationElement]::IsSelectionItemPatternAvailableProperty)) {
                $control.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                return
            }
            $control = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($control)
        }
        throw 'No selectable item ancestor exists.'
    }
    do {
        $data = Find-Id 'Explore.data'
        if ($null -ne $data) { break }
        Start-Sleep -Milliseconds 200
    } until ([DateTime]::UtcNow -ge $deadline)
    if ($data.Current.IsEnabled) { Invoke-Control $data }
    do {
        $files = Find-Id 'FileList'
        $table = if ($files) { Find-Name $files $Scene }
        if ($table) { break }
        Start-Sleep -Milliseconds 200
    } until ([DateTime]::UtcNow -ge $deadline)
    if (-not $table) { throw "The fixture table $Scene is absent." }
    Select-Control $table
    Start-Sleep -Milliseconds 200
    $items = (Find-Id 'ItemList').FindAll([System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem))
    if ($items.Count -lt 3) { throw 'Expected the header and at least two source dialogue lines.' }
    Select-Control $items[1]
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        Start-Sleep -Milliseconds 100
        $status = Find-Id 'Dialogue.AudioStatus'
    } until (($status -and $status.Current.Name -like 'Matched:*') -or [DateTime]::UtcNow -ge $deadline)
    if (-not $status -or $status.Current.Name -notlike 'Matched:*') { throw "First row did not resolve uniquely: $($status.Current.Name)" }
    Invoke-Control (Find-Id 'Dialogue.Play')
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        Start-Sleep -Milliseconds 100
        $progress = Find-Id 'DialogueProgress'
        $position = if ($progress) { $progress.Current.Name } else { '' }
    } until ($position -match '^00:0[1-9] / 00:0[1-9]' -or [DateTime]::UtcNow -ge $deadline)
    if ($position -notmatch '^00:0[1-9] / 00:0[1-9]') { throw "Media timeline did not advance: $position" }
    Write-Output "Unique original voice resolved and platform playback advanced: $position"
    if ($Screenshot) {
        Add-Type -AssemblyName System.Drawing
        $bounds = $window.Current.BoundingRectangle
        $bitmap = [System.Drawing.Bitmap]::new([int]$bounds.Width, [int]$bounds.Height)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.CopyFromScreen([int]$bounds.X, [int]$bounds.Y, 0, 0, $bitmap.Size)
            $bitmap.Save([IO.Path]::GetFullPath($Screenshot), [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally { $graphics.Dispose(); $bitmap.Dispose() }
    }
    Select-Control $items[2]
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    do {
        Start-Sleep -Milliseconds 100
        $status = Find-Id 'Dialogue.AudioStatus'
    } until (($status -and $status.Current.Name -like 'Missing:*') -or [DateTime]::UtcNow -ge $deadline)
    if (-not $status -or $status.Current.Name -notlike 'Missing:*') { throw 'The unprovided second voice was not reported missing.' }
    if ((Find-Id 'Dialogue.Play').Current.IsEnabled) { throw 'A missing voice can be played.' }
    Write-Output 'Changing rows stopped playback; missing voice remains explicitly unavailable.'
    Invoke-Control (Find-Name $window 'Refresh')
    Start-Sleep -Milliseconds 400
    $play = Find-Id 'Dialogue.Play'
    if ($play -and -not $play.Current.IsOffscreen -and $play.Current.IsEnabled) { throw 'Refresh retained stale playable dialogue.' }
    Write-Output 'Source refresh cleared dialogue preview and selection.'
}
finally {
    $process.Refresh()
    if (-not $process.HasExited) {
        $null = $process.CloseMainWindow()
        if (-not $process.WaitForExit(5000)) { Stop-Process -Id $process.Id -Force }
    }
    $process.Dispose()
}

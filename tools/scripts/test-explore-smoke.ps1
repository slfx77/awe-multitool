<#
.SYNOPSIS
Checks the launched AWE window through UI Automation, without keyboard or mouse input.
.DESCRIPTION
Without ActorModel, retains the Explore navigation smoke. ActorModel is the exact
source-relative original BFBB SB_Model.GR2 path under Folder. That optional journey
requires the English UI, a resizable window of at least 1920x1080, source-default
and explicit outfit4 selection, main-viewer source-default/bind-pose roundtrip,
concise thumbnail identity, native animation play/pause, and source refresh. It proves
prepared clip state/retention and advancing/paused playback position, not rendered
pixels or a persistent cache hit.
No screenshots are taken: the existing desktop screenshot helper is not window-only.
.PARAMETER AnimationBrowser
Optionally selects the original in-source SB_Idle1 clip, then verifies that the
proven model-only SB_Model rejection preserves the clip, outfit and export state.
Requires ActorModel and its exact retained original identity; uses UIA only.
.PARAMETER OutfitTransaction
Optionally locks the known original outfit1 for read-only exclusive access while
outfit4 remains displayed. Its real sharing-violation rejection must preserve the
actor, clip, paused playback, camera mode and prepared export. The handle is always
released before successful outfit1 retry and outfit4 restoration; no input bytes change.
Requires the exact original ActorModel and existing outfit1/outfit4 source files.
.PARAMETER ReviewSeconds
Optional review pause (0-60 seconds), after refresh/reselection and inspector
collapse, or after failure. Prints the owned PID and HWND for window-only inspection.
.EXAMPLE
./test-explore-smoke.ps1 -Folder 'C:/games/BFBB/DATA1' -ActorModel 'Models/People/sb/SB_Model.GR2' -ReviewSeconds 30
#>
param(
    [string]$Executable = (Join-Path $PSScriptRoot '../../src/AweMultitool/bin/Release/net10.0-windows10.0.26100.0/win-x64/AweMultitool.exe'),
    [string]$Folder,
    [string]$ActorModel,
    [switch]$AnimationBrowser,
    [switch]$OutfitTransaction,
    [ValidateRange(0, 60)][int]$ReviewSeconds = 0
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$exePath = (Resolve-Path -LiteralPath $Executable).Path
# This explicitly requested GUI test needs a visible owned window; only its shell harness is hidden.
$launch = @{ FilePath = $exePath; PassThru = $true; WindowStyle = 'Normal' }
if ($Folder) {
    $folderPath = (Resolve-Path -LiteralPath $Folder).Path
    if (-not (Test-Path -LiteralPath $folderPath -PathType Container)) { throw 'Folder must be a directory.' }
    $launch.ArgumentList = '"' + $folderPath + '"'
}
if ($ActorModel) {
    if (-not $Folder -or [IO.Path]::IsPathRooted($ActorModel)) {
        throw 'ActorModel requires Folder and an exact source-relative BFBB SB_Model.GR2 path.'
    }
    $actorPath = [IO.Path]::GetFullPath($ActorModel, $folderPath)
    $relative = [IO.Path]::GetRelativePath($folderPath, $actorPath)
    if ($relative -eq '..' -or $relative.StartsWith('..' + [IO.Path]::DirectorySeparatorChar) -or
        [IO.Path]::IsPathRooted($relative) -or [IO.Path]::GetFileName($actorPath) -ine 'SB_Model.GR2') {
        throw 'ActorModel must select SB_Model.GR2 inside Folder.'
    }
    $outfitPath = Join-Path ([IO.Path]::GetDirectoryName($actorPath)) 'outfit4_Model.GR2'
    foreach ($inputPath in @($actorPath, $outfitPath)) {
        if (-not (Test-Path -LiteralPath $inputPath -PathType Leaf)) { throw "Missing actor input: $inputPath" }
    }
    $outfitLabel = [IO.Path]::GetRelativePath($folderPath, $outfitPath)
}
elseif ($ReviewSeconds) { throw 'ReviewSeconds requires ActorModel.' }
if ($AnimationBrowser -or $OutfitTransaction) {
    if (-not $ActorModel -or $ActorModel.Replace('\', '/') -ine 'Models/People/sb/SB_Model.GR2') {
        throw 'AnimationBrowser and OutfitTransaction require the exact Models/People/sb/SB_Model.GR2 actor under its DATA1 folder.'
    }
    # Retained base-rig.json binds this original to a counted zero embedded-clip declaration.
    $expectedModelHash = '27fccfd74e8c26097cf6c3b9a87bc06108760a1de6f9c3ddfe47823b99b3bf65'
    if ((Get-FileHash -LiteralPath $actorPath -Algorithm SHA256).Hash -ine $expectedModelHash) {
        throw 'The transactional appearance checks require the retained original SB_Model.GR2.'
    }
    if (-not (Test-Path -LiteralPath (Join-Path ([IO.Path]::GetDirectoryName($actorPath)) 'SB_Idle1.GR2') -PathType Leaf)) {
        throw 'Missing original SB_Idle1.GR2 beside the selected actor.'
    }
}
if ($OutfitTransaction) {
    $transactionOutfitPath = Join-Path ([IO.Path]::GetDirectoryName($actorPath)) 'outfit1_Model.GR2'
    if (-not (Test-Path -LiteralPath $transactionOutfitPath -PathType Leaf)) {
        throw 'OutfitTransaction requires the original source-default outfit1_Model.GR2.'
    }
    $transactionOutfitLabel = [IO.Path]::GetRelativePath($folderPath, $transactionOutfitPath)
}
$process = Start-Process @launch
$window = $null
$failure = $null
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
        if ($button.Current.ProcessId -ne $process.Id) { throw 'Refusing UIA action outside the launched process.' }
        $invoke = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $invoke.Invoke()
        Start-Sleep -Milliseconds 250
    }
    function Wait-Navigation([string]$stage, [scriptblock]$probe) {
        Write-Host "Stage: $stage"
        $navigationDeadline = [DateTime]::UtcNow.AddSeconds(10)
        do {
            $process.Refresh()
            if ($process.HasExited) { throw "Owned process exited during $stage." }
            try {
                $value = & $probe
                if ($value) { return $value }
            }
            catch [System.Windows.Automation.ElementNotAvailableException] { }
            Start-Sleep -Milliseconds 100
        } while ([DateTime]::UtcNow -lt $navigationDeadline)
        throw "UIA navigation timed out during $stage."
    }
    function Get-NavigationItem([string]$id) {
        return Wait-Navigation $id {
            $item = Find-ById $id
            if ($item -and $item.Current.ProcessId -eq $process.Id -and -not $item.Current.IsOffscreen) { return $item }
        }
    }
    function Set-ApplicationNavigation([bool]$expanded) {
        # The current WinUI template supplies TogglePaneButton. Keep navigation open
        # during route changes; compact mode hides its child route peers.
        $toggle = Get-NavigationItem 'TogglePaneButton'
        $isExpanded = {
            $item = Find-ById 'Navigation.Explore'
            $item -and -not $item.Current.IsOffscreen -and
                $item.Current.BoundingRectangle.Width -gt $toggle.Current.BoundingRectangle.Width + 8
        }
        if ([bool](& $isExpanded) -ne $expanded) { Invoke-Button $toggle }
        $null = Wait-Navigation "application navigation expanded=$expanded" {
            [bool](& $isExpanded) -eq $expanded
        }
    }
    function Expand-NavigationItem([string]$id) {
        $item = Get-NavigationItem $id
        $expand = $item.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        if ($expand.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) {
            $expand.Expand()
        }
    }
    function Select-ExploreRoute([string]$id, [string]$ExpectedSelection = $id, [string]$ExpectedContent) {
        $retainedModels = $id -eq 'Explore.assets' -and $ExpectedSelection -eq 'Explore.assets.Models' -and
            $ExpectedContent -eq 'Models.Workspace'
        if ($ExpectedSelection -ne $id -and -not $retainedModels) {
            throw 'Only the retained Models route permits parent selection, with Models.Workspace visible.'
        }
        Set-ApplicationNavigation $true
        Expand-NavigationItem 'Navigation.Explore'
        $segments = $id.Split('.')
        if ($segments.Count -gt 2) { Expand-NavigationItem ($segments[0] + '.' + $segments[1]) }
        $item = Get-NavigationItem $id
        $selection = $null
        $invoke = $null
        if ($item.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$selection)) {
            $selection.Select()
        }
        elseif ($item.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$invoke)) {
            $invoke.Invoke()
        }
        else { throw "Navigation route has neither SelectionItem nor Invoke: $id" }
        $expectedSegments = $ExpectedSelection.Split('.')
        if ($expectedSegments.Count -gt 2) {
            Expand-NavigationItem ($expectedSegments[0] + '.' + $expectedSegments[1])
        }
        $null = Wait-Navigation "selected route $ExpectedSelection" {
            $selectionMatches = $false
            # ExploreShell accepts either the current parent or the retained child as global selection.
            # A parent selection alone cannot prove that its previous child content was restored.
            $candidateIds = if ($retainedModels) { @($ExpectedSelection, $id) } else { @($id) }
            foreach ($candidateId in $candidateIds) {
                $selected = Find-ById $candidateId
                $pattern = $null
                if ($selected -and $selected.Current.ProcessId -eq $process.Id -and -not $selected.Current.IsOffscreen -and
                    $selected.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern) -and
                    $pattern.Current.IsSelected) { $selectionMatches = $true }
            }
            if (-not $selectionMatches) { return }
            if ($ExpectedContent) {
                $content = Find-ById $ExpectedContent
                if (-not ($content -and $content.Current.ProcessId -eq $process.Id -and -not $content.Current.IsOffscreen)) { return }
            }
            $true
        }
    }
    do {
        $open = Find-ById 'Explore.OpenFolder'
        if ($null -ne $open) { break }
        Start-Sleep -Milliseconds 200
    } until ([DateTime]::UtcNow -ge $deadline)
    if ($null -eq $open) { throw 'Shared source header was absent.' }
    if (-not $ActorModel) {
        foreach ($route in @('Explore.maps.Levels', 'Explore.assets.Textures', 'Explore.data',
            'Explore.assets.Textures', 'Explore.maps.Levels', 'Explore.data')) {
            Select-ExploreRoute $route
            Write-Output "Selected $route"
        }
        Select-ExploreRoute 'Explore.assets.Models'
        Select-ExploreRoute 'Explore.data'
        Select-ExploreRoute 'Explore.assets' -ExpectedSelection 'Explore.assets.Models' -ExpectedContent 'Models.Workspace'
        Write-Output 'Assets retained Models after navigating away and back.'
        foreach ($route in @('Explore.assets.Audio', 'Explore.assets.Textures', 'Explore.maps.Levels',
            'Explore.maps.Scenes', 'Explore.maps.Gen4', 'Explore.data')) {
            Select-ExploreRoute $route
        }
        Write-Output 'Visited all seven native panes.'
        $sourceButtons = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $open.Current.Name))
        if ($sourceButtons.Count -ne 1) { throw "Expected one source picker, found $($sourceButtons.Count)." }
        if ($Folder) {
            $refresh = Find-ById 'Explore.Refresh'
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
    else {
        $journeyDeadline = [DateTime]::UtcNow.AddSeconds(180)
        function Wait-ActorState([string]$stage, [scriptblock]$probe) {
            Write-Host "Stage: $stage"
            # Poll only the owned process; stale peers during replacement are retried.
            do {
                $process.Refresh()
                if ($process.HasExited) { throw "Actor journey exited during $stage ($($process.ExitCode))." }
                try {
                    $value = & $probe
                    if ($value) { return $value }
                }
                catch [System.Windows.Automation.ElementNotAvailableException] { }
                Start-Sleep -Milliseconds 150
            } while ([DateTime]::UtcNow -lt $journeyDeadline)
            throw "Actor journey timed out during $stage."
        }
        function Find-ActorId([string]$id, [switch]$IncludePopups) {
            $condition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
            $roots = @($window)
            if ($IncludePopups) {
                $owned = [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
                $roots += @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                    [System.Windows.Automation.TreeScope]::Children, $owned))
            }
            foreach ($root in $roots) {
                foreach ($element in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)) {
                    if ($element.Current.ProcessId -eq $process.Id -and -not $element.Current.IsOffscreen) { return $element }
                }
            }
        }
        function Set-ActorBrowserView([string]$id) {
            $button = Wait-ActorState "browser view $id" { Find-ActorId $id }
            if ($button.Current.ProcessId -ne $process.Id) {
                throw 'Refusing browser-view action outside the launched process.'
            }
            $invoke = $null
            $toggle = $null
            if (-not $button.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$toggle)) {
                throw "Browser view has no observable toggle state: $id"
            }
            if ($button.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$invoke)) {
                $invoke.Invoke()
            }
            elseif ($toggle.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) {
                $toggle.Toggle()
            }
            $null = Wait-ActorState "selected browser view $id" {
                $current = Find-ActorId $id
                $current -and $current.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq
                    [System.Windows.Automation.ToggleState]::On
            }
        }
        function Select-ActorItem($item) {
            if ($null -eq $item -or $item.Current.ProcessId -ne $process.Id) {
                throw 'Expected a selectable item in the launched process.'
            }
            $selection = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
            $selection.Select()
        }
        function Set-ActorInspector([bool]$expanded) {
            $wanted = if ($expanded) { 'Models.InspectorPanel.Collapse' } else { 'Models.InspectorPanel.Expand' }
            $action = if ($expanded) { 'Models.InspectorPanel.Expand' } else { 'Models.InspectorPanel.Collapse' }
            if (-not (Find-ActorId $wanted)) { Invoke-Button (Find-ActorId $action) }
            $null = Wait-ActorState "inspector expanded=$expanded" { Find-ActorId $wanted }
        }
        function Get-ActorBrowser {
            # Models overrides the shared ItemsView ID to ModelList (including
            # current thumbnail mode); retain the shared Gallery ID as a fallback.
            $browser = Find-ActorId 'ModelList'
            if ($null -eq $browser) { $browser = Find-ActorId 'Gallery' }
            return $browser
        }
        function Get-ActorRow {
            $gallery = Get-ActorBrowser
            if ($null -eq $gallery) { return }
            $condition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, 'SB_Model')
            foreach ($item in $gallery.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)) {
                $selection = $null
                if ($item.Current.ProcessId -eq $process.Id -and -not $item.Current.IsOffscreen -and
                    $item.Current.HelpText.IndexOf($actorPath, [StringComparison]::OrdinalIgnoreCase) -ge 0 -and
                    $item.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$selection)) {
                    return $item
                }
            }
        }
        function Select-ActorRow {
            $search = Wait-ActorState 'model search' { Find-ActorId 'Browser.Search' }
            $search.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('SB_Model')
            $row = Wait-ActorState 'exact original model row' { Get-ActorRow }
            Select-ActorItem $row
            $null = Wait-ActorState 'selected native preview controls' {
                $row = Get-ActorRow
                $viewport = Find-ActorId 'Models.Native.Viewport'
                $frame = Find-ActorId 'SceneCamera.Frame'
                $row -and $viewport -and $frame -and $frame.Current.IsEnabled -and
                    $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
            }
        }
        function Wait-ActorTileIdentity {
            return Wait-ActorState 'concise thumbnail identity' {
                $row = Get-ActorRow
                if ($row -and $row.Current.HelpText -eq $actorPath) { return $row.Current.HelpText }
            }
        }
        function Wait-ActorMainPose([bool]$sourceDefault) {
            $choice = if ($sourceDefault) { 'Source default' } else { 'Bind pose' }
            return Wait-ActorState "main viewer $choice with actual prepared clip count" {
                $combo = Find-ActorId 'AnimationCombo'
                $details = Find-ActorId 'Models.Details'
                $viewport = Find-ActorId 'Models.Native.Viewport'
                $frame = Find-ActorId 'SceneCamera.Frame'
                if (-not ($combo -and $details -and $viewport -and $frame -and $frame.Current.IsEnabled)) { return }
                $selected = $combo.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                if ($selected.Count -ne 1 -or $selected[0].Current.Name -ne $choice) { return }
                $names = @($details.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                    [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
                        $_.Current.ProcessId -eq $process.Id -and -not $_.Current.IsOffscreen
                    } | ForEach-Object { $_.Current.Name })
                $animation = @($names | Where-Object { $_ -like 'Animation: *' } | Select-Object -Unique)
                if ($animation.Count -ne 1) { return }
                $expectedClips = if ($sourceDefault) { 'Clips: 1' } else { 'Clips: 0' }
                $staleClips = if ($sourceDefault) { 'Clips: 0' } else { 'Clips: 1' }
                if ($names -notcontains $expectedClips -or $names -contains $staleClips) { return }
                $nativeClips = Find-ActorId 'SceneAnimation.Clip'
                if ($sourceDefault) {
                    if ($animation[0] -ne 'Animation: SB_Idle1.GR2' -or -not $nativeClips) { return }
                    $nativeSelection = $nativeClips.GetCurrentPattern(
                        [System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                    if ($nativeSelection.Count -ne 1 -or $nativeSelection[0].Current.Name -ne 'SB_Idle1.GR2') { return }
                }
                elseif ($animation[0] -ne 'Animation: Bind pose' -or $nativeClips) { return }
                $row = Get-ActorRow
                if (-not ($row -and $row.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected)) { return }
                [pscustomobject]@{ Animation = $animation[0]; Clips = $expectedClips; NativeClip = if ($sourceDefault) { $nativeSelection[0].Current.Name } else { $null } }
            }
        }
        function Select-ActorAnimation([bool]$sourceDefault) {
            $combo = Wait-ActorState 'animation selector' { Find-ActorId 'AnimationCombo' }
            $expand = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
            $expand.Expand()
            # For the exact BFBB initial actor, PopulateAnimations places source default then bind pose.
            $optionId = if ($sourceDefault) { 'Models.Animation.Option.0' } else { 'Models.Animation.Option.1' }
            $expectedName = if ($sourceDefault) { 'Source default' } else { 'Bind pose' }
            $item = Wait-ActorState "animation option $expectedName" { Find-ActorId $optionId -IncludePopups }
            if ($item.Current.Name -ne $expectedName) { throw "Unexpected animation option: $($item.Current.Name)" }
            Select-ActorItem $item
            $expand.Collapse()
            $pose = Wait-ActorMainPose $sourceDefault
            Write-Output "Main viewer: $($pose.Animation); $($pose.Clips)."
        }
        function Get-ActorPlayback($captured = $null) {
            if ($captured) {
                $button = $captured.Button
                $position = $captured.PositionControl
                $range = $captured.Range
                try {
                    foreach ($control in @($button, $position, $captured.LoopControl)) {
                        $controlCurrent = $control.Current
                        if ($controlCurrent.ProcessId -ne $process.Id -or -not $controlCurrent.IsEnabled -or $controlCurrent.IsOffscreen) {
                            throw 'Captured playback controls are no longer enabled and visible in the owned process.'
                        }
                    }
                    $buttonId = $button.GetRuntimeId() -join ','
                    $positionId = $position.GetRuntimeId() -join ','
                    if ($buttonId -ne $captured.ButtonRuntimeId -or $positionId -ne $captured.PositionRuntimeId -or
                        ($captured.LoopControl.GetRuntimeId() -join ',') -ne $captured.LoopRuntimeId) {
                        throw 'Captured playback controls were replaced during the playback check.'
                    }
                    if ($captured.LoopPattern.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) {
                        throw 'Native animation loop changed during the playback check.'
                    }
                    $action = $button.Current.Name
                    $current = $range.Current
                }
                catch [System.Windows.Automation.ElementNotAvailableException] {
                    throw [InvalidOperationException]::new('Captured playback controls became stale during the playback check.', $_.Exception)
                }
                if ($current.Minimum -ne $captured.Minimum -or $current.Maximum -ne $captured.Maximum) {
                    throw 'Native animation range changed during the playback check.'
                }
            }
            else {
                $errorText = Find-ActorId 'SceneAnimation.Playback.Error'
                if ($errorText) { throw "Native animation failed: $($errorText.Current.Name)" }
                $button = Find-ActorId 'SceneAnimation.Playback.PlayPause'
                $position = Find-ActorId 'SceneAnimation.Playback.Position'
                if (-not ($button -and $position -and $button.Current.IsEnabled -and $position.Current.IsEnabled)) { return }
                $range = $null
                if (-not $position.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$range)) {
                    throw 'Native animation position has no UIA RangeValue pattern.'
                }
                $action = $button.Current.Name
                $current = $range.Current
                $buttonId = $button.GetRuntimeId() -join ','
                $positionId = $position.GetRuntimeId() -join ','
            }
            if (-not [double]::IsFinite($current.Value) -or -not [double]::IsFinite($current.Minimum) -or
                -not [double]::IsFinite($current.Maximum) -or $current.Maximum -le $current.Minimum -or
                $current.Value -lt $current.Minimum -or $current.Value -gt $current.Maximum) {
                throw 'Native animation position has an invalid range or value.'
            }
            [pscustomobject]@{
                Button = $button; Action = $action; Position = $current.Value
                Minimum = $current.Minimum; Maximum = $current.Maximum; PositionControl = $position; Range = $range
                ButtonRuntimeId = $buttonId; PositionRuntimeId = $positionId
            }
        }
        function Set-ActorPlaybackLoop([System.Windows.Automation.ToggleState]$expected) {
            $button = Wait-Navigation 'native animation loop control' {
                $current = Find-ActorId 'SceneAnimation.Loop'
                if ($current -and $current.Current.IsEnabled) { return $current }
            }
            if ($button.Current.ProcessId -ne $process.Id) { throw 'Refusing loop action outside the launched process.' }
            $toggle = $null
            if (-not $button.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$toggle)) {
                throw 'Native animation loop control has no UIA Toggle pattern.'
            }
            if ($toggle.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Indeterminate) {
                throw 'Native animation loop control has an indeterminate state.'
            }
            if ($toggle.Current.ToggleState -ne $expected) {
                $invoke = $null
                if ($button.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$invoke)) {
                    $invoke.Invoke()
                }
                else { $toggle.Toggle() }
            }
            $null = Wait-Navigation "native animation loop $expected" {
                $current = Find-ActorId 'SceneAnimation.Loop'
                $current -and $current.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq $expected
            }
        }
        function Test-ActorPlayback {
            $initial = Wait-Navigation 'native animation ready to play' {
                $state = Get-ActorPlayback
                if ($state -and $state.Action -eq 'Play') { return $state }
            }
            $loop = Wait-Navigation 'native animation original loop state' { Find-ActorId 'SceneAnimation.Loop' }
            $originalLoop = $loop.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
            if ($originalLoop -eq [System.Windows.Automation.ToggleState]::Indeterminate) {
                throw 'Native animation loop control has an indeterminate state.'
            }
            $tolerance = ($initial.Maximum - $initial.Minimum) / 10000
            $observed = @{ Last = $initial; Available = $true; Samples = 0 }
            $playbackFailure = $null
            $paused = $null
            try {
                # Short clips must keep playing while UIA observes two actual advancing samples.
                Set-ActorPlaybackLoop ([System.Windows.Automation.ToggleState]::On)
                $reset = Wait-Navigation 'native animation paused after setting loop' {
                    $state = Get-ActorPlayback
                    if ($state -and $state.Action -eq 'Play' -and $state.Minimum -eq $initial.Minimum -and
                        $state.Maximum -eq $initial.Maximum -and [Math]::Abs($state.Position - $initial.Position) -le $tolerance) { return $state }
                }
                if ($reset.PositionControl.Current.ProcessId -ne $process.Id -or $reset.Range.Current.IsReadOnly) {
                    throw 'Native animation position is not an owned writable UIA range.'
                }
                $reset.Range.SetValue($reset.Minimum)
                $before = Wait-Navigation 'native animation at clip start' {
                    $state = Get-ActorPlayback
                    if ($state -and $state.Action -eq 'Play' -and $state.Minimum -eq $initial.Minimum -and
                        $state.Maximum -eq $initial.Maximum -and [Math]::Abs($state.Position - $initial.Minimum) -le $tolerance) { return $state }
                }
                # Retain only this unchanged playback phase's controls; polling must not scan the full model tree.
                $loop = Find-ActorId 'SceneAnimation.Loop'
                if (-not $loop) { throw 'Native animation loop control disappeared before playback.' }
                $before | Add-Member -NotePropertyMembers @{
                    LoopControl = $loop
                    LoopPattern = $loop.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
                    LoopRuntimeId = $loop.GetRuntimeId() -join ','
                }
                Write-Host ("Native playback before Play: action={0}; position={1:R}; range={2:R}..{3:R}; loop=On (original={4})." -f
                    $before.Action, $before.Position, $before.Minimum, $before.Maximum, $originalLoop)
                $observed.Last = $before
                Invoke-Button $before.Button
                $advanced = Wait-Navigation 'native animation position advances while playing' {
                    $state = Get-ActorPlayback $before
                    $observed.Available = $null -ne $state
                    if ($state) { $observed.Last = $state; $observed.Samples++ }
                    if ($state -and $state.Action -eq 'Pause' -and
                        $state.Position -gt $before.Position + $tolerance) { return $state }
                }
                # A second advancing sample rules out a one-time position update on Play.
                $advancedAgain = Wait-Navigation 'native animation position continues advancing' {
                    $state = Get-ActorPlayback $before
                    $observed.Available = $null -ne $state
                    if ($state) { $observed.Last = $state; $observed.Samples++ }
                    $delta = $state.Position - $advanced.Position
                    # The retained loop control is still On; a lower distinct sample crossed the clip boundary.
                    if ($delta -lt -$tolerance) { $delta += $before.Maximum - $before.Minimum }
                    if ($state.Action -eq 'Pause' -and $delta -gt $tolerance) { return $state }
                }
                Invoke-Button $advancedAgain.Button
                $null = Wait-Navigation 'native animation paused' {
                    $state = Get-ActorPlayback $before
                    $state -and $state.Action -eq 'Play'
                }
                # Allow a queued presentation update to settle before measuring the held position.
                Start-Sleep -Milliseconds 250
                $paused = Get-ActorPlayback $before
                if (-not $paused -or $paused.Action -ne 'Play' -or $paused.Position -ge $paused.Maximum - $tolerance) {
                    throw 'Native animation did not pause before the end of its clip.'
                }
                $stableUntil = [DateTime]::UtcNow.AddMilliseconds(750)
                do {
                    Start-Sleep -Milliseconds 100
                    $process.Refresh()
                    if ($process.HasExited) { throw 'Owned process exited while checking paused animation.' }
                    $state = Get-ActorPlayback $before
                    if (-not $state -or $state.Action -ne 'Play' -or $state.Minimum -ne $before.Minimum -or
                        $state.Maximum -ne $before.Maximum -or [Math]::Abs($state.Position - $paused.Position) -gt $tolerance) {
                        throw 'Native animation position changed while paused.'
                    }
                } while ([DateTime]::UtcNow -lt $stableUntil)
            }
            catch {
                $playbackFailure = $_
                $last = $observed.Last
                Write-Host ("Native playback last observation: available={0}; samples={1}; action={2}; position={3:R}; range={4:R}..{5:R}." -f
                    $observed.Available, $observed.Samples, $last.Action, $last.Position, $last.Minimum, $last.Maximum)
                try {
                    $errorText = Find-ActorId 'SceneAnimation.Playback.Error'
                    if ($errorText) { Write-Host "Native animation failure: $($errorText.Current.Name)" }
                }
                catch { Write-Host "Could not inspect native animation error: $($_.Exception.Message)" }
                throw
            }
            finally {
                try { Set-ActorPlaybackLoop $originalLoop }
                catch {
                    if ($playbackFailure) { Write-Host "Could not restore native animation loop state: $($_.Exception.Message)" }
                    else { throw }
                }
            }
            $null = Wait-Navigation 'native animation paused position after loop restoration' {
                $state = Get-ActorPlayback
                $state -and $state.Action -eq 'Play' -and $state.Minimum -eq $before.Minimum -and
                    $state.Maximum -eq $before.Maximum -and [Math]::Abs($state.Position - $paused.Position) -le $tolerance
            }
            $null = Wait-ActorMainPose $true
            Write-Output ("Native animation play/pause passed: position {0:F3} -> {1:F3} -> {2:F3}; paused at {3:F3} for at least 750 ms (UIA range {4}..{5})." -f
                $before.Position, $advanced.Position, $advancedAgain.Position, $paused.Position, $before.Minimum, $before.Maximum)
        }
        function Get-VisibleOutfitOptions {
            $owned = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
            $items = [System.Windows.Automation.AndCondition]::new($owned,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::ListItem))
            foreach ($root in @($window) + @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children, $owned))) {
                foreach ($item in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $items)) {
                    if (-not $item.Current.IsOffscreen -and ($item.Current.AutomationId -eq 'Models.Outfit.None' -or
                        $item.Current.AutomationId.StartsWith('Models.Outfit.Option.'))) { $item }
                }
            }
        }
        function Find-ActorOutfitOption($combo, [bool]$sourceDefault, [string]$requestedLabel = $outfitLabel) {
            Write-Host 'Stage: locating virtualized outfit option (at most 10 scroll pages)'
            $visible = @(Wait-ActorState 'owned outfit popup items' { Get-VisibleOutfitOptions })
            for ($page = 0; $page -le 10; $page++) {
                foreach ($item in $visible) {
                    if (($sourceDefault -and $item.Current.AutomationId -eq 'Models.Outfit.None') -or
                        (-not $sourceDefault -and $item.Current.Name -eq $requestedLabel)) { return $item }
                }
                # Raw ancestors of a proven outfit option locate its popup's own
                # virtualizing/scroll container, never an unrelated browser scroller.
                $containers = @($combo)
                $parent = $visible[0]
                for ($depth = 0; $depth -lt 20 -and $null -ne $parent; $depth++) {
                    $parent = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($parent)
                    if ($null -eq $parent -or $parent.Current.ProcessId -ne $process.Id) { break }
                    $containers += $parent
                    if ([System.Windows.Automation.Automation]::Compare($parent, $window)) { break }
                }
                $scroll = $null
                $scrollOwner = $null
                foreach ($container in $containers) {
                    if ($container.Current.ProcessId -ne $process.Id) { throw 'Outfit container left the owned process.' }
                    $itemContainer = $null
                    if ($container.TryGetCurrentPattern([System.Windows.Automation.ItemContainerPattern]::Pattern, [ref]$itemContainer)) {
                        try {
                            $property = if ($sourceDefault) { [System.Windows.Automation.AutomationElement]::AutomationIdProperty }
                                else { [System.Windows.Automation.AutomationElement]::NameProperty }
                            $value = if ($sourceDefault) { 'Models.Outfit.None' } else { $requestedLabel }
                            $candidate = $itemContainer.FindItemByProperty($null, $property, $value)
                            if ($candidate -and $candidate.Current.ProcessId -eq $process.Id) {
                                $virtual = $null
                                if ($candidate.TryGetCurrentPattern([System.Windows.Automation.VirtualizedItemPattern]::Pattern, [ref]$virtual)) {
                                    $virtual.Realize()
                                }
                                $scrollItem = $null
                                if ($candidate.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$scrollItem)) {
                                    $scrollItem.ScrollIntoView()
                                }
                                if (-not $candidate.Current.IsOffscreen -and
                                    (($sourceDefault -and $candidate.Current.AutomationId -eq 'Models.Outfit.None') -or
                                    (-not $sourceDefault -and $candidate.Current.Name -eq $requestedLabel -and
                                        $candidate.Current.AutomationId.StartsWith('Models.Outfit.Option.')))) { return $candidate }
                            }
                        }
                        catch [System.Windows.Automation.ElementNotAvailableException] { }
                        catch [InvalidOperationException] { }
                        catch [ArgumentException] { }
                    }
                    $candidateScroll = $null
                    if ($null -eq $scroll -and $container.TryGetCurrentPattern(
                        [System.Windows.Automation.ScrollPattern]::Pattern, [ref]$candidateScroll) -and
                        $candidateScroll.Current.VerticallyScrollable) {
                        $scroll = $candidateScroll
                        $scrollOwner = $container
                    }
                }
                if ($page -eq 10 -or [DateTime]::UtcNow -ge $journeyDeadline) { break }
                if ($null -eq $scroll -or $scrollOwner.Current.ProcessId -ne $process.Id) {
                    throw 'Owned outfit popup has no usable virtual-item or scrolling pattern.'
                }
                $amount = if ($sourceDefault) { [System.Windows.Automation.ScrollAmount]::LargeDecrement }
                    else { [System.Windows.Automation.ScrollAmount]::LargeIncrement }
                $scroll.Scroll([System.Windows.Automation.ScrollAmount]::NoAmount, $amount)
                Start-Sleep -Milliseconds 150
                $visible = @(Wait-ActorState "outfit page $($page + 1)" { Get-VisibleOutfitOptions })
            }
            throw 'Exact outfit option was not found within 10 owned-popup scroll pages.'
        }
        function Select-ActorOutfit([bool]$sourceDefault, [string]$requestedLabel = $outfitLabel) {
            $combo = Wait-ActorState 'outfit selector' { Find-ActorId 'Models.Outfit.Selection' }
            $expand = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
            $expand.Expand()
            $item = Find-ActorOutfitOption $combo $sourceDefault $requestedLabel
            Select-ActorItem $item
            $expand.Collapse()
            $null = Wait-ActorState 'chosen outfit retained' {
                $selected = $combo.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                $selected.Count -eq 1 -and $(if ($sourceDefault) {
                    $selected[0].Current.AutomationId -eq 'Models.Outfit.None'
                } else { $selected[0].Current.Name -eq $requestedLabel })
            }
        }

        function Select-ActorDetailsPanel([string]$id) {
            $item = Wait-ActorState "inspector panel $id" { Find-ActorId $id }
            if ($item.Current.ProcessId -ne $process.Id) { throw 'Inspector panel left the owned process.' }
            $selection = $null
            if ($item.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$selection)) {
                $selection.Select()
            }
            else { Invoke-Button $item }
        }
        function Get-ActorAnimationBrowserState {
            return Wait-ActorState 'explicit idle, original actor, outfit and native clip retained' {
                $choice = Find-ActorId 'AnimationCombo'
                $native = Find-ActorId 'SceneAnimation.Clip'
                $outfit = Find-ActorId 'Models.Outfit.Selection'
                $details = Find-ActorId 'Models.Details'
                $frame = Find-ActorId 'SceneCamera.Frame'
                $row = Get-ActorRow
                if (-not ($choice -and $native -and $outfit -and $details -and $frame -and $frame.Current.IsEnabled -and
                    (Find-ActorId 'Models.Native.Viewport') -and $row -and $row.GetCurrentPattern(
                        [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected)) { return }
                $selected = $choice.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                $clip = $native.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                $clothing = $outfit.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                if ($selected.Count -ne 1 -or $selected[0].Current.Name -ne 'Clip: SB_Idle1' -or
                    $clip.Count -ne 1 -or $clip[0].Current.Name -ne 'SB_Idle1.GR2' -or
                    $clothing.Count -ne 1 -or $clothing[0].Current.Name -ne $outfitLabel) { return }
                $names = @($details.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                    [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
                        $_.Current.ProcessId -eq $process.Id -and -not $_.Current.IsOffscreen
                    } | ForEach-Object { $_.Current.Name })
                if ($names -notcontains 'Animation: SB_Idle1.GR2' -or $names -notcontains 'Clips: 1' -or
                    $names -contains 'Clips: 0') { return }
                return ($selected[0].Current.Name + '|' + $clip[0].Current.Name + '|' + $clothing[0].Current.Name)
            }
        }
        function Assert-ActorPreparedExport {
            Select-ActorDetailsPanel 'Models.ExportPanel'
            try {
                $null = Wait-ActorState 'prepared selected-model export remains enabled' {
                    $button = Find-ActorId 'Models.ExportSelected'
                    $button -and $button.Current.IsEnabled
                }
            }
            finally { Select-ActorDetailsPanel 'DetailsPanelItem' }
        }
        function Select-ActorAnimationCandidate([string]$fileName) {
            Invoke-Button (Wait-ActorState 'animation source browser' { Find-ActorId 'Models.Animation.Browse' })
            $search = Wait-ActorState 'owned animation search popup' { Find-ActorId 'Models.Animation.Source' -IncludePopups }
            if ($search.Current.ProcessId -ne $process.Id) { throw 'Animation search left the owned process.' }
            $value = $null
            if (-not $search.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$value)) {
                # AutoSuggestBox exposes its editable value on the owned inner TextBox.
                $editable = $search.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                        [System.Windows.Automation.ControlType]::Edit))
                if (-not $editable -or $editable.Current.ProcessId -ne $process.Id -or
                    $editable.Current.IsOffscreen -or -not $editable.TryGetCurrentPattern(
                        [System.Windows.Automation.ValuePattern]::Pattern, [ref]$value)) {
                    throw 'Animation search has no owned editable UIA ValuePattern; synthetic input is not permitted.'
                }
            }
            $value.SetValue('Models/People/sb/' + $fileName)
            $expectedName = $fileName + ' — Models/People/sb'
            $candidate = Wait-ActorState "exact original animation candidate $fileName" {
                $owned = [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
                $named = [System.Windows.Automation.AndCondition]::new($owned,
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::NameProperty, $expectedName))
                foreach ($root in @($window) + @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                    [System.Windows.Automation.TreeScope]::Children, $owned))) {
                    foreach ($item in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $named)) {
                        if ($item.Current.ProcessId -eq $process.Id -and -not $item.Current.IsOffscreen -and
                            $item.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem) { return $item }
                    }
                }
            }
            # A suggestion must invoke the native query-submission action, not merely highlight a row.
            # If the provider does not expose it, fail honestly rather than synthesize Enter or a click.
            Invoke-Button $candidate
        }
        function Test-ActorAnimationBrowser {
            Write-Host 'Stage: original in-source animation browser and transactional rejection'
            Select-ActorAnimationCandidate 'SB_Idle1.GR2'
            $before = Get-ActorAnimationBrowserState
            Assert-ActorPreparedExport
            Select-ActorAnimationCandidate 'SB_Model.GR2'
            $null = Wait-ActorState 'actual model-only animation reader rejection' {
                $status = Find-ActorId 'Application.Status'
                $status -and $status.Current.Name.Contains('The selected Granny 2 source contains no supported animation clips.')
            }
            $after = Get-ActorAnimationBrowserState
            if ($before -cne $after) { throw 'Rejected animation replaced the previous clip, actor or outfit selection.' }
            Assert-ActorPreparedExport
            Write-Output 'Original animation browser passed: SB_Idle1.GR2 retained after model-only SB_Model.GR2 rejection; outfit4, native clip/details and prepared export remain available.'
            # Restore the original harness journey; later refresh still verifies source-default reset.
            Select-ActorAnimation $true
        }

        function Test-ActorOutfitTransaction {
            Write-Host 'Stage: unreadable original outfit preserves the admitted actor'
            $null = Wait-ActorMainPose $true
            Test-ActorPlayback
            Assert-ActorPreparedExport
            $before = Get-ActorPlayback
            $camera = Wait-ActorState 'native camera mode selector' { Find-ActorId 'SceneCamera.Mode' }
            $beforeMode = $camera.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
            if ($beforeMode.Count -ne 1) { throw 'Native camera mode has no single admitted selection.' }
            $modeName = $beforeMode[0].Current.Name
            $statusBefore = (Wait-ActorState 'application status' { Find-ActorId 'Application.Status' }).Current.Name
            $combo = Wait-ActorState 'outfit selector' { Find-ActorId 'Models.Outfit.Selection' }
            $lockedInput = $null
            try {
                # The file is never opened for write. Existing folder readers use FileShare.Read,
                # so this held handle supplies a deterministic real unreadable-input failure.
                $lockedInput = [IO.FileStream]::new($transactionOutfitPath, [IO.FileMode]::Open,
                    [IO.FileAccess]::Read, [IO.FileShare]::None)
                $expand = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                $expand.Expand()
                $item = Find-ActorOutfitOption $combo $false $transactionOutfitLabel
                Select-ActorItem $item
                $expand.Collapse()
                $null = Wait-ActorState 'new sharing-violation rejection of original outfit1' {
                    $status = Find-ActorId 'Application.Status'
                    $status -and $status.Current.Name -cne $statusBefore -and
                        $status.Current.Name.Contains('outfit1_Model.GR2') -and
                        $status.Current.Name.Contains('being used by another process')
                }
                $null = Wait-ActorMainPose $true
                $selected = $combo.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                $afterMode = (Find-ActorId 'SceneCamera.Mode').GetCurrentPattern(
                    [System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                $after = Get-ActorPlayback
                $tolerance = ($before.Maximum - $before.Minimum) / 10000
                $row = Get-ActorRow
                if ($selected.Count -ne 1 -or $selected[0].Current.Name -ne $outfitLabel -or
                    $afterMode.Count -ne 1 -or $afterMode[0].Current.Name -ne $modeName -or
                    -not $row -or -not $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected -or
                    -not $after -or $after.Action -ne 'Play' -or $after.Minimum -ne $before.Minimum -or
                    $after.Maximum -ne $before.Maximum -or [Math]::Abs($after.Position - $before.Position) -gt $tolerance) {
                    throw 'Rejected outfit replaced selection, camera mode or the paused native animation.'
                }
                Assert-ActorPreparedExport
            }
            finally {
                if ($lockedInput) { $lockedInput.Dispose() }
            }
            # A real successful retry discriminates an unreadable valid source from an incompatible model.
            Select-ActorOutfit $false $transactionOutfitLabel
            $null = Wait-ActorMainPose $true
            Assert-ActorPreparedExport
            Select-ActorOutfit $false
            $null = Wait-ActorMainPose $true
            Write-Output 'Read-only outfit1 lock/rejection/unlock/retry passed; outfit4, actor/clip, paused playback, camera mode and prepared export survived rejection.'
        }

        function Refresh-ActorWindow([string]$stage) {
            $process.Refresh()
            if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
                $candidate = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
                if ($candidate.Current.ProcessId -ne $process.Id) { throw 'Refusing a window outside the launched process.' }
                $script:window = $candidate
            }
            $nodes = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)
            $visibleCount = @($nodes | Where-Object { -not $_.Current.IsOffscreen }).Count
            Write-Output ("Owned window at {0}: PID={1}; HWND=0x{2:X}; UIA-HWND=0x{3:X}; descendants={4}; visible={5}; bounds={6}" -f
                $stage, $process.Id, $process.MainWindowHandle.ToInt64(), $window.Current.NativeWindowHandle,
                $nodes.Count, $visibleCount, $window.Current.BoundingRectangle)
        }
        Refresh-ActorWindow 'before maximizing'
        $windowPattern = $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
        if ($windowPattern.Current.WindowVisualState -ne [System.Windows.Automation.WindowVisualState]::Maximized) {
            $windowPattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
        }
        Refresh-ActorWindow 'after maximizing'
        $null = Wait-ActorState 'window at least 1920x1080' {
            $bounds = $window.Current.BoundingRectangle
            $bounds.Width -ge 1920 -and $bounds.Height -ge 1080
        }
        Select-ExploreRoute 'Explore.assets.Models'
        $null = Wait-ActorState 'Models browser' { Find-ActorId 'Browser.View.List' }
        Set-ActorBrowserView 'Browser.View.List'
        Select-ActorRow
        Set-ActorInspector $true
        $null = Wait-ActorState 'source-default outfit' {
            $combo = Find-ActorId 'Models.Outfit.Selection'
            if ($combo) {
                $selected = $combo.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                $selected.Count -eq 1 -and $selected[0].Current.AutomationId -eq 'Models.Outfit.None'
            }
        }
        Write-Output 'Selected exact original model and source-default outfit; native preview controls are available.'
        $defaultSelection = (Find-ActorId 'Models.Outfit.Selection').GetCurrentPattern(
            [System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
        if ($defaultSelection[0].Current.Name -ne 'Source default') {
            throw "Source-default outfit has an incorrect or blank UIA Name: '$($defaultSelection[0].Current.Name)'."
        }
        $initialPose = Wait-ActorMainPose $true
        Write-Output "Main viewer: $($initialPose.Animation); $($initialPose.Clips); source-default outfit label is nonblank."
        Select-ActorAnimation $false
        Select-ActorAnimation $true
        Test-ActorPlayback
        Set-ActorBrowserView 'Browser.View.Thumbnails'
        $initialIdentity = Wait-ActorTileIdentity
        Write-Output 'Thumbnail source identity is concise.'

        Select-ActorOutfit $false
        $null = Wait-ActorTileIdentity
        Write-Output "Explicit outfit selected: $outfitLabel"
        if ($OutfitTransaction) { Test-ActorOutfitTransaction }
        if ($AnimationBrowser) { Test-ActorAnimationBrowser }
        Select-ExploreRoute 'Explore.data'
        Select-ExploreRoute 'Explore.assets' -ExpectedSelection 'Explore.assets.Models' -ExpectedContent 'Models.Workspace'
        $null = Wait-ActorState 'retained Models selection and explicit outfit' {
            $row = Get-ActorRow
            $combo = Find-ActorId 'Models.Outfit.Selection'
            if (-not ($row -and $combo)) { return }
            $selectedOutfit = $combo.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
            $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected -and
                $selectedOutfit.Count -eq 1 -and $selectedOutfit[0].Current.Name -eq $outfitLabel
        }
        Select-ActorOutfit $true
        $null = Wait-ActorMainPose $true
        Assert-ActorPreparedExport
        $null = Wait-ActorTileIdentity

        # A second explicit choice makes source-refresh reset independently observable.
        Select-ActorOutfit $false
        $null = Wait-ActorTileIdentity
        Invoke-Button (Find-ById 'Explore.Refresh')
        $null = Wait-ActorState 'refresh revoked model selection' {
            $gallery = Get-ActorBrowser
            $gallery -and $gallery.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection().Count -eq 0
        }
        Select-ActorRow
        Set-ActorInspector $true
        $null = Wait-ActorState 'refresh reset explicit outfit' {
            $combo = Find-ActorId 'Models.Outfit.Selection'
            if ($combo) {
                $selected = $combo.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
                $selected.Count -eq 1 -and $selected[0].Current.AutomationId -eq 'Models.Outfit.None'
            }
        }
        $refreshedIdentity = Wait-ActorTileIdentity
        if ($refreshedIdentity -cne $initialIdentity) { throw 'Unchanged source identity changed after refresh.' }
        Set-ActorInspector $false
        Set-ApplicationNavigation $false
        $null = Wait-ActorState 'final native preview and collapsed inspector' {
            (Find-ActorId 'Models.Native.Viewport') -and (Find-ActorId 'Models.InspectorPanel.Expand')
        }
        $bounds = $window.Current.BoundingRectangle
        if ($bounds.Width -lt 1920 -or $bounds.Height -lt 1080) { throw 'Review window fell below 1920x1080.' }
        Write-Output ("Actor review ready: PID={0}; HWND=0x{1:X}; window={2}x{3}; stage=refreshed/source-default/native-controls/concise-tile-identity/inspector-collapsed." -f
            $process.Id, $process.MainWindowHandle.ToInt64(), $bounds.Width, $bounds.Height)
        Write-Output 'UI selection, source identity retention and native animation play/pause passed. Thumbnail visibility, rendered pixels and persistent cache-hit proof require separate review; no screenshot was taken.'
        $reviewDeadline = [DateTime]::UtcNow.AddSeconds($ReviewSeconds)
        while ([DateTime]::UtcNow -lt $reviewDeadline) {
            $process.Refresh()
            if ($process.HasExited) { throw 'Owned process exited during review.' }
            Start-Sleep -Milliseconds 250
        }
    }
}
catch {
    $failure = $_
    Write-Output ("UIA failure stack: " + $failure.ScriptStackTrace)
    try {
        if ($null -ne $window) {
            Write-Output ("Owned window failure state: PID={0}; HWND=0x{1:X}; bounds={2}; offscreen={3}; state={4}" -f
                $process.Id, $process.MainWindowHandle.ToInt64(), $window.Current.BoundingRectangle,
                $window.Current.IsOffscreen,
                $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Current.WindowVisualState)
            $condition = [System.Windows.Automation.AndCondition]::new(
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id),
                [System.Windows.Automation.AndCondition]::new(
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::IsOffscreenProperty, $false),
                    [System.Windows.Automation.NotCondition]::new(
                        [System.Windows.Automation.PropertyCondition]::new(
                            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, ''))))
            $visible = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
            for ($index = 0; $index -lt [Math]::Min(60, $visible.Count); $index++) {
                $current = $visible[$index].Current
                $name = $current.Name.Replace([char]13, ' ').Replace([char]10, ' ')
                if ($name.Length -gt 100) { $name = $name.Substring(0, 100) }
                Write-Output ("Owned UIA: {0} [{1}] {2}" -f $current.AutomationId, $current.ClassName, $name)
            }
        }
    }
    catch { Write-Warning ("Owned UIA failure snapshot unavailable: " + $_.Exception.Message) }
    if ($ReviewSeconds) {
        Write-Output "Failure review pause: owned PID=$($process.Id); $ReviewSeconds seconds before normal shutdown."
        $failureReviewDeadline = [DateTime]::UtcNow.AddSeconds($ReviewSeconds)
        while ([DateTime]::UtcNow -lt $failureReviewDeadline) {
            $process.Refresh()
            if ($process.HasExited) { break }
            Start-Sleep -Milliseconds 250
        }
    }
}

finally {
    $shutdownFailure = $null
    try {
        $process.Refresh()
        if (-not $process.HasExited) {
            if ($null -eq $window -or $window.Current.ProcessId -ne $process.Id) {
                throw 'No owned UIA window is available for normal shutdown.'
            }
            $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
            if (-not $process.WaitForExit(30000)) { throw 'Normal UIA shutdown did not complete within 30 seconds.' }
        }
        if ($process.ExitCode -ne 0) { throw "Owned application exited with code $($process.ExitCode)." }
    }
    catch {
        $shutdownFailure = $_
        $process.Refresh()
        if (-not $process.HasExited) {
            Stop-Process -Id $process.Id -Force
            Write-Warning 'Forced cleanup of the owned process was required; this run fails shutdown acceptance.'
        }
    }
    finally { $process.Dispose() }
    if ($null -ne $shutdownFailure) {
        if ($null -ne $failure) {
            throw [AggregateException]::new('Journey and normal shutdown failed.',
                [Exception[]]@($failure.Exception, $shutdownFailure.Exception))
        }
        throw $shutdownFailure
    }
}
if ($null -ne $failure) { throw $failure }
Write-Output 'Owned application completed normal shutdown with exit code 0.'

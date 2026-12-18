param(
    [string]$Executable = (Join-Path $PSScriptRoot '../../src/AweMultitool/bin/Release/net10.0-windows10.0.26100.0/win-x64/AweMultitool.exe'),
    [Parameter(Mandatory)][string]$Fixture,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class ArchiveSmokeNative {
    delegate bool EnumProc(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr window, EnumProc callback, IntPtr parameter);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder value, int length);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, EntryPoint="SendMessageW")] public static extern IntPtr SetText(IntPtr window, uint message, IntPtr parameter, string value);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, EntryPoint="SendMessageW")] public static extern IntPtr GetText(IntPtr window, uint message, IntPtr length, StringBuilder value);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr first, IntPtr second);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr window);
    public static IntPtr Find(IntPtr parent, string name, int id) {
        IntPtr found=IntPtr.Zero;
        EnumChildWindows(parent, (window, unused) => {
            if (GetDlgCtrlID(window)!=id) return true;
            var type=new StringBuilder(256); GetClassName(window,type,256);
            if(type.ToString()!=name) return true;
            found=window; return false;
        },IntPtr.Zero);
        return found;
    }
}
'@
$exe = (Resolve-Path -LiteralPath $Executable).Path
$source = (Resolve-Path -LiteralPath $Fixture).Path
$outputPath = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $outputPath) { throw 'Use a fresh smoke output directory.' }
[void][IO.Directory]::CreateDirectory($outputPath)
$process = Start-Process -FilePath $exe -ArgumentList ('"' + $source + '"') -WindowStyle Hidden -PassThru
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        Start-Sleep -Milliseconds 200
        $process.Refresh()
        if ($process.HasExited) { throw 'Archive GUI exited during startup.' }
    } until ($process.MainWindowHandle -ne 0 -or [DateTime]::UtcNow -ge $deadline)
    if ($process.MainWindowHandle -eq 0) { throw 'No owned GUI window appeared.' }
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    function Find-Id([string]$id) {
        return $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id))
    }
    function Find-Name([string]$name) {
        return $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,$name))
    }
    function Wait-Text([string]$pattern) {
        $deadline = [DateTime]::UtcNow.AddSeconds(20)
        do {
            $texts = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Text))
            $found = $texts | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.Name -like $pattern } | Select-Object -First 1
            if ($found) { Write-Output $found.Current.Name; return }
            Start-Sleep -Milliseconds 150
        } while ([DateTime]::UtcNow -lt $deadline)
        throw "Expected visible text did not appear: $pattern"
    }
    function Invoke-Element($element) {
        if ($null -eq $element) { throw 'Required action was absent.' }
        $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 150
    }
    function Switch-Element($element) {
        if ($null -eq $element) { throw 'Required check box was absent.' }
        $element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        Start-Sleep -Milliseconds 150
    }
    function Select-Record([string]$identity) {
        $row = Find-Id ('Archive.' + $identity)
        if ($null -eq $row) { throw "Record identity missing: $identity" }
        $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).AddToSelection()
    }
    function Set-Filter([string]$value) {
        (Find-Id 'Archive.Filter').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($value)
        Start-Sleep -Milliseconds 250
    }
    function Complete-Picker([string]$path, [bool]$folder) {
        $deadline = [DateTime]::UtcNow.AddSeconds(15)
        do {
            $dialog = $window.FindFirst([System.Windows.Automation.TreeScope]::Children,
                [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ClassNameProperty,'#32770'))
            if ($dialog) { break }
            Start-Sleep -Milliseconds 200
        } while ([DateTime]::UtcNow -lt $deadline)
        if ($null -eq $dialog) { throw 'Owned picker did not appear.' }
        $handle = [IntPtr]$dialog.Current.NativeWindowHandle
        $editId = if ($folder) { 1152 } else { 1148 }
        $edit = [ArchiveSmokeNative]::Find($handle,'Edit',$editId)
        $ok = [ArchiveSmokeNative]::Find($handle,'Button',1)
        if ($edit -eq [IntPtr]::Zero -or $ok -eq [IntPtr]::Zero) { throw 'Owned picker controls were absent.' }
        [void][ArchiveSmokeNative]::SetText($edit,0xC,[IntPtr]::Zero,$path)
        $readBack = [Text.StringBuilder]::new(4096)
        [void][ArchiveSmokeNative]::GetText($edit,0xD,[IntPtr]4096,$readBack)
        if ($readBack.ToString() -ne $path) { throw 'Explicit picker path failed read-back; refusing to commit.' }
        [void][ArchiveSmokeNative]::SendMessage($ok,0xF5,[IntPtr]::Zero,[IntPtr]::Zero)
        Start-Sleep -Milliseconds 700
        if ([ArchiveSmokeNative]::IsWindow($handle)) { throw 'Picker did not accept the explicit full path.' }
    }
    Wait-Text '4 of 4 items'; Wait-Text '0 selected'
    $maps = Find-Id 'Explore.maps'
    if ($maps -and -not $maps.Current.IsOffscreen) { throw 'Archive source incorrectly exposed native Maps.' }
    Select-Record 'records/00000000'
    Select-Record 'records/00000001'
    Wait-Text '2 selected'
    Invoke-Element (Find-Id 'Explore.assets')
    Wait-Text 'Original image*1 × 1'
    Set-Filter 'voice'
    Wait-Text '1 of 4 items'; Wait-Text '2 selected'
    Switch-Element (Find-Id 'Archive.SelectVisible')
    Wait-Text 'Original WAVE ready*'
    Invoke-Element (Find-Id 'Archive.Play')
    Wait-Text '00:01 / 00:02'
    Invoke-Element (Find-Id 'Explore.data')
    Invoke-Element (Find-Id 'Explore.assets')
    Wait-Text 'Original WAVE ready*'
    if ((Find-Id 'Archive.Stop').Current.IsEnabled) { throw 'Audio remained active after leaving Assets.' }
    Set-Filter 'native'
    Switch-Element (Find-Id 'Archive.SelectVisible')
    Wait-Text 'No standalone image or WAVE preview*'
    Set-Filter ''
    Wait-Text '4 of 4 items'; Wait-Text '4 selected'
    Invoke-Element (Find-Id 'Archive.Export')
    Complete-Picker $outputPath $true
    Wait-Text '*exported 4 of 4 selected records*0 failed'
    $files = Get-ChildItem -LiteralPath $outputPath -File -Recurse
    if ($files.Count -ne 4) { throw 'GUI did not export all four originals.' }
    $expected = Get-Content -LiteralPath (Join-Path (Split-Path $source) 'expected.json') -Raw | ConvertFrom-Json
    $hashes = @($files | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() })
    foreach ($record in $expected) { if ($record.sha256 -notin $hashes) { throw 'GUI export did not preserve an original payload hash.' } }
    Invoke-Element (Find-Name 'Refresh')
    Wait-Text '4 of 4 items'; Wait-Text '0 selected'
    Invoke-Element (Find-Id 'Explore.OpenFolder')
    Complete-Picker $outputPath $true
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    do { $maps=Find-Id 'Explore.maps'; if($maps -and -not $maps.Current.IsOffscreen){break}; Start-Sleep -Milliseconds 200 } while([DateTime]::UtcNow -lt $deadline)
    if (-not $maps -or $maps.Current.IsOffscreen) { throw 'Folder source did not restore native Maps.' }
    Invoke-Element (Find-Id 'Explore.OpenArchive')
    Complete-Picker $source $false
    Wait-Text '4 of 4 items'; Wait-Text '0 selected'
    Write-Output 'Archive GUI identity/filter/selection/image/audio/unsupported/export/refresh/folder replacement passed.'
}
finally {
    $process.Refresh()
    if (-not $process.HasExited) {
        [void]$process.CloseMainWindow()
        if (-not $process.WaitForExit(10000)) { Stop-Process -Id $process.Id -Force }
    }
    Write-Output "Owned AWT process $($process.Id) exited."
    $process.Dispose()
}

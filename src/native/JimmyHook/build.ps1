# Build the JimmyHook proxy (dinput8.dll), 32-bit, statically linked.
#
# Bare `cl` on this machine resolves to c:\msdev\bin\CL.EXE - Visual C++ 4.0
# from 1995 - so the compiler is always invoked by absolute path from the VS
# 2026 x86 cross toolchain. Nothing here depends on PATH.
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',

    # Copy the built DLL (and controls.ini, if missing) into the game folder.
    [switch]$Deploy,

    # The PLAYABLE copy. The corpus build under Sample\Builds stays pristine; the patched install
    # (disc check removed, DirectDraw wrapper, this hook) lives under Sample\Playable.
    [string]$GameDir = (Join-Path $PSScriptRoot '..\..\..\Sample\Playable\Jimmy Neutron Boy Genius\DATA1')
)

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$outDir = Join-Path $here "bin\$Configuration"
$objDir = Join-Path $here "obj\$Configuration"
New-Item -ItemType Directory -Force $outDir | Out-Null
New-Item -ItemType Directory -Force $objDir | Out-Null

# --- locate the toolchain -------------------------------------------------
$vsRoot = 'C:\Program Files\Microsoft Visual Studio\18\Community'
if (-not (Test-Path $vsRoot)) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $vsRoot = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    }
}
if (-not (Test-Path $vsRoot)) { throw "Visual Studio with the C++ toolset was not found." }

$msvcRoot = Join-Path $vsRoot 'VC\Tools\MSVC'
$msvc = Get-ChildItem $msvcRoot | Sort-Object Name -Descending | Select-Object -First 1
if (-not $msvc -or [version]$msvc.Name -lt [version]'14.50') {
    throw "JimmyHook requires the Visual Studio 2026 v145 toolset (MSVC 14.50 or newer)."
}
$binDir = Join-Path $msvc.FullName 'bin\Hostx64\x86'
$cl = Join-Path $binDir 'cl.exe'
$link = Join-Path $binDir 'link.exe'
if (-not (Test-Path $cl)) { throw "cl.exe not found at $cl" }

$sdkRoot = 'C:\Program Files (x86)\Windows Kits\10'
$sdkVer = (Get-ChildItem (Join-Path $sdkRoot 'Include') |
    Where-Object { $_.Name -match '^10\.' } | Sort-Object Name -Descending | Select-Object -First 1).Name
if (-not $sdkVer) { throw "No Windows 10/11 SDK found under $sdkRoot" }

Write-Host "toolset : $($msvc.Name)  (Hostx64/x86)"
Write-Host "sdk     : $sdkVer"

$inc = @(
    (Join-Path $msvc.FullName 'include')
    (Join-Path $sdkRoot "Include\$sdkVer\ucrt")
    (Join-Path $sdkRoot "Include\$sdkVer\um")
    (Join-Path $sdkRoot "Include\$sdkVer\shared")
)
$lib = @(
    (Join-Path $msvc.FullName 'lib\x86')
    (Join-Path $sdkRoot "Lib\$sdkVer\ucrt\x86")
    (Join-Path $sdkRoot "Lib\$sdkVer\um\x86")
)

# cl.exe reads INCLUDE/LIB from the environment; setting them here is exactly
# what vcvarsall.bat would do, minus the shell round-trip.
$env:INCLUDE = ($inc -join ';')
$env:LIB = ($lib -join ';')

# --- compile + link -------------------------------------------------------
$sources = @('dllmain.cpp', 'input_hook.cpp', 'video_patch.cpp', 'mouse_patch.cpp', 'camera_hook.cpp',
             'config.cpp', 'iat.cpp', 'log.cpp') |
    ForEach-Object { Join-Path $here $_ }

$clFlags = @(
    # /FS lets several cl.exe instances (or an IDE build running alongside this
    # script) share one .pdb instead of failing with C1041.
    '/nologo', '/c', '/W4', '/WX', '/EHsc', '/GS', '/permissive-', '/FS'
    '/DWIN32', '/D_WINDOWS', '/D_USRDLL', '/DWIN32_LEAN_AND_MEAN'
    "/Fo:$objDir\"
    "/Fd:$objDir\JimmyHook.pdb"
)
if ($Configuration -eq 'Release') { $clFlags += @('/O2', '/MT', '/Zi', '/DNDEBUG') }
else { $clFlags += @('/Od', '/MTd', '/Zi', '/D_DEBUG') }

Write-Host "`n[cl] compiling $($sources.Count) files..."
& $cl @clFlags @sources
if ($LASTEXITCODE -ne 0) { throw "cl.exe failed ($LASTEXITCODE)" }

$objs = Get-ChildItem $objDir -Filter *.obj | ForEach-Object { $_.FullName }
$dll = Join-Path $outDir 'dinput8.dll'

$linkFlags = @(
    '/nologo', '/DLL', '/MACHINE:X86', '/SUBSYSTEM:WINDOWS'
    '/DEF:' + (Join-Path $here 'JimmyHook.def')
    '/OUT:' + $dll
    '/IMPLIB:' + (Join-Path $objDir 'dinput8.lib')
    '/PDB:' + (Join-Path $outDir 'dinput8.pdb')
    '/DEBUG', '/OPT:REF', '/OPT:ICF', '/DYNAMICBASE', '/NXCOMPAT'
    'kernel32.lib', 'user32.lib'
)

Write-Host "[link] -> $dll"
& $link @linkFlags @objs
if ($LASTEXITCODE -ne 0) { throw "link.exe failed ($LASTEXITCODE)" }

# --- verify ---------------------------------------------------------------
$dumpbin = Join-Path $binDir 'dumpbin.exe'
$hdr = & $dumpbin /nologo /headers $dll
$machine = ($hdr | Select-String 'machine \(' | Select-Object -First 1).ToString().Trim()
$exports = & $dumpbin /nologo /exports $dll

Write-Host "`n=== verification ==="
Write-Host "  $machine"
if ($machine -notmatch 'x86') { throw "NOT a 32-bit DLL: $machine" }

$names = $exports | Select-String '^\s+\d+\s+[0-9A-F]+\s+[0-9A-F]{8}\s+(\S+)' |
    ForEach-Object { $_.Matches[0].Groups[1].Value }
Write-Host "  exports: $($names -join ', ')"
foreach ($want in 'DirectInput8Create', 'DllCanUnloadNow', 'DllGetClassObject',
                  'DllRegisterServer', 'DllUnregisterServer') {
    if ($names -notcontains $want) { throw "missing export $want" }
}
Write-Host "  all 5 dinput8 exports present"
Write-Host "  size: $((Get-Item $dll).Length) bytes"

if ($Deploy) {
    if (-not (Test-Path $GameDir)) { throw "game dir not found: $GameDir" }
    Get-Process -Name Neutron, NeutronSW -ErrorAction SilentlyContinue |
        ForEach-Object { Stop-Process -Id $_.Id -Force }
    Copy-Item $dll (Join-Path $GameDir 'dinput8.dll') -Force
    $iniDst = Join-Path $GameDir 'controls.ini'
    if (-not (Test-Path $iniDst)) { Copy-Item (Join-Path $here 'controls.ini') $iniDst }
    Write-Host "`ndeployed to $GameDir"
}

Write-Host "`nOK: $dll"

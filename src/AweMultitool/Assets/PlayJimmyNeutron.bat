@echo off
rem =====================================================================
rem  Jimmy Neutron: Boy Genius - modernized launcher (Windows 11)
rem
rem  Launch the game through this file instead of Neutron.exe directly.
rem
rem  1. Clear stale instances. The game creates its window WITHOUT the
rem     "visible" style, so a hung copy leaves nothing on screen or in the
rem     taskbar. Its first action at startup is FindWindow("OMT SingleWindow"),
rem     and if it finds one it shows "A game is already in progress" and
rem     exits. A stale process therefore blocks every later launch invisibly.
rem
rem  2. __COMPAT_LAYER=! turns OFF Windows' automatic compatibility shims for
rem     this launch. Windows auto-applies a "DWM8And16BitMitigation" shim to
rem     16-bit DirectDraw games like this one, and that shim fights DDrawCompat
rem     (the ddraw.dll wrapper) for control of the 16-bit display surface -
rem     which makes the game crash on boot ("abnormal program termination").
rem
rem  3. Retry a failed startup. DDrawCompat intermittently fails to bring up
rem     the renderer on this game - measured at roughly 1 launch in 10 - and
rem     when it does, it takes the process down before anything is drawn. Two
rem     signatures were captured, both entirely inside ddraw.dll:
rem
rem       "Failed to create the real primary surface: 0x88760234"
rem           = DDERR_PRIMARYSURFACEALREADYEXISTS, after which DDrawCompat
rem             throws and deliberately terminates the process;
rem       an access violation reading 0x00000254 at ddraw.dll+0x53499
rem           = a null dereference during DDrawCompat's own initialization.
rem
rem     Neither is caused by the game, the patch, or your install, and there
rem     is nothing to fix on this side - so the launcher simply tries again.
rem     It retries ONLY when the renderer never came up, which it decides by
rem     looking for DDrawCompat's own "Using Direct3D device type" line in the
rem     log. Quitting the game normally - even seconds after it starts - always
rem     leaves that line behind, so a deliberate exit is never relaunched.
rem =====================================================================
setlocal
set "GAMEDIR=%~dp0"
set "LOG=%GAMEDIR%DDrawCompat-Neutron.log"
set "MARKER=Using Direct3D device type"
set "RETRYWAIT=12"

rem Must be set before any delayed expansion is enabled, or "!" is eaten.
set __COMPAT_LAYER=!

for /l %%A in (1,1,4) do (
    taskkill /F /IM Neutron.exe   >nul 2>&1
    taskkill /F /IM NeutronSW.exe >nul 2>&1
    timeout /t 1 /nobreak >nul 2>&1

    start "" /wait "%GAMEDIR%Neutron.exe"

    rem No log means we cannot tell a crash from a clean exit - never guess.
    if not exist "%LOG%" goto :quit
    findstr /c:"%MARKER%" "%LOG%" >nul 2>&1 && goto :quit

    echo.
    echo   The renderer did not start. This is a known DDrawCompat startup
    echo   failure, not a problem with your installation. Retrying...
    echo   [attempt %%A of 4]
    echo.

    rem Wait before retrying. Relaunching immediately after the process dies is
    rem measurably the worst thing to do: the display driver has not finished
    rem releasing the old fullscreen primary surface, which is exactly what
    rem DDERR_PRIMARYSURFACEALREADYEXISTS means. Retrying into that window turns
    rem one failure into four.
    timeout /t %RETRYWAIT% /nobreak >nul 2>&1
)

echo.
echo   The game failed to start four times in a row.
echo   That is worse than the usual intermittent failure, so something else
echo   is likely wrong. DDrawCompat-Neutron.log next to this file records
echo   the reason on its last few lines.
echo.
pause

:quit
endlocal

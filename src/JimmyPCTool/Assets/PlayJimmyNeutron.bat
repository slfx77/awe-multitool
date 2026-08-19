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
rem =====================================================================
taskkill /F /IM Neutron.exe   >nul 2>&1
taskkill /F /IM NeutronSW.exe >nul 2>&1

set __COMPAT_LAYER=!
start "" "%~dp0Neutron.exe"

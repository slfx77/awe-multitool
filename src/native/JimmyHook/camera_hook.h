// Mouse-look: the mouse turns the player and the game's own follow-cam swings
// the camera round with him. See camera_hook.cpp for the trace and the
// measurements it rests on.
#pragma once

#include "config.h"

// Installs two inline hooks. A no-op unless [mouse] Mode = look. Safe to call
// before the game has created anything: it only patches code in the main module,
// and every write is guarded by an exact byte comparison first.
void JhInstallCameraHook(const JhConfig& cfg);

// True once both hooks are live.
bool JhCameraActive();

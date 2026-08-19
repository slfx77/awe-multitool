// Widescreen: widen the video mode the game asks DirectDraw for.
#pragma once

#include "config.h"

// Apply the widescreen mode change (and optionally the HUD aspect fix) if the
// config asks for it. Safe to call unconditionally; it validates everything it
// touches and does nothing if anything looks unfamiliar.
void JhApplyVideoPatch(const JhConfig& cfg);

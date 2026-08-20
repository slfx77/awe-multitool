// Stop the mouse driving the player. See mouse_patch.cpp for the trace.
#pragma once

#include "config.h"

// Applied once at startup, before the game reads a single frame of input.
// A no-op unless [mouse] Mode is set to something other than "stock".
void JhApplyMousePatch(const JhConfig& cfg);

// Import Address Table patching.
//
// Everything here resolves by *name* at runtime. Nothing is keyed to a
// hardcoded address: OMT2.dll prefers 0x10000000 and has been observed loading
// there, but a rebase (ASLR, a conflicting module) would silently turn a
// hardcoded IAT address into a wild write.
#pragma once

#include <windows.h>

// Replace the IAT slot in `module` that resolves `dllName!funcName` with
// `newFn`. Returns the previous slot value (the function the module would have
// called), or NULL if the slot was not found.
//
// Handles both the normal case (OriginalFirstThunk present, match by name) and
// bound/stripped imports (match the slot's current value against the real
// export address).
void* JhIatHook(HMODULE module, const char* dllName, const char* funcName, void* newFn);

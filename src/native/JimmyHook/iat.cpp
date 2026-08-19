#include "iat.h"
#include "log.h"

#include <string.h>

static bool PatchSlot(void** slot, void* newFn, void** oldOut)
{
    DWORD prot = 0;
    if (!VirtualProtect(slot, sizeof(void*), PAGE_READWRITE, &prot)) {
        return false;
    }
    *oldOut = *slot;
    *slot = newFn;
    DWORD ignored = 0;
    VirtualProtect(slot, sizeof(void*), prot, &ignored);
    FlushInstructionCache(GetCurrentProcess(), slot, sizeof(void*));
    return true;
}

void* JhIatHook(HMODULE module, const char* dllName, const char* funcName, void* newFn)
{
    if (!module || !dllName || !funcName || !newFn) {
        return NULL;
    }

    BYTE* mod = (BYTE*)module;
    PIMAGE_DOS_HEADER dos = (PIMAGE_DOS_HEADER)mod;
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) {
        JH_INFO("iat: %s has no MZ header", dllName);
        return NULL;
    }
    PIMAGE_NT_HEADERS nt = (PIMAGE_NT_HEADERS)(mod + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) {
        JH_INFO("iat: bad PE signature");
        return NULL;
    }

    IMAGE_DATA_DIRECTORY dir = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
    if (dir.VirtualAddress == 0 || dir.Size == 0) {
        JH_INFO("iat: no import directory");
        return NULL;
    }

    // The real export address, used as the fallback match key when a descriptor
    // has no name thunks to walk.
    void* realFn = NULL;
    HMODULE provider = GetModuleHandleA(dllName);
    if (provider) {
        realFn = (void*)GetProcAddress(provider, funcName);
    }

    PIMAGE_IMPORT_DESCRIPTOR desc = (PIMAGE_IMPORT_DESCRIPTOR)(mod + dir.VirtualAddress);
    for (; desc->Name != 0; ++desc) {
        const char* name = (const char*)(mod + desc->Name);
        if (_stricmp(name, dllName) != 0) {
            continue;
        }
        if (desc->FirstThunk == 0) {
            continue;
        }

        PIMAGE_THUNK_DATA first = (PIMAGE_THUNK_DATA)(mod + desc->FirstThunk);
        PIMAGE_THUNK_DATA orig = desc->OriginalFirstThunk
                                     ? (PIMAGE_THUNK_DATA)(mod + desc->OriginalFirstThunk)
                                     : NULL;

        for (SIZE_T i = 0; first[i].u1.Function != 0; ++i) {
            bool match = false;

            if (orig && orig[i].u1.AddressOfData != 0) {
                if (!IMAGE_SNAP_BY_ORDINAL(orig[i].u1.Ordinal)) {
                    PIMAGE_IMPORT_BY_NAME ibn =
                        (PIMAGE_IMPORT_BY_NAME)(mod + orig[i].u1.AddressOfData);
                    match = (strcmp((const char*)ibn->Name, funcName) == 0);
                }
            } else if (realFn) {
                // Bound or stripped: compare what the slot currently points at.
                match = ((void*)first[i].u1.Function == realFn);
            }

            if (!match) {
                continue;
            }

            void* old = NULL;
            if (!PatchSlot((void**)&first[i].u1.Function, newFn, &old)) {
                JH_INFO("iat: VirtualProtect failed for %s!%s", dllName, funcName);
                return NULL;
            }
            JH_INFO("iat: hooked %s!%s  slot=0x%08X  old=0x%08X -> new=0x%08X%s",
                    dllName, funcName, (unsigned)(UINT_PTR)&first[i].u1.Function,
                    (unsigned)(UINT_PTR)old, (unsigned)(UINT_PTR)newFn,
                    (realFn && old != realFn) ? "  (slot was already hooked by another module)" : "");
            return old;
        }
    }

    JH_INFO("iat: %s!%s not found in import table", dllName, funcName);
    return NULL;
}

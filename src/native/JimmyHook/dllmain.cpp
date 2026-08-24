// JimmyHook - keyboard remapping for Jimmy Neutron: Boy Genius (THQ, 2001).
//
// Ships as a proxy dinput8.dll in the game folder. OMT2.dll statically imports
// DINPUT8.dll!DirectInput8Create, and dinput8 is not a KnownDLL, so the loader
// resolves this copy from the application directory at process init - before
// anything the game does. All five exports are forwarded to the real
// %SystemRoot%\SysWOW64\dinput8.dll; DDrawCompat also uses DirectInput, so a
// broken forward would take input and audio down with it.
//
// ddraw.dll in this folder belongs to DDrawCompat and is deliberately left
// alone.
//
// If controls.ini is absent the mapping is the identity and no hook is
// installed at all, so the game runs exactly as it shipped.

#include <windows.h>
#include <string.h>

#include "camera_hook.h"
#include "config.h"
#include "input_hook.h"
#include "iat.h"
#include "log.h"
#include "mouse_patch.h"
#include "video_patch.h"

static HMODULE   s_self = NULL;
static HMODULE   s_realDinput8 = NULL;
static JhConfig  s_cfg;
static bool      s_wantHooks = false;
static CRITICAL_SECTION s_loadLock;

// ---------------------------------------------------------------------------
// Real dinput8 forwarding
// ---------------------------------------------------------------------------

// Loaded lazily on the first export call, never from DllMain: LoadLibrary under
// the loader lock is the classic way to deadlock a process at startup.
static HMODULE RealDinput8()
{
    if (s_realDinput8) {
        return s_realDinput8;
    }
    EnterCriticalSection(&s_loadLock);
    if (!s_realDinput8) {
        char path[MAX_PATH];
        UINT n = GetSystemDirectoryA(path, MAX_PATH);
        if (n > 0 && n < MAX_PATH - 16) {
            strncat_s(path, MAX_PATH, "\\dinput8.dll", _TRUNCATE);
            s_realDinput8 = LoadLibraryA(path);
            JH_INFO("proxy: loaded real %s -> 0x%08X", path, (unsigned)(UINT_PTR)s_realDinput8);
        }
        if (!s_realDinput8) {
            JH_INFO("proxy: FAILED to load the system dinput8.dll (err %lu)", GetLastError());
        }
    }
    LeaveCriticalSection(&s_loadLock);
    return s_realDinput8;
}

static FARPROC RealProc(const char* name)
{
    HMODULE m = RealDinput8();
    return m ? GetProcAddress(m, name) : NULL;
}

// Any export call is proof the loader has finished with OMT2.dll, so it is a
// good second chance to install the pump hooks if DllMain was too early.
static void EnsureHooks()
{
    if (s_wantHooks && !JhHooksInstalled()) {
        JhInstallHooks(s_cfg);
    }
}

typedef HRESULT(WINAPI* PFN_DirectInput8Create)(HINSTANCE, DWORD, const GUID*, void**, void*);
typedef HRESULT(WINAPI* PFN_DllGetClassObject)(const GUID*, const GUID*, void**);
typedef HRESULT(WINAPI* PFN_Hr0)(void);

extern "C" HRESULT WINAPI DirectInput8Create(HINSTANCE hinst, DWORD dwVersion,
                                             const GUID* riidltf, void** ppvOut,
                                             void* punkOuter)
{
    EnsureHooks();
    PFN_DirectInput8Create fn = (PFN_DirectInput8Create)RealProc("DirectInput8Create");
    if (!fn) {
        return E_FAIL;
    }
    return fn(hinst, dwVersion, riidltf, ppvOut, punkOuter);
}

extern "C" HRESULT WINAPI DllGetClassObject(const GUID* rclsid, const GUID* riid, void** ppv)
{
    EnsureHooks();
    PFN_DllGetClassObject fn = (PFN_DllGetClassObject)RealProc("DllGetClassObject");
    if (!fn) {
        return CLASS_E_CLASSNOTAVAILABLE;
    }
    return fn(rclsid, riid, ppv);
}

extern "C" HRESULT WINAPI DllCanUnloadNow(void)
{
    PFN_Hr0 fn = (PFN_Hr0)RealProc("DllCanUnloadNow");
    // S_FALSE = "do not unload me", the safe answer while our hooks are live.
    return fn ? fn() : S_FALSE;
}

extern "C" HRESULT WINAPI DllRegisterServer(void)
{
    PFN_Hr0 fn = (PFN_Hr0)RealProc("DllRegisterServer");
    return fn ? fn() : E_FAIL;
}

extern "C" HRESULT WINAPI DllUnregisterServer(void)
{
    PFN_Hr0 fn = (PFN_Hr0)RealProc("DllUnregisterServer");
    return fn ? fn() : E_FAIL;
}

// ---------------------------------------------------------------------------
// Startup
// ---------------------------------------------------------------------------

// Last-resort installer. Only started if DllMain could not hook OMT2 and no
// export has been called yet; it gives up after ~15 seconds.
static DWORD WINAPI RetryThread(LPVOID)
{
    for (int i = 0; i < 150 && !JhHooksInstalled(); ++i) {
        Sleep(100);
        JhInstallHooks(s_cfg);
    }
    if (!JhHooksInstalled()) {
        JH_INFO("install: gave up after 15s - the game will use its stock controls");
    } else {
        JH_INFO("install: succeeded from the retry thread");
    }
    return 0;
}

static void LogMapping(const JhConfig& cfg)
{
    JH_INFO("--- control map (physical key -> key the 2001 engine sees) ---");
    for (int i = 0; i < 256; ++i) {
        if (cfg.map[i] != (BYTE)i) {
            JH_INFO("    %-10s -> %s", JhVkName((BYTE)i), JhVkName(cfg.map[i]));
        }
    }
    if (cfg.identity) {
        JH_INFO("    (identity - nothing is remapped)");
    }
    JH_INFO("--- everything not listed passes through unchanged ---");
}

static void Startup(HMODULE self)
{
    s_self = self;
    InitializeCriticalSection(&s_loadLock);
    JhLogInit(self);

    JH_INFO("JimmyHook (proxy dinput8.dll) attached to pid %lu", GetCurrentProcessId());

    // controls.ini lives next to the executable.
    char ini[MAX_PATH] = { 0 };
    if (GetModuleFileNameA(NULL, ini, MAX_PATH) > 0) {
        char* slash = strrchr(ini, '\\');
        if (slash) {
            slash[1] = 0;
            strncat_s(ini, MAX_PATH, "controls.ini", _TRUNCATE);
        }
    }

    if (!JhConfigLoad(s_cfg, ini)) {
        // Second chance: next to this DLL, in case the game was started with a
        // different working directory layout.
        char alt[MAX_PATH] = { 0 };
        if (GetModuleFileNameA(self, alt, MAX_PATH) > 0) {
            char* slash = strrchr(alt, '\\');
            if (slash) {
                slash[1] = 0;
                strncat_s(alt, MAX_PATH, "controls.ini", _TRUNCATE);
                if (_stricmp(alt, ini) != 0) {
                    JhConfigLoad(s_cfg, alt);
                }
            }
        }
    }

    g_jhLogLevel = s_cfg.logLevel;
    LogMapping(s_cfg);

    // Before any hook: the mode globals are read during display init, which
    // happens well after DllMain but before the first message is pumped. The
    // mouse patch is code rather than data, but the same timing works and
    // getting it in early means no frame ever sees the stock behaviour.
    JhApplyVideoPatch(s_cfg);
    JhApplyMousePatch(s_cfg);
    JhInstallCameraHook(s_cfg);
    JhStartDdrawWatch(s_cfg);

    // The hooks are only worth installing if they would actually do something.
    // With no controls.ini this is the identity map with everything off, so
    // nothing is patched at all and the game is bit-for-bit stock.
    //
    // Mode=off is in this test even though the mouse patch itself needs no
    // hook: releasing the wrapper's cursor clip does, and that is half of what
    // switching the mouse off means.
    if (s_cfg.identity && !s_cfg.suppressFocusLoss && !s_cfg.altTabFriendly &&
        s_cfg.mouseMode != JH_MOUSE_OFF && s_cfg.mouseMode != JH_MOUSE_LOOK) {
        JH_INFO("nothing more to change - not installing any message hook");
        return;
    }

    s_wantHooks = true;
    if (!JhInstallHooks(s_cfg)) {
        HANDLE t = CreateThread(NULL, 0, RetryThread, NULL, 0, NULL);
        if (t) {
            CloseHandle(t);
        }
    }
}

BOOL APIENTRY DllMain(HMODULE hModule, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(hModule);
        Startup(hModule);
    }
    return TRUE;
}

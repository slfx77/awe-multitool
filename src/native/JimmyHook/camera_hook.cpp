// Mouse-look.
//
// The engine has no camera API - 0 of OMT2's 1358 exports name a camera, eye or
// look-at - but it does not need one. The camera is a plain object reachable
// from a global, and the view matrix is rebuilt from its fields every frame:
//
//   [0x00509A50]        the viewport/camera object
//       +0x44/+0x48/+0x4C   world position, float
//       +0x50               pitch, int16
//       +0x52               yaw,   int16
//       +0x54               roll,  int16 (the game keeps this 0)
//
// The angle unit is 16384 per turn, which is not a guess: 0x00476F10 masks each
// of those three fields with 0x3FFF and uses the result to index a pair of
// tables 0x10004 bytes apart - a 16384-entry sin/cos table.
//
// What the game does with all this, measured live rather than inferred: a
// follow-cam springs the camera position towards a point behind the player and
// then aims it at him, so the camera's yaw *converges on the player's heading*.
// Sampled while the camera settled, yaw went 10008, 9430, 8830, 8309, 7543,
// 7082 - and 7082 units is 155.6 degrees, against a player heading of exactly
// 155.00 degrees. Camera yaw in degrees equals player heading in degrees, with
// no offset and no sign flip.
//
// That is what makes this cheap. Rather than fight the follow-cam by writing the
// camera's own position and angles - which means reimplementing its spring, its
// look-at, and its handedness, and getting all three right - drive the thing the
// follow-cam already follows. Turn the player, and the camera comes with him.
// That is also exactly the behaviour asked for: the character's facing redirects
// with the camera.
//
//   [0x005099E4]        the player object (set by 0x00475A40, cleared 0x0047474D)
//       +0x214/+0x218/+0x21C   world position, float
//       +0x278                 heading, float DEGREES - the authoritative one
//       +0x228                 heading, float DEGREES - follows +0x278
//       +0x704                 mode word; 0 is ordinary on-foot movement
//
// +0x228 drives both the model and the direction he walks: measured, a forward
// walk moved him along atan2(-dx, dz) == heading.
//
// Two hooks:
//
//   A. 0x0046A460 get_mouse_delta - take the deltas for ourselves and hand the
//      game zeroes, which kills its own mouse steering at the source.
//   B. 0x0047E58C - five bytes immediately after the frame's logic pass
//      (call 0x00473740 at 0x0047E582) and immediately before the two things
//      that consume the camera: the sky-layer matrix at 0x0047E5A0 and the
//      engine's render_viewport at 0x0047E6DF. Nothing writes the camera or the
//      player between those two points, so a write here is final for the frame.
//
// Hook B applies the mouse as a DELTA to whatever heading the game just
// computed, rather than forcing an absolute value. Keyboard turning therefore
// still works and composes with the mouse instead of being overwritten by it.

#include "camera_hook.h"
#include "log.h"

#include <windows.h>
#include <math.h>
#include <string.h>

static const UINT_PTR EXE_BASE = 0x00400000;

// Globals, all verified against the running process.
static const UINT_PTR G_PLAYER = 0x005099E4;
static const UINT_PTR G_VIEWPORT = 0x00509A50;
static const UINT_PTR G_CUTSCENE = 0x004F8430;   // non-zero while a scripted camera owns the view

// Set while the fire button is held. Written as a plain byte by 0x0046A3A0 (=1)
// and 0x0046A3B0 (=0), reached through the jump table at 0x0046A2BC.
static const UINT_PTR FIRE_FLAG = 0x00509834;

// Two coupled headings, both float degrees. +0x0278 is authoritative and
// +0x228 follows it - see the write in ApplyMouseLook for the measurement.
static const int PLAYER_HEADING_TARGET = 0x278;
static const int PLAYER_HEADING = 0x228;
static const int PLAYER_MODE = 0x704;      // int16, 0 = on foot
static const int VP_YAW = 0x52;            // int16, 16384 per turn

static const UINT_PTR MOUSE_FN = 0x0046A460;
static const UINT_PTR FRAME_HOOK = 0x0047E58C;

// The five bytes at the frame hook: mov eax, dword ptr [0x00509A38].
static const BYTE FRAME_EXPECTED[5] = { 0xA1, 0x38, 0x9A, 0x50, 0x00 };

// get_mouse_delta opens with `sub esp,8` (3 bytes) then `lea eax,[esp+4]`
// (4 bytes). Seven bytes, neither position-dependent, so relocating them into a
// trampoline needs no fixups.
static const BYTE MOUSE_EXPECTED[7] = { 0x83, 0xEC, 0x08, 0x8D, 0x44, 0x24, 0x04 };
static const SIZE_T MOUSE_STOLEN = 7;

// Degrees of turn a single frame may contribute. See the clamp for why.
static const float MAX_TURN_PER_FRAME = 45.0f;

static bool  s_active = false;
static float s_sensitivity = 0.15f;   // degrees of heading per pixel of mouse movement
static bool  s_invertX = false;
static bool  s_allModes = false;
static bool  s_aimWithMouse = true;

// Accumulated between the mouse hook firing and the frame hook consuming it.
static volatile LONG s_pendingX = 0;

static BYTE* s_mouseTrampoline = NULL;

typedef void (__cdecl* PFN_GetMouseDelta)(short*, short*);

// ---------------------------------------------------------------------------
// Patching helpers
// ---------------------------------------------------------------------------

static bool WriteCode(UINT_PTR at, const void* bytes, SIZE_T len)
{
    DWORD old = 0;
    if (!VirtualProtect((LPVOID)at, len, PAGE_EXECUTE_READWRITE, &old)) {
        return false;
    }
    memcpy((void*)at, bytes, len);
    DWORD ignored = 0;
    VirtualProtect((LPVOID)at, len, old, &ignored);
    FlushInstructionCache(GetCurrentProcess(), (LPCVOID)at, len);
    return true;
}

static bool Expect(UINT_PTR at, const BYTE* want, SIZE_T len, const char* what)
{
    const BYTE* got = (const BYTE*)at;
    for (SIZE_T i = 0; i < len; ++i) {
        if (got[i] != want[i]) {
            JH_INFO("camera: %s NOT hooked - unexpected byte at 0x%08X+%u "
                    "(found %02X, expected %02X)",
                    what, (unsigned)at, (unsigned)i, got[i], want[i]);
            return false;
        }
    }
    return true;
}

// Writes `jmp rel32` at `at`, padding to `len` with NOPs.
static bool WriteJump(UINT_PTR at, const void* target, SIZE_T len)
{
    BYTE patch[16];
    memset(patch, 0x90, sizeof(patch));
    patch[0] = 0xE9;
    *(LONG*)(patch + 1) = (LONG)((UINT_PTR)target - (at + 5));
    return WriteCode(at, patch, len);
}

// Executable scratch for a trampoline. Allocated rather than static so it is
// never in a page the loader marked read-only.
static BYTE* AllocCode(SIZE_T len)
{
    return (BYTE*)VirtualAlloc(NULL, len, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
}

// ---------------------------------------------------------------------------
// Hook A - the mouse
// ---------------------------------------------------------------------------

static void __cdecl MouseDetour(short* dx, short* dy)
{
    ((PFN_GetMouseDelta)s_mouseTrampoline)(dx, dy);

    if (dx) {
        InterlockedExchangeAdd(&s_pendingX, (LONG)*dx);
        *dx = 0;
    }
    if (dy) {
        // Vertical is normally dropped. The game reads it as a second
        // walk-forward trigger (dy/dt against 40.0f), never as a camera pitch,
        // and at modern frame rates that threshold is met by under a pixel per
        // frame - which is most of why the stock mouse made him wander.
        //
        // The exception is aiming. Items like the baseball launcher reuse the
        // forward/back input to raise and lower the shot while the fire button
        // is held, so dropping it there took the mouse out of aiming as well.
        // While the fire flag at 0x00509834 is set, hand the game its vertical
        // delta back and let it mean what it meant in 2001.
        //
        // Horizontal is still taken even while firing, so mouse-look keeps
        // working through a shot rather than reverting to the stock steering.
        const bool aiming = s_aimWithMouse && *(BYTE*)FIRE_FLAG != 0;
        if (!aiming) {
            *dy = 0;
        }
    }
}

// ---------------------------------------------------------------------------
// Hook B - the frame
// ---------------------------------------------------------------------------

static float Wrap360(float deg)
{
    deg = fmodf(deg, 360.0f);
    return (deg < 0.0f) ? deg + 360.0f : deg;
}

// ---------------------------------------------------------------------------
// Which object are we driving?
//
// By class NAME, read from RTTI at runtime, rather than by a hardcoded vtable
// address. Deriving the addresses statically looked easy and is a trap: these
// classes have more than one vtable, so walking RTTI backwards gives C3DJimmy
// as 0x004A372C while the pointer actually stored in the object is 0x004A373C.
// The offset differs per class, so a table built that way would be quietly wrong
// for some entries and there would be no symptom until someone rode the thing.
//
// MSVC 32-bit layout: vtable[-1] is the CompleteObjectLocator, COL+0xC is the
// TypeDescriptor, and TypeDescriptor+8 is the decorated name - ".?AVC3DJimmy@@".
// Every dereference is bounds-checked against the module image first, because
// this runs on an object the game handed us and a bad frame must not fault.
// ---------------------------------------------------------------------------

static UINT_PTR s_imageEnd = 0;

// Copied, not pointed at: this is read on the game's render thread for the life
// of the process, and borrowing the caller's config would make that correct only
// by accident of where it happens to be stored.
static char  s_classes[JH_MAX_CLASSES][JH_MAX_CLASS_NAME];
static float s_classRate[JH_MAX_CLASSES];
static int   s_classCount = 0;

// Index into the allow-list, or -1. The index is what the turn ceiling and the
// observed stock rate are both keyed by, so the lookup returns it rather than a
// yes/no.
static int JhClassIndex(const char* cls)
{
    for (int i = 0; i < s_classCount; ++i) {
        if (_stricmp(cls, s_classes[i]) == 0) {
            return i;
        }
    }
    return -1;
}

// ---------------------------------------------------------------------------
// Frame time, and what each object's own controls can do.
//
// The ceiling is a rate rather than a per-frame step because a per-frame step
// is a different limit on every machine.
//
// Measuring that rate needs one precaution, learned the hard way. The engine
// steers through a pair - +0x278 is the heading asked for, +0x228 the heading
// reached - and the controller drags the second towards the first for as long
// as they differ. So the heading keeps moving for many frames AFTER we write,
// under its own power, and a sampler that merely skips the frames it wrote on
// reads that echo back as "stock" turning. The ceiling then ratchets upward
// until it caps nothing at all: measured, the scooter's learned limit climbed
// 9 -> 26 -> 41 -> 53 -> 421 deg/s in a single session, and Jimmy's to 680.
//
// Requiring the mouse to have been quiet for a while first removes the echo,
// because by then the pair has converged and anything still turning is the
// keyboard.
// ---------------------------------------------------------------------------

static double s_qpcFreq = 0.0;
static double s_frameDt = 0.0;
static LARGE_INTEGER s_lastTick = { 0 };
static LARGE_INTEGER s_lastWriteTick = { 0 };
static float s_lastHeading = 0.0f;
static int   s_lastIdx = -1;
static float s_stockPeak[JH_MAX_CLASSES] = { 0.0f };

// How long the mouse must have been still before a sample counts.
static const double WRITE_QUIET_PERIOD = 0.5;

// Past this it is a teleport, a respawn or a scripted spin, not steering.
static const double MAX_CREDIBLE_TURN_RATE = 720.0;

static void TickFrameClock(int idx, float heading)
{
    LARGE_INTEGER now;
    QueryPerformanceCounter(&now);

    s_frameDt = 0.0;
    if (s_qpcFreq > 0.0 && s_lastTick.QuadPart) {
        const double dt = (double)(now.QuadPart - s_lastTick.QuadPart) / s_qpcFreq;
        // Shorter than half a millisecond or longer than a quarter second is a
        // hitch, an alt-tab or a load, not a frame worth scaling by.
        if (dt > 0.0005 && dt < 0.25) {
            s_frameDt = dt;

            const bool quiet = s_lastWriteTick.QuadPart == 0 ||
                (double)(now.QuadPart - s_lastWriteTick.QuadPart) / s_qpcFreq
                    > WRITE_QUIET_PERIOD;

            if (quiet && idx >= 0 && idx == s_lastIdx) {
                float d = heading - s_lastHeading;
                while (d > 180.0f) {
                    d -= 360.0f;
                }
                while (d < -180.0f) {
                    d += 360.0f;
                }
                const double rate = fabs((double)d) / dt;
                if (rate < MAX_CREDIBLE_TURN_RATE && rate > (double)s_stockPeak[idx] + 5.0) {
                    s_stockPeak[idx] = (float)rate;
                    JH_INFO("camera: %s turns at up to %.0f deg/s on its own controls",
                            s_classes[idx], (double)s_stockPeak[idx]);
                }
            }
        }
    }

    s_lastTick = now;
    s_lastHeading = heading;
    s_lastIdx = idx;
}

static bool InImage(UINT_PTR p)
{
    return p >= EXE_BASE && p < s_imageEnd;
}

// Copies the undecorated class name of `obj` into `out`. False if anything about
// the RTTI chain looks wrong.
static bool ObjectClassName(void* obj, char* out, size_t cap)
{
    if (!obj || !InImage((UINT_PTR)*(DWORD*)obj)) {
        return false;
    }
    const DWORD* vtable = *(const DWORD**)obj;
    const UINT_PTR col = vtable[-1];
    if (!InImage(col) || !InImage(col + 0x0C)) {
        return false;
    }
    const UINT_PTR td = *(const DWORD*)(col + 0x0C);
    if (!InImage(td) || !InImage(td + 8)) {
        return false;
    }

    const char* name = (const char*)(td + 8);
    if (name[0] != '.' || name[1] != '?' || name[2] != 'A') {
        return false;
    }
    name += 4;                       // past ".?AV"

    size_t n = 0;
    while (n + 1 < cap && name[n] && name[n] != '@') {
        out[n] = name[n];
        ++n;
    }
    out[n] = 0;
    return n > 0;
}

static void ApplyMouseLook()
{
    void* vp = *(void**)G_VIEWPORT;
    void* pl = *(void**)G_PLAYER;
    if (!vp || !pl) {
        return;   // menus, loading; the player global is genuinely NULLed
    }
    if (*(BYTE*)G_CUTSCENE) {
        return;   // a scripted camera owns the view - measured as 1 outside gameplay, 0 during
    }
    char cls[48];
    if (!ObjectClassName(pl, cls, sizeof(cls))) {
        return;
    }
    const bool onFoot = (strcmp(cls, "C3DJimmy") == 0);

    // The player controller dispatches on a movement mode through a four-entry
    // jump table at 0x00438BA4 (0x00438B1E reads the word, 0x00438B2A jumps).
    // Mode 0 is ordinary on-foot movement. Other modes are Jimmy's own
    // controller doing something else - the jetpack, most likely - and stand
    // down by default rather than being steered on an untested assumption,
    // which means stock controls there rather than broken ones.
    //
    // The word belongs to that controller, so it is only read for Jimmy. On
    // anything else +0x704 is not a mode at all and the value is meaningless:
    // the scooter reported 9359 there, which is simply whatever C3DJeep keeps
    // at that offset.
    const short mode = onFoot ? *(short*)((BYTE*)pl + PLAYER_MODE) : (short)0;
    const int  idx = JhClassIndex(cls);
    const bool classOk = (idx >= 0);
    const bool modeOk = !onFoot || mode == 0 || s_allModes;
    const bool allowed = classOk && modeOk;

    // Before any early return, so the clock stays continuous and the sampler
    // keeps learning even while mouse-look is standing down. The heading it
    // watches is the one actually reached, not the one asked for: that is what
    // the player sees the object do, and it is what the ceiling has to bound.
    TickFrameClock(idx, *(float*)((BYTE*)pl + PLAYER_HEADING));

    static char lastCls[48] = { 0 };
    static short lastMode = -1;
    if (mode != lastMode || strcmp(cls, lastCls) != 0) {
        lastMode = mode;
        strncpy_s(lastCls, sizeof(lastCls), cls, _TRUNCATE);

        // Name the gate that actually fired. These two stand-downs have entirely
        // different fixes, and reporting the class one for both sent a search
        // for a missing class name when the mode gate was what stopped it.
        const char* why =
            allowed  ? "active" :
            !classOk ? "standing down (add the class to [mouse] Objects to steer it)"
                     : "standing down (this movement mode is not steered - "
                       "[mouse] AllModes = 1 overrides)";
        if (onFoot) {
            JH_INFO("camera: now driving %s (movement mode %d) - mouse-look %s",
                    cls, (int)mode, why);
        } else {
            JH_INFO("camera: now driving %s - mouse-look %s", cls, why);
        }
    }
    if (!allowed) {
        return;
    }

    LONG raw = InterlockedExchange(&s_pendingX, 0);
    if (raw == 0) {
        return;
    }

    // Sign settled by playing it, which is the only way it could be settled: the
    // chain runs mouse -> dx (returned as centre-minus-cursor, so already
    // negated) -> heading in degrees -> the follow-cam's yaw -> a view matrix
    // built from three negated Euler angles, and the handedness at the far end
    // is not recoverable from the disassembly without rendering something.
    // Measured: this way round is right-is-right.
    float delta = (float)raw * s_sensitivity;
    if (s_invertX) {
        delta = -delta;
    }

    // A single frame should never be able to spin you round. This is not a feel
    // control - at any sane sensitivity an ordinary mouse movement is nowhere
    // near it - it is a guard against one frame receiving an absurd delta: a
    // frame hitch that lets several frames' worth of movement pile up, the
    // pointer being warped by something else, or the cursor hitting the edge of
    // the window and reporting the whole half-width at once.
    if (delta > MAX_TURN_PER_FRAME) {
        delta = MAX_TURN_PER_FRAME;
    } else if (delta < -MAX_TURN_PER_FRAME) {
        delta = -MAX_TURN_PER_FRAME;
    }

    // Hold the mouse to what this object's own controls achieve.
    //
    // A ceiling on the RATE, with the object still moved instantly. The
    // alternative - moving only the asked-for heading and letting the engine
    // close the gap - sounds more faithful and plays worse: holding a turn key
    // advances that heading continuously and opens the gap to its full lock, so
    // it turns at the maximum, while one frame of mouse movement opens a gap of
    // only a few degrees and therefore crawls. Tried, and it was slower than the
    // keyboard rather than equal to it. Capping the rate keeps the mouse's
    // authority and takes away only the part that was never earned: cornering
    // faster than the vehicle can.
    const float configured = (idx >= 0) ? s_classRate[idx] : JH_RATE_UNCAPPED;
    const double limit = (configured > 0.0f) ? (double)configured
                       : (configured < 0.0f) ? (double)s_stockPeak[idx]
                       : 0.0;
    // A learned ceiling is 0 until the game has been seen turning the thing on
    // its own, and 0 means "not known yet", which leaves the mouse working
    // rather than locking up.
    if (limit > 0.0 && s_frameDt > 0.0) {
        const double step = limit * s_frameDt;
        if ((double)delta > step) {
            delta = (float)step;
        } else if ((double)delta < -step) {
            delta = (float)-step;
        }
    }

    // Turn the LEADER and let the follower match, rather than shoving the
    // follower and having the leader drag it back.
    //
    // Measured: nudging +0x228 alone from 114.54 to 174.54 left +0x0278 sitting
    // at 114.54, and over the next second the heading came back and then tracked
    // +0x0278 value-for-value (138.29/138.29, 137.42/137.42, 94.54/94.54). So
    // +0x0278 is authoritative and +0x228 follows it.
    //
    // That is the whole of the wall bug: writing only the follower means the
    // moment anything stops the pair being dragged along - the camera jammed
    // against geometry, say - the leader wins and he snaps back to facing the way
    // it wants. Writing both also removes the lag between them, which is what the
    // turn felt like it had.
    // Add the mouse's own contribution to each of the pair, and nothing else.
    //
    // The obvious-looking version - set the follower equal to the leader - is
    // wrong, and measurably so. The game turns Jimmy by advancing the leader and
    // letting the follower chase it at a governed rate; the gap between them
    // pins at exactly 20 degrees under sustained keyboard turning, which is that
    // governor working. Assigning follower = leader deletes it, so holding a
    // turn key drives him at the leader's full rate instead of the governed one,
    // and a mouse turn in the same direction stacks on top of an already
    // ungoverned keyboard turn. That is the spin.
    //
    // Giving each field only the mouse delta leaves the governor intact for the
    // keyboard while the mouse still moves both immediately, so mouse-look stays
    // sharp and A/D keep their stock feel.
    //
    float* lead = (float*)((BYTE*)pl + PLAYER_HEADING_TARGET);
    float* follow = (float*)((BYTE*)pl + PLAYER_HEADING);

    *lead = Wrap360(*lead + delta);
    *follow = Wrap360(*follow + delta);

    // Starts the quiet period the rate sampler waits out, so the turning this
    // write causes over the next several frames is never measured as the
    // object's own.
    s_lastWriteTick = s_lastTick;

    const float h = *follow;

    static volatile LONG n = 0;
    LONG i = InterlockedIncrement(&n);
    if (g_jhLogLevel >= JH_LOG_DEBUG && (i <= 5 || (i % 600) == 0)) {
        JH_DEBUG("camera: mouse %+ld px -> heading %+.2f deg -> %.2f (camera yaw %d)",
                 raw, delta, h, (int)*(short*)((BYTE*)vp + VP_YAW));
    }
}

static UINT_PTR s_frameReturn = FRAME_HOOK + 5;

// The frame hook has to run our code and then the five bytes it displaced. Naked
// so nothing the compiler emits can disturb the register state the game's next
// instruction depends on - only eax is written by the stolen instruction, but
// the game reads ebx, esi and edi across this point.
static __declspec(naked) void FrameDetour()
{
    __asm {
        pushad
        pushfd
        call ApplyMouseLook
        popfd
        popad
        mov  eax, dword ptr [0x00509A38]   // the instruction we displaced
        jmp  [s_frameReturn]
    }
}

// ---------------------------------------------------------------------------
// Install
// ---------------------------------------------------------------------------

bool JhCameraActive()
{
    return s_active;
}

void JhInstallCameraHook(const JhConfig& cfg)
{
    if (cfg.mouseMode != JH_MOUSE_LOOK) {
        return;
    }

    if ((UINT_PTR)GetModuleHandleA(NULL) != EXE_BASE) {
        JH_INFO("camera: main module is not at 0x%08X - mouse-look unavailable",
                (unsigned)EXE_BASE);
        return;
    }
    if (!Expect(MOUSE_FN, MOUSE_EXPECTED, MOUSE_STOLEN, "get_mouse_delta") ||
        !Expect(FRAME_HOOK, FRAME_EXPECTED, sizeof(FRAME_EXPECTED), "the frame")) {
        JH_INFO("camera: this is not the build these offsets came from - mouse-look off");
        return;
    }

    {
        PIMAGE_DOS_HEADER dos = (PIMAGE_DOS_HEADER)EXE_BASE;
        PIMAGE_NT_HEADERS nt = (PIMAGE_NT_HEADERS)(EXE_BASE + dos->e_lfanew);
        s_imageEnd = EXE_BASE + nt->OptionalHeader.SizeOfImage;
    }
    memcpy(s_classes, cfg.mouseClasses, sizeof(s_classes));
    memcpy(s_classRate, cfg.mouseClassRate, sizeof(s_classRate));
    s_classCount = cfg.mouseClassCount;
    {
        LARGE_INTEGER freq;
        s_qpcFreq = QueryPerformanceFrequency(&freq) ? (double)freq.QuadPart : 0.0;
    }
    s_sensitivity = cfg.mouseSensitivity / 100.0f * 0.15f;
    s_invertX = cfg.mouseInvertX;
    s_allModes = cfg.mouseAllModes;
    s_aimWithMouse = cfg.mouseAimWithMouse;

    // Trampoline for get_mouse_delta: the seven stolen bytes, then back.
    s_mouseTrampoline = AllocCode(MOUSE_STOLEN + 5);
    if (!s_mouseTrampoline) {
        JH_INFO("camera: could not allocate a trampoline - mouse-look off");
        return;
    }
    memcpy(s_mouseTrampoline, (const void*)MOUSE_FN, MOUSE_STOLEN);
    s_mouseTrampoline[MOUSE_STOLEN] = 0xE9;
    *(LONG*)(s_mouseTrampoline + MOUSE_STOLEN + 1) =
        (LONG)((MOUSE_FN + MOUSE_STOLEN) - ((UINT_PTR)s_mouseTrampoline + MOUSE_STOLEN + 5));

    if (!WriteJump(MOUSE_FN, (void*)&MouseDetour, MOUSE_STOLEN)) {
        JH_INFO("camera: could not patch get_mouse_delta - mouse-look off");
        return;
    }
    if (!WriteJump(FRAME_HOOK, (void*)&FrameDetour, sizeof(FRAME_EXPECTED))) {
        JH_INFO("camera: could not patch the frame hook - mouse-look half-installed, "
                "the mouse is now inert");
        return;
    }

    s_active = true;
    JH_INFO("camera: mouse-look on - %0.3f deg per pixel%s",
            (double)s_sensitivity, s_invertX ? ", X inverted" : "");
    JH_INFO("camera: the mouse turns Jimmy and the game's own follow-cam swings the "
            "camera round with him");
    for (int i = 0; i < cfg.mouseClassCount; ++i) {
        const float r = cfg.mouseClassRate[i];
        if (r > 0.0f) {
            JH_INFO("camera: steering %s, turning no faster than %.0f deg/s",
                    cfg.mouseClasses[i], (double)r);
        } else if (r < 0.0f) {
            JH_INFO("camera: steering %s, turning no faster than its own controls manage "
                    "(learned by watching)", cfg.mouseClasses[i]);
        } else {
            JH_INFO("camera: steering %s, turn rate uncapped", cfg.mouseClasses[i]);
        }
    }
}

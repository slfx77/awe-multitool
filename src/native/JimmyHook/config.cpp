#include "config.h"
#include "log.h"

#include <stdio.h>
#include <string.h>
#include <stdlib.h>

// ---------------------------------------------------------------------------
// Key names
// ---------------------------------------------------------------------------

struct KeyName {
    const char* name;
    BYTE vk;
};

// Friendly aliases first; the letter/digit/F-key ranges are handled
// programmatically so this table stays short.
static const KeyName kNamedKeys[] = {
    { "UP",         VK_UP },        { "DOWN",       VK_DOWN },
    { "LEFT",       VK_LEFT },      { "RIGHT",      VK_RIGHT },
    { "SPACE",      VK_SPACE },     { "SPACEBAR",   VK_SPACE },
    { "TAB",        VK_TAB },
    { "RETURN",     VK_RETURN },    { "ENTER",      VK_RETURN },
    { "CONTROL",    VK_CONTROL },   { "CTRL",       VK_CONTROL },
    { "SHIFT",      VK_SHIFT },
    { "ALT",        VK_MENU },      { "MENU",       VK_MENU },
    { "ESCAPE",     VK_ESCAPE },    { "ESC",        VK_ESCAPE },
    { "INSERT",     VK_INSERT },    { "INS",        VK_INSERT },
    { "DELETE",     VK_DELETE },    { "DEL",        VK_DELETE },
    { "HOME",       VK_HOME },      { "END",        VK_END },
    { "PAGEUP",     VK_PRIOR },     { "PRIOR",      VK_PRIOR },
    { "PAGEDOWN",   VK_NEXT },      { "NEXT",       VK_NEXT },
    { "BACKSPACE",  VK_BACK },      { "BACK",       VK_BACK },
    { "CAPSLOCK",   VK_CAPITAL },   { "PAUSE",      VK_PAUSE },
    { "COMMA",      VK_OEM_COMMA }, { "PERIOD",     VK_OEM_PERIOD },
    { "SLASH",      VK_OEM_2 },     { "SEMICOLON",  VK_OEM_1 },
    { "APOSTROPHE", VK_OEM_7 },     { "GRAVE",      VK_OEM_3 },
    { "TILDE",      VK_OEM_3 },     { "MINUS",      VK_OEM_MINUS },
    { "EQUALS",     VK_OEM_PLUS },  { "LBRACKET",   VK_OEM_4 },
    { "RBRACKET",   VK_OEM_6 },     { "BACKSLASH",  VK_OEM_5 },
};

// Parse a key name into a virtual-key code. Returns 0 on failure (0 is not a
// usable VK, so it doubles as the error value).
static BYTE ParseKeyName(const char* s)
{
    if (!s || !*s) {
        return 0;
    }

    size_t len = strlen(s);

    // Single letter or digit.
    if (len == 1) {
        char c = s[0];
        if (c >= 'A' && c <= 'Z') return (BYTE)c;
        if (c >= 'a' && c <= 'z') return (BYTE)(c - 'a' + 'A');
        if (c >= '0' && c <= '9') return (BYTE)c;
        return 0;
    }

    // F1 - F24
    if ((s[0] == 'F' || s[0] == 'f') && len <= 3) {
        bool digits = true;
        for (size_t i = 1; i < len; ++i) {
            if (s[i] < '0' || s[i] > '9') { digits = false; break; }
        }
        if (digits) {
            int n = atoi(s + 1);
            if (n >= 1 && n <= 24) {
                return (BYTE)(VK_F1 + n - 1);
            }
        }
    }

    // NUMPAD0 - NUMPAD9
    if (_strnicmp(s, "NUMPAD", 6) == 0 && len == 7 && s[6] >= '0' && s[6] <= '9') {
        return (BYTE)(VK_NUMPAD0 + (s[6] - '0'));
    }

    // Raw hex escape hatch, e.g. 0x4D
    if (len > 2 && s[0] == '0' && (s[1] == 'x' || s[1] == 'X')) {
        long v = strtol(s + 2, NULL, 16);
        if (v > 0 && v <= 0xFF) {
            return (BYTE)v;
        }
    }

    for (size_t i = 0; i < _countof(kNamedKeys); ++i) {
        if (_stricmp(s, kNamedKeys[i].name) == 0) {
            return kNamedKeys[i].vk;
        }
    }
    return 0;
}

const char* JhVkName(BYTE vk)
{
    // Rotating pool, not a single buffer: log lines routinely name two keys
    // ("W -> UP"), and a single static would make both arguments print the same
    // string. Four slots covers every call site here.
    static char pool[4][16];
    static unsigned turn = 0;
    char* buf = pool[turn++ & 3];
    const size_t cap = sizeof(pool[0]);

    // Our own sentinel rather than a real key name. Anyone who writes the raw
    // code 0x07 in controls.ini gets this too, which is accurate: it is the
    // slot nothing reads.
    if (vk == JH_VK_UNBOUND) {
        return "(unbound)";
    }
    if ((vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9')) {
        buf[0] = (char)vk; buf[1] = 0;
        return buf;
    }
    if (vk >= VK_F1 && vk <= VK_F24) {
        _snprintf_s(buf, cap, _TRUNCATE, "F%d", vk - VK_F1 + 1);
        return buf;
    }
    if (vk >= VK_NUMPAD0 && vk <= VK_NUMPAD9) {
        _snprintf_s(buf, cap, _TRUNCATE, "NUMPAD%d", vk - VK_NUMPAD0);
        return buf;
    }
    for (size_t i = 0; i < _countof(kNamedKeys); ++i) {
        if (kNamedKeys[i].vk == vk) {
            _snprintf_s(buf, cap, _TRUNCATE, "%s", kNamedKeys[i].name);
            return buf;
        }
    }
    _snprintf_s(buf, cap, _TRUNCATE, "0x%02X", vk);
    return buf;
}

// ---------------------------------------------------------------------------
// Actions
// ---------------------------------------------------------------------------

// The virtual key the 2001 engine actually tests for each action. Verified by
// scanning Neutron.exe for references into the keystate array at 0x00509838:
// every one of these indices has live xrefs.
//
// Several actions have more than one stock key. Jump in particular is a
// three-way OR of INSERT, SHIFT and NUMPAD0 - the same triple appears at
// 0x004378DD/E6/EF, 0x0041D471/7E/8B, 0x004215C4/CC/D4 and 0x0042A775/7E/87.
// INSERT is the one used here, so that unbinding SHIFT (which is what most
// people want - it is a modifier, not a jump button) cannot disturb Jump.
struct Action {
    const char* name;
    BYTE engineVk;
};

static const Action kActions[] = {
    { "MoveForward",  VK_UP },
    { "MoveBack",     VK_DOWN },
    { "TurnLeft",     VK_LEFT },
    { "TurnRight",    VK_RIGHT },
    { "Jump",         VK_INSERT },
    { "Fire",         VK_RETURN },
    { "GadgetScreen", VK_TAB },
    { "Menu",         VK_ESCAPE },
    { "Back",         VK_ESCAPE },
};

static const Action* FindAction(const char* name)
{
    for (size_t i = 0; i < _countof(kActions); ++i) {
        if (_stricmp(name, kActions[i].name) == 0) {
            return &kActions[i];
        }
    }
    return NULL;
}

// ---------------------------------------------------------------------------
// Presets
// ---------------------------------------------------------------------------

struct Pair { BYTE from, to; };

// WASD movement, SPACE to jump, and SHIFT unbound. SPACE loses its secondary
// "open gadget screen" role, which TAB still covers; SHIFT loses jump, which it
// only ever had as one of three stock jump keys, and which makes it impossible
// to walk-and-hold anything else with the left hand.
// W/A/S/D themselves have zero references in the game's keystate array, so
// binding them cannot shadow an existing function.
static const Pair kModernPreset[] = {
    { 'W', VK_UP },
    { 'S', VK_DOWN },
    { 'A', VK_LEFT },
    { 'D', VK_RIGHT },
    { VK_SPACE, VK_INSERT },
    { VK_SHIFT, JH_VK_UNBOUND },
};

// ---------------------------------------------------------------------------
// Parsing
// ---------------------------------------------------------------------------

// Accept the usual spellings so nobody has to guess: 1/0, on/off, yes/no,
// true/false. Anything unrecognised keeps the current value.
static bool ParseBool(const char* s, bool current)
{
    if (!s || !*s) {
        return current;
    }
    if (_stricmp(s, "1") == 0 || _stricmp(s, "on") == 0 ||
        _stricmp(s, "yes") == 0 || _stricmp(s, "true") == 0) {
        return true;
    }
    if (_stricmp(s, "0") == 0 || _stricmp(s, "off") == 0 ||
        _stricmp(s, "no") == 0 || _stricmp(s, "false") == 0) {
        return false;
    }
    return current;
}

void JhConfigDefaults(JhConfig& cfg)
{
    cfg.present = false;
    cfg.identity = true;
    cfg.logLevel = JH_LOG_INFO;
    cfg.remapCount = 0;
    cfg.unbindCount = 0;
    // Off by default: with no controls.ini the game must behave exactly as it
    // shipped, and pausing on focus loss is what it shipped with.
    cfg.suppressFocusLoss = false;
    cfg.altTabFriendly = false;
    cfg.mouseMode = JH_MOUSE_STOCK;
    cfg.mouseSensitivity = 100;
    cfg.mouseInvertX = false;
    cfg.mouseAllModes = false;
    cfg.mouseAimWithMouse = true;
    // Jimmy on foot, and the scooter. Both confirmed by playing them; every
    // other class stands down and says so in the log.
    //
    // Jimmy is uncapped because outrunning his slow keyboard turn is the whole
    // point of mouse-look on foot. The scooter is capped to its own handling:
    // uncapped, the mouse takes corners the vehicle cannot, which makes the game
    // quietly easier than it was designed to be.
    memset(cfg.mouseClasses, 0, sizeof(cfg.mouseClasses));
    strncpy_s(cfg.mouseClasses[0], JH_MAX_CLASS_NAME, "C3DJimmy", _TRUNCATE);
    cfg.mouseClassRate[0] = JH_RATE_UNCAPPED;
    strncpy_s(cfg.mouseClasses[1], JH_MAX_CLASS_NAME, "C3DJeep", _TRUNCATE);
    cfg.mouseClassRate[1] = JH_RATE_STOCK;
    cfg.mouseClassCount = 2;
    cfg.widescreen = false;
    cfg.widescreenWidth = 848;   // 848/480 = 1.767, and 848*3 = 2544 still fits 2560
    cfg.widescreenHud = true;
    for (int i = 0; i < 256; ++i) {
        cfg.map[i] = (BYTE)i;
    }
}

static char* Trim(char* s)
{
    while (*s == ' ' || *s == '\t' || *s == '\r' || *s == '\n') {
        ++s;
    }
    char* end = s + strlen(s);
    while (end > s) {
        char c = end[-1];
        if (c != ' ' && c != '\t' && c != '\r' && c != '\n') {
            break;
        }
        *--end = 0;
    }
    return s;
}

static void Bind(JhConfig& cfg, BYTE physical, BYTE engine, const char* why)
{
    if (physical == 0) {
        return;
    }
    if (cfg.map[physical] != physical && cfg.map[physical] != engine) {
        JH_INFO("config: warning - %s is bound twice (was -> %s, now -> %s)",
                JhVkName(physical), JhVkName(cfg.map[physical]), JhVkName(engine));
    }
    cfg.map[physical] = engine;
    JH_DEBUG("config: bind %s -> %s (%s)", JhVkName(physical), JhVkName(engine), why);
}

static void ApplyPreset(JhConfig& cfg, const char* preset)
{
    if (_stricmp(preset, "modern") == 0) {
        for (size_t i = 0; i < _countof(kModernPreset); ++i) {
            Bind(cfg, kModernPreset[i].from, kModernPreset[i].to, "preset=modern");
        }
        JH_INFO("config: applied preset 'modern'");
    } else if (_stricmp(preset, "original") == 0 || _stricmp(preset, "stock") == 0) {
        JH_INFO("config: preset 'original' - identity mapping");
    } else {
        JH_INFO("config: warning - unknown preset '%s', treating as 'original'", preset);
    }
}

// Read the whole file. controls.ini is a handful of lines; a 64 KB ceiling is
// generous and avoids any streaming logic inside DllMain.
static char* ReadWholeFile(const char* path, DWORD* sizeOut)
{
    HANDLE h = CreateFileA(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (h == INVALID_HANDLE_VALUE) {
        return NULL;
    }
    DWORD size = GetFileSize(h, NULL);
    if (size == INVALID_FILE_SIZE || size > 64 * 1024) {
        CloseHandle(h);
        return NULL;
    }
    char* buf = (char*)HeapAlloc(GetProcessHeap(), 0, size + 1);
    if (!buf) {
        CloseHandle(h);
        return NULL;
    }
    DWORD got = 0;
    if (!ReadFile(h, buf, size, &got, NULL)) {
        got = 0;
    }
    CloseHandle(h);
    buf[got] = 0;
    *sizeOut = got;
    return buf;
}

bool JhConfigLoad(JhConfig& cfg, const char* iniPath)
{
    JhConfigDefaults(cfg);

    DWORD size = 0;
    char* text = ReadWholeFile(iniPath, &size);
    if (!text) {
        JH_INFO("config: %s not found - identity mapping, hook is a no-op", iniPath);
        return false;
    }
    cfg.present = true;
    JH_INFO("config: loaded %s (%lu bytes)", iniPath, (unsigned long)size);

    // Two passes over an untouched buffer. Pass 0 handles [general] so that
    // `log = debug` is live before the binds are logged and `preset` is applied
    // before the explicit per-action overrides that must win over it. Each line
    // is copied out first, because tokenising a value is destructive and pass 1
    // has to see the original text again.
    char section[64];
    char line[512];
    for (int pass = 0; pass < 2; ++pass) {
        const char* p = text;
        section[0] = 0;
        while (*p) {
            const char* eol = strchr(p, '\n');
            size_t len = eol ? (size_t)(eol - p) : strlen(p);
            if (len >= sizeof(line)) {
                len = sizeof(line) - 1;
            }
            memcpy(line, p, len);
            line[len] = 0;
            p = eol ? eol + 1 : p + strlen(p);

            char* semi = strpbrk(line, ";#");
            if (semi) {
                *semi = 0;
            }
            char* s = Trim(line);
            if (*s == 0) {
                continue;
            }

            if (*s == '[') {
                char* close = strchr(s, ']');
                if (close) {
                    *close = 0;
                    strncpy_s(section, sizeof(section), Trim(s + 1), _TRUNCATE);
                }
                continue;
            }

            char* eq = strchr(s, '=');
            if (!eq) {
                continue;
            }
            *eq = 0;
            char* key = Trim(s);
            char* val = Trim(eq + 1);

            if (pass == 0 && _stricmp(section, "general") == 0) {
                if (_stricmp(key, "log") == 0) {
                    if (_stricmp(val, "off") == 0)        cfg.logLevel = JH_LOG_OFF;
                    else if (_stricmp(val, "debug") == 0) cfg.logLevel = JH_LOG_DEBUG;
                    else                                  cfg.logLevel = JH_LOG_INFO;
                    g_jhLogLevel = cfg.logLevel;
                } else if (_stricmp(key, "preset") == 0) {
                    ApplyPreset(cfg, val);
                }
            } else if (pass == 0 && _stricmp(section, "video") == 0) {
                if (_stricmp(key, "Widescreen") == 0) {
                    cfg.widescreen = ParseBool(val, cfg.widescreen);
                } else if (_stricmp(key, "Width") == 0) {
                    int w = atoi(val);
                    if (w > 0) {
                        cfg.widescreenWidth = w;
                    }
                } else if (_stricmp(key, "WidescreenHud") == 0) {
                    cfg.widescreenHud = ParseBool(val, cfg.widescreenHud);
                }
            } else if (pass == 0 && _stricmp(section, "compat") == 0) {
                if (_stricmp(key, "SuppressFocusLoss") == 0) {
                    cfg.suppressFocusLoss = ParseBool(val, cfg.suppressFocusLoss);
                    JH_INFO("config: SuppressFocusLoss = %s",
                            cfg.suppressFocusLoss ? "on" : "off");
                } else if (_stricmp(key, "AltTabFriendly") == 0) {
                    cfg.altTabFriendly = ParseBool(val, cfg.altTabFriendly);
                    JH_INFO("config: AltTabFriendly = %s", cfg.altTabFriendly ? "on" : "off");
                }
            } else if (pass == 0 && _stricmp(section, "mouse") == 0) {
                if (_stricmp(key, "Mode") == 0) {
                    if (_stricmp(val, "off") == 0 || _stricmp(val, "0") == 0) {
                        cfg.mouseMode = JH_MOUSE_OFF;
                    } else if (_stricmp(val, "steer") == 0 || _stricmp(val, "turn") == 0) {
                        cfg.mouseMode = JH_MOUSE_STEER;
                    } else if (_stricmp(val, "look") == 0 || _stricmp(val, "camera") == 0) {
                        cfg.mouseMode = JH_MOUSE_LOOK;
                    } else if (_stricmp(val, "stock") == 0 || _stricmp(val, "original") == 0) {
                        cfg.mouseMode = JH_MOUSE_STOCK;
                    } else {
                        JH_INFO("config: warning - unknown mouse Mode '%s' "
                                "(expected look, off, steer or stock)", val);
                    }
                } else if (_stricmp(key, "Sensitivity") == 0) {
                    int v = atoi(val);
                    if (v >= 10 && v <= 1000) {
                        cfg.mouseSensitivity = v;
                    } else {
                        JH_INFO("config: warning - mouse Sensitivity %s out of range "
                                "(10-1000), keeping %d", val, cfg.mouseSensitivity);
                    }
                } else if (_stricmp(key, "InvertX") == 0) {
                    cfg.mouseInvertX = ParseBool(val, cfg.mouseInvertX);
                } else if (_stricmp(key, "AllModes") == 0) {
                    cfg.mouseAllModes = ParseBool(val, cfg.mouseAllModes);
                } else if (_stricmp(key, "AimWithMouse") == 0) {
                    cfg.mouseAimWithMouse = ParseBool(val, cfg.mouseAimWithMouse);
                } else if (_stricmp(key, "Objects") == 0) {
                    // An explicit list replaces the default rather than adding
                    // to it, so a class can be removed as well as added.
                    cfg.mouseClassCount = 0;
                    char* ctx = NULL;
                    for (char* tok = strtok_s(val, ", 	", &ctx);
                         tok && cfg.mouseClassCount < JH_MAX_CLASSES;
                         tok = strtok_s(NULL, ", 	", &ctx)) {
                        // "Name", "Name:stock" or "Name:<degrees per second>".
                        // The colon is split off before the name is stored so a
                        // bare name keeps meaning exactly what it always did.
                        float rate = JH_RATE_UNCAPPED;
                        char* colon = strchr(tok, ':');
                        if (colon) {
                            *colon = 0;
                            const char* spec = Trim(colon + 1);
                            if (_stricmp(spec, "stock") == 0) {
                                rate = JH_RATE_STOCK;
                            } else if (_stricmp(spec, "off") == 0 ||
                                       _stricmp(spec, "none") == 0) {
                                rate = JH_RATE_UNCAPPED;
                            } else {
                                double v = atof(spec);
                                if (v > 0.0 && v <= 10000.0) {
                                    rate = (float)v;
                                } else {
                                    JH_INFO("config: warning - turn limit '%s' for %s is not "
                                            "'stock', 'off' or a positive number of degrees "
                                            "per second - leaving %s uncapped", spec, tok, tok);
                                }
                            }
                        }
                        strncpy_s(cfg.mouseClasses[cfg.mouseClassCount],
                                  JH_MAX_CLASS_NAME, tok, _TRUNCATE);
                        cfg.mouseClassRate[cfg.mouseClassCount] = rate;
                        ++cfg.mouseClassCount;
                    }
                    JH_INFO("config: mouse-look will steer %d class%s",
                            cfg.mouseClassCount, cfg.mouseClassCount == 1 ? "" : "es");
                }
            } else if (pass == 1 && _stricmp(section, "keyboard") == 0) {
                const Action* act = FindAction(key);
                if (!act) {
                    JH_INFO("config: warning - unknown action '%s'", key);
                } else {
                    // Comma or space separated list of physical keys.
                    char* ctx = NULL;
                    for (char* tok = strtok_s(val, ", \t", &ctx); tok;
                         tok = strtok_s(NULL, ", \t", &ctx)) {
                        BYTE vk = ParseKeyName(tok);
                        if (vk == 0) {
                            JH_INFO("config: warning - unknown key '%s' for %s", tok, key);
                        } else {
                            Bind(cfg, vk, act->engineVk, key);
                        }
                    }
                }
            } else if (pass == 1 && _stricmp(section, "remap") == 0) {
                BYTE from = ParseKeyName(key);
                // "NONE" is an unbind, not a key: the press is routed to a slot
                // the game never reads, so the key stops doing whatever the
                // 2001 build had it doing.
                const bool unbind = _stricmp(val, "none") == 0 ||
                                    _stricmp(val, "off") == 0 ||
                                    strcmp(val, "-") == 0;
                BYTE to = unbind ? (BYTE)JH_VK_UNBOUND : ParseKeyName(val);
                if (from == 0 || to == 0) {
                    JH_INFO("config: warning - bad [remap] line '%s = %s'", key, val);
                } else {
                    Bind(cfg, from, to, unbind ? "unbind" : "remap");
                }
            }
        }
    }

    HeapFree(GetProcessHeap(), 0, text);

    cfg.remapCount = 0;
    cfg.unbindCount = 0;
    for (int i = 0; i < 256; ++i) {
        if (cfg.map[i] != (BYTE)i) {
            ++cfg.remapCount;
            if (cfg.map[i] == JH_VK_UNBOUND) {
                ++cfg.unbindCount;
            }
        }
    }
    cfg.identity = (cfg.remapCount == 0);
    return true;
}

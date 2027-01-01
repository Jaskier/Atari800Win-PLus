/****************************************************************************
File    : a800_shim.c
@(#) #IS# Cross-platform platform layer for the Atari800Win PLus C core.
@(#) #LM# 2026-12-28
@(#) #NOTE# The upstream core (Atari800/src) was written against the Windows
         platform layer in Sources/Core (*_win.c, registry.c, timing.c) and
         the GUI control hooks in Sources/ *.cpp files. None of those compile
         cross-platform. This file supplies, in plain C, every symbol the core
         references but that the Windows build provides elsewhere:
           - the g_* platform control structs (g_Screen/g_Input/g_Misc/g_Sound)
           - the CFG_* ROM-path config + CFG_MatchTextParameter
           - the GUI control hooks (InitialiseMachine/HandleResetEvent/
             SelectCartType/Timer_Start)
           - monitor console + registry stubs
           - the PLATFORM_* abstraction (Atari800/src/platform.h)
         plus the a800_* C API (a800_net.h) that the .NET/Avalonia GUI drives.
         Audio, display and input are intentionally minimal here: this file
         proves boot + video + the frame loop. miniaudio and real input wiring
         land next. See native/NOTES.md.
****************************************************************************/

#include "a800_types.h"   /* config.h + portable base types (windows.h on _WIN32) */
#include "a800_net.h"     /* the C API this file implements */
#ifdef _WIN32
#include <io.h>           /* _pipe/_read/_write/_close/_dup/_fdopen (monitor bridge) */
#include <fcntl.h>        /* _O_TEXT */
#else
#include <unistd.h>
#endif
#include "monitor.h"      /* MONITOR_Run */
#include "cpu.h"          /* CPU_cim_encountered */

/* Core umbrella: platform.h + every Atari800/src header (Atari800_*, CARTRIDGE_*,
   Colours_*, Screen_atari, the per-frame functions, memory/CPU/GTIA/... state). */
#include "atari800.h"
#include "log.h"

/* Platform control-struct definitions + extern decls for the g_* globals the
   core reaches into. Patched to be portable (no D3D / no live Windows deps). */
#include "globals.h"      /* g_nTestVal, g_ulAtariState, ATARI_* state flags */
#include "display_win.h"  /* struct ScreenCtrl_t, g_Screen */
#include "input_win.h"    /* struct InputCtrl_t,  g_Input  */
#include "input.h"        /* INPUT_key_code / INPUT_key_shift / INPUT_key_consol */
#include "akey.h"         /* AKEY_* key codes */
#include "misc_win.h"     /* struct MiscCtrl_t,   g_Misc, Misc_* decls       */
#include "sound_win.h"    /* struct SoundCtrl_t,  g_Sound  */
#include "cfg.h"          /* CFG_*_filename decls + CFG_MatchTextParameter   */
#include "esc.h"           /* ESC_enable_sio_patch + ESC_UpdatePatches        */
#include "devices.h"       /* Devices_enable_{h,p,r}_patch                    */
#include "antic.h"          /* ANTIC_artif_mode + ANTIC_UpdateArtifacting      */
#include "colours.h"        /* Colours_setup levels + Colours_external         */
#include "colours_external.h" /* COLOURS_EXTERNAL_ReadFilename/Remove (.act)  */
#include "sio.h"           /* SIO_Dismount, SIO_drive_status, SIO_filename     */
#include "cassette.h"      /* CASSETTE_* (tape)                          */
#include "cartridge.h"     /* CARTRIDGE_* (cartridge type dialog)        */

#include <string.h>
#include "miniaudio.h"    /* audio playback device (third_party/) */
#include <stdio.h>   /* temporary debug prints — remove once the boot crash is fixed */
#include <stdio.h>

/* =========================================================================
   Platform control globals.
   The structs are defined by the patched *_win.h headers; here we provide the
   storage. Zero-initialised is the correct boot state (the core's own init
   populates the fields it needs). g_ulAtariState starts UNINITIALIZED, exactly
   as Atari800_Initialise sets it.
   ========================================================================= */
struct ScreenCtrl_t g_Screen;
struct InputCtrl_t  g_Input;
struct MiscCtrl_t   g_Misc;
struct SoundCtrl_t  g_Sound;
int                 g_nTestVal     = 0;
ULONG               g_ulAtariState = ATARI_UNINITIALIZED;

/* =========================================================================
   ROM / BASIC image paths (CFG_*). The Windows build fills these from the
   registry; the .NET GUI fills them via a800_set_rom_path(). Empty string means
   "not set" (Util_filenamenotset semantics downstream).
   ========================================================================= */
char CFG_osa_filename[FILENAME_MAX];
char CFG_osb_filename[FILENAME_MAX];
char CFG_xlxe_filename[FILENAME_MAX];
char CFG_5200_filename[FILENAME_MAX];
char CFG_basic_filename[FILENAME_MAX];

/* Case-insensitive search of `param` within cfg_strings; returns the matching
   index or -1. Mirrors the config-helper semantics the core relies on. */
int CFG_MatchTextParameter(char const *param, char const * const cfg_strings[],
                           int cfg_strings_size)
{
    int i;
    if (param == NULL || cfg_strings == NULL)
        return -1;
    for (i = 0; i < cfg_strings_size; ++i) {
        if (cfg_strings[i] != NULL &&
            Util_stricmp(cfg_strings[i], param) == 0)
            return i;
    }
    return -1;
}

/* =========================================================================
   GUI control hooks the core calls during load / reset / start.
   ========================================================================= */

/* Loads the selected OS ROM / BASIC (Atari800_InitialiseMachine) and reports
   failure the way the Windows InitialiseMachine did (minus the Windows UI and
   the R: device / registry-drive bits, which are Windows-only). */
BOOL InitialiseMachine(void)
{
    if (!Atari800_InitialiseMachine()) {
        g_ulAtariState |= ATARI_LOAD_FAILED;
        return FALSE;
    }
    return TRUE;
}

/* The Windows version only cleared the optional snapshot / binary-load file
   paths (GUI niceties) and poked the cheat / Kaillera servers. Nothing here
   uses those, so a reset needs no extra work. */
void HandleResetEvent(void)
{
}

/* Cartridge auto-detection. The Windows build pops a dialog; headless we just
   report "no cartridge" until cart loading grows real size-based detection. */
int SelectCartType(int nCartSize)
{
    (void)nCartSize;
    return CARTRIDGE_NONE;
}

/* The Windows build armed a VBI/rollover timer here. The Avalonia render loop
   paces a800_step(), so the shim owns throttling and this hook is a no-op. */
void Timer_Start(BOOL bCheckRollover)
{
    (void)bCheckRollover;
}

/* =========================================================================
   Monitor console (P37) + registry stubs.
   ========================================================================= */

/* monitor.c's MONITOR_Run() allocates its own stdio pair via these two hooks.
   We bridge them to the Avalonia host with two anonymous pipes: C# writes
   command lines into _in_w and reads transcript from _out_r. dup() before
   _fdopen so PLUS_EXIT_MONITOR's fclose() closes only the monitor's copy. */
static int g_mon_in_r = -1, g_mon_in_w = -1;   /* C# -> monitor stdin  */
static int g_mon_out_r = -1, g_mon_out_w = -1; /* monitor stdout -> C# */

#ifdef _WIN32
/* MSVC _pipe takes (handles, size, textmode), MinGW (handles, size, oflag). */
static int mon_pipe(int *rh, int *wh)
{
    int h[2];
    if (_pipe(h, 4096, _O_TEXT) != 0) return -1;
    *rh = h[0]; *wh = h[1]; return 0;
}
#define MON_FDOPEN _fdopen
#define MON_DUP    _dup
#define MON_READ   _read
#define MON_WRITE  _write
#define MON_CLOSE  _close
#else
static int mon_pipe(int *rh, int *wh)
{
    int p[2];
    if (pipe(p) != 0) return -1;
    *rh = p[0]; *wh = p[1]; return 0;
}
#define MON_FDOPEN fdopen
#define MON_DUP    dup
#define MON_READ   read
#define MON_WRITE  write
#define MON_CLOSE  close
#endif

BOOL Misc_AllocMonitorConsole(FILE **monitor_out, FILE **monitor_in)
{
    if (mon_pipe(&g_mon_in_r, &g_mon_in_w) != 0) return FALSE;
    if (mon_pipe(&g_mon_out_r, &g_mon_out_w) != 0)
    {
        MON_CLOSE(g_mon_in_r); MON_CLOSE(g_mon_in_w);
        g_mon_in_r = g_mon_in_w = -1;
        return FALSE;
    }
    *monitor_out = MON_FDOPEN(MON_DUP(g_mon_out_w), "wt");
    *monitor_in  = MON_FDOPEN(MON_DUP(g_mon_in_r), "rt");
    if (!*monitor_out || !*monitor_in) return FALSE;
    setvbuf(*monitor_out, NULL, _IOLBF, 1024); /* prompt must reach the GUI at once */
    return TRUE;
}

void Misc_FreeMonitorConsole(FILE *monitor_out, FILE *monitor_in)
{
    if (monitor_out) fclose(monitor_out);
    if (monitor_in) fclose(monitor_in);
}

A800_API int a800_monitor_run(void)
{
    return MONITOR_Run();
}

A800_API int a800_monitor_send(const char *line)
{
    if (g_mon_in_w < 0) return -1;
    int w = (int)strlen(line);
    if (w > 0 && MON_WRITE(g_mon_in_w, line, w) != w) return -1;
    return MON_WRITE(g_mon_in_w, "\n", 1) == 1 ? w + 1 : -1;
}

/* Blocking read of monitor transcript. Returns >0 bytes, 0 = EOF (monitor
   closed), -2 = bridge not up yet (retry). Never closes the read end here:
   a800_monitor_close_reader() does that from the reader thread after EOF. */
A800_API int a800_monitor_read(char *buf, int maxlen)
{
    if (g_mon_out_r < 0) return -2;
    return MON_READ(g_mon_out_r, buf, maxlen);
}

/* Called by the run thread when MONITOR_Run has returned: drops the write and
   input ends so the reader drains the pipe and sees EOF. Leaves g_mon_out_r
   for the reader itself (closing it under a blocked read would be UB). */
A800_API void a800_monitor_close_bridge(void)
{
    if (g_mon_out_w >= 0) { MON_CLOSE(g_mon_out_w); g_mon_out_w = -1; }
    if (g_mon_in_w  >= 0) { MON_CLOSE(g_mon_in_w);  g_mon_in_w  = -1; }
    if (g_mon_in_r  >= 0) { MON_CLOSE(g_mon_in_r);  g_mon_in_r  = -1; }
}

A800_API void a800_monitor_close_reader(void)
{
    if (g_mon_out_r >= 0) { MON_CLOSE(g_mon_out_r); g_mon_out_r = -1; }
}

/* CPU exception flag (the original's "Atari crashed" trigger). Test and clear
   so the frame loop fires once per incident. */
A800_API int a800_debug_cim_test_clear(void)
{
    int v = CPU_cim_encountered;
    CPU_cim_encountered = FALSE;
    return v;
}

BOOL Misc_ExecutePrintCmd(LPSTR command)
{
    (void)command;
    return FALSE;
}

void Misc_PrintTime(void)
{
    /* Windows wrote a timestamp to the log window; nothing to do headless. */
}

void WriteAtari800Registry(void)
{
    /* Registry persistence is replaced by the .NET config layer. */
}

/* =========================================================================
   PLATFORM_* abstraction (Atari800/src/platform.h).
   ========================================================================= */
int PLATFORM_Initialise(int *argc, char *argv[])
{
    (void)argc; (void)argv;
    /* Must return TRUE: the core's Atari800_Initialise runs a short-circuit
       || chain (atari.c) and a FALSE here skips Screen_Initialise, leaving
       Screen_atari NULL and crashing ANTIC_Frame on the first rendered frame. */
    return 1;
}

int PLATFORM_Exit(int run_monitor)
{
    (void)run_monitor;
    return 0;
}

/* Joystick state per port, Atari pin convention (active-low bits:
   b4 up, b3 down, b2 left, b1 right, b0 fire; 0xFF = idle). GUI/Faza-2 sets it
   via a800_set_joystick; idle must stay 0xFF, not 0. */
static int g_joystick[2] = { 0xFF, 0xFF };

void a800_set_joystick(int port, int mask)
{
    if (port >= 0 && port <= 1)
        g_joystick[port] = mask & 0xFF;
}

int a800_get_joystick(int port)
{
    return (port >= 0 && port <= 1) ? g_joystick[port] : 0xFF;
}

int PLATFORM_PORT(int port)
{
    /* Joystick pins are active-low: 0xFF = nothing pressed. Returning a raw 0
       here (as this stub once did) = fire+all directions permanently held, which
       makes menu-driven demos snap their selection back to the first entry. */
    return (port >= 0 && port <= 1) ? g_joystick[port] : 0xFF;
}

int PLATFORM_TRIG(int trig)
{
    /* Core semantics: 1 = trigger RELEASED. g_joystick masks are raw PORTB-style
       active-low (bit 4 = trigger line, 1 = released) — so pass the bit through.
       Inverted here once (returned 0 for released), which froze Bruce Lee's
       loader in a "wait for all triggers released" loop at the title screen. */
    return (trig >= 0 && trig <= 3) ? ((g_joystick[trig & 1] & 0x10) ? 1 : 0) : 1;
}

void PLATFORM_PaletteUpdate(void)
{
    /* The framebuffer conversion reads Colours_table live every frame, so a
       palette change is picked up automatically; nothing to push. */
}

/* =========================================================================
   Framebuffer + bridge state.
   ========================================================================= */
static uint8_t         g_framebuffer[A800_FB_WIDTH * A800_FB_HEIGHT * 4]; /* BGRA */
static bool            g_ready      = false;   /* a800_init done */
static bool            g_machine_init = false; /* Atari800_Initialise done once per process */
static bool            g_started    = false;   /* machine initialised + ROM loaded */
static unsigned long long g_frames  = 0;
static int            g_key_code   = AKEY_NONE;  /* injected key (AKEY_*), applied to INPUT_key_code each frame */
static int            g_consol     = INPUT_CONSOL_NONE; /* console keys OPTION|SELECT|START, applied to INPUT_key_consol each frame */

/* Convert the core's 384x240 one-byte-per-pixel palette-index buffer
   (Screen_atari, first 336 columns visible) into a 336x240 BGRA framebuffer
   using the live Colours_table palette. This is the same mapping
   Screen_SavePCX uses, so what you see matches a correct Atari800 render. */
static void a800_update_framebuffer(void)
{
    const uint8_t *src;
    int x, y;

    if (Screen_atari == NULL)
        return;

    src = (const uint8_t *)Screen_atari;
    for (y = 0; y < A800_FB_HEIGHT; ++y) {
        /* Screen_atari is stored TOP-DOWN — the core's own screenshot code
           writes it row-by-row in memory order (Screen_SavePNG/PCX in
           screen.c) — and the visible 336 columns start after the
           ATARI_HORZ_CLIP left margin, so copy straight + skip the margin.
           (An earlier version flipped rows here, claiming a bottom-up
           layout; that made the whole picture upside-down.) */
        const uint8_t *row = src + (size_t)y * Screen_WIDTH + ATARI_HORZ_CLIP;
        uint8_t *dst = g_framebuffer + (size_t)y * (A800_FB_WIDTH * 4);
        for (x = 0; x < A800_FB_WIDTH; ++x) {
            int idx = row[x];
            dst[x * 4 + 0] = (uint8_t)Colours_GetB(idx);
            dst[x * 4 + 1] = (uint8_t)Colours_GetG(idx);
            dst[x * 4 + 2] = (uint8_t)Colours_GetR(idx);
            dst[x * 4 + 3] = 0xFF;
        }
    }
}

/* =========================================================================
   Audio (miniaudio). The core synthesises POKEY into MZPOKEYSND_process_buffer
   via POKEY_Frame(); MZPOKEYSND_UpdateProcessBuffer() finalises the frame (and
   folds in the VOTRAX voice) and returns the sample count. We drain those
   samples into a small s16 ring buffer that a miniaudio playback callback
   reads from. miniaudio v0.11.26 ships no ma_ring_buffer, so the ring is
   hand-rolled (power-of-two capacity -> cheap mask). Audio is best-effort: a
   failed device init just leaves the emulator silent.
   ========================================================================= */

#define A800_AUDIO_RATE     44100
#define A800_AUDIO_CAP      65536            /* power of two -> mask 0xFFFF */
#define A800_AUDIO_CAP_MASK (A800_AUDIO_CAP - 1)

static int16_t   g_audio_buf[A800_AUDIO_CAP];
static uint32_t  g_audio_wr, g_audio_rd;
static ma_device g_audio_dev;
static bool      g_audio_ready = false;

/* Sound settings (shim-level; the portable core only reads g_Sound.nDigitized). */
static bool      g_sound_enabled = true;
static bool      g_sound_muted   = false;
static int       g_sound_volume  = 100;   /* percent gain, 0-100 */
static int       g_sound_rate    = A800_AUDIO_RATE;
static bool      g_sound_stereo  = false; /* emulate two Pokeys (5200-style) */
static int       g_sound_quality = 2;     /* 1=classic, 2..4=mz filter q0..2 */

static void a800_audio_callback(ma_device *pDevice, void *pOutput,
                                const void *pInput, ma_uint32 frameCount)
{
    (void)pDevice; (void)pInput;
    int16_t *out = (int16_t *)pOutput;
    const int ch = g_sound_stereo ? 2 : 1;
    const bool live = g_sound_enabled && !g_sound_muted;
    for (ma_uint32 i = 0; i < frameCount; ++i) {
        for (int c = 0; c < ch; ++c) {
            int16_t s = 0;
            if (g_audio_rd != g_audio_wr) {
                s = g_audio_buf[g_audio_rd & A800_AUDIO_CAP_MASK];
                ++g_audio_rd;               /* always consume: muted = discard */
                if (g_sound_volume < 100)
                    s = (int16_t)((int)s * g_sound_volume / 100);
            }
            out[i * ch + c] = live ? s : 0; /* underrun / muted -> silence */
        }
    }
}

/* Configure POKEY synthesis + start the playback device. Returns true on
 * success; false just means "no audio" (the emulator still runs). */
static bool a800_audio_device_start(int rate, bool stereo)
{
    /* MZPOKEYSND_Init returns 0 on OK (mzpokeysnd.c); there is no POKEYSND_OK
     * constant in the upstream tree, and sound_win.c does not check either. */
    if (POKEYSND_Init(POKEYSND_FREQ_17_EXACT, rate, stereo ? 2 : 1,
                      POKEYSND_BIT16, TRUE) != 0) {
        fprintf(stderr, "[a800] POKEYSND_Init failed\n");
        return false;
    }
    g_audio_wr = g_audio_rd = 0;

    ma_device_config cfg = ma_device_config_init(ma_device_type_playback);
    cfg.playback.format   = ma_format_s16;
    cfg.playback.channels = stereo ? 2 : 1;
    cfg.sampleRate        = rate;
    cfg.dataCallback      = a800_audio_callback;
    if (ma_device_init(NULL, &cfg, &g_audio_dev) != MA_SUCCESS) {
        fprintf(stderr, "[a800] ma_device_init failed (no audio device?)\n");
        return false;
    }
    if (ma_device_start(&g_audio_dev) != MA_SUCCESS) {
        fprintf(stderr, "[a800] ma_device_start failed\n");
        ma_device_uninit(&g_audio_dev);
        return false;
    }
    g_audio_ready = true;
    return true;
}

static bool a800_audio_init(void)
{
    return a800_audio_device_start(g_sound_rate, g_sound_stereo);
}

/* Re-create the device after a rate/stereo change. No-op if audio never
 * started (the settings then apply on the next a800_start). */
static void a800_audio_reinit(void)
{
    if (!g_audio_ready) return;
    ma_device_uninit(&g_audio_dev);
    g_audio_ready = false;
    a800_audio_device_start(g_sound_rate, g_sound_stereo);
}

static void a800_audio_shutdown(void)
{
    if (!g_audio_ready) return;
    ma_device_uninit(&g_audio_dev);
    g_audio_ready = false;
}

/* After each POKEY_Frame(): copy the freshly synthesised samples into the ring.
   The core maps its idle signal (0) to a ~75%-full-scale pedestal (-24449), so
   strip the DC on the way out: silence must be silence, and the stream-start
   transition must not pop. One-pole estimator, ~0.7 Hz corner — inaudible, all
   real audio passes untouched. Seeded with the first sample so the ramp-up
   itself doesn't thump. */
static float g_audio_dc = 0.0f;
static bool  g_audio_dc_init = false;
static void a800_audio_pump(void)
{
    if (!g_audio_ready) return;
    int samples = MZPOKEYSND_UpdateProcessBuffer();
    if (samples <= 0) return;
    const int16_t *src = (const int16_t *)MZPOKEYSND_process_buffer;
    for (int i = 0; i < samples; ++i) {
        if (!g_audio_dc_init) { g_audio_dc = src[0]; g_audio_dc_init = true; }
        g_audio_dc += (src[i] - g_audio_dc) * (1.0f / 1024.0f);
        g_audio_buf[g_audio_wr & A800_AUDIO_CAP_MASK] = (int16_t)(src[i] - g_audio_dc);
        ++g_audio_wr;
    }
}

/* =========================================================================
   a800_* C API
   ========================================================================= */

int a800_init(const char *rom_dir, const char *state_dir)
{
    (void)state_dir; /* reserved for save-state / NVRAM paths */

    /* Re-init without shutdown would reset the ROM config under a live core. */
    if (g_ready)
        return 0;

    /* Start from a clean config. */
    CFG_osa_filename[0]  = '\0';
    CFG_osb_filename[0]  = '\0';
    CFG_xlxe_filename[0] = '\0';
    CFG_5200_filename[0] = '\0';
    CFG_basic_filename[0] = '\0';

    /* Sound defaults (the original Win+ registry defaults). */
    g_Sound.nDigitized = 1;

    if (rom_dir != NULL && rom_dir[0] != '\0') {
        /* Convenience: point the XL/XE OS + BASIC at the usual names inside
           rom_dir. The GUI overrides these with a800_set_rom_path(). */
        char path[FILENAME_MAX];
        /* '/' works on both Windows (Win32 normalises it) and POSIX. */
        snprintf(path, sizeof(path), "%s/atarixl.rom", rom_dir);
        strncpy(CFG_xlxe_filename, path, FILENAME_MAX - 1);
        snprintf(path, sizeof(path), "%s/ataribas.rom", rom_dir);
        strncpy(CFG_basic_filename, path, FILENAME_MAX - 1);
    }

    g_ready = true;
    return 0;
}

void a800_set_rom_path(int kind, const char *path)
{
    char *dst = NULL;
    switch (kind) {
        case A800_ROM_OSA:   dst = CFG_osa_filename;  break;
        case A800_ROM_OSB:   dst = CFG_osb_filename;  break;
        case A800_ROM_XLXE:  dst = CFG_xlxe_filename; break;
        case A800_ROM_5200:  dst = CFG_5200_filename; break;
        case A800_ROM_BASIC: dst = CFG_basic_filename; break;
        default: return;
    }
    if (path == NULL) path = "";
    strncpy(dst, path, FILENAME_MAX - 1);
    dst[FILENAME_MAX - 1] = '\0';
}

const char *a800_get_rom_path(int kind)
{
    switch (kind) {
        case A800_ROM_OSA:   return CFG_osa_filename;
        case A800_ROM_OSB:   return CFG_osb_filename;
        case A800_ROM_XLXE:  return CFG_xlxe_filename;
        case A800_ROM_5200:  return CFG_5200_filename;
        case A800_ROM_BASIC: return CFG_basic_filename;
        default:             return "";
    }
}

int a800_start(bool coldstart)
{
    int argc = 1;
    char *argv[1];
    argv[0] = (char *)"atari800";

    if (!g_ready)
        return -1;

    /* Core init runs ONCE per process: re-running Atari800_Initialise over a
       live core double-initialises SOUND/SCREEN/MEMORY and crashes (Stop then
       Start in the GUI). InitialiseMachine below is the core's own reboot
       path and is safe to repeat. */
    if (!g_machine_init)
    {
        if (!Atari800_Initialise(&argc, argv))
            return -1;
        g_machine_init = true;
    }

    /* Load the OS ROM / BASIC. */
    if (!InitialiseMachine())
        return -2;

    g_ulAtariState = ATARI_RUNNING;
    g_frames = 0;

    if (coldstart)
        Atari800_Coldstart();

    /* Start POKEY synthesis + the audio output device (best-effort), but only
       on the first start — Stop in the GUI is loop-only, the device stays open. */
    if (!g_started)
        a800_audio_init();
    g_started = true;

    /* Render one frame immediately so the GUI has something to show. */
    a800_update_framebuffer();
    return 0;
}

void a800_step(void)
{
    /* Only run the frame loop once the machine is initialised; otherwise the
       core's per-frame functions would touch uninitialised state. */
    if (!g_started)
        return;

    /* Replicate CAtari800WinApp::Emulate()'s core sequence (Sources/
       Atari800Win.cpp:505-512), minus the Windows-only RDevice/Kaillera/
       cheat/mouse/attract hooks. ANTIC_Frame(1) renders into Screen_atari. */
    INPUT_key_code  = g_key_code;
    INPUT_key_shift = (g_key_code & AKEY_SHFT) ? 1 : 0;
    /* g_consol is the GUI console-key state (a800_consol). GTIA_Frame below
       samples INPUT_key_consol into the $D01F CONSEL latch at its top, so keep
       it live every frame. The old unconditional `= INPUT_CONSOL_NONE` here
       made console keys unpressable. */
    INPUT_key_consol = g_consol;
    Devices_Frame();
    INPUT_Frame();
    GTIA_Frame();
    ANTIC_Frame(1);
    POKEY_Frame();
    a800_audio_pump();

    a800_update_framebuffer();
    ++g_frames;
}

const uint8_t *a800_get_framebuffer(void)
{
    return g_ready ? g_framebuffer : NULL;
}

bool a800_is_started(void)          { return g_started; }

int a800_framebuffer_width(void)  { return A800_FB_WIDTH; }
int a800_framebuffer_height(void) { return A800_FB_HEIGHT; }
int a800_framebuffer_stride(void) { return A800_FB_WIDTH * 4; }

void a800_key(int key, bool down)
{
    g_key_code = down ? key : AKEY_NONE;
}
/* Atari console keys (OPTION/SELECT/START) are not ATASCII — they pull the
   CONSOL register lines low. mask = INPUT_CONSOL_OPTION|SELECT|START bits. */
A800_API void a800_consol(int mask, bool down)
{
    g_consol = down ? (g_consol & ~mask) : (g_consol | mask);
    INPUT_key_consol = g_consol;   /* immediate effect for GTIA_Sample callers */
}

void a800_set_machine_type(int machine_type) { Atari800_machine_type = machine_type; }
void a800_set_tv_mode(int tv_mode)           { Atari800_SetTVMode(tv_mode); }
int  a800_get_machine_type(void)             { return Atari800_machine_type; }
int  a800_get_tv_mode(void)                  { return Atari800_tv_mode; }
void a800_set_memory_size(int size)          { MEMORY_ram_size = size; }
int  a800_get_memory_size(void)              { return MEMORY_ram_size; }
/* The core's audio renderer produces samples_per_frame samples per a800_step
   and is calibrated to the TV rate, so the GUI must pace a800_step at exactly
   this rate (49.86 Hz PAL / 59.92 Hz NTSC) or the audio ring starves/drains. */
double a800_frames_per_second(void)          { return (Atari800_tv_mode == Atari800_TV_NTSC) ? Atari800_FPS_NTSC : Atari800_FPS_PAL; }

unsigned long long a800_frames(void)    { return g_frames; }

/* ---- Faza 2: disk drive status, activity and counters for the GUI ---- */

/* Called from Atari800/src/sio.c SIO_ReadSector / SIO_WriteSector, once per
   sector transfer attempt (unit is 0-based). */
static unsigned long long g_drive_last_frame[SIO_MAX_DRIVES];
static unsigned long long g_sectors_read, g_sectors_written;

void PLATFORM_DiskActivity(int unit, int writing)
{
    if (unit < 0 || unit >= SIO_MAX_DRIVES) return;
    g_drive_last_frame[unit] = g_frames;
    if (writing) g_sectors_written++; else g_sectors_read++;
}

/* 1 while a transfer touched this drive within the last ~0.2 s. */
int a800_drive_active(int drive)
{
    if (drive < 0 || drive >= SIO_MAX_DRIVES) return 0;
    return (g_frames - g_drive_last_frame[drive] < 12) ? 1 : 0;
}

unsigned long long a800_sectors_read(void)    { return g_sectors_read; }
unsigned long long a800_sectors_written(void) { return g_sectors_written; }
void a800_reset_sector_counters(void)         { g_sectors_read = g_sectors_written = 0; }

/* SIO_UnitStatus: 0 off, 1 no disk, 2 read-only, 3 read-write. */
int a800_get_drive_status(int drive)
{
    if (drive < 0 || drive >= SIO_MAX_DRIVES) return 0;
    return SIO_drive_status[drive];
}

/* Full image path when mounted, else "". Returns 1 when a disk is in. */
int a800_get_drive_filename(int drive, char *buf, int buflen)
{
    if (drive < 0 || drive >= SIO_MAX_DRIVES || buf == NULL || buflen <= 0) return 0;
    buf[0] = '\0';
    if (SIO_drive_status[drive] != SIO_READ_ONLY && SIO_drive_status[drive] != SIO_READ_WRITE)
        return 0;
    strncpy(buf, SIO_filename[drive], buflen - 1);
    buf[buflen - 1] = '\0';
    return 1;
}

int a800_disk_dismount(int drive)
{
    if (drive < 0 || drive >= SIO_MAX_DRIVES) return 0;
    /* Disable (drive OFF), not just eject: an existing drive without a disk
       makes the OS show BOOT ERROR instead of booting the next drive/BASIC.
       Atari800Win PLus ejected to Off for the same reason. Re-attach re-enables. */
    SIO_DisableDrive(drive + 1); /* core is 1-based here */
    return 1;
}

/* ---- Host-dir hard disks (devices.c) ---- */

int a800_get_h_dir(int slot, char *buf, int buflen)
{
    if (slot < 0 || slot >= 4 || buf == NULL || buflen <= 0) return 0;
    strncpy(buf, Devices_atari_h_dir[slot], buflen - 1);
    buf[buflen - 1] = '\0';
    return buf[0] != '\0';
}

/* dir == NULL or "" removes the slot. */
int a800_set_h_dir(int slot, const char *dir)
{
    if (slot < 0 || slot >= 4) return 0;
    if (dir == NULL) dir = "";
    strncpy(Devices_atari_h_dir[slot], dir, FILENAME_MAX - 1);
    Devices_atari_h_dir[slot][FILENAME_MAX - 1] = '\0';
    Devices_h_current_dir[slot][0] = '\0';
    Devices_H_CloseAll(); /* open files may point at the old dir */
    return 1;
}

int a800_get_h_read_only(void) { return Devices_h_read_only; }
void a800_set_h_read_only(int on) { Devices_h_read_only = on ? 1 : 0; }
bool a800_is_running(void)              { return g_ready; }

void a800_shutdown(void)
{
    if (g_ready) {
        a800_audio_shutdown();
        Atari800_Exit(0);
        g_ready = false;
        g_started = false;
        g_machine_init = false;
    }
}

/* --- Minimal paletted PNG writer ------------------------------------------
   libpng is disabled in include/config.h, so the core's Screen_SaveScreenshot()
   returned FALSE for every .png name and F10 / Print Screen silently wrote
   nothing. This writer uses STORED deflate blocks (no zlib, no libpng): the
   files are ~81 KB uncompressed, which is fine for screenshots.
   Pixel source mirrors Screen_SaveScreenshot()'s non-interlaced path:
   one byte per pixel at Screen_atari + ATARI_LEFT_MARGIN, stride Screen_WIDTH. */
#define PNG_W      336  /* ATARI_VISIBLE_WIDTH (macro private to screen.c) */
#define PNG_H      240  /* Screen_HEIGHT                                   */
#define PNG_MARGIN 24   /* ATARI_LEFT_MARGIN (macro private to screen.c)   */
#define PNG_STRIDE 384  /* Screen_WIDTH                                    */

static unsigned long png_crc_upd(unsigned long c, const unsigned char *p, size_t n)
{
    static unsigned long tab[256];
    static int init = 0;
    size_t i;
    if (!init) {
        unsigned long k;
        int j;
        for (k = 0; k < 256; k++) {
            unsigned long v = k;
            for (j = 0; j < 8; j++)
                v = (v & 1) ? (0xEDB88320u ^ (v >> 1)) : (v >> 1);
            tab[k] = v;
        }
        init = 1;
    }
    for (i = 0; i < n; i++)
        c = tab[(c ^ p[i]) & 0xFFu] ^ (c >> 8);
    return c;
}

static void png_put_be32(unsigned char *p, unsigned long v)
{
    p[0] = (unsigned char)(v >> 24); p[1] = (unsigned char)(v >> 16);
    p[2] = (unsigned char)(v >> 8);  p[3] = (unsigned char)v;
}

static void png_chunk(FILE *fp, const char *type, const unsigned char *data, unsigned long len)
{
    unsigned char head[8], tail[4];
    unsigned long c;
    png_put_be32(head, len);
    memcpy(head + 4, type, 4);
    fwrite(head, 1, 8, fp);
    c = png_crc_upd(0xFFFFFFFFu, head + 4, 4);
    if (len) {
        fwrite(data, 1, len, fp);
        c = png_crc_upd(c, data, len);
    }
    png_put_be32(tail, c ^ 0xFFFFFFFFu);
    fwrite(tail, 1, 4, fp);
}

static int png_write_screen(FILE *fp)
{
    static unsigned char rawbuf[PNG_H * (PNG_W + 1)];
    static unsigned char stream[2 + 2 * 5 + PNG_H * (PNG_W + 1) + 4];
    static unsigned char plte[256 * 3];
    static const unsigned char sig[8] = { 137, 80, 78, 71, 13, 10, 26, 10 };
    unsigned char ihdr[13];
    const unsigned char *src = (const unsigned char *)Screen_atari + PNG_MARGIN;
    unsigned long a = 1, b = 0, adler;
    size_t rawlen = PNG_H * (PNG_W + 1), pos, remaining;
    const unsigned char *p;
    int i, y;

    for (y = 0; y < PNG_H; y++) {          /* filter-0 rows, drop overscan */
        rawbuf[y * (PNG_W + 1)] = 0;
        memcpy(rawbuf + y * (PNG_W + 1) + 1, src + (size_t)y * PNG_STRIDE, PNG_W);
    }
    for (i = 0; i < (int)rawlen; i++) {    /* adler32 over the raw stream   */
        a = (a + rawbuf[i]) % 65521u;
        b = (b + a) % 65521u;
    }
    adler = (b << 16) | a;

    fwrite(sig, 1, 8, fp);
    png_put_be32(ihdr,      PNG_W);
    png_put_be32(ihdr + 4,  PNG_H);
    ihdr[8] = 8;   /* bit depth            */
    ihdr[9] = 3;   /* color type: palette  */
    ihdr[10] = ihdr[11] = ihdr[12] = 0;
    png_chunk(fp, "IHDR", ihdr, 13);
    for (i = 0; i < 256; i++) {
        plte[i * 3    ] = Colours_GetR(i);
        plte[i * 3 + 1] = Colours_GetG(i);
        plte[i * 3 + 2] = Colours_GetB(i);
    }
    png_chunk(fp, "PLTE", plte, 256 * 3);

    stream[0] = 0x78; stream[1] = 0x01;    /* zlib header, no preset dict   */
    pos = 2;
    p = rawbuf;
    remaining = rawlen;
    while (remaining) {                     /* STORED deflate blocks        */
        unsigned len16 = (remaining > 65535u) ? 65535u : (unsigned)remaining;
        int last = (len16 == remaining);
        stream[pos++] = (unsigned char)(last ? 1 : 0);   /* BFINAL, BTYPE=00 */
        stream[pos++] = (unsigned char)(len16 & 0xFF);
        stream[pos++] = (unsigned char)(len16 >> 8);
        stream[pos++] = (unsigned char)((~len16) & 0xFF);
        stream[pos++] = (unsigned char)((~len16) >> 8);
        memcpy(stream + pos, p, len16);
        pos += len16; p += len16; remaining -= len16;
    }
    png_put_be32(stream + pos, adler);
    pos += 4;
    png_chunk(fp, "IDAT", stream, (unsigned long)pos);
    png_chunk(fp, "IEND", NULL, 0);
    return ferror(fp) == 0;
}

/* Save a screenshot as PNG straight from the core framebuffer (see writer
   above); also used by F10 and Print Screen from the .NET front end. */
A800_API int a800_debug_save_screenshot(const char *filename)
{
    FILE *fp;
    if (filename == NULL || Screen_atari == NULL)
        return 0;
    fp = fopen(filename, "wb");
    if (fp == NULL)
        return 0;
    if (!png_write_screen(fp)) {
        fclose(fp);
        remove(filename);   /* never leave a half-written PNG behind */
        return 0;
    }
    fclose(fp);
    return 1;
}

int a800_debug_key_code(void)
{
    return INPUT_key_code;
}

/* Debug helper: raw RAM peek ($0000-$7FFF) for headless keyboard tests. */
A800_API int a800_debug_peek(int addr)
{
    return (addr >= 0 && addr < 0x8000) ? MEMORY_mem[addr] : -1;
}

A800_API void a800_debug_poke(int addr, int byte)
{
    if (addr >= 0 && addr < 0x10000)
        MEMORY_PutByte((UWORD)addr, (UBYTE)(byte & 0xff));
}

/* Debug helpers: full bus read + CPU PC, for headless boot diagnostics. */
A800_API int a800_debug_peek_raw(int addr)
{
    return MEMORY_GetByte((UWORD)addr);
}

A800_API int a800_debug_pc(void)
{
    return (int)CPU_regPC;
}

/* GTIA trigger lines + latches, packed: TRIG0..3 in bits 0..3, latch0..3 in bits 4..7.
   Also bit8 = GRACTL latch-enable. Debug for games stuck on TRIG reads. */
A800_API int a800_debug_trig(void)
{
    int v = 0;
    for (int i = 0; i < 4; i++)
    {
        v |= (GTIA_TRIG[i] & 1) << i;
        v |= (GTIA_TRIG_latch[i] & 1) << (i + 4);
    }
    if (GTIA_GRACTL & 4) v |= 0x100;
    return v;
}

/* Raw pot line input (0..255): mouse X/Y land here in ST/AMIGA/TRAK/PAD modes. */
A800_API int a800_debug_pot(int n)
{
    if (n < 0 || n > 7) return -1;
    return POKEY_POT_input[n];
}

/* Packed POKEY keyboard state: IRQEN | IRQST<<8 | SKSTAT<<16 | KBCODE<<24 */
A800_API int a800_debug_pokey(void)
{
    return POKEY_IRQEN | (POKEY_IRQST << 8) | (POKEY_SKSTAT << 16) | (POKEY_KBCODE << 24);
}

/* ---- file images (cartridge / disk / tape / binary) ------------------ */
/* AFILE_OpenFile auto-detects the file type (ATR/XFD/CART/ROM/CAS/STATE/...)
   via AFILE_DetectFileType and mounts it. Returns the AFILE_* type (>=1) on
   success, AFILE_ERROR (0) on failure. */
int a800_open_file(const char *path, bool reboot, int diskno, bool readonly)
{
    if (path == NULL || path[0] == '\0') return AFILE_ERROR;
    /* Mounting before the first Start used to silently lose the disk:
       Atari800_Initialise (run by the first a800_start) calls SIO_Initialise,
       which sets every drive to SIO_OFF. Initialise the core here so the
       mount survives; a800_start skips its one-time init when g_machine_init
       is already set. */
    if (g_ready && !g_machine_init)
    {
        int argc = 1;
        char *argv[1] = { (char *)"atari800" };
        if (Atari800_Initialise(&argc, argv))
            g_machine_init = true;
    }
    return AFILE_OpenFile(path, reboot ? 1 : 0, diskno, readonly ? 1 : 0);
}

/* ---- boot without re-init (BootTypeDlg equivalent) -------------------- */
/* cold=1 → Atari800_Coldstart(), cold=0 → Atari800_Warmstart(). Cheap and
   safe after the machine is initialised, unlike a800_start (full reboot). */
void a800_boot(int cold)
{
    if (cold) Atari800_Coldstart();
    else      Atari800_Warmstart();
}

/* XL/XE OS boots a cassette only while the Start console key is held during
   reset (atari.c Coldstart reads CASSETTE_hold_start) — same as the core's
   -boottape. */
A800_API void a800_tape_boot(void)
{
    CASSETTE_hold_start = 1;
    Atari800_Coldstart();
}

/* ---- cassette / tape (Faza 3) ------------------------------------------ */
/* The tape motor is driven by the emulated computer (LOAD/SAVE "",8:), not
   by the GUI — the dialog only reports it (CASSETTE_GetMotor). */
/* 1 when a tape is inserted and valid. The core exposes no public "inserted"
   flag (cassette_filename is set BEFORE CheckFile validates, cassette_file is
   static), so the shim tracks its own insert/remove result. */
static int g_tape_present = 0;

int a800_tape_insert(const char *path)
{
    if (path == NULL || path[0] == '\0') return 0;
    CASSETTE_Remove();            /* prevent resource leaks, like the Win32 GUI */
    g_tape_present = CASSETTE_Insert(path) ? 1 : 0;
    return g_tape_present;
}

void a800_tape_remove(void)
{
    CASSETTE_Remove();
    g_tape_present = 0;
}

/* Create an empty .cas (FUJI header) with the given description and insert
   it. Mirrors NewTapeImageDlg::OnOK plus the immediate insert. */
int a800_tape_create(const char *path, const char *description)
{
    FILE *fp = NULL;
    int isCAS = 0;
    if (path == NULL || path[0] == '\0') return 0;
    strncpy(cassette_description, description ? description : "",
            CASSETTE_DESCRIPTION_MAX - 1);
    cassette_description[CASSETTE_DESCRIPTION_MAX - 1] = '\0';
    if (!CASSETTE_CreateFile(path, &fp, &isCAS)) return 0;
    if (fp) fclose(fp);
    return a800_tape_insert(path);
}

int a800_tape_present(void)
{
    return g_tape_present;
}

int a800_tape_motor(void)        { return CASSETTE_GetMotor() ? 1 : 0; }
int a800_tape_save_mode(void)    { return CASSETTE_IsSaveFile() ? 1 : 0; }
int a800_tape_block(void)        { return cassette_current_block; }
int a800_tape_max_block(void)    { return cassette_max_block; }

/* Rewind = jump to block 1 (same as TapeDlg's Rewind button). */
void a800_tape_rewind(void)      { cassette_current_block = 1; }

/* Slider seek; clamped to 1..max_block+1 (the +1 is the end-of-tape slot). */
void a800_tape_set_block(int block)
{
    int hi = cassette_max_block > 0 ? cassette_max_block + 1 : 1;
    if (block < 1) block = 1;
    if (block > hi) block = hi;
    cassette_current_block = block;
}

int a800_tape_get_name(char *buf, int buflen)
{
    if (buf == NULL || buflen <= 0) return 0;
    buf[0] = '\0';
    if (!a800_tape_present()) return 0;
    strncpy(buf, cassette_filename, buflen - 1);
    buf[buflen - 1] = '\0';
    return 1;
}

int a800_tape_get_desc(char *buf, int buflen)
{
    if (buf == NULL || buflen <= 0) return 0;
    buf[0] = '\0';
    if (!a800_tape_present()) return 0;
    strncpy(buf, cassette_description, buflen - 1);
    buf[buflen - 1] = '\0';
    return 1;
}

/* ---- cartridge attach with type dialog (Faza 3) ------------------------- */
/* Split of the Win32 FileService AttachCartridge so .NET can show the type
   dialog between insert and type commit:
   a800_cart_insert → CARTRIDGE_Insert return code:
     >0  size in KB, CARTRIDGE_type may already hold a unique size match
      0  .car header ok, CARTRIDGE_type set — no dialog needed
     <0  error (CARTRIDGE_CANT_OPEN / BAD_FORMAT / BAD_CHECKSUM, -1..-3)     */
int a800_cart_insert(const char *path)
{
    if (path == NULL || path[0] == '\0') return CARTRIDGE_CANT_OPEN;
    return CARTRIDGE_Insert(path);
}

int a800_cart_type(void)         { return CARTRIDGE_type; }

/* Commit a (possibly forced) type and map it, like AttachCartridge. */
void a800_cart_set_type(int type)
{
    if (type == CARTRIDGE_NONE) return;
    CARTRIDGE_type = type;
    CARTRIDGE_Start();
}

void a800_cart_remove(void)      { CARTRIDGE_Remove(); }

/* ---- save / load state ------------------------------------------------ */
/* mode = fopen mode string (statesav.c GZOPEN), NOT an extension: ""
   tripped the MSVC invalid-parameter handler and killed the process.
   Verbose=1 also stores the ROMs into the file (needed with patched ROMs).
   Both return the core's TRUE(1)/FALSE(0). Load re-initialises the machine. */
int a800_save_state(const char *path, int verbose)
{
    if (path == NULL || path[0] == '\0' || !g_started) return 0;
    return StateSav_SaveAtariState(path, "wb", verbose ? 1 : 0);
}

int a800_load_state(const char *path)
{
    if (path == NULL || path[0] == '\0') return 0;
    return StateSav_ReadAtariState(path, "rb");
}

/* ---- palette / colours ------------------------------------------------ */
/* preset is clamped to a real preset (Colours_SetPreset rejects CUSTOM). */
void a800_set_palette_preset(int preset)
{
    if (Colours_setup == NULL) return; /* machine not initialised yet */
    if (preset < COLOURS_PRESET_STANDARD || preset > COLOURS_PRESET_VIBRANT)
        preset = COLOURS_PRESET_STANDARD;
    Colours_SetPreset((Colours_preset_t)preset);
    Colours_Update();
}

int a800_get_palette_preset(void)
{
    if (Colours_setup == NULL) return COLOURS_PRESET_STANDARD;
    return (int)Colours_GetPreset();
}

void a800_set_colours(double saturation, double contrast,
                      double brightness, double gamma)
{
    if (Colours_setup == NULL) return;
    /* Clamp to the core's allowed ranges (COLOURS_*_MIN/MAX). */
    if (saturation < COLOURS_SATURATION_MIN) saturation = COLOURS_SATURATION_MIN;
    if (saturation > COLOURS_SATURATION_MAX) saturation = COLOURS_SATURATION_MAX;
    if (contrast   < COLOURS_CONTRAST_MIN)   contrast   = COLOURS_CONTRAST_MIN;
    if (contrast   > COLOURS_CONTRAST_MAX)   contrast   = COLOURS_CONTRAST_MAX;
    if (brightness < COLOURS_BRIGHTNESS_MIN) brightness = COLOURS_BRIGHTNESS_MIN;
    if (brightness > COLOURS_BRIGHTNESS_MAX) brightness = COLOURS_BRIGHTNESS_MAX;
    if (gamma      < COLOURS_GAMMA_MIN)      gamma      = COLOURS_GAMMA_MIN;
    if (gamma      > COLOURS_GAMMA_MAX)      gamma      = COLOURS_GAMMA_MAX;
    Colours_setup->saturation = saturation;
    Colours_setup->contrast   = contrast;
    Colours_setup->brightness = brightness;
    Colours_setup->gamma      = gamma;
    Colours_Update();
}

/* ---- Faza 1 option toggles (old Atari→Options menu, Sources/*.cpp) -----
   Setters work on the running machine, like the old handlers did: the OS
   patch table is rebuilt by ESC_UpdatePatches(), collision masks are read
   every frame by GTIA. Disable BASIC needs a reboot to take full effect —
   the GUI decides when to reboot (old MS_REBOOT_WHEN_BASIC). */

int a800_get_sio_patch(void) { return ESC_enable_sio_patch; }
void a800_set_sio_patch(int on)
{
    ESC_enable_sio_patch = on;
    ESC_UpdatePatches();
}

int a800_get_h_patch(void) { return Devices_enable_h_patch; }
void a800_set_h_patch(int on)
{
    Devices_enable_h_patch = on;
    ESC_UpdatePatches();
}

int a800_get_p_patch(void) { return Devices_enable_p_patch; }
void a800_set_p_patch(int on)
{
    Devices_enable_p_patch = on;
    ESC_UpdatePatches();
}

/* R: = TCP/IP network device; the core compiles its handlers only under
   R_IO_DEVICE, but the flag always exists, so toggling stays harmless. */
int a800_get_r_patch(void) { return Devices_enable_r_patch; }
void a800_set_r_patch(int on)
{
    Devices_enable_r_patch = on;
    ESC_UpdatePatches();
}

int a800_get_disable_basic(void) { return Atari800_disable_basic; }
void a800_set_disable_basic(int on) { Atari800_disable_basic = on; }

/* Old Misc_UpdateCollisions (misc_win.c:112): enable = all four masks 0x0f. */
int a800_get_collisions_enabled(void)
{
    return GTIA_collisions_mask_missile_playfield && GTIA_collisions_mask_player_playfield
        && GTIA_collisions_mask_missile_player && GTIA_collisions_mask_player_player;
}
void a800_set_collisions_enabled(int on)
{
    UBYTE v = on ? 0x0f : 0;
    GTIA_collisions_mask_missile_playfield = v;
    GTIA_collisions_mask_player_playfield  = v;
    GTIA_collisions_mask_missile_player    = v;
    GTIA_collisions_mask_player_player     = v;
}

void a800_reset_colours(void)
{
    if (Colours_setup == NULL) return;
    Colours_RestoreDefaults();
    Colours_Update();
}

/* ---- Faza 5: artifacting + palette levels / external .act ---------------
   ANTIC_artif_mode 0..4 (0 = off); the draw tables are swapped by
   ANTIC_UpdateArtifacting(), mandatory after every change (antic.h:83). */
int a800_get_artif_mode(void) { return ANTIC_artif_mode; }
void a800_set_artif_mode(int mode)
{
    if (mode < 0 || mode > 4) mode = 0;
    ANTIC_artif_mode = mode;
    ANTIC_UpdateArtifacting();
}

/* Black/white level of the palette (0..255, BT.601 defaults 16/235). */
void a800_get_palette_levels(int *black, int *white)
{
    if (black) *black = Colours_setup ? Colours_setup->black_level : 0;
    if (white) *white = Colours_setup ? Colours_setup->white_level : 255;
}
void a800_set_palette_levels(int black, int white)
{
    if (Colours_setup == NULL) return;
    if (black < 0) black = 0; if (black > 255) black = 255;
    if (white < 0) white = 0; if (white > 255) white = 255;
    /* White below black inverts the LUT scaling (colours_ntsc.c:149). */
    if (white <= black) white = (black < 255) ? black + 1 : 255;
    Colours_setup->black_level = black;
    Colours_setup->white_level = white;
    Colours_Update();
}

/* External .act palette (768 bytes RGB). Colours_external points at the
   NTSC or PAL variant, set by Colours_Initialize — NULL before first boot. */
int a800_load_palette(const char *path)
{
    if (path == NULL || path[0] == '\0' || Colours_external == NULL) return 0;
    if (!COLOURS_EXTERNAL_ReadFilename(Colours_external, (char *)path)) return 0;
    Colours_Update();
    return 1;
}

void a800_unload_palette(void)
{
    if (Colours_external == NULL) return;
    COLOURS_EXTERNAL_Remove(Colours_external);
    Colours_Update();
}

/* ---- input / joystick config ------------------------------------------ */
/* The emulated mouse/device is attached to ONE Atari port (INPUT_mouse_port).
   mode is an INPUT_MOUSE_* value (input.h: 0=none, 9=joystick, etc.). */
void a800_set_mouse(int port, int mode)
{
    if (port < 0 || port > 3) return;
    INPUT_mouse_port = port;
    INPUT_mouse_mode = mode;
}

int a800_get_mouse_port(void) { return INPUT_mouse_port; }
int a800_get_mouse_mode(void) { return INPUT_mouse_mode; }

/* Relative motion accumulates until INPUT_Frame consumes it (input.c:647
   applies delta * INPUT_mouse_speed). Buttons: 0 = button 1, 1 = button 2. */

/* input.c ignores ALL mouse state unless IS_CAPTURE_MOUSE is set in g_Input.ulState
   (input.c:639 __PLUS gate, normally set by the Win32 WndSetMouseStatus). */
void a800_set_mouse_capture(int on)
{
    if (on) g_Input.ulState |= IS_CAPTURE_MOUSE;
    else    g_Input.ulState &= ~IS_CAPTURE_MOUSE;
}

void a800_mouse_move(int dx, int dy)
{
    INPUT_mouse_delta_x += dx;
    INPUT_mouse_delta_y += dy;
}

void a800_mouse_button(int button, int down)
{
    if (button < 0 || button > 1) return;
    if (down) INPUT_mouse_buttons |= 1 << button;
    else      INPUT_mouse_buttons &= ~(1 << button);
}

/* Mouse->Atari scaling (input.c uses INPUT_mouse_speed; 1..10, default 3). */
void a800_set_mouse_speed(int speed)
{
    if (speed < 1 || speed > 10) return;
    INPUT_mouse_speed = speed;
}
int a800_get_mouse_speed(void) { return INPUT_mouse_speed; }

void a800_set_joy_autofire(int port, int rate)
{
    if (port < 0 || port > 3) return;
    INPUT_joy_autofire[port] = rate;
}

int a800_get_joy_autofire(int port)
{
    if (port < 0 || port > 3) return 0;
    return INPUT_joy_autofire[port];
}

void a800_set_joy_multijoy(bool on) { INPUT_joy_multijoy = on ? 1 : 0; }
bool a800_get_joy_multijoy(void)    { return INPUT_joy_multijoy != 0; }

void a800_set_joy_block_opposite(bool on) { INPUT_joy_block_opposite_directions = on ? 1 : 0; }
bool a800_get_joy_block_opposite(void)    { return INPUT_joy_block_opposite_directions != 0; }

void a800_set_joy_5200_calib(int min, int center, int max)
{
    if (min    < 0) min    = 0;   if (min    > 255) min    = 255;
    if (center < 0) center = 0;   if (center > 255) center = 255;
    if (max    < 0) max    = 0;   if (max    > 255) max    = 255;
    if (min >= center) min = center - 1;
    if (max <= center) max = center + 1;
    INPUT_joy_5200_min    = min;
    INPUT_joy_5200_center = center;
    INPUT_joy_5200_max    = max;
}

int a800_get_joy_5200_min(void)    { return INPUT_joy_5200_min; }
int a800_get_joy_5200_center(void) { return INPUT_joy_5200_center; }
int a800_get_joy_5200_max(void)    { return INPUT_joy_5200_max; }

/* ---- sound config ------------------------------------------------------- */
void a800_set_sound_enabled(bool on) { g_sound_enabled = on; }
bool a800_get_sound_enabled(void)    { return g_sound_enabled; }

void a800_set_sound_muted(bool on)   { g_sound_muted = on; }
bool a800_get_sound_muted(void)      { return g_sound_muted; }

void a800_set_sound_volume(int percent)
{
    if (percent < 0)   percent = 0;
    if (percent > 100) percent = 100;
    g_sound_volume = percent;
}
int a800_get_sound_volume(void) { return g_sound_volume; }

static bool a800_sound_rate_valid(int hz)
{
    return hz == 8000  || hz == 11025 || hz == 21280 || hz == 22050 ||
           hz == 31920 || hz == 44100 || hz == 48000;
}

void a800_set_sound_rate(int hz)
{
    if (!a800_sound_rate_valid(hz) || hz == g_sound_rate) return;
    g_sound_rate = hz;
    a800_audio_reinit();
}
int a800_get_sound_rate(void) { return g_sound_rate; }

void a800_set_sound_stereo(bool on)
{
    if (on == g_sound_stereo) return;
    g_sound_stereo = on;
    POKEYSND_stereo_enabled = on ? 1 : 0;
    a800_audio_reinit();
}
bool a800_get_sound_stereo(void) { return g_sound_stereo; }

/* POKEY synthesis quality 1..4 — the original dialog's knob. Same mapping as
   Sound_SetQuality in the win32 sound_win.c: 1 = Ron Fries' classic
   synthesis, 2..4 = mzpokeysnd with remez filter quality 0..2. Re-creates
   the synth like a rate change (brief audio interruption). */
void a800_set_sound_quality(int q)
{
    if (q < 1 || q > 4 || q == g_sound_quality) return;
    g_sound_quality = q;
    POKEYSND_enable_new_pokey = (q > 1) ? 1 : 0;
    POKEYSND_SetMzQuality((q - 2) % 3);
    a800_audio_reinit();
}
int a800_get_sound_quality(void) { return g_sound_quality; }

void a800_set_sound_digitized(bool on) { g_Sound.nDigitized = on ? 1 : 0; }
bool a800_get_sound_digitized(void)    { return g_Sound.nDigitized != 0; }

/* ---- emulator log (Phase 7 item 35) ------------------------------------- */
/* Copy the core's buffered log (log.c Log_buffer, BUFFERED_LOG in config.h)
   into the caller's buffer. Read-only: the viewer window polls it. */
int a800_log_copy(char *out, int maxlen)
{
    int n = (int)strlen(Log_buffer);
    if (n > maxlen - 1) n = maxlen - 1;
    memcpy(out, Log_buffer, n);
    out[n] = 0;
    return n;
}

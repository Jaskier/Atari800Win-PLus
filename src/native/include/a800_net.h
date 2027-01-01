/****************************************************************************
File    : a800_net.h
@(#) #IS# C API bridging the Atari800Win PLus C core to a .NET/Avalonia GUI.
@(#) #LM# 2026-12-28
@(#) #NOTE# This is the ONLY header the managed side needs. Keep it a flat,
         stable, extern "C" surface. Add new entry points here, never in core
         headers, so the ABI stays independent of the upstream core.
****************************************************************************/

#ifndef A800_NET_H
#define A800_NET_H

#include <stdint.h>
#include <stdbool.h>

/* Symbol visibility. Building the shared lib defines A800NET_EXPORTS, which
   makes the API dllexport'd (MSVC) / default-visible (GCC/Clang). Consumers
   see an empty macro and resolve via the import library. */
#if defined(_WIN32) || defined(__CYGWIN__)
  #ifdef A800NET_EXPORTS
    #define A800_API __declspec(dllexport)
  #else
    #define A800_API
  #endif
#else
  #define A800_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

/* Visible Atari framebuffer geometry (PAL/NTSC both fit). */
#define A800_FB_WIDTH   336
#define A800_FB_HEIGHT  240
#define A800_FB_BYTES_PER_PIXEL 4   /* BGRA, matches Avalonia WriteableBitmap.Bgra32 */

/* ---- lifecycle ------------------------------------------------------- */
/* rom_dir: directory holding Atari800Win-PLus OS ROMs (OSA/OSB/XLXE/5200/BASIC).
   state_dir: directory for save states / nvram. Both may be NULL to use defaults.
   Returns 0 on success, non-zero on failure. Call once before anything else. */
A800_API int  a800_init(const char *rom_dir, const char *state_dir);

/* (Re)start the machine. coldstart=true -> full power-on (reset), else warm.
   Returns 0 on success. Must be called after a800_init and before a800_step. */
A800_API int  a800_start(bool coldstart);

/* Tear down the emulator. Safe to call even if not started. */
A800_API void a800_shutdown(void);

/* Diagnostics (testing): the key code currently held for the core. */
A800_API int  a800_debug_key_code(void);

/* Diagnostics (testing): dump the core's own screenshot (PCX, proven correct
   orientation) straight from Screen_atari, for framebuffer orientation tests. */
A800_API int  a800_debug_save_screenshot(const char *filename);

/* ---- frame loop ------------------------------------------------------ */
/* Advance the emulator by exactly one video frame and refresh the internal
   framebuffer. Call this from the GUI render loop (e.g. on a CompositionTarget
   rendering tick or a timer). Not thread-safe with a800_get_framebuffer. */
A800_API void a800_step(void);
/* Video frames per second the core runs at (PAL 49.86 / NTSC 59.92). The GUI
   must pace a800_step at exactly this rate: the POKEY audio renderer is
   calibrated to it, so slower pacing starves the audio ring (crackle) and
   faster pacing drifts the ring. */
A800_API double a800_frames_per_second(void);

/* Pointer to the latest rendered frame: BGRA, row-major, stride
   A800_FB_WIDTH*4. Valid until the next a800_step(). NULL if not started. */
A800_API const uint8_t *a800_get_framebuffer(void);
A800_API int  a800_framebuffer_width(void);
A800_API int  a800_framebuffer_height(void);
A800_API int  a800_framebuffer_stride(void);

/* ---- input ----------------------------------------------------------- */
/* Inject an Atari keyboard / console key. `key` is an Atari800 key code
   (see akey.h KEY_* values). down=true presses, down=false releases.
   Best-effort: unknown codes are ignored. */
A800_API void a800_key(int key, bool down);

/* ---- ROM images ------------------------------------------------------ */
/* OS ROM / BASIC image kinds for a800_set_rom_path. */
#define A800_ROM_OSA   0   /* Atari OS A (48K)          */
#define A800_ROM_OSB   1   /* Atari OS B (48K)          */
#define A800_ROM_XLXE  2   /* Atari XL/XE OS            */
#define A800_ROM_5200  3   /* Atari 5200 OS             */
#define A800_ROM_BASIC 4   /* Atari BASIC               */
/* Set the path of one OS ROM / BASIC image. Call before a800_start.
   path=NULL or "" clears it. These map onto the core CFG_*_filename. */
A800_API void a800_set_rom_path(int kind, const char *path);
/* Returns the current path of one ROM / BASIC slot ("" if unset). The pointer
   stays valid until the next a800_set_rom_path / a800_init call. */
A800_API const char *a800_get_rom_path(int kind);

/* ---- machine config -------------------------------------------------- */
/* machine_type: 0=OSA (400/800), 1=OSB (800), 2=XL/XE, 3=5200
   (Atari800_machine_type values). tv_mode: 312=PAL, 262=NTSC (scanlines per
   frame — Atari800_TV_PAL/Atari800_TV_NTSC). Machine applies on next reset;
   TV mode applies immediately. */
A800_API void a800_set_machine_type(int machine_type);
A800_API void a800_set_tv_mode(int tv_mode);
A800_API int  a800_get_machine_type(void);
A800_API int  a800_get_tv_mode(void);
/* memory size in KB: 16/48/52/64/128/576/1088, or 320=Rambo, 321=Compy Shop
   (MEMORY_ram_size values). Apply before a800_start / next reset. */
A800_API void a800_set_memory_size(int size);
A800_API int  a800_get_memory_size(void);

/* ---- file images (cartridge / disk / tape / binary) ------------------ */
/* Auto-detects the file type (ATR/XFD/CART/ROM/CAS/STATE/...) via
   AFILE_DetectFileType and mounts it with AFILE_OpenFile. reboot: coldstart
   after mounting (true) or not. diskno: drive number 1-8. readonly: mount
   disks read-only. Returns the AFILE_* type (>=1) on success, AFILE_ERROR (0)
   on failure. Must be called after a800_start (the machine is running). */
A800_API int  a800_open_file(const char *path, bool reboot, int diskno, bool readonly);

/* ---- boot without re-init (BootTypeDlg equivalent) -------------- */
/* cold!=0 → Atari800_Coldstart(), else Atari800_Warmstart(). Safe while the
   machine is running; a800_start stays the full (re)init path. */
A800_API void a800_boot(int cold);

/* Boot the inserted cassette: cold reset with Start held (core's -boottape). */
A800_API void a800_tape_boot(void);

/* Console keys on the CONSOL register: mask bits 4=OPTION 2=SELECT 1=START. */
A800_API void a800_consol(int mask, bool down);

/* ---- cassette / tape ------------------------------------------- */
/* Motor is driven by the emulated computer; the GUI only reads it. */
A800_API int  a800_tape_insert(const char *path);
A800_API void a800_tape_remove(void);
A800_API int  a800_tape_create(const char *path, const char *description);
A800_API int  a800_tape_present(void);
A800_API int  a800_tape_motor(void);
A800_API int  a800_tape_save_mode(void);
A800_API int  a800_tape_block(void);
A800_API int  a800_tape_max_block(void);
A800_API void a800_tape_rewind(void);
A800_API void a800_tape_set_block(int block);
A800_API int  a800_tape_get_name(char *buf, int buflen);
A800_API int  a800_tape_get_desc(char *buf, int buflen);

/* ---- cartridge with type selection ----------------------------- */
/* a800_cart_insert: CARTRIDGE_Insert code (>0 size KB, 0 .car header ok,
   <0 error). a800_cart_type: current CARTRIDGE_type (post-insert it may
   hold a unique size/header match — preselect it in the dialog).
   a800_cart_set_type: force type + CARTRIDGE_Start. Detach = a800_cart_remove. */
A800_API int  a800_cart_insert(const char *path);
A800_API int  a800_cart_type(void);
A800_API void a800_cart_set_type(int type);
A800_API void a800_cart_remove(void);

/* ---- save / load state ------------------------------------------------ */
/* Wrap StateSav_SaveAtariState / StateSav_ReadAtariState. mode is the core's
   state-mode string ("" = full state). Returns 0 on success. The machine must
   be started for save; load re-initialises the machine from the image. */
A800_API int  a800_save_state(const char *path, int verbose);
A800_API int  a800_load_state(const char *path);

/* ---- palette / colours ------------------------------------------------ */
/* preset: Colours_preset_t value (0=Standard, 1=DeepBlack, 2=Vibrant,
   3=Custom). Applied immediately (Colours_Update). */
A800_API void a800_set_palette_preset(int preset);
A800_API int  a800_get_palette_preset(void);
/* Adjust the live palette setup. saturation/gamma are clamped to [-1,1],
   contrast/brightness to [-2,2] (the core's COLOURS_*_MIN/MAX ranges).
   Calls Colours_Update() so the change is visible on the next frame. */
A800_API void a800_set_colours(double saturation, double contrast,
                               double brightness, double gamma);
/* Restore the default palette for the current TV system + Colours_Update(). */
A800_API void a800_reset_colours(void);

/* Faza 5: ANTIC artifacting mode 0..4 (0 = off), live-switchable
   (ANTIC_UpdateArtifacting is called by the setter). */
A800_API int  a800_get_artif_mode(void);
A800_API void a800_set_artif_mode(int mode);
/* Palette black/white levels (0..255; BT.601 advises 16/235, core default 0/255). */
A800_API void a800_get_palette_levels(int *black, int *white);
A800_API void a800_set_palette_levels(int black, int white);
/* External .act palette (768-byte RGB): load returns 1 on success; unload
   restores the built-in palette. Both are no-ops before the first boot. */
A800_API int  a800_load_palette(const char *path);
A800_API void a800_unload_palette(void);

/* SIO speedup patch (old F11), H: hard-disk / P: printer / R: TCP/IP device
   patches, Disable BASIC and the GTIA collision master switch. Patches apply
   live (ESC_UpdatePatches); Disable BASIC needs a reboot to fully take hold. */
A800_API int  a800_get_sio_patch(void);
A800_API void a800_set_sio_patch(int on);
A800_API int  a800_get_h_patch(void);
A800_API void a800_set_h_patch(int on);
A800_API int  a800_get_p_patch(void);
A800_API void a800_set_p_patch(int on);
A800_API int  a800_get_r_patch(void);
A800_API void a800_set_r_patch(int on);
A800_API int  a800_get_disable_basic(void);
A800_API void a800_set_disable_basic(int on);
/* collisions enabled = all four GTIA collision masks non-zero (0x0f). */
A800_API int  a800_get_collisions_enabled(void);
A800_API void a800_set_collisions_enabled(int on);

/* ---- input / joystick config ------------------------------------------ */
/* Attach the mouse-emulated device to an Atari port. port: 0-3. mode:
   INPUT_MOUSE_* values (see input.h: 0=none, 9=joystick, etc.). */
A800_API void a800_set_mouse(int port, int mode);
A800_API int  a800_get_mouse_port(void);
A800_API int  a800_get_mouse_mode(void);
/* Relative mouse motion (accumulates until INPUT_Frame consumes it) and
   buttons (0 = button 1, 1 = button 2; down != 0 = pressed). The core only
   honours mouse state while a800_set_mouse_capture(1) is in effect. */
A800_API void a800_set_mouse_capture(int on);
A800_API void a800_mouse_move(int dx, int dy);
A800_API void a800_mouse_button(int button, int down);
/* Mouse->Atari scaling, 1..10 (default 3). */
A800_API void a800_set_mouse_speed(int speed);
A800_API int  a800_get_mouse_speed(void);
/* Autofire rate for a joystick port (0=off, 1-7=rate). port: 0-3. */
A800_API void a800_set_joy_autofire(int port, int rate);
A800_API int  a800_get_joy_autofire(int port);

/* Joystick port state, Atari pin convention, active-low:
   b4 up | b3 down | b2 left | b1 right | b0 fire; 0xFF = nothing pressed. */
A800_API void a800_set_joystick(int port, int mask);
A800_API int  a800_get_joystick(int port);
/* MultiJoy4 interface emulation (true=on). */
A800_API void a800_set_joy_multijoy(bool on);
A800_API bool a800_get_joy_multijoy(void);
/* Block opposite joystick directions (e.g. left+right cancel out). Core
   default: on. */
A800_API void a800_set_joy_block_opposite(bool on);
A800_API bool a800_get_joy_block_opposite(void);

/* Status: 0 off, 1 no disk, 2 read-only, 3 read-write. */
A800_API int  a800_get_drive_status(int drive);
/* Full image path when a disk is in; returns 1 when mounted, 0 when not. */
A800_API int  a800_get_drive_filename(int drive, char *buf, int buflen);
/* Ejects the disk (drive becomes "no disk"/"off" as before). */
A800_API int  a800_disk_dismount(int drive);
/* 1 while the drive did a sector transfer within the last ~0.2 s. */
A800_API int  a800_drive_active(int drive);
A800_API unsigned long long a800_sectors_read(void);
A800_API unsigned long long a800_sectors_written(void);
A800_API void a800_reset_sector_counters(void);

/* ---- P: host-dir hard disks. slot: 0-3. ---- */
A800_API int  a800_get_h_dir(int slot, char *buf, int buflen);
/* dir == NULL or "" removes the slot. */
A800_API int  a800_set_h_dir(int slot, const char *dir);
A800_API int  a800_get_h_read_only(void);
A800_API void a800_set_h_read_only(int on);
/* 5200 analog-stick calibration thresholds, each clamped to 0-255 and kept
   ordered (min < center < max). Only meaningful on the 5200 machine. */
A800_API void a800_set_joy_5200_calib(int min, int center, int max);
A800_API int  a800_get_joy_5200_min(void);
A800_API int  a800_get_joy_5200_center(void);
A800_API int  a800_get_joy_5200_max(void);

/* ---- sound configuration ------------------------------------------------ */
/* The portable core only reads g_Sound.nDigitized; enable / mute / volume /
   rate / stereo are implemented in the shim (sample gain + device re-init).
   Changing rate or stereo re-creates the playback device (brief glitch).
   Valid rates: 8000, 11025, 21280, 22050, 31920, 44100, 48000 (Hz).
   Volume: 0-100 percent gain. Stereo = emulate two Pokeys: real two-chip
   sound needs the 5200; on XL/XE the second chip is silent. */
A800_API void a800_set_sound_enabled(bool on);
A800_API bool a800_get_sound_enabled(void);
A800_API void a800_set_sound_muted(bool on);
A800_API bool a800_get_sound_muted(void);
A800_API void a800_set_sound_volume(int percent);
A800_API int  a800_get_sound_volume(void);
A800_API void a800_set_sound_rate(int hz);
A800_API int  a800_get_sound_rate(void);
A800_API void a800_set_sound_stereo(bool on);
A800_API bool a800_get_sound_stereo(void);
A800_API void a800_set_sound_quality(int q);   /* 1=classic, 2..4=mz q0..2 */
A800_API int  a800_get_sound_quality(void);
A800_API void a800_set_sound_digitized(bool on);
A800_API bool a800_get_sound_digitized(void);

/* ---- file converters ---------------------------------- */
/* DCM->ATR via the core's CompFile_DCMtoATR; returns success (1/0). */
A800_API int  a800_convert_dcm2atr(const char *src, const char *dst);
/* XFD->ATR state machine mirroring xfd2atr.h (XFD2ATR_OK/QUERY_BOOT/ERR_*,
   boot_type: 0 logical, 1 physical, 2 sio2pc). Call close after any outcome. */
A800_API int  a800_convert_xfd_open(const char *src);
A800_API int  a800_convert_xfd_convert(const char *dst, int boot_type);
A800_API void a800_convert_xfd_close(void);

/* ---- misc ------------------------------------------------------------ */
/* Number of frames rendered since a800_start (for status / FPS). */
A800_API unsigned long long a800_frames(void);
/* True once a800_init succeeded and the machine is loaded. */
A800_API bool a800_is_running(void);
/* True while the machine is booted (between a800_start and a800_shutdown);
   the GUI uses it to tell a fresh boot from resuming after a loop-only stop. */
A800_API bool a800_is_started(void);

#ifdef __cplusplus
}
#endif

#endif /* A800_NET_H */

/* Copy the emulator's buffered log (log.c) into out (NUL-terminated, at most
   maxlen-1 chars). Returns the copied length. Non-destructive. */
A800_API int a800_log_copy(char *out, int maxlen);


/* Faza-7 P37: 6502 monitor bridge. a800_monitor_run() blocks (run it on a
   host thread) until the monitor's "q" command exits MONITOR_Run. */
A800_API int  a800_monitor_run(void);
A800_API int  a800_monitor_send(const char *line);          /* one command line */
A800_API int  a800_monitor_read(char *buf, int maxlen);     /* blocking; 0=EOF  */
A800_API void a800_monitor_close_bridge(void);              /* after run returns */

A800_API void a800_monitor_close_reader(void);   /* reader thread, after EOF */
A800_API int  a800_debug_cim_test_clear(void);   /* CPU exception, test+clear */

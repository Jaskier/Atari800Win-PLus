/****************************************************************************
File    : test_a800.c
@(#) #IS# Headless smoke test for the a800net bridge.
@(#) #LM# 2026-12-28
@(#) #NOTE# Boots the core, renders a few frames and writes the framebuffer to
         frame.ppm so video output can be verified without a GUI. Usage:
           a800_test [path\to\rom\dir]   (dir holding ATARIXL.ROM + ATARIBAS.ROM)
         a800_init derives the XL/XE OS + BASIC paths from the directory. With
         no directory the start fails gracefully (black frame, no crash) — this
         still proves the library links and the frame loop is safe to call.
****************************************************************************/
#include "a800_net.h"
#include "akey.h"      /* AKEY_* key codes (Atari keyboard scancodes) */
#include <stdio.h>

int main(int argc, char **argv)
{
    const char *rom_dir = (argc > 1) ? argv[1] : NULL;
    int i, rc;
    const uint8_t *fb;
    FILE *f;

    /* Pass the ROM directory so a800_init points XL/XE OS + BASIC at the
       usual names inside it (atarixl.rom / ataribas.rom). */
    if (a800_init(rom_dir, NULL) != 0) {
        fprintf(stderr, "a800_init failed\n");
        return 1;
    }

    rc = a800_start(true);
    printf("a800_start -> %d (%s)\n", rc,
           rc == 0 ? "ok" : (rc == -2 ? "ROM load failed — pass a ROM directory" : "error"));

    for (i = 0; i < 120; ++i)
        a800_step();

    fb = a800_get_framebuffer();
    if (fb != NULL) {
        f = fopen("frame.ppm", "wb");
        if (f != NULL) {
            int w = a800_framebuffer_width();
            int h = a800_framebuffer_height();
            int x, y;
            fprintf(f, "P6\n%d %d\n255\n", w, h);
            for (y = 0; y < h; ++y)
                for (x = 0; x < w; ++x) {
                    const uint8_t *p = fb + ((size_t)y * w + x) * 4;
                    fputc(p[2], f); /* R */
                    fputc(p[1], f); /* G */
                    fputc(p[0], f); /* B */
                }
            fclose(f);
            printf("wrote frame.ppm (%dx%d, frames=%llu)\n",
                   w, h, a800_frames());
        }
    }

    /* Ground truth: the core's own screenshot code writes Screen_atari in
       memory order. If frame.ppm is flipped vs truth.pcx, the shim conversion
       is the bug (not the display path). */
    if (a800_debug_save_screenshot("truth.pcx") == 0)  /* FALSE=0, TRUE=1 */
        fprintf(stderr, "truth.pcx dump failed\n");

    /* Keyboard injection check: a800_key must reach the core's INPUT_key_code
       (the same global the Atari800 INPUT system reads). AKEY_A is the Atari
       keyboard code for 'A'. */
    a800_key(AKEY_A, true);
    a800_step();
    printf("key injection: a800_key(AKEY_A,true) -> INPUT_key_code=%d (AKEY_A=%d)\n",
           a800_debug_key_code(), AKEY_A);
    a800_key(AKEY_A, false);
    a800_step();
    printf("after release: INPUT_key_code=%d (AKEY_NONE=%d)\n",
           a800_debug_key_code(), AKEY_NONE);

    a800_shutdown();
    return 0;
}
#include <stdio.h>
#include <stdbool.h>
#include "../include/a800_net.h"

/* Verifies the Settings-crash fix: the GUI reads palette/mouse/joy state in
   SettingsWindow.OnLoaded, which can run BEFORE a800_start (Colours_setup is
   NULL until then). Before the fix a800_get_palette_preset dereferenced a NULL
   Colours_setup and crashed. These calls must all be safe pre-Start. */
int main(void)
{
    a800_init(NULL, NULL); /* only sets config; Colours_setup stays NULL until a800_start */

    int p  = a800_get_palette_preset();
    int mp = a800_get_mouse_port();
    int mm = a800_get_mouse_mode();
    int af = a800_get_joy_autofire(0);
    bool mj = a800_get_joy_multijoy();
    printf("PRE-START getters: preset=%d mouse_port=%d mouse_mode=%d autofire0=%d multijoy=%d\n",
           p, mp, mm, af, (int)mj);

    a800_set_palette_preset(2);
    a800_reset_colours();
    a800_set_colours(0.5, 1.0, 1.0, 1.0);
    a800_set_mouse(1, 9);
    a800_set_joy_autofire(0, 1);
    a800_set_joy_multijoy(true);
    printf("PRE-START setters: OK (no crash)\n");

    a800_shutdown();
    printf("RESULT: NO CRASH - fix verified\n");
    return 0;
}
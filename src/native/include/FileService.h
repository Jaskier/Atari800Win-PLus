/* Portable shadow: the legacy Include/FileService.h is MFC/Win32-only.
   atari.c includes it under __PLUS but uses no symbols from it, so an
   empty header suffices for the native (non-Windows) build. */
#ifndef A800_FILESERVICE_SHADOW_H
#define A800_FILESERVICE_SHADOW_H

#include "a800_types.h"

/* Declared here (as in the legacy header); implemented in a800_shim.c. */
int SelectCartType(int nCartSize);

#endif

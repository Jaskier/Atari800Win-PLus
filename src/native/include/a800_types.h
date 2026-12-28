/****************************************************************************
File    : a800_types.h
@(#) #IS# Portable Win32 type shims for the Atari800 C core + platform shim.

The original Atari800Win PLus core and its platform headers were written
against Win32. Rather than modify the core, this header supplies the small
set of Win32 typedefs the core actually touches, so the *unmodified* core
compiles on Windows (real Win32 types via <windows.h>) and on Linux/macOS
(opaque placeholders). The native shim never uses the real Win32 objects
(HDC/HWND/PAVIFILE/LPDIRECTSOUNDBUFFER); they exist only so the headers parse.

Include this BEFORE any platform header. It is idempotent.
*/

#ifndef A800_TYPES_H
#define A800_TYPES_H

#include <stdio.h>
#include <stdint.h>
#include <stddef.h>

#ifdef _WIN32

  #include <windows.h>

  /* Not pulled in via <windows.h>; the native shim does not use the real
     DirectSound/AVI objects, so opaque placeholders suffice. We never include
     <vfw.h>/<dsound.h> in the native build, so these cannot collide. */
  typedef void* PAVIFILE;
  typedef void* LPDIRECTSOUNDBUFFER;

#else /* !_WIN32 */

  /* ULONG is defined by atari.h as unsigned int on non-Windows; do not
     typedef it here or every TU including both headers breaks. */
  typedef unsigned int       UINT;
  typedef unsigned short     WORD;
  typedef unsigned char      BYTE;
  typedef char               CHAR;
  typedef int                BOOL;
  typedef unsigned long      DWORD;
  typedef unsigned long long ULONG64;
  typedef signed   long      LONG;
  typedef unsigned long      WPARAM;
  typedef signed   long      LPARAM;

  /* Opaque Win32 handles/pointers — unused by the native shim. */
  typedef void*              HDC;
  typedef void*              HWND;
  typedef void*              HINSTANCE;
  typedef void*              HMODULE;
  typedef void*              HANDLE;
  typedef void*              LPVOID;
  typedef void*              PAVIFILE;
  typedef void*              LPDIRECTSOUNDBUFFER;

  typedef char*              LPSTR;
  typedef const char*        LPCSTR;
  typedef void*              HKEY;
  typedef void*              LPBITMAPINFO;
  typedef struct { BYTE peRed, peGreen, peBlue, peFlags; } PALETTEENTRY;
  typedef unsigned char*     PUCHAR;
  typedef unsigned char      UCHAR;
  typedef int*               LPINT;
  typedef unsigned int*      PUINT;
  typedef WORD*              LPWORD;
  typedef BYTE*              LPBYTE;
  typedef DWORD*             LPDWORD;

  #ifndef TRUE
    #define TRUE  1
    #define FALSE 0
  #endif

  #include <limits.h>   /* FILENAME_MAX on POSIX */
  #ifndef MAX_PATH
    #define MAX_PATH 4096
  #endif

#endif /* _WIN32 */

#endif /* A800_TYPES_H */

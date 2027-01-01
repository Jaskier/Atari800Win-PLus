/****************************************************************************
File    : miniaudio.c
@(#) #IS# miniaudio implementation unit (compiled into a800net.dll).
@(#) #LM# 2026-12-28
@(#) #NOTE# miniaudio is a single-header library; exactly one translation
         unit must define MINIAUDIO_IMPLEMENTATION before including it. This
         is that unit. The header lives in native/third_party/miniaudio.h
         (added to the a800net include path by CMakeLists.txt).
****************************************************************************/
#define MINIAUDIO_IMPLEMENTATION
#include "miniaudio.h"
# =============================================================================
# Atari800Net — cross-platform native foundation
#
# Builds the UNMODIFIED Atari800 C core (Atari800/src) plus a thin platform
# shim (src/native/src) into a single shared library (a800net) that the .NET /
# Avalonia GUI P/Invokes. The portable platform headers in src/native/include
# shadow the Win32 ones in Include/ so the core compiles on Windows AND Linux
# without modification.
# =============================================================================
cmake_minimum_required(VERSION 3.20)
project(a800net LANGUAGES C)

if(NOT CMAKE_BUILD_TYPE AND NOT CMAKE_CONFIGURATION_TYPES)
  set(CMAKE_BUILD_TYPE Release CACHE STRING "" FORCE)
endif()

set(CMAKE_C_STANDARD 99)
set(CMAKE_C_STANDARD_REQUIRED ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)   # feeds clangd / IDEs

# Repo layout: this file lives in <repo>/src/native ; core is <repo>/Atari800/src
get_filename_component(REPO_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../.." ABSOLUTE)
set(CORE_DIR   "${REPO_DIR}/Atari800/src")
set(SHIM_INC   "${CMAKE_CURRENT_SOURCE_DIR}/include")  # FIRST: portable shadows
# Do NOT put ${REPO_DIR}/Include on the include path: it contains MSVC-only
# stdint.h/unistd.h/config.h that hijack system headers on non-MSVC builds.
# Copy only the legacy headers the portable core actually needs into a
# generated shadow dir instead (kept in sync at configure time).
set(LEGACY_SHADOW "${CMAKE_CURRENT_BINARY_DIR}/legacy-shadow")
file(COPY
  "${REPO_DIR}/Include/atari800.h" "${REPO_DIR}/Include/cfg.h"
  "${REPO_DIR}/Include/macros.h" "${REPO_DIR}/Include/rdevice.h"
  "${REPO_DIR}/Include/registry.h" "${REPO_DIR}/Include/timing.h"
  "${REPO_DIR}/Include/xfd2atr.h"
  DESTINATION "${LEGACY_SHADOW}")

# --- The 32 portable core translation units (verified to compile clean) -----
set(CORE_SRC
  "${CORE_DIR}/afile.c"      "${CORE_DIR}/antic.c"      "${CORE_DIR}/atari.c"
  "${CORE_DIR}/binload.c"    "${CORE_DIR}/cartridge.c"  "${CORE_DIR}/cassette.c"
  "${CORE_DIR}/colours.c"    "${CORE_DIR}/colours_external.c"
  "${CORE_DIR}/colours_ntsc.c" "${CORE_DIR}/colours_pal.c"
  "${CORE_DIR}/compfile.c"   "${CORE_DIR}/cpu.c"        "${CORE_DIR}/cycle_map.c"
  "${CORE_DIR}/devices.c"    "${CORE_DIR}/esc.c"        "${CORE_DIR}/gtia.c"
  "${CORE_DIR}/input.c"      "${CORE_DIR}/log.c"        "${CORE_DIR}/memory.c"
  "${CORE_DIR}/monitor.c"    "${CORE_DIR}/mzpokeysnd.c" "${CORE_DIR}/pbi.c"
  "${CORE_DIR}/pia.c"        "${CORE_DIR}/pokey.c"      "${CORE_DIR}/pokeysnd.c"
  "${CORE_DIR}/remez.c"      "${CORE_DIR}/rtime.c"      "${CORE_DIR}/screen.c"
  "${CORE_DIR}/sio.c"        "${CORE_DIR}/sndsave.c"    "${CORE_DIR}/statesav.c"
  "${CORE_DIR}/util.c")

# --- Core object library (unmodified sources, portable headers) -------------
add_library(a800core OBJECT ${CORE_SRC})
target_include_directories(a800core PUBLIC
  "${SHIM_INC}"     # portable platform headers + config.h  (shadow Include/)
  "${CORE_DIR}"     # core headers (atari.h, platform.h, ...)
  "${LEGACY_SHADOW}")  # selected legacy headers only (see above)
target_compile_definitions(a800core PUBLIC
  __PLUS
  _CRT_SECURE_NO_WARNINGS
  $<$<C_COMPILER_ID:MSVC>:_CRT_NONSTDC_NO_DEPRECATE>)
if(MSVC)
  target_compile_options(a800core PRIVATE /W3 /utf-8)
else()
  target_compile_options(a800core PRIVATE -Wall -Wno-unused-function)
  # The core calls the MSVC spelling unconditionally in a few places.
  target_compile_definitions(a800core PUBLIC _snprintf=snprintf _getcwd=getcwd)
endif()

# --- Platform shim + final shared library -----------------------------------
# a800_shim.c supplies every platform symbol the core references; linking the
# core objects in via a800core (PUBLIC includes/defs propagate) makes the
# Windows linker the oracle: a800net.dll only builds if every symbol resolves.
file(GLOB SHIM_SRC "${CMAKE_CURRENT_SOURCE_DIR}/src/*.c")
add_library(a800net SHARED ${SHIM_SRC} "${REPO_DIR}/Sources/Core/xfd2atr.c")
target_include_directories(a800net PRIVATE "${LEGACY_SHADOW}" "${CORE_DIR}")
# Expose the public API header dir (a800_net.h) to anything linking a800net.
target_include_directories(a800net PUBLIC "${SHIM_INC}")
# miniaudio.h lives in third_party/ (the implementation unit src/miniaudio.c
# is picked up by the SHIM_SRC glob above).
target_include_directories(a800net PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/third_party")
target_link_libraries(a800net PRIVATE a800core)
if(NOT MSVC)
  target_link_libraries(a800net PRIVATE m)
endif()
# A800NET_EXPORTS makes a800_net.h emit dllexport for the API while building
# the DLL; consumers (a800_test, the .NET host) see an empty A800_API and
# resolve through the generated import library.
target_compile_definitions(a800net PRIVATE A800NET_EXPORTS)
if(MSVC)
  target_compile_options(a800net PRIVATE /W3 /utf-8)
else()
  # Hide everything except A800_API (visibility("default")) on ELF/Mach-O.
  target_compile_options(a800net PRIVATE -Wall -Wno-unused-function -fvisibility=hidden)
endif()

# --- Minimal headless harness: boot, render N frames, dump a PPM ------------
add_executable(a800_test test_a800.c)
target_link_libraries(a800_test PRIVATE a800net)
# akey.h (AKEY_* key codes) lives in the core source dir, which a800net does
# not re-export (it links a800core PRIVATE), so add it for the test harness.
target_include_directories(a800_test PRIVATE "${CORE_DIR}")

message(STATUS "a800net: core object library configured (${CORE_DIR})")

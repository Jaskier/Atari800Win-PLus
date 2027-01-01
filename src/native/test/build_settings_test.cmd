@echo off
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvarsall.bat" x64
cd /d "D:\Projekty\Atari800Win-PLus\src\native\test"
cl /nologo /O2 settings_crash_test.c /Fe:settings_crash_test.exe /Fo:settings_crash_test.obj /link "D:\Projekty\Atari800Win-PLus\src\native\Build\Release\a800net.lib" /SUBSYSTEM:CONSOLE
if exist settings_crash_test.exe (
  settings_crash_test.exe
) else (
  echo COMPILE_FAILED
)
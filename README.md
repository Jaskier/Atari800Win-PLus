# Atari800Win Plus — organizacja źródeł i budowanie

Repozytorium zawiera dwie rzeczy:

1. **Oryginalny Atari800Win Plus** — stara aplikacja MFC/Win32 (`Sources/`, `Include/`, `Res/`) wraz ze źródłami rdzenia emulatora (`Atari800/`). Część legacy, nierozwijana.
2. **Nowy port w trakcie prac** — warstwa natywna w C (`src/native/`) + aplikacja Avalonia/.NET (`src/Atari800.NET/`). Rdzeń emulatora (`Atari800/src`) jest kompilowany **niemodyfikowany**; cała integracja platformy siedzi w cienkim shimie (`src/native/src/a800_shim.c`), który wystawia API wołane przez P/Invoke z .NET.

## Drzewo katalogów

```
Atari800/            rdzeń emulatora (C) — upstream, niemodyfikowany
Include/             stare nagłówki MSVC dla aplikacji MFC
Sources/             kod źródłowy starej aplikacji MFC
Res/                 zasoby starej aplikacji (ikony, dialogi, .rc)
Distribution/        stare pomocniki (ATARI800WIN.HLP), klawiatury, palety
Help/                stare dokumenty
Build/               instalatory i stare solucje (VS2005, Vs2010, NSIS)
Lib/                 stare biblioteki
src/
  native/            nowa warstwa natywna (CMake → a800net.dll / liba800net.so)
    CMakeLists.txt   definicja buildu: rdzeń + shim → biblioteka współdzielona
    src/             a800_shim.c (API C↔.NET), miniaudio.c (implementacja audio)
    include/         przenośne nagłówki: a800_net.h, a800_types.h, config.h
                     + lustrzane zamienniki nagłówków Win32 (display_win.h itp.)
    third_party/     miniaudio.h — vendored, single-header, ~4 MB
    test_a800.c      test wiersza poleceń dla rdzenia (target CMake `a800_test`)
    test/            settings_crash_test.c + build_settings_test.cmd
    Build/           [ignorowany] artefakty CMake (Windows)
  Atari800.NET/      nowa aplikacja (Avalonia 12.2.2, .NET 11)
    MainWindow.axaml(.cs)      okno główne, menu (Atari → Machine / TV / Memory)
    DisplayDialog, SoundDialog,
    JoystickDialog,
    KeyboardDialog,
    SettingsWindow              dialogi konfiguracji
    Native/A800Native.cs        wiązania P/Invoke do a800net
    Native/AtariKeyMap.cs       mapowanie klawiszy
    Program.cs, App.axaml       punkt wejścia, zasoby aplikacji
    app.manifest                manifest aplikacji
```

Artefakty buildu (`src/native/Build/`, `src/native/build-linux/`) są wyłączone z gita przez `src/native/.gitignore`.

## Budowanie — nowy port (Windows)

Wymagania:

- Visual Studio 2026 (18) z componentem „Desktop development with C++"
- .NET SDK 11 (projekt celuje w `net11.0`)
- CMake ≥ 3.20 — instalowany razem z VS; jeśli nie jest w `PATH`, użyj:
  `C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe`

**1. Warstwa natywna** (budować pierwsza — aplikacja kopiuje jej DLL):

```bat
cmake -S src\native -B src\native\Build -G "Visual Studio 18 2026" -A x64
cmake --build src\native\Build --config Release
```

Wynik: `src\native\Build\Release\a800net.dll` (+ `a800_test.exe`).

**2. Aplikacja:**

```bat
cd src\Atari800.NET
dotnet build
```

Target `CopyNativeLib` automatycznie kopiuje `a800net.dll` obok aplikacji
(`bin\Debug\net11.0` albo `bin\Release\net11.0`) — też przy buildach bez zmian.
Jeśli zobaczysz ostrzeżenie **A8000**, warstwa natywna nie została zbudowana —
uruchom krok 1.

Uruchomienie: `bin\Debug\net11.0\Atari800.NET.exe` lub `dotnet run` w `src\Atari800.NET`.

**Testy:** `src\native\Build\Release\a800_test.exe` (target CMake `a800_test`);
test crashu ustawień: `src\native\test\build_settings_test.cmd` (wymaga vcvarsall x64).

## Budowanie — Linux

```sh
cmake -S src/native -B src/native/build-linux
cmake --build src/native/build-linux
```

Wynik: `liba800net.so` (na UNIX CMake dodatkowo linkuje `m`). Aplikacja Avalonia jest
multiplatformowa; nagłówki w `src/native/include/` są przenośne — `config.h`
trzyma symboli Windows-only poza builds win32 (patrz komentarze w pliku).

## Budowanie — stara aplikacja MFC (legacy)

Solucje: `Build\VS2005\Atari800WinPLus.sln` i `Build\Vs2010\Atari800WinPLus.sln`
(ery VS2005/VS2010 — bez pracy nie zbudują się nowoczesnym toolsetem).
Kody: `Sources/` + `Include/` + `Res/`. Część wygasła — rozwijany jest `src/`.

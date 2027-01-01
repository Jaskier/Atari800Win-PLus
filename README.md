# Atari800.NET — Atari 800XL emulator for Windows and Linux

Avalonia port (GUI + C++ core) of [Atari800Win Plus](https://github.com/Presiden/Atari800Win-Plus) (GPLv3).
The Atari emulator core is the untouched C code of Atari800Win Plus
(`src/native/atari800src/`), built here as a static library.
It is wrapped by a thin C shim (`src/native/src/a800_shim.c`) compiled
to a native library and consumed from C# (.NET 11, Avalonia UI) via P/Invoke.

## Stan obecny

Działa:

- pełny rdzeń emulatora Atari800Win Plus (bez zmian w kodzie `atari800src/`),
- GUI w Avalonia — okno główne + okna konfiguracyjne i narzędziowe,
- obraz (skala, artifacting, palety, pełny ekran), dźwięk POKEY, klawiatura ATASCII,
  mysz, joysticki, paddle,
- nośniki: dyski (5 stacji, w tym P:), kartridże, taśma, obrazy `.at2`,
- save states, screenshoty, trener, patche, MON/BASIC, konwersje obrazów,
- zasobnik systemowy, pojedyncza instancja, auto-restart po awarii,
- skojarzenia plików (Windows), kreator pierwszego uruchomienia,
- budowanie przez CMake (rdzeń) + dotnet (GUI), struktura pod Visual Studio.

Pliki w `atari800src/` pozostają bez zmian — modyfikacje to wyłącznie
własne pliki shima/konwersji (patrz „Kod natywny").

## Architektura

```
Atari800.NET.exe (net11.0)
   └─> Avalonia GUI (MainWindow + okna dialogowe)
         └─> Emulator/EmulatorNetCore — jedyny pośrednik GUI ↔ rdzeń
               (cykl życia, ramka, montaż mediów, stany zapisu, ustawienia)
               └─> A800Native (P/Invoke)
                     ├─ Windows: a800net.dll (shim) ──> a800core.dll ──> a800.lib (rdzeń)
                     └─ Linux:   liba800net.so ──────> liba800core.so ─> a800.lib
```

- `src/Atari800.NET/Emulator/` — cała logika bez GUI: `EmulatorNetCore`
  (cykl życia, klatki, nośniki, save states, screenshoty, sesja, most
  ustawień), `SettingsService` (settings.json), `KeyBindings` (przypisania
  klawiszy), `FileAssociations`, typy pomocnicze. Okna dialogowe rozmawiają
  z rdzeniem wyłącznie przez `EmulatorNetCore`.
- `src/native/src/` — nasze pliki C (shim, konwersja obrazów, miniaudio);
  rdzeń (`atari800src/`, 14 plików + `mame/`) kopiowany automatycznie przez
  CMake i budowany bez zmian.
- `Distribution/` (Trainer, Rom, Palette, Keyboard) trafia obok pliku exe
  do `bin` i `dist` — patrz „Katalogi danych".

## Budowanie

### Skrypty (rekomendowane)

```powershell
# Windows: rdzeń natywny (CMake) + publish win-x64 → dist\windows-x64\ + zip
.\build-windows.ps1
```

```sh
# Linux / WSL: to samo dla linux-x64 → dist/ubuntu-x64/ + tar.gz
./build-ubuntu.sh
```

Oba skrypty: kompilują rdzeń CMake'm (Windows: CMake wyszukiwany w Visual Studio,
jeśli nie ma go w PATH), publikują `--self-contained` (odbiorca nie potrzebuje .NET)
i pakują wynik. `dist/*/` zawiera spłaszczone natywne biblioteki platformy
docelowej bez plików `.pdb` pakietów NuGet oraz katalogi danych.

### Ręcznie

```powershell
# Windows
cmake -S src/native -B src/native/Build
cmake --build src/native/Build --config Release
dotnet publish src/Atari800.NET -c Release -r win-x64 --self-contained true -o dist/windows-x64
```

```sh
# Linux / WSL — osobny katalog buildu, żeby cache Visual Studio nie przeszkadzał
cmake -S src/native -B src/native/Build-linux -DCMAKE_BUILD_TYPE=Release
cmake --build src/native/Build-linux
dotnet publish src/Atari800.NET -c Release -r linux-x64 --self-contained true -o dist/ubuntu-x64
```

Wymagany .NET SDK 11.0 (`global.json` wskazuje 11.0.100). Aplikacja używa
API dostępnego od .NET 11 **preview 6** — zainstaluj kanał preview, kanał GA
samej wersji 11.0 może nie wystarczyć. Na Windows potrzebny Visual Studio 2022
(z workflow C++) do zbudowania rdzenia.

## Katalogi danych (`Distribution/`)

Kopiowane obok exe (w `bin` i w `dist`):

- `Trainer/` — tabele trainerskie, z translacją ATASCII↔ASCII,
- `Rom/` — domyślne ROM-y; puste sloty są automatycznie uzupełniane plikami
  z `<katalog exe>\Rom` (`ATARIXL.ROM`, `ATARIOSB.ROM`, `ATARIBAS.ROM`…),
  ścieżki wskazane ręcznie zawsze wygrywają,
- `Palette/` — mapy kolorów PAL / NTSC,
- `Keyboard/` — szablony klawiatur (US i PL ATASCII).

## Uruchomienie

```sh
dotnet run --project src/Atari800.NET
# lub po prostu plik exe z bin/ albo dist/
```

Argumenty wiersza poleceń:

- ścieżka do pliku medialnego (`*.atr`, `*.xex`, `*.car`, `*.atx`, `*.cas`,
  `*.a8c`, `*.wav`, …) — montuje go i startuje z nim (obsługa skojarzeń),
- `--selftest-dialogs` — tryb weryfikacyjny: otwiera wszystkie okna i kończy
  proces z kodem 0; błędy trafiają do `crash-*.log` obok exe.

Ustawienia: `settings.json` w katalogu exe (tryb przenośny); przy pierwszym
uruchomieniu migracja ze starego `%APPDATA%\Atari800.NET\settings.json`.
Brak jakichkolwiek ustawień → kreator pierwszego uruchomienia
(katalog ROM-ów, skojarzenia plików tylko na Windows).
Log emulatora: `emulator.log` obok exe (podgląd: menu Help → View Emulator Log).

## Funkcje

- **Cykl życia**: start/stop/reset/zimny start, pauza (F9), restart aplikacji,
  MON (F1) i BASIC (F2), menu „When Atari Crashes" (restart/stop/brak akcji).
- **Maszyna**: Atari 400/800 (OSA/OSB), XL/XE, 5200; PAL/NTSC;
  pamięć 16 KB–1088 KB (Compy/Rambo/576/1088); ROM-y w oknie ROM images;
  artifacting (Alt+A: None/Blue-Brown/GTIA/CTIA), palety z pliku, kontrast,
  skalowanie (Nearest/Bilinear/Cubic), pełny ekran, reset kolorów.
- **Nośniki**: 5 stacji dysków (D1–D4 + P:, wirtualna stacja zapisująca
  obok exe jako `P*.atr`), write-protect, kolejka wymiany (karuzela),
  boot normal/cartridge, obrót napędu; taśma: CAS/A8C/WAV, play/rewind/FKeys,
  nagrywanie do WAV; menedżer plików `.at2` (dyski twarde, partycje).
- **Narzędzia**: trener (wczytywanie tabel, wyszukiwarka, translacja ATASCII),
  lista patchy (PA/CT), save/load state (+ verbose), screenshot PNG (F10),
  konwersje: ROM/BIN→CAR (obszar, nagłówek, inicjalizacja), XFD→ATR, DCM→ATR,
  ATASCII→ASCII i ASCII→ATASCII (plik lub schowek).
- **Wejście**: klawiatura ATASCII (Caps Lock przełącza tryb ATASCII,
  `Alt` = Option), szablony klawiatur US/PL, mysz (paddle/tablet,
  absolute/relative, przechwytywanie F12), joysticki 1–4 z autofire,
  paddle i rysik; skróty konfigurowalne w oknie Keyboard.
- **Dźwięk**: POKEY (miniaudio/ALSA/WASAPI), wyciszenie, stereo/mono,
  pauza po zminimalizowaniu.
- **System**: zasobnik (minimalizacja do tray, podwójny klik przywraca),
  pojedyncza instancja (drugi start otwiera istniejące okno),
  auto-restart po awarii, skojarzenia plików Windows,
  kreator pierwszego uruchomienia, okna „Drives/P: drive/Screenshot"
  z ostatnimi katalogami.

## Skróty klawiszowe

| Klawisz | Akcja |
|---|---|
| F1 | MON — monitor maszyny |
| F2 | BASIC |
| F9 | Pauza |
| F10 | Screenshot PNG |
| F12 | Przechwycenie myszy |
| Alt+A | Przełączenie artifactingu |
| Caps Lock (LED) | Klawiatura ATASCII |

Klawisze rdzenia (Option, System Reset, Select+Break…) są konfigurowane
w oknie Keyboard; szablon „US (ATASCII)" i „Polski (programisty)" udostępnia
okno Keyboard templates.

## Kod natywny (`src/native/`)

CMake buduje bibliotekę `a800net` z naszych plików:
- `src/a800_shim.c` — C API (`include/a800_net.h`): cykl życia, klatki,
  klawisze, media, stany, dźwięk;
- `src/a800_convert.c` — konwersje obrazów i tabele trainerskie (wbudowane);
- `src/miniaudio.c` — backend dźwięku (miniaudio, single-file).

`atari800src/` (14 plików + `mame/`) to rdzeń Atari800Win Plus kopiowany
przez CMake i kompilowany bez zmian. Interpolacja dźwięku używa wbudowanego
filtra MAME, bez zewnętrznych plików. Na Linuxie shim nie wymaga SDL —
linkuje tylko `a800core` i `m`.

## Znane braki

- **Rozdzielczość 1088×1023** nieobsługiwana — ramka konwertowana do
  336×240 (NTSC) / 320×240 (PAL); tryby HR nie wyświetlą się poprawnie.
- **Brak host-drives `h1:`–`h8:`** po stronie ATARI (katalog hosta tylko
  w GUI); menedżer `.at2` działa na obrazach plików.
- **RTC bez podtrzymania** — zegar/dane resetują się między uruchomieniami.
- **Tylko POKEY** — brak SID / SSI2004 / FM.
- **Ochrony dysków** — emulacja podstawowa, obrazy z zaawansowanymi
  zabezpieczeniami mogą nie ruszyć.
- **Kartridże** — boot i podstawowe typy, brak długiej listy wyspecjalizowanych.
- **Render Skia**, nie D3D11 — przy bardzo dużych oknach możliwe przycinki.
- **ANTIC/DL** widoczne tylko w debugerze, brak osobnych monitorów.
- Skojarzenia plików i krok skojarzeń w kreatorze tylko na Windows.

## Budowanie i uruchomienie na Linuxie

`./build-ubuntu.sh` robi wszystko (rdzeń + publish + tar.gz). Wymagane:
gcc, cmake, .NET 11 SDK oraz biblioteki runtime:

```sh
sudo apt install libx11-6 libice6 libsm6 libfontconfig1 libxext6 libxrender1 \
                 libgl1 libasound2 libxkbcommon0 libxi6 libxrandr2
```

- GUI w WSL2 wymaga WSLg (`/mnt/wslg`); bez karty dźwiękowej aplikacja
  działa dalej bez dźwięku,
- na NTFS (projekt pod `/mnt/d`) opublikowany plik wykonywalny potrafi zgubić
  bit wykonywalności — archiwum `tar.gz` ze skryptu zachowuje uprawnienia,
  ręczne odpalenie binarki z `dist` na NTFS może wymagać `chmod +x`,
- natywne biblioteki w katalogu publikacji: `liba800net.so`, `liba800core.so`,
  `libSkiaSharp.so`, `libHarfBuzzSharp.so`.

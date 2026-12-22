# Narzędzia DOS (`tools/dos`)

Launchery gier i instalację na kopii HDD opisuje [dokumentacja gier](games/README.md).

Zbiór natywnych programów testowych, dem graficznych/dźwiękowych, benchmarków i narzędzi użytkowych dla emulowanego IBM PC (XT 8088/8086, AT 286, PS/2 MCGA, 386/387).

Całość jest podzielona na **7 kompaktowych modułów** źródłowych. Wszystkie produkty kompilacji trafiają wyłącznie do katalogu `artifacts/` (który można w każdej chwili usunąć w całości i odbudować od zera dwoma poleceniami). **W Gicie przechowywane są wyłącznie źródła.**

---

## Przegląd modułów

| Moduł | Wynik na obrazie | Przeznaczenie (na podstawie kodu) | Dokumentacja / źródła |
|---|---|---|---|
| **viddemo** | `VIDDEMO.EXE`, `DEMOS/VIDEO/{VIDDEMO.EXE, CGADEMO.COM, VGADEMO.COM}` | Kompleksowe demo i samotesty (`ID OK`/`KARTA OK`) dla **CGA, MDA, Hercules, EGA, VGA** (w tym Mode X `320×240`) + lekkie dema `CGADEMO.COM` (8088) i `VGADEMO.COM` (8086). | [README](viddemo/README.md) · [viddemo.c](viddemo/viddemo.c) · [cgademo](viddemo/cgademo/README.md) · [vgademo](viddemo/vgademo/README.md) |
| **mcgatest** | `artifacts/dos-floppies/mcgatest.img` | Bootowalna dyskietka `720 KB` bez DOS-u do testowania **MCGA** (`ibm-ps2-25`, `ibm-ps2-30`): tryby 3/4/6 oraz MCGA `11h` i `13h` przez porty i `INT 10h`. | [README](mcgatest/README.md) · [mcgatest.S](mcgatest/mcgatest.S) |
| **imgview** | `TOOLS/IMGVIEW.EXE` | Przeglądarka **PNG** dla DOS od 8086 (`libpng` + `zlib`): Hercules, CGA, EGA, MCGA, VGA, VESA VBE 1.2+ (8–32 bpp), kanał alfa, przeplot Adam7 + wersja Windows. | [README](imgview/README.md) · [dos.c](imgview/dos.c) · [dos-video.c](imgview/dos-video.c) |
| **player** | `PLAYER.EXE`, `DEMOS/AUDIO/PLAYER.EXE` | Odtwarzacz muzyki **AdLib / OPL2** (`.IMF`, `.WLF`, `.RAW`, `.RAD`, `.AMD`) + zintegrowany silnik **Sound Blaster 2.0 `.MOD`** (`mod/modplay.c`, mikser `_asm`, eksport `.WAV`, `F10 Setup`). | [README](player/README.md) · [player.c](player/player.c) · [trk.c](player/trk.c) · [modplay.c](player/mod/modplay.c) |
| **bench** | `BENCH/{DHRY8.EXE, DHRY2.EXE, FRACTAL.EXE, *.BAT}`, `DEMOS/TEST/BENCH.COM` | Zestaw benchmarków CPU/FPU: **Dhrystone 2.1** (`8086`/`80286`), mikrobenchmark instrukcji `8088`/`8087` (`BENCH.COM`) oraz benchmark **x87 vs fixed-point** na fraktalach (`FRACTAL.EXE`). | [README](bench/README.md) · [dosbench](bench/dosbench/README.md) · [fractal](bench/fractal/README.md) |
| **pctest** | `DEMOS/TEST/*.EXE` | Testy peryferiów (`ADLIBTES`, `COMTEST`, `COVOXTES`, `GAMETEST`, `LPTTEST`, `MOUSETES`, `SBTEST`) oraz testy `80286`/`80386`/`80387`/`DOS4GW` (`R386`, `PM386`, `PAGING`, `V86`, `FPU387`, `DOS4GWRT`). | [README](pctest/README.md) · [build.sh](pctest/build.sh) |
| **tui** | `DEMOS/TEST/TUIDEMO.EXE` | Wspólna biblioteka trybu tekstowego `80×25` z buforem cienia bez migotania (`tui.c`), przeglądarką plików (`tuifiles.c`) i timerem PIT (`tuitimer.c`). | [README](tui/README.md) · [tui.c](tui/tui.c) · [tuidemo.c](tui/tuidemo.c) |

---

## Odbudowa od zera i wdrożenie (2 komendy)

Po skasowaniu `artifacts/` (`Remove-Item -Recurse -Force artifacts`) wszystko buduje się i wdraża na obrazy dwoma poleceniami:

```powershell
wsl -e bash -lc "cd /mnt/c/Users/przem/source/wpfApp4 && bash tools/dos/build-all.sh"
python tools/dos/sync-images.py --clean --images images ..\wpf-app\images
```

- `build-all.sh` kompiluje wszystkie 7 modułów do `artifacts/dos-obj/<moduł>/`, waliduje nazwy **DOS 8.3** i składa gotowe drzewo w `artifacts/dos-tree/` (plus dyskietkę w `artifacts/dos-floppies/`).
- `sync-images.py --clean` usuwa stare binaria `.EXE`/`.COM` z `DEMOS/`, `BENCH/`, `TOOLS/` (oraz `PLAYER.EXE`/`VIDDEMO.EXE` w katalogu głównym) na obrazach HDD z MBR i kopiuje świeżą zawartość `artifacts/dos-tree/`, zachowując pliki systemowe DOS, gry, muzykę i obrazy.

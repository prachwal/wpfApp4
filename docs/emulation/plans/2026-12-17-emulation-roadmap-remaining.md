# Zaległości z roadmapy emulacji (do zrobienia)

## Cel i zakres

Dokument zbiera niezrealizowane jeszcze zadania z planu rozbudowy emulatorów i nowych maszyn (etapy 0–3), które pozostały otwarte po wdrożeniu maszyn niskim kosztem i domknięciu braków w istniejących platformach. Nie powiela opisów ukończonych maszyn ani dziennika pośrednich iteracji — stan wdrożony utrzymują [roadmapa maszyn](../machines-roadmap.md) i [checklista możliwości](../machine-capabilities-checklist.json).

## Stan

`plan` (Aktualizacja: 2026-12-19)

Wszystkie główne funkcje z etapów 0–3 są zaimplementowane i zweryfikowane w emulatorze (w tym przez MCP dla widoków UI). Otwarte pozostają przede wszystkim **pomiary oraz kalibracja na fizycznym sprzęcie** (`c128`, `msx2`, `x68000`, `pc`, `apple2`) oraz **drobne przypadki brzegowe PPU i CGB w Game Boyu**.

## Kryteria ukończenia i otwarte zadania

### 1. Duże zadania z Etapu 3 (kalibracja sprzętowa)

- [ ] **Commodore 128 (`c128`)**
  - **Zrobione w emulatorze**: działają MMU, przełączanie 8502/Z80, VDC 8563 (przewijanie pionowe R24, mapowanie DRAM, odstęp wierszy, kolory bitmap, odrzucanie zapisów podczas zajętości wg [zgłoszenia sprzętowego](https://sourceforge.net/p/vice-emu/bugs/2049/)) oraz stacja 1571 (ROM `310654-05`, start BASIC, `GO64`, CP/M `DIR`). Dodano [programy pomiarowe VDC](../../../tools/diagnostics/c128/README.md) (bloki 1–256 B, odczyt/zapis VRAM, próba R19/R31 dla 17 opóźnień; na zdjęciu z `VDCVICEtesting` odczytano ok. 1215 znaków vs 1456/2048 B w emulatorze).
  - **Pozostaje otwarte**: zebranie wyników z fizycznego C128 oraz kalibracja dokładnej długości i skutków zajętości/gotowości VDC na sprzęcie.

- [ ] **MSX2 (`msx2`)**
  - **Zrobione w emulatorze**: V9938 (`SCREEN 5–8`, mapper RAM, arbitraż slotów VRAM wg [pomiarów V9938](https://openmsx.org/vdp-vram-timing/vdp-timing.html) i [openMSX](https://github.com/openMSX/openMSX/blob/master/src/video/VDPAccessSlots.cc), kody logiczne 0–15 wg [MAME](https://sources.debian.org/src/mame/0.289%2Bdfsg1-1/src/devices/video/v9938.cpp/)). Porównano `SCREEN 8` (różnica `LMMM` do 2–3 cykli Z80 wobec `cmdcycles`) oraz `SCREEN 5` (zapisy `HMMV`/`HMMM`/`YMMM`/`LMMM`/`LMMV` w tolerancji 15% względem śladów analizatora i `cmd_timings`). Przygotowano [programy pomiarowe `cmdcycles` dla `SCREEN 5–7` i próbę CPU/VRAM](../../../tools/diagnostics/msx/README.md) (576 prób).
  - **Pozostaje otwarte**: zebranie wyników z fizycznego MSX dla `SCREEN 6/7`, `LINE`, niedozwolonych kodów logicznych (5–7, 13–15) oraz szczegółowych faz arbitrażu CPU/VDP.

- [ ] **Sharp X68000 (`x68000`)**
  - **Zrobione w emulatorze**: CRTC (GPIP4/6/7 w 5 trybach, w tym przeplot i podwójne skanowanie wg MAME), TVRAM, GVRAM, sprite, FDC/DMA, YM2151 + ADPCM (key-on/off wg `ymfm`, LFO, osobne kanały PCM i WAV) oraz boot Human68k 3.02 (`ver`). Przygotowano [narzędzia analizy audio i zboczy GPIP](../../../tools/diagnostics/x68000/README.md).
  - **Pozostaje otwarte**: zebranie nagrań PCM i przebiegów z analizatora GPIP na fizycznym X68000 oraz kalibracja na ich podstawie sygnałów i audio.

- [ ] **IBM PC 386/486 (`pc`)**
  - **Zrobione w emulatorze**: korpus 80386EX w trybie rzeczywistym (1 750 577 wektorów), `XADD`/`CMPXCHG` (65 536 par + nakładające się operandy), FreeDOS na profilach `pc386`, `pc486sx`, `pc486dx` i `pc486dx2`, 32-bitowy tryb chroniony, stronicowanie/`#PF`/`CPL 3`, czas `CMPXCHG` na 486 (7/10/6 cykli wg [dokumentacji Intel486 DX](https://bitsavers.trailing-edge.com/components/intel/80486/486DX_Data_Sheet_Oct92.pdf#page=153)) oraz [generator pomiarów 80486](../../../tools/diagnostics/i80486/README.md) (`--paging`, `--page-fault`, `--identify`).
  - **Pozostaje otwarte**: uruchomienie i odtworzenie wyników z fizycznego 80486 (cykle magistrali, pozostałe błędy stron i poziomy uprzywilejowania).

### 2. Luki w istniejących maszynach (Etap 1 i 3.3)

- [ ] **Nintendo Game Boy Color (`gameboy`)**
  - **Zrobione w emulatorze**: `dmg-acid2` i `cgb-acid2` (w 3 trybach), `cgb-acid-hell` na CGB-C/CGB-D, 28/28 testów mapperów Mooneye MBC1/2/5, 3/3 `rtc3test` (MBC3 RTC), 6/6 OAM DMA (DMG/CGB), 13/13 timera i 13/13 czasowania instrukcji Mooneye na DMG, transfer HDMA w CGB (`MagenTests`), palety startowe CGB dla gier DMG z nagłówka kartridża oraz wybór palety przyciskami podczas startu (12 kombinacji `D-Pad` + `A`/`B` wg `SameBoy/BootROMs/cgb_boot.asm`, zweryfikowane w `DmgBootPaletteTests`). W zestawie [porównania Mealybug](../../../tools/diagnostics/mealybug-compare.py) zgodnych jest **49/71** klatek.
  - **Pozostaje otwarte**:
    - pozostałe **22/71** klatki Mealybug (m.in. `m3_scy_change` — 541 px różnicy, `m3_lcdc_win_en_change_multiple_wx` — 366 px, `m3_lcdc_obj_size_change_scx` — 75 px, `m3_lcdc_tile_sel*`);
    - osobny model dla 2 referencji DMG-B;
    - pełne czasowanie natywnego CGB i wzorzec `cgb-acid-hell` z fizycznego CGB-D.

- [ ] **Apple II (`apple2`) — kalibracja sprzętowa**
  - **Zrobione w emulatorze**: `profilePersistence` (`SelectedProfile_IsPersistedAndRestored`), testy bootstrapu Disk II 16/13, DOS 3.3, `SAVE`/`LOAD` i `PR#1`/`IN#2`, kwadraturowy dekoder NTSC hi-res (filtr chrominancji ~0,55 MHz, bit poprzedniego pobrania) oraz Silentype (odczyt zwrotny, limit grzania ~10 ms, odtwarzanie stanu) wraz z [narzędziami pomiarowymi Apple II](../../../tools/diagnostics/apple2/README.md).
  - **Pozostaje otwarte**: pomiar rzeczywistego sygnału monitora NTSC (synchronizacja i odpowiedź filtru) oraz kalibracja parametrów cieplnych/wydruku Silentype na fizycznym sprzęcie.

- [x] **Apple II (`apple2`) — profil i Disk II**: trwałość profilu oraz testy Disk II 16/13 i `PR#1`/`IN#2` domknięte.
- [x] **Sinclair ZX80 / ZX81 (`zx80`, `zx81`)**: testy `SAVE`/`LOAD` z BASIC-a przez `TypeText` z lokalnymi ROM-ami.
- [x] **ZX Spectrum (`zxspectrum`)**: zapis `.trd` i `.scl`, stan ZX Interface 1 / Microdrive oraz test startu `+2`.
- [x] **Commodore 64 (`c64`)**: wskazywanie myszą 1351 i piórem świetlnym przez `HostMouseBehavior` i `EmulatorViewModel`.

### 3. Porządki współdzielonych układów (Etap 0)

- [x] Układy przeniesiono do współdzielonych projektów urządzeń: `Tms9918a` i `Sn76489Psg` (`Devices.TexasInstruments`), `Z80Pio` i `Z80Sio` (`Devices.Zilog`), `Mos6551` (`Devices.MosTechnology`), `ZxPrinter` (`WpfApp4.Emu.Abstractions`).

### 4. Weryfikacja UI na żywo przez MCP

- [x] Zweryfikowano przez MCP zrzuty widoków `ColecoVision`, `Sg1000`, `Atari5200`, `CosmacVip`, `MasterSystem`, `CoCo` oraz `Apple2`/`Apple2e` (włączenie scanlines i domyślna geometria CRT 4:3).

## MCP

Weryfikacja otwartych punktów UI i runtime odbywa się przez wbudowany serwer `wpfapp4-runtime` (`emulator_control`, `emulator_media`, `ui_interact`, `window_control`).

## Powiązane materiały

- [Roadmapa maszyn](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [Inwentarz układów](../chips/inventory.md)
- [Indeks planów emulacji](README.md)

# Sega Mega Drive / Genesis

**ID:** megadrive  
**Moduł:** WpfApp4.Modules.MegaDrive  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Motorola 68000 + Zilog Z80 (instruction-level timing) |
| Wideo | Mega Drive Mode 5 VDP; line-boundary rendering and approximate DMA/FIFO timing |
| Audio | SN76489-style PSG + approximate YM2612 FM/DAC |
| Modele / profile | megadrive-ntsc, megadrive-pal |
| Formaty nośników | .md, .bin, .gen |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Motorola 68000 + Zilog Z80 (instruction-level timing)
- [x] Wideo: Mega Drive Mode 5 VDP; line-boundary rendering and approximate DMA/FIFO timing
- [x] Audio: SN76489-style PSG + approximate YM2612 FM/DAC
- [x] Modele/profile wymienione w inwentarzu: megadrive-ntsc, megadrive-pal
- [x] Nośniki wymienione w inwentarzu: .md, .bin, .gen

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- CPU cores execute whole instructions; VDP raster-register writes are applied at line boundaries, not at their exact pixel positions.
- VDP FIFO, DMA slot budgets, one-cycle-per-word 68k DMA stalls, and the approximately 2,573-master-tick (VDP clock ÷2) Z80 VBlank pulse are not cycle-exact.
- YM2612 output is a simplified sine/operator approximation; exact operator algorithms, envelope rates, detune, LFO, busy timing, and DAC behavior are not cycle-accurate.
- Cartridge ROMs are raw read-only images up to 8 MiB; images over 4 MiB use the SSF2 bank registers (synthetic images only, no mapper game ROM tested). Header SRAM is saved beside the ROM as .srm, but only when its start address is even; odd-byte-only SRAM headers ($200001) are not recognized. TMSS and other mappers (Sega 'Mapper', EEPROM) are absent.
- The debugger selects either the 68000 or Z80 and exposes that CPU's registers, memory, disassembly, stepping and breakpoints. Z80 single-step advances through the machine scheduler; it may execute multiple Z80 instructions during one 68000 instruction, so breakpoint detection can be delayed by that interval.

## Checklista funkcji aplikacji

To kryteria interfejsu i integracji; nie są miarą zgodności sprzętowej.

### Rdzeń i interfejs

- [x] Włączanie/wyłączanie — gotowe
- [x] Start/pauza/stop — gotowe
- [x] Reset — gotowe
- [x] Tryby prędkości — gotowe
- [x] Telemetria FPS i cykli — gotowe
- [x] Wybór profilu/ROM-u — gotowe
- [x] Skanlines i proporcje obrazu — gotowe
- [x] Klawiatura i pasek poleceń — nie dotyczy
- [x] Gamepad/joystick — gotowe
- [x] Audio WinMM i ustawienia — gotowe
- [x] Integracja MCP — gotowe
- [x] Lokalizacja PL/EN — gotowe
- [x] Build bez ostrzeżeń i testy — gotowe

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — gotowe
- [x] Filtr fosforu — nie dotyczy
- [x] Regulacja kolorów CRT — gotowe
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — 68000 i Z80

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [megadrive](../megadrive.md)


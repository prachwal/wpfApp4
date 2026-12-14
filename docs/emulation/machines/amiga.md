# Commodore Amiga 500

**ID:** amiga  
**Moduł:** WpfApp4.Modules.Amiga  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Motorola 68000 PAL 7.09379 MHz, instruction-level timing; OCS A500 bus with effective CIA-A OVL |
| Wideo | 640x512 PAL OCS indexed bitplane renderer with Copper: LoRes 1-5 planes, LoRes HAM (5-6 planes) and EHB (6 planes), HiRes 1-4 planes, dual playfield, scroll, display windows, interlace (LACE, LOF); RGB12 palette; raster updates at line boundaries; 8 LoRes sprites with DMA list, priorities, attached pairs and collisions |
| Audio | Paula: four 8-bit DMA/CPU voices mixed to stereo PCM, ADKCON modulation and CIA-A PA1 filter; MCP WAV runtime acceptance pending |
| Modele / profile | a500-pal-512k, a500-pal-1m |
| Formaty nośników | .adf |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Wymaga lokalnego Kickstartu. Workbench 1.3 uruchomiono ręcznie z ADF; brak automatycznego testu bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Motorola 68000 PAL 7.09379 MHz, instruction-level timing; OCS A500 bus with effective CIA-A OVL
- [x] Wideo: 640x512 PAL OCS indexed bitplane renderer with Copper: LoRes 1-5 planes, LoRes HAM (5-6 planes) and EHB (6 planes), HiRes 1-4 planes, dual playfield, scroll, display windows, interlace (LACE, LOF); RGB12 palette; raster updates at line boundaries; 8 LoRes sprites with DMA list, priorities, attached pairs and collisions
- [x] Audio: Paula: four 8-bit DMA/CPU voices mixed to stereo PCM, ADKCON modulation and CIA-A PA1 filter; MCP WAV runtime acceptance pending
- [x] Modele/profile wymienione w inwentarzu: a500-pal-512k, a500-pal-1m
- [x] Nośniki wymienione w inwentarzu: .adf

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- No local Kickstart ROM is distributed; without roms/amiga/kick13.rom or kick204.rom guest execution is disabled.
- Blitter: no DMA slot arbitration; the blit is computed when DMA allows it, and BBUSY counts estimated cycles only while DMAEN and BLTEN are set.
- No ECS register set. Sprite DMA has no slot arbitration (no bus time is taken from the CPU or Copper); sprites and collisions are evaluated per picture line, not per beam position.
- Floppy drives DF0/DF1 are in the module and MCP (disk_insert, disk_eject, disk_save) with .adf files only. An ADF is a sector image, not raw MFM. Workbench 1.3 boots from an ADF (checked by hand).
- Digital joysticks on ports 1/2 use JOY0DAT/JOY1DAT direction bits and active-low CIA-A PA6/PA7 fire inputs; MCP set_joystick holds state until buttons: []. Paula UART registers, serial panel/MCP connection and CIA-B modem pins are implemented, but shared peripherals carry only 8-bit bytes and Workbench SER acceptance still needs a guest Workbench disk. Keyboard resync works; CIA timer/TOD external-event timing is approximate.
- Paula output is implemented, but ROM/MCP runtime audio and WAV capture acceptance remains pending.
- No cycle-exact DMA slot arbitration; raster register effects are line-granular.
- ROM/MCP runtime audio acceptance has not yet been run in this session.
- ROM/MCP WAV capture acceptance has not yet been run in this session.

## Checklista funkcji aplikacji

To kryteria interfejsu i integracji; nie są miarą zgodności sprzętowej.

### Rdzeń i interfejs

- [x] Włączanie/wyłączanie — gotowe
- [x] Start/pauza/stop — gotowe (start, pauza z zachowaniem stanu, wznowienie i wyłączenie/włączenie sprawdzone z syntetycznym Kickstartem)
- [x] Reset — gotowe
- [x] Tryby prędkości — gotowe
- [x] Telemetria FPS i cykli — gotowe
- [x] Wybór profilu/ROM-u — gotowe
- [x] Skanlines i proporcje obrazu — gotowe (wspólny widok ma skanlinie i dopasowuje obraz A500 do 4:3)
- [x] Klawiatura i pasek poleceń — gotowe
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
- [x] Regulacja kolorów CRT — gotowe (siła, bleed, nasycenie, krzywizna i poświata we wspólnym widoku)
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe (rejestry 68000, pamięć, disassembler i breakpointy; test modułu sprawdza kontrakt debuggera)

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [amiga](../amiga.md)
- [amiga-chip-status](../amiga-chip-status.md)


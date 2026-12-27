# Commodore Amiga 500

**ID:** amiga  
**Moduł:** WpfApp4.Modules.Amiga  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Motorola 68000 PAL 7.09379 MHz with IRC/IRD prefetch and OCS Chip RAM DMA wait-states; OCS A500 bus with CIA-A OVL and A501 RTC |
| Wideo | 640x512 PAL OCS indexed bitplane renderer with mid-scanline Copper/Denise splits: LoRes 1-5 planes, LoRes HAM (5-6 planes) and EHB (6 planes), HiRes 1-4 planes, dual playfield, scroll, display windows, interlace (312/313 LOF); RGB12 palette; 8 LoRes sprites with DMA list, priorities, attached pairs and collisions |
| Audio | Paula: 4-channel 8-bit DMA/CPU state machine (000-101) over 227-slot Agnus arbiter, stereo PCM, ADKCON modulation, CIA-A PA1 LED filter and A500 4.42 kHz RC filter |
| Modele / profile | a500-pal-512k, a500-pal-1m |
| Formaty nośników | .adf, .dms |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Wymaga lokalnego Kickstartu. Workbench 1.3 uruchomiono ręcznie z ADF; brak automatycznego testu bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Motorola 68000 PAL 7.09379 MHz with IRC/IRD prefetch and OCS Chip RAM DMA wait-states; OCS A500 bus with CIA-A OVL and A501 RTC
- [x] Wideo: 640x512 PAL OCS indexed bitplane renderer with mid-scanline Copper/Denise splits: LoRes 1-5 planes, LoRes HAM (5-6 planes) and EHB (6 planes), HiRes 1-4 planes, dual playfield, scroll, display windows, interlace (312/313 LOF); RGB12 palette; 8 LoRes sprites with DMA list, priorities, attached pairs and collisions
- [x] Audio: Paula: 4-channel 8-bit DMA/CPU state machine (000-101) over 227-slot Agnus arbiter, stereo PCM, ADKCON modulation, CIA-A PA1 LED filter and A500 4.42 kHz RC filter
- [x] Modele/profile wymienione w inwentarzu: a500-pal-512k, a500-pal-1m
- [x] Nośniki wymienione w inwentarzu: .adf, .dms

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- No local Kickstart ROM is distributed; without roms/amiga/kick13.rom or kick204.rom guest execution is disabled.
- No ECS register set. Sprite and collision evaluation runs per Copper segment across the visible scanline.
- Floppy drives DF0/DF1 support standard 901,120-byte .adf (read/write), extended UAE--ADF/UAE-1ADF raw MFM .adf (read-only), .dms modes 0-4 (read-only), and per-track weak-bit masks; .dms Heavy1/Heavy2 (modes 5/6) and .ipf/.scp are not supported.
- Digital joysticks on ports 1/2 use JOY0DAT/JOY1DAT direction bits and active-low CIA-A PA6/PA7 fire inputs; POT0DAT/POT1DAT clear on POTGO START. Paula UART implements 8/9-bit SERDAT/SERDATR framing, TBE/RBF, overrun and UARTBRK, while shared peripherals carry 8-bit bytes; Workbench SER acceptance still needs a guest Workbench disk.
- ROM/MCP runtime audio and WAV capture acceptance has not yet been run in this session.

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


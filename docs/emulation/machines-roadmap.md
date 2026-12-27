# WpfApp4 — Inwentarz maszyn, kontrakty i plan rozbudowy

Dokument opisuje aktualny stan emulowanych maszyn w `WpfApp4`, macierz zaimplementowanych funkcji, wymagane kontrakty C# w `WpfApp4.Abstractions` oraz plan etapowy dodania brakujących elementów.

Maszynowo czytelna checklista oczekiwań znajduje się w [machine-capabilities-checklist.json](machine-capabilities-checklist.json).

Model 8087/80287 obejmuje bramkę NMI IBM 5150, IRQ13 AT i przybliżony czas 287. Ograniczenia wyjątków i czasu opisuje [karta 8087](chips/processors/i8087/README.md).

Model impulsów portu gier, zatrzask klawiatury XT i bramkę determinizmu
opisuje [karta PC](machines/pc.md#port-gier-i-klawiatura-xt).

Zegar i tryby tekstowe CGA oraz niezaliczone bramki 8088 MPH i Area 5150
opisuje [karta CGA](machines/pc.md#cga-zegar-i-tryby-tekstowe).

Tryby graficzne EGA i wyniki porównania rastra zawiera [karta EGA](chips/machines/pc/ega/README.md).

## Peryferia nowych maszyn

Zakres i kryteria odbioru opisuje [plan wdrożenia](plans/2026-12-20-new-machines-peripherals-implementation-plan.md). Szczegóły map portów, formatów i ograniczeń zawierają karty [SVI](machines/svi.md), [Atom](machines/atom.md), [CreatiVision](machines/creativision.md), [Sord M5](machines/sordm5.md), [Einstein](machines/einstein.md), [MTX](machines/mtx.md), [BBC Micro](machines/bbcmicro.md), [Oric](machines/oric.md) i [CoCo/Dragon](machines/coco.md). Odbiór rozruchu wymaga zgodnych lokalnych ROM-ów i obrazów nośników.

Nowe procesory można budować na wspólnej bazie `CpuBase` (konfiguracja, tabela opkodów, punkty nadpisania; pilot Intel 8080/8085), opisanej w [mechanizmie Custom CPU](custom-cpu-framework.md); żadna maszyna z tabeli poniżej jeszcze z niej nie korzysta.

---

## 1. Aktualne maszyny i emulowany sprzęt

| Maszyna | Modele / profile ROM | CPU | Wideo | Audio | Pamięć i nośniki | Kontrolery |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **Commodore 128** (`c128`) | Profil `c128`, lokalne ROM-y C128 i C64 | MOS 8502 i Z80, przełączanie przez MMU | VIC-IIe 40 kolumn, VDC 8563 80 kolumn | SID 6581 | 128 KiB, banki i obszary wspólne, D64/D71/PRG, TAP, CRT typu 0; opcjonalna stacja 1571 | Dwa porty joysticka, dodatkowe klawisze C128; BASIC V7.0, GO64 i CP/M z DIR sprawdzone z lokalnymi ROM-ami i cpm.d64; czasowanie jest przybliżone. [Karta](machines/c128.md) |
| **Commodore 64** (`c64`) | Original C64, Open-Source ROMs, Built-in Test ROM; PAL / NTSC | MOS 6510 (6502) | VIC-II (PAL/NTSC, 4:3 CRT) | SID MOS 6581 / 8580 (WinMM 44.1 kHz) | 64 KB RAM, 1541 (HLE + Exact 1541: `.d64`/`.prg`, `.g64` tylko w trybie Exact), Datassette (`.tap`/`.t64`/`.tzx`), Kartridże (`.crt`/`.bin`), REU | 2 porty Joystick + Gamepad; mysz 1351 i pióro świetlne przez wskazywanie na ekranie i MCP; Wersja CIA: pole w panelu i `set_cia_revision` (6526 domyślnie, albo 6526A; zmiana przebudowuje maszynę); RS-232: `serial_interface` wybiera userport (domyślnie), UP9600, SwiftLink DE/DF lub Turbo232 DE/DF (zmiana przebudowuje maszynę i gubi dysk, kasetę i kartridż); WiC64 na porcie użytkownika (`set_expansion`, HTTP/TCP; protokoły R/E i wybrane polecenia W, zob. [wic64.md](wic64.md)); [RR-Net](rr-net.md) łączy kopie C64 w sieci wewnętrznej; drukarki IEC (MPS-801/803, NL-10, FX-80/100, plotter 1520) zapisują wydruk jako strony PNG, zob. [printers.md](printers.md) |
| **Amstrad CPC** (`amstrad`) | CPC 464 (64 KB + kaseta), CPC 6128 (128 KB + FDD + CP/M Plus 3.0) | Zilog Z80 (4 MHz) | CRTC 6845 + Gate Array (4:3 CRT, tryb GT65 zielony) | AY-3-8912 PSG (WinMM 44.1 kHz) | 64/128 KB RAM, FDC µPD765 (`.dsk`), kaseta (`.cdt`/`.wav`), Centronics (`printer-fx80`/`printer-fx100`), szybki boot `|CPM` | 2 porty Joystick + Gamepad |
| **MSX1** (`msx`) | C-BIOS 0.29 (48 KB z logo, domyślny), Philips VG-8020 (+ Disk / BASIC), National CF-3300 + Disk, Philips VG-8010 | Zilog Z80 (3.58 MHz) | TMS9918A VDP (60 Hz NTSC, 4:3 CRT) | AY-3-8910 PSG (WinMM 44.1 kHz) | 64 KB RAM, sloty/podsloty, CF-3300 WD2793 FDC (`.dsk`/`.img` MSX-DOS), kaseta (`.cas`), Centronics (`printer-fx80`/`printer-fx100`), slot kartridża (`.rom`) | 2 porty Joystick + Gamepad |
| **MSX2** (`msx2`) | C-BIOS MSX2 (logo i sub-ROM) | Zilog Z80 (3.58 MHz) | Yamaha V9938, 128 KiB VRAM | AY-3-8910 PSG | 512 KiB mapper RAM, sloty i podsloty, kartridż (`.rom`), Centronics | 2 porty Joystick + Gamepad |
| **ZX Spectrum** (`zxspectrum`) | ZX Spectrum 16K, 48K, +, 128K, +2, +2A/+2B, +3, Pentagon 128, Timex TC2048, TS2068 | Zilog Z80 (3.50–3.58 MHz) | ULA (50 Hz, 352×296, 4:3 CRT, FLASH/BRIGHT); Timex SCLD: drugi ekran, kolor 8×1, hi-res (uśredniany); TS2068 60 Hz | Beeper 1-bit + AY-3-8912 (wbudowany w 128K/+2/+2A/+3/Pentagon/TS2068; w 16K/48K/+/TC2048 przez odłączalny Melodik, 1,75 MHz), WinMM 44.1 kHz | 16/48/128 KB RAM (`$7FFD`, `$1FFD`, Timex `$F4`), Magnetofon (`.tap`), `+3 .dsk`, Beta 128 w Pentagonie (`.trd` odczyt/zapis, `.scl` odczyt/zapis plików katalogu); ZX Interface 1 + 1 Microdrive (`.mdr`, 16K/48K/+/128K, stan w `.zxstate`); sieć ZX Net (Interface 1) między kopiami ZX, zob. [zx-net.md](zx-net.md); karta Ethernet Spectranet (16K/48K/+/128K, nie razem z Interface 1; wymaga lokalnego obrazu flash), zob. [spectranet.md](spectranet.md); opcjonalna ZX Printer (raster, tylko 16K/48K/+), zob. [printers.md](printers.md) | Kempston: odłączalny (`IN 31`, A5=0, `000FUDLR`), w TC2048 wbudowany; TS2068: 2 porty przez rejestr 14 AY; Gamepad |
| **Kaypro** (`kaypro`) | Kaypro II (wbudowany ROM, 81-149C), Kaypro 4 (81-232) (CP/M 2.2 / 4.0) | Zilog Z80 (2.5 MHz) | CRT 80x24 Text Mode (Amber/Green phosphor) | Beeper / Piezo audio | 64 KB RAM, FDC WD1793 (`.img`, `.ima`, `.dsk`, `.raw`, `.bin`) | Brak joysticka. Klawiatura numeryczna + skróty CP/M; RS-232: wirtualny kabel, tylko bajty (bez ustawień linii); drukarka Centronics zawsze podłączona, wydruk jako strony PNG (Epson FX-80) i opcjonalnie dopisywany do pliku (`printer_file_attach`), zob. [printers.md](printers.md) |
| **Sinclair ZX80** (`zx80`) | ZX80 (wbudowany ROM 4 KB, wymagany lokalny plik `roms/zx80/zx80.rom`) | Zilog Z80 (3.25 MHz) | ULA bez układu: obraz 256×192 mono przez NOP-injection przy fetchu M1 z lustra D-FILE (0x8000+; ULA podaje bajt display z tej samej pozycji z wyczyszczonym bitem 15), glyph z tabeli `(I<<8)&0xFE00`, wiersz z rejestru B ROM-u, flush scanline przy wyjściu z HALT (pump przerwań HALT-only); monochrome phosphor + CRT w widoku współdzielonym | brak (ZX80 nie ma głośnika); kaseta: impulsowy dek `.o/.80` (EAR bit 7 odczytu portu, MIC bit 3 zapisu, motor włączany przy włożeniu kasety, nagrywanie z panelu, zapis przez MediaFileVersion) | 4 KB ROM @ `$0000`; profile RAM: 1 KB (lustro całego `0x4000-0xFFFF`) i 16 KB (pakiet: realnie `0x4000-0x7FFF`, powyżej `0x8000` dziura czyta `0xFF`; RAM-CHECK ROM-u sam wykrywa rozmiar); klawiatura 8×5 przez partial decode portu (A0 + bajt wysoki), snapshoty `.zx80state` | Brak joysticka, drukarki (ROM ZX80 jej nie obsługuje) i kartridży; ROM-owy LOAD/SAVE można już wywołać z BASIC-a przez `TypeText` (testu pełnego roundtripu jeszcze nie ma); klawiatura 8×5 z legendą zmierzoną na ROM-ie, `TypeText` planuje całe wpisywanie, ekran czytany z pliku display (heurystyka: podział po 0x76) |
| **Sinclair ZX81** (`zx81`) | ZX81 (wbudowany ROM 8 KB, wymagany lokalny plik `roms/zx81/zx81.rom`) | Zilog Z80 (3.25 MHz) | ULA bez układu, dwa tier-y: NMI co 207 T dla ramki (włączany/wyłączany portem, A0/A1) + maskowalne INT dla wierszy treści z zawinięcia R `0x7F→0x00` (gated IFF1 + cień EI); NOP-injection przy fetchu M1 z lustra D-FILE (0x8000+; ULA podaje bajt display z tej samej pozycji z wyczyszczonym bitem 15), glyph z tabeli `(I<<8)&0xFE00`, wiersz z rejestru B ROM-u; monochrome phosphor + CRT w widoku współdzielonym | brak (ZX81 nie ma głośnika); kaseta: impulsowy dek `.p/.p81` (EAR bit 7 odczytu, MIC bit 3 zapisu bez bramkowania, motor sterowany zakresem PC ROM-owego SAVE/LOAD `0x0340-0x03C2`, nagrywanie z panelu, zapis przez MediaFileVersion) | 8 KB ROM @ `$0000`; profile RAM: 1 KB (lustro całego `0x4000-0xFFFF`), 16 KB (pakiet: realnie `0x4000-0x7FFF`, powyżej `0x8000` dziura czyta `0xFF`) i 56 KB (klasy Memopak: całe `0x4000-0xFFFF` bez luster; ROM i tak skalibruje 16 KB — dodatkowy obszar dla oprogramowania piszącego ponad RAMTOP); klawiatura 8×5 przez partial decode portu, snapshoty `.zx81state` (z akumulatorem NMI) | Brak joysticka, drukarki (ZX Printer niezaimplementowana — projekt w `docs/emulation/zx81.md`) i kartridży; ROM-owy LOAD/SAVE można już wywołać z BASIC-a przez `TypeText` (testu pełnego roundtripu jeszcze nie ma); klawiatura 8×5 z legendą zmierzoną na ROM-ie, ekran czytany z pliku display (stała linia 33 B), bo raster maluje tylko część ekranu |
| **Atari 800/800XL** (`atari800`) | Atari 800XL NTSC/PAL, 65XE PAL (64K), Atari 800 Altirra OS / OS-B NTSC / OS-A PAL (48K, BASIC na kartridżu) | MOS 6502 (1.79 MHz) | ANTIC + GTIA (4:3 CRT, tryby graficzne) | POKEY (WinMM 44.1 kHz) | 48/64 KB RAM, FDD (`.atr`), kaseta (`.cas`), Kartridże (`.car`, `.rom`, `.bin`); brak `.xfd`; FujiNet-PC przez NetSIO, przez systemowe SIO i bajt po bajcie przez POKEY (`set_expansion` `fujinet`, zob. [fujinet.md](fujinet.md)); wybór połączenia wideo: kompozyt, S-Video, RGB (`set_video_connection`, zapisywany w ustawieniach pod kluczem `atari800.video`); drukarka tekstowa Epson FX-80 przez P: (`printer-fx80`, SIO `$40`, priorytet przed FujiNet), zob. [printers.md](printers.md) | Joystick porty + Gamepad |
| **Konsola 6502** (`console6502`) | Maszyna szkoleniowa; profile zegara 1/2/4 MHz; firmware generowany w kodzie (bez plików ROM) | MOS 6502 (1/2/4 MHz) | Terminal tekstowy 80x25, wbudowany font Spleen 8x16 | brak | 32 KB RAM, konsola pod `$D000`; surowe programy `.bin` | Brak joysticka; klawiatura jako terminal |
| **Konsola CDP1802** (`console1802`) | Maszyna szkoleniowa; profile zegara 1/2/4 MHz; firmware generowany w kodzie (bez plików ROM); debugger CPU w współdzielonym monitorze | RCA CDP1802 (1/2/4 MHz) | Terminal tekstowy 80x25, wbudowany font Spleen 8x16 | brak | 32 KB RAM, konsola pod `$FF00`, ROM 3840 B pod `$F000`; surowe programy `.bin` | Brak joysticka; klawiatura jako terminal; boot po cyklu inicjalizacji wchodzi do firmware przez R0 |
| **Konsola 68000** (`console68000`) | Konsola edukacyjna; profile 4/8/16 MHz; wbudowany ROM monitorowy | Motorola 68000 (4/8/16 MHz) | Terminal tekstowy 80x25, wbudowany font Spleen 8x16 | brak | 1 MiB RAM, ROM 64 KiB pod `$F00000`, konsola MMIO `$FF0000-$FF0006`; surowe `.bin` od `$001000` | Reset vectors ROM-u są kopiowane do RAM `$000000-$000007`, bo CPU pobiera SSP/PC spod 0; monitor ma baner, echo i D/G/M/? na stałym adresie `$001000` (bez parsera adresów) |
| **Sinclair QL** (`sinclairql`) | Profile `ql-js`, `ql-mg`, `ql-js-640k`; ROM-y 48 KiB tylko lokalnie w `roms/sinclairql/` | Cpu68000, zgodność instrukcji MC68008, 7,5 MHz | ZX8301, 512x256 ARGB, tryby 4/8 kolorów; flash fazowe w uproszczeniu | IPC HLE generuje przybliżony kwadratowy PCM 44,1 kHz z komendy BEEP; WinMM i WAV stereo | RAM 128/640 KiB od `$20000`; QLAY `.mdv` 174930 B, surowy strumień z interwałem 40 µs/bajt, szeregowy wybór MDV1/MDV2 i osobne rejestry ścieżek ZX8302 `$18020-$18023`; `MediaLocks` + `MediaFileVersion` | ROM JS obsługuje przerwanie ramki ZX8302 i pobiera F1 przez szeregowe IPC. Klawiatura i porty CTL1/CTL2 współdzielą matrycę KEYROW. IPC kolejkuje sprzętowe pozycje i modyfikatory, a wklejanie tekstu generuje kolejne naciśnięcia według czasu emulacji. Brak fizycznego 8049, sweep/modulacji pitch i dokładnej fali 8049; brak dekodowania rekordów/preambuł/sum QLAY i modelu błędów sygnału; `Cpu68000` nie odwzorowuje 8-bitowej szyny 68008 ani contention ZX8301; debugger adresuje 20 bitów. ZX8302 SER1/SER2 mają wspólny panel, 11-bitowy nadajnik z baud 75–19200 i ograniczone kolejki IPC; 8-bitowa odpowiedź RDS1/RDS2 jest tymczasowym HLE, a odbiór ROM/runtime pozostaje do sprawdzenia. Szczegóły: [sinclair-ql.md](sinclair-ql.md) |
| **Macintosh Classic** (`macintosh`) | Profile `mac-128k`, `mac-512k`, `mac-plus`; ROM 64/128 KiB wyłącznie lokalnie w `roms/macintosh/` | Motorola 68000, 7.8336 MHz | framebuffer 512×342 mono, 1-bit, bez alokacji per render | PCM mono 22 254 Hz, PA0–PA2 osiem poziomów (liniowe HLE), PA3 wybór strony, PB7 mute; WinMM i WAV 16-bit | 128/512 KiB lub 1 MiB RAM; overlay resetowy ROM pod `$000000`, ROM alias `$400000–$4FFFFF`; VIA `$EFE1FE–$EFFFFE`, even lane, CA2 1-sec IRQ, RTC/PRAM 20 B (128K/512K) lub 256 B (Plus), SCC rejestry/IPL2; HLE klawiatury przez CB1/CB2 i `send_text` dla ograniczonego ASCII; hostowa mysz HLE przez kwadraturę PB4/PB5 oraz SCC DCD; panel RS-232C bajtowy na SCC A (modem) | Plus z ROM-em: gong startowy, RTC i PRAM (bateria wpięta w sesji WPF, czas hosta) sprawdzone testami z lokalnym ROM-em; pełna fizyczna zgodność klawiatury i rozszerzony układ nie są potwierdzone. SCC: FIFO 3 znaki, tryby przerwań, nadawanie taktowane generatorem, pętla/echo; bez trybów sync/SDLC, CRC, przerwy, parzystości/ramki, auto enables, a odbiór od hosta nie jest taktowany baud. Mysz: kwadratura DCD, a wskaźnik hosta jest prowadzony do pozycji kursora pętlą zamkniętą (bez ucieczki i rozjazdu); System 4.1 reaguje (kliknięcie, podwójne kliknięcie); `emulator_control` `get_pointer`/`move_pointer` czyta i ustawia wskaźnik Maca, także we współrzędnych pulpitu Windows. IWM ma ścieżkę odczytu i zapisu (tryb asynchroniczny) z wewnętrznego i zewnętrznego napędu Sony (pusta dyskietka = plik z samych zer; Initialize w Systemie 4.1 sprawdzone; bez trybu synchronicznego; obrazy `.dsk`/`.img`/`.dc42` 400K/800K; plik tylko do odczytu = dysk chroniony; zapisy w pamięci do `disk_save`/wysunięcia/zamknięcia, `.conflict-*`); lokalne ROM-y startują blok rozruchowy z dyskietki, a System Tools 2.0 (System 4.1, Finder 5.5, 800K) startuje na Plusie do pulpitu Findera i sam zapisuje na dysk; System 6/7 i profile 128K/512K z prawdziwym Systemem nie były sprawdzone. Brak SCSI. Debugger adresuje 24 bity. Szczegóły: [macintosh-classic.md](macintosh-classic.md) |
| **Apple Lisa** (`applelisa`) | Profile `lisa2-5` (512 KiB) i `lisa2-10` (1 MiB); opcjonalny lokalny 16 KiB ROM `roms/applelisa/boot_h.rom` | Motorola 68000, 5.09376 MHz; segmentowy MMU 4×128 | 720×364 mono, fizyczna strona przez latch; zegar ramki 60 Hz i bit 2 statusu VBL `$F800` przez 458 cykli CPU; faza rastra przybliżona | VIA1 shift register CB2 + 3-bitowa głośność Portu B; PCM 44,1 kHz przez WinMM i WAV | RAM 512 KiB/1 MiB; segmentowe SOR/SLR, FC-aware translation, ROM special space, VIA1/VIA2; SCC bus map (A+B) + level-6 autovector, kanał A na panelu szeregowym (same bajty); stacja 400K `.dc42`/`.img`; dysk twardy ProFile (5/10 MB) i Widget (10 MB) na VIA2 (532 B/blok) | Lokalny boot ROM startuje i rysuje panel „RESTART / CONTINUE / STARTUP FROM …”, a z obrazu BLU ładuje ekran narzędzia BLU. Kontekst User to `(SEG2<<1)|SEG1`, ramka BusError zachowuje SSP, `$F801` bit 3 raportuje bus timeout. Klawiatura/COPS HLE ma zweryfikowaną matrycę US z Shift/key-up, kliknięcie `$06`/`$86`, zegar `$02` i ID `$80`+`$2F`; kontroler 400K obsługuje też FORMAT/FORMAT TRACK/GO AWAY. ProFile/Widget podpięty pod `IEmulatorHardDiskController` (`harddisk_insert`/`eject`, brak własnego obrazu Lisa OS w repo do testu końcowego). Debugger 24-bitowy. Szczegóły: [apple-lisa.md](apple-lisa.md), etapy: [plan bootu](plans/2026-12-13-apple-lisa-boot-plan.md). |
| **Commodore Amiga 500** (`amiga`) | `a500-pal-512k`, `a500-pal-1m`; Kickstart `.rom` lokalnie | Motorola 68000 PAL 7.09379 MHz, kolejka prefetch IRC/IRD i wait-states Chip RAM | OCS bitplanes LoRes/HiRes z Copperem mid-scanline, HAM, EHB, dual playfield, przewijanie, okna i przeplot 312/313 LOF, 8 sprite'ów z DMA i kolizjami, ramka 640×512 | Paula: 4-kanałowa maszyna stanów DMA (000–101), stereo PCM, ADKCON modulacja, filtr PA1 + filtr RC 4,42 kHz; runtime MCP WAV acceptance pending | 512 KiB Chip RAM + opcjonalne 512 KiB Slow RAM (z RTC A501 `$DC0000`); CIA8520, arbiter 227 slotów DMA (`AmigaDmaScheduler`), krokowy Blitter, 9-bit Paula UART, ROM overlay; DF0/DF1: `.adf` (standard 901 120 B oraz rozszerzone `UAE--ADF`/`UAE-1ADF` z raw MFM i słabymi bitami), `.dms` (tryby 0–4) | Cyklowy arbiter slotów DMA Agnusa, krokowy Blitter, mid-scanline Copper/Denise, maszyna stanów audio Pauli i kolejka prefetch 68000; stacje DF0/DF1 w module i MCP (zapis dla standardowego ADF, odczyt rozszerzonego ADF/`.dms`), Workbench 1.3 bootuje z ADF; klawiatura i mysz działają. Guest execution requires local ROM; 24-bit debugger. Szczegóły: [amiga.md](amiga.md) |
| **Sharp X68000 CZ-600C** (`x68000`) | `x68000-cz600c-10mhz-1m`; lokalny IPL 128 KiB i CGROM 768 KiB | Motorola 68000 10 MHz; instruction-level | CRTC, TVRAM, GVRAM, sprite i tła PCG, palety i sygnały GPIP | Przybliżone YM2151 i MSM6258, mono PCM i WAV | 1 MiB RAM, 16 KiB SRAM, FDC/DMA, SCC, PPI i MFP | Testy obejmują warstwy obrazu, zapis stanu i ładowanie Human68k 3.02 do RAM. Dokładność czasowania i audio oraz interaktywny prompt wymagają weryfikacji. Zob. [x68000.md](machines/x68000.md) |
| **Atari ST** (`atarist`) | `st-520-pal`, `st-1040-pal`, `st-1040-mono`; 192 KiB local TOS or EmuTOS in `roms/atarist/` | Motorola 68000, 8.021 MHz model | Shifter planar Low/Medium/High, 640×400 output; 512×313 PAL and 224×501 mono timing model | YM2149 PCM through WinMM; WAV capture follows session audio | 512 KiB/1 MiB RAM; `.st`/`.msa` floppy plus raw `.img`/`.hd` ACSI disk, `MediaLocks`/`MediaFileVersion`; state copies floppy and ACSI contents and retains the host path for media ownership/write-back | IKBD keyboard/mouse/joystick query, two joystick ports; MFP IPL6, HBL/VBL and Timer-D RS-232 through the shared serial panel. ACSI command-level (EmuTOS boot acceptance pending), no host MIDI, full keyboard map, or cycle-exact timing; 24-bit debugger. See [atari-st.md](atari-st.md) |
| **Sega Mega Drive / Genesis** (`megadrive`) | `megadrive-ntsc`, `megadrive-pal`; local raw `.bin`/`.md`/`.gen` cartridges up to 8 MiB (SSF2 bank registers above 4 MiB) | Motorola 68000 + Zilog Z80; integer clock phases, instruction-level CPU timing | Mode 5 H32/H40, Plane A/B, Window, sprites; 320×240 output with NTSC/PAL line mapping | SN76489-style PSG + simplified YM2612 FM/DAC; WinMM playback and WAV | 64 KiB main RAM, 8 KiB Z80 RAM, 32 KiB bank window; cartridge header SRAM is stored beside the ROM as `.srm` (even start address only) | Two controller ports; VDP H/V IRQ to 68000. Mid-line raster writes, DMA arbitration, YM2612, and VBlank-to-Z80 IRQ are approximate/missing; 24-bit debugger. See [megadrive.md](megadrive.md) |
| **Apple I** (`apple1`) | Woz Monitor, Woz + Integer BASIC, Krusader (4 KB pod `$F000`), MiniMonitor (generowany w kodzie, bez ROM-ów); ROM-y tylko lokalnie w `roms/apple1/` | MOS 6502 (1,022727 MHz) | Tekst 40x24, Signetics 2513 7x8 (bez ROM-u: font Spleen) | brak | 4/8/16/32/48 KB RAM + 4 KB pod `$E000`, PIA 6820 pod `$D010`; kaseta ACI `.wav` (PROM `apple1-aci.rom` opcjonalny; C100R sprawdzone), Krusader od 16 KB RAM, wklejanie listingów `.txt` | Brak joysticka; tylko wielkie litery |
| **Apple II** (`apple2`) | `apple2-48k`, `apple2-plus`, `apple2-plus-gaming`, `apple2-plus-office`, `apple2-plus-prodos`, `apple2-plus-cpm`; profile zapamiętywane w `MachineProfiles`; wybieralny ROM 8 KiB pod `$E000–$FFFF`, opcjonalny Programmer's Aid pod `$D000` | MOS 6502 (1,022727 MHz) | Tekst 40x24, lo-res 40x48/16 kolorów, hi-res 280x192 z uproszczonymi sześcioma kolorami artefaktowymi i mixed mode; bez cyklowego przebiegu composite | Przełącznik głośnika, PCM 44,1 kHz i nagrywanie WAV | 48 KiB RAM, klawiatura pod `$C000`, Game I/O, kaseta WAV, 8 slotów, `$C100–$C7FF` ROM, wspólny `$C800–$CFFF`, selekcja `$CFFF`, Language Card w slocie 0, Disk II z `.do`/`.po` 16-sector 6-and-2 i `.d13` 13-sector 5-and-3; Parallel Printer w slocie 1; Super Serial Card z 6551 i IRQ procesora w slocie 2, opcjonalnym ROM-em i hostowym portem serial | Moduł i MCP udostępniają firmware, napędy Disk II, `printer-fx80` oraz serial po włożeniu SSC. Warunkowe testy uruchamiają syntetyczny sektor przez PROM-y Disk II 13/16; Apple II Plus sprawdza PR#1 i IN#2 z lokalnymi ROM-ami i jawną konfiguracją ACIA. Pełny rozruch DOS, SAVE/LOAD i automatyczna inicjalizacja SSC wymagają weryfikacji, `PR#1`/`IN#2` wymagają lokalnych PROM-ów. Firmware SSC bez 341-0065 pozostaje niezweryfikowane. Szczegóły: [apple2.md](machines/apple2.md) |
| **Apple IIe** (`apple2e`) | `apple2e-enhanced`, `apple2e-gaming`, `apple2e-prodos`; ROM 16 KiB (`$C000–$FFFF`) + Video ROM 4 KiB | WDC 65C02 (1,022727 MHz) | Tekst 40/80x24 z `ALTCHARSET`/MouseText, Lo-Res, Double Lo-Res, Hi-Res, Double Hi-Res | Przełącznik głośnika, Mockingboard C, PCM 44,1 kHz i nagrywanie WAV | 128 KiB RAM (64 KiB Main + 64 KiB Aux), MMU `$C000–$C01F`, wbudowany Language Card, wewnętrzny Cx/C8 ROM i sloty 1–7 | Moduł i MCP udostępniają firmware, sloty 1–7, Disk II, ProDOS HDD, Mockingboard i Joyport. Szczegóły: [apple2e.md](machines/apple2e.md) |
| **CP/M** (`cpm`) | CP/M 2.2-lite: BDOS i CCP-lite po stronie hosta, bez ROM-ów; profile Z80, 8080 i 8085 | Zilog Z80 (4 MHz) / Intel 8080 (2 MHz) / Intel 8085 (3 MHz) | Terminal tekstowy 80x25 (font Spleen) | brak | 64 KB RAM; dysk `A:` = folder (wybrany folder chroniony przed zapisem), programy `.com`; drukarka Centronics opcjonalna (`printer-fx80` / `printer-fx100`) przez BDOS List Output | Brak joysticka; bez startu z obrazu dysku i bez BDOS 33-37/40 |
| **TRS-80 Model I** (`trs80`) | Level II BASIC (ROM 12 KB tylko lokalnie w `roms/trs80-model-1/`) albo wbudowane demo klawiatury; generator znaków `TRS80-CG2.F12` (bez niego font Spleen) | Zilog Z80 (1,7734 MHz) | 64x16 / 32x16, grafika blokowa 2x3 | Przybliżone PCM mono z wyjścia kasety portu `$FF`, 44,1 kHz przez WinMM; urządzenie, głośność i wyciszenie z `UserSettings` (nie pomiar amplitudy sprzętowej) | 4/16/32/48 KB RAM, kaseta `.wav` (CSAVE/CLOAD), odłączalny Expansion Interface (przerwanie 40 Hz) ze stacjami 0-3: JV1 (35/40/80 ścieżek, `.dsk`/`.jv1`) i `.dmk` (start NEWDOS/80 sprawdzony); bez interfejsu najwyżej 16 KB RAM; Centronics przez `$37E8` z EI, `LPRINT`/`LLIST`, FX-80/FX-100 i strony PNG | Brak joysticka; strzałki, BREAK i CLEAR na matrycy |
| **IBM PC 5150 / XT 5160 / AT 5170** (`pc`) | `pc5150-{cga,mda,hercules,ega,vga}`, `pc5160-{cga,mda,hercules,ega,vga}`, `pc5170-{ega,vga}`, `pc386-vga`, `pc486sx-vga`, `pc486dx-vga`, `pc486dx2-vga` (profil = konfiguracja płyty z kartą wideo i stacjami; zbudowana przez `PcHardwareMapper`, konfiguracja z brakami sprzętu jest odrzucana przy starcie) (AT: BIOS 64 KB tylko lokalnie w `roms/ibm-pc-at-5170/`, 2 MB RAM, WD1003 na płycie, postoje DMA i przybliżony czas napędów w trybie exacttiming); BIOS GLaBIOS 8 KB tylko lokalnie w `roms/ibm-pc-5150/` (XT używa tego samego BIOS-u); **PS/2 (T15, `partial`)**: presety konfiguracji `ibm-ps2-25`, `ibm-ps2-30`, `ibm-ps2-30-286`, `ibm-ps2-50`, `ibm-ps2-60` (nie profile; bez własnych BIOS-ów IBM i bez bajtu modelu: GLaBIOS XT albo BIOS AT 5170), zob. [pc-mcga.md](pc-mcga.md), [pc-ps2-mca.md](pc-ps2-mca.md) | Intel 8088 (4,77 MHz); AT: Intel 80286 (6 lub 8 MHz); Generic PC 386: Intel 80386DX (20 MHz); Generic PC 486: warianty 80486DX/SX/DX2 (domyślnie 33 MHz) na `Pc386Machine` i `AtBus`, z 486DX/DX2 mającymi FPU zintegrowane; wspólne profile zachowują kontrolery AT, RAM do 64 MiB i A20 przez 8042/92h; BIOS Bochs legacy 64 KiB tylko lokalnie w `roms/ibm-pc-386/`; ATAPI CD-ROM na drugim kanale IDE (`cd0`, [atapi-cdrom.md](atapi-cdrom.md)); bez PCI; NE2000 z backendami `net-none`, `net-hub` i `net-slirp` po zgodzie użytkownika (zob. [ne2000.md](ne2000.md), [network-security-review.md](network-security-review.md)); PS/2 25/30: 8086, 30-286/50/60: 80286 | CGA / MDA / Hercules / EGA / VGA wybierane w profilu; pozostałe szczegóły jak wyżej | Głośnik PC (PWM i RealSound), AdLib (OPL2), Sound Blaster 2.0/16 (PCM 8/16-bit, stereo, ADPCM), Covox na LPT1; WinMM i nagrywanie WAV | Dyskietki, dysk twardy i nośniki jak wyżej; Generic PC 386/486: ATAPI CD-ROM (`.iso`, surowy `.bin`, tylko odczyt); 486 ma zintegrowane FPU w DX/DX2, SX może użyć osobnego 80487SX | Joystick 1 przez port gier 201h; klawiatura i peryferia jak wyżej. Warunkowe testy BIOS-u i rozruchu FreeDOS obejmują 386/486; wymagają lokalnych obrazów. Pełny korpus 80386EX w trybie rzeczywistym: 1 750 577 zaliczonych wektorów. Korpus sprzętowy 80486 pozostaje niedostępny. |
| **Commodore VIC-20** (`vic20`) | Profile `pal` i `ntsc`; ROM-y BASIC, KERNAL i znaki tylko lokalnie w `roms/vic20/` | MOS 6502 (1,108 / 1,023 MHz) | VIC-I 6561/6560, 216x240 z ramką | VIC-I: 3 głosy i szum (WinMM, WAV) | RAM bazowy 5 KB i bloki $0400, $2000, $4000, $A000; D64/PRG (stacja 8 na poziomie KERNAL-a), kaseta TAP, kartridże CRT/PRG/4-8 KB (także bankowane i Final Expansion) | Joystick w porcie 1 (gamepad, MCP); F1-F8, CTRL (Tab), C= (Page Down), RESTORE, RUN/STOP, CLR i kursory; RS-232 (programowy UART na VIA, czas bitu z KERNAL-a; bez ustawień linii): wirtualny kabel (terminal, loopback, modem); drukarki IEC (MPS-801/803, NL-10, FX-80/100, plotter 1520) zapisują wydruk jako strony PNG, zob. [printers.md](printers.md) |
| **Commodore Plus/4, C16, C116** (`plus4`) | Profile `plus4-pal`, `plus4-ntsc`, `c16-pal`, `c16-ntsc`, `c116-pal`; ROM-y BASIC 3.5, KERNAL i opcjonalne 3-plus-1 tylko lokalnie w `roms/plus4/` | MOS 7501 (TED: 886,7 / 894,9 kHz) | TED 7360, 384x264 z ramką | TED: 2 głosy i szum (WinMM, WAV) | 64 KB (Plus/4) lub 16 KB (C16, C116); D64/PRG (stacja 8 na poziomie KERNAL-a), kaseta TAP, kartridże CRT, surowe 8-64 KB i pliki okien `.c1l/.c1h/.c2l/.c2h` | 2 porty joysticka (gamepad w wybranym porcie, MCP); F1-F8 (F8 = HELP), CTRL (Tab), C= (Page Down), RUN/STOP, CLR i kursory; RS-232 tylko w Plus/4 (ACIA 6551, z ustawieniami linii): wirtualny kabel (terminal, loopback, modem); drukarki IEC (MPS-801/803, NL-10, FX-80/100, plotter 1520) zapisują wydruk jako strony PNG, zob. [printers.md](printers.md) |
| **Commodore PET i SuperPET** (`pet`) | Profile `pet-2001-8k`, `pet-2001-16k`, `pet-2001-32k`, `pet-4000-16k`, `pet-4000-32k`, `pet-8000-32k`, `pet-8000-96k`, `superpet-6809`, `superpet-6502`; ROM-y BASIC 1/2/4, EDIT, KERNAL i znaki tylko lokalnie w `roms/pet/`, Waterloo w `roms/superpet/` | MOS 6502 (1 MHz); SuperPET także MC6809 | 40 albo 80 kolumn x 25 wierszy (CRTC 6545 w 4000/8000), zielona klatka 640x450 | VIA CB2 (WinMM, WAV) | 8-96 KB (8096: bankowanie przez $FFF0); stacja IEEE-488 z D64, D80 (odczyt) i PRG (odczyt), kaseta TAP; opcjonalne drukarki `printer-mps801`/`printer-mps803` na IEEE-488, adres 4 | Klawiatura graficzna (2001, 4032) i biznesowa (8032, 8096); Home, CLR, DEL, RUN/STOP; bez joysticka i kartridży; RS-232 tylko w SuperPET (ACIA 6551, z ustawieniami linii): wirtualny kabel (terminal, loopback, modem); wydruk PNG, zob. [printers.md](printers.md) |
| **Nintendo Entertainment System** (`nes`) | `nes-ntsc`, `nes-pal` | wariant Ricoh 2A03 rdzenia 6502, bez BCD | PPU 256 × 240, tło i sprite’y renderowane po kropce | APU z DMC, PCM mono 44,1 kHz, WinMM i WAV | 2 KiB RAM CPU, kartridże `.nes` (iNES/NES 2.0, mappery 0-5, 7, 9-11, 19, 21-26, 28, 34, 69, 85), bateria `.sav` | Dwa pady sterowane przez MCP, klawiatura mapowana na pierwszy pad. Pierwszy etap w toku. Ograniczenia i testy opisuje [nes.md](nes/nes.md). |

| **Nintendo Game Boy / Game Boy Color** (`gameboy`) | `dmg`, `cgb`; lokalne kartridże `.gb`/`.gbc` | Sharp LR35902, zegar 4,194304 MHz (8,388608 MHz w CGB double speed) | PPU DMG/CGB, framebuffer 160×144; transfer bazowy z karą SCX, osobne fazy pobierania danych tła i obiektów, timing przybliżony; palety CGB RGB555, banki VRAM/atrybuty, GDMA/HDMA | APU DMG/CGB 4 kanały, WinMM i WAV | ROM-only/MBC1/2/3/5; MBC3 RTC; RAM baterii `.sav` z ochroną `MediaLocks`/`MediaFileVersion`; 32 KiB WRAM (SVBK) i 16 KiB VRAM (VBK) w CGB | Przyciski kierunkowe i A/B/Start/Select; serial wewnętrzny bez emulacji drugiego urządzenia. Mealybug daje 49 zgodnych obrazów z 71. Dwie referencje DMG-B wymagają osobnego modelu. Szczegóły: [game-boy.md](game-boy.md) |
| **ColecoVision** (`colecovision`) | `colecovision` | Zilog Z80 (3.58 MHz) | TMS9918A VDP | SN76489 PSG | 8 KiB BIOS, 1 KiB RAM, kartridże `.col`/`.rom`/`.bin` | Dwa kontrolery + klawiaturki numeryczne |
| **Spectravideo SVI** (`svi`) | `svi328`, `svi318` | Zilog Z80 (3.58 MHz) | TMS9918A VDP | AY-3-8910 PSG | 32 KB ROM, 32/64 KB RAM, PPI 8255, kartridże `.rom`/`.bin` | 2 porty joysticka + matryca klawiatury |
| **VTech CreatiVision** (`creativision`) | `creativision` | MOS 6502 (2.0 MHz) | TMS9918A VDP | SN76489 PSG | 2 KB BIOS, 1 KB RAM, kartridże `.rom`/`.bin` | 2 porty joysticka |
| **Sord M5** (`sordm5`) | `sordm5`, `sordm5-32k` | Zilog Z80 (3.58 MHz) | TMS9918A VDP | SN76489 PSG | 8 KB BIOS, 4/32/64 KB RAM, kartridże `.rom`/`.bin`, kaseta `.cas`, FD-5, SI-5, Centronics | 2 porty joysticka, kierunki na `37h/3Fh` |
| **Tatung Einstein** (`einstein`) | `einstein`, `einstein-256` | Zilog Z80 (4.0 MHz) | TMS9918A VDP | AY-3-8910 PSG | 8 KB BIOS, 64/256 KB RAM, WD1793 FDC, dyskietki `.dsk`, kaseta `.wav` w 256K | 2 porty joysticka |
| **Memotech MTX 500 / 512** (`mtx`) | `mtx500`, `mtx512` | Zilog Z80 (4.0 MHz) | TMS9918A VDP | SN76489 PSG | 8 KB BIOS, 32/64 KB RAM, kartridże i programy `.rom`/`.bin`/`.mtx`/`.run` | 2 porty joysticka |
| **Acorn BBC Micro Model B** (`bbcmicro`) | `bbc-b`, `bbc-a` | MOS 6502 (2.0 MHz) | CRTC 6545 + Video ULA (640×256, tryby 1/2/4-bpp i Mode 7 40×25) | SN76489 PSG | 16 KB OS ROM, 16×16 KB Sideways ROM (`0xFE30`), 16/32 KB RAM, WD1793 FDC, nośniki `.rom`/`.bin`/`.ssd`/`.dsd` | Klawiatura matrycowa + 2 porty joysticka + 2× VIA 6522. [Karta](machines/bbcmicro.md) |
| **Tangerine Oric-1 / Atmos** (`oric`) | `oric-atmos`, `oric-1` | MOS 6502 (1.0 MHz) | Oric ULA (240×224, tekst 40×28 `0xBB80` i hires 240×200 `0xA000–0xBF3F` z atrybutami szeregowymi) | AY-3-8912 PSG (sterowany przez VIA 6522) | 16/48 KB RAM (+16 KB overlay RAM), 16 KB ROM, VIA 6522 (`0x0300–0x030F`), Microdisc WD1793 (`0x0310–0x031F`), nośniki `.tap`/`.dsk`/`.rom` | Klawiatura matrycowa 8×8 + 2 porty joysticka (matryca/IJK). [Karta](machines/oric.md) |
| **Acorn Atom** (`atom`) | `atom` (32 KB RAM), `atom-2k` (2 KB RAM, 5 KB z Disk Pack) | MOS 6502 (1.0 MHz) | MC6847 VDG | Speaker Bit 2 (PPI Port C) | 4 KB utility ROM, 16 KB BASIC/Kernel ROM, PPI 8255, VIA 6522, nośniki `.rom`/`.bin`/`.atm` | Klawiatura matrycowa |
| **Sega SG-1000 / SC-3000** (`sg1000`) | `sg1000`, `sc3000` | Zilog Z80 (3.58 MHz) | TMS9918A VDP | SN76489 PSG | 1/2 KiB RAM, `Ppi8255` (SC-3000), kartridże `.sg`/`.sc`/`.rom`/`.bin` | 2 porty Joystick + klawiatura SC-3000 |
| **Atari 5200** (`atari5200`) | `atari-5200` | MOS 6502 (1.79 MHz) | ANTIC + GTIA | POKEY | 16 KiB RAM, kartridże `.a52`/`.bin`/`.rom` | Analogowy joystick (POT0–POT3) + klawiaturka |
| **COSMAC VIP** (`cosmacvip`) | `cosmacvip` | RCA CDP1802 | CDP1861 Pixie (64×32 / 64×64) | Q-line beeper | 4 KiB RAM, programy `.ch8`/`.bin`/`.rom` | Klawiatura heksadecymalna 0–F |
| **Sega Master System / Game Gear** (`mastersystem`) | `sms`, `gg` | Zilog Z80 (3.58 MHz) | VDP Mode 4 | SN76489 PSG | 8 KiB RAM, mapper Sega, kartridże `.sms`/`.gg`/`.sg`/`.rom`/`.bin` | 2 porty Joystick / przyciski Game Gear |
| **TRS-80 Color Computer / Dragon 32** (`coco`) | `coco`, `dragon32` | Motorola 6809 (0.89 MHz) | MC6847 VDG | 6-bit DAC + 1-bit sound | 32/64 KiB RAM, SAM + 2× `Pia6820`, kartridże `.ccc`/`.rom`/`.bin` | Klawiatura + analogowy joystick |

### Narzędzia towarzyszące w `WpfApp4`
- **Start (scalone zakładki):** Pulpit szybkiego uruchamiania maszyn i narzędzi + **Obszar roboczy** + **Ekran rastrowy** (geometria PAR/DAR, glify ROM, benchmark FPS, pop-out).
- **Obrazy nośników (`WpfApp4.Modules.Media`):** inspekcja i eksport plików z obrazów Commodore (`.d64`/`.t64`), Amstrad (`.dsk`), PC (FAT12/HDD).
- **Odtwarzacz muzyki (`WpfApp4.Modules.Music`):** 8 silników (SID 6581/8580, AY/PT3/STC/YM/VTX/PSG, Trackery MOD/S3M/XM, AdLib OPL) + oscyloskop `ScopeView`.
- **Diagnostyka i Ustawienia:** czytnik logów, wybór wyjścia audio/głośności, konfiguracja i tester kontrolerów, motyw Fluent (System/Light/Dark), i18n (`pl-PL`/`en-US`), wbudowany serwer MCP (`http://127.0.0.1:51923/mcp`).

---

## 2. Macierz funkcji (stan obecny vs braki)

| Funkcja | C64 | Amstrad CPC | MSX1 | ZX Spectrum | Kaypro | Atari 800/800XL | Status / Uwagi |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| Power ON/OFF + Start/Stop + Reset | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | Kontrakt `IEmulatorRuntimeController` |
| Prędkość 100% / Unlimited + telemetria | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | |
| Wybór modelu / zestawu ROM + persystencja | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | Kontrakt `IEmulatorProfileSelector` + `UserSettings.MachineProfiles` |
| Filtr CRT (scanlines) + 4:3 DPI | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | |
| Regulacje CRT: siła, rozlewanie barw, nasycenie (T22.03) | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | `set_display` (`crtStrength` 0-100, domyślnie 0 = wyłączone; `colorBleed` 0-100; `saturation` 0-200, domyślnie 100). Suwaki na wspólnym widoku `RasterMachineView`; w pozostałych widokach tylko MCP. Brak osobnych krzywych PAL/NTSC (jest jedno nasycenie). Wszystkie opcje obrazu (scanlines, blending, fosfor, CRT, rozlewanie, nasycenie) są zapisywane per kopia maszyny (`UserSettings.MachineDisplays`) i wracają po uruchomieniu; usunięcie kopii kasuje jej ustawienia |
| Pasek komend BASIC/DOS + klawiatura | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | |
| Rozszerzenia C64: drugi SID, REU, mysz 1351, pióro (`set_expansion`, `set_mouse`, `set_light_pen`) | 🟡 | – | – | – | – | – | Katalog `C64Expansions` (T21). Klawiatura ekranowa (T21.05) i RS-232 do pliku (T21.06) zrobione. Wskazywanie myszą/piórem na ekranie i MCP jest dostępne; zgoda na TCP z MCP niezrobiona (`modem-tcp` otwiera połączenia przez AT z `serial_send`) |
| Gamepad → Joystick | ✅ | ✅ | ✅ | ✅ | n/d | ✅ | Kaypro nie ma joysticka |
| MCP (`emulator_control` / `emulator_media`) | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | |
| Zrzut ekranu PNG | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | Kontrakt `IEmulatorCaptureController` + `PngFrameExporter` |
| Nagrywanie audio WAV | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | Kontrakt `IEmulatorCaptureController` + `WavStreamRecorder` |
| Save States (F5/F9 + plik) | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | Kontrakt `IEmulatorStateController`. IBM PC: częściowo (`saveStatesF5F9: partial`); XT obejmuje m.in. XT-IDE, port gier, EGA/VGA, MCGA, Covox, AdLib, Sound Blaster, 8087 i podgląd LPT bez pliku wyjściowego. SB odmawia zapisu podczas nagrywania ADC lub przy oczekujących próbkach wejściowych; plik wyjściowy drukarki blokuje migawkę; Bazowy AT pc5170-ega i pc5170-vga (2 MiB, 6 MHz) z opcjonalnym 80287, AdLib lub Sound Blasterem zapisuje stan AtBus; wymaga tego samego BIOS-u, opcjonalnego ROM-u wideo i obrazu WD1003. Bazowe profile pc386-vga, pc486sx-vga, pc486dx-vga i pc486dx2-vga zapisują stan wersji 3 przy RAM do 64 MiB i zegarach bazowych, wraz z ATAPI, AdLib/Sound Blaster i 80387, jeśli są obecne. ATAPI sprawdza SHA-256 zamontowanej płyty. Migawka obejmuje przydzielone strony RAM powyżej 16 MiB. AdLib i Sound Blaster zachowują stan syntezy i DMA; aktywne nagrywanie ADC lub oczekujące próbki wejściowe blokują zapis. Karty sieciowe z połączeniem zewnętrznym nie są zapisywane. Migawki XT i AT obejmują także COM1/COM2, mysz szeregową i stan myszy PS/2, jeśli jest podłączona. Migawki obejmują też LPT1 z rejestrami i konfiguracją IRQ, mysz absolutną oraz NE2000 z backendem net-none. Zewnętrzny backend sieciowy blokuje zapis. Zewnętrzne połączenie szeregowe blokuje zapis. Zapis i odczyt 486DX2 sprawdzono przez MCP. |
| Debugger CPU / RAM / Breakpointy | ✅ (6502) | ✅ (Z80) | ✅ (Z80) | ✅ (Z80) | ✅ (Z80) | ✅ (6502) | Kontrakt `IEmulatorDebuggerController`; IBM PC: częściowo (`cpuRamDebugger: partial`), fizyczna pamięć jest dostępna do limitu CPU, dekoder 286/386/486 obejmuje typowe grupy całkowitoliczbowe, systemowe i obsługiwane instrukcje x87, ale nie jest pełny. Dla bieżącego PC bez stronicowania używa rozmiaru z CS; dla pozostałych adresów przyjmuje tryb 16-bitowy. Breakpointy 386/486 zachowują pełny offset EIP; dla 8086/286 używają IP. Listing 8088/286 zachowuje pełny adres fizyczny; cel skoku względnego jest liniowy bez znanej bazy CS. |
| Monitor monochromatyczny / zielony / bursztynowy | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | Kontrakt `IEmulatorDisplayOptions` (`MonitorPhosphorMode`) |
| Pełna obsługa nośników platformy | ✅ | ✅ | ✅ (`.dsk`, `.rom`, `.cas`) | ✅ (`.tap`, `.tzx`, `+3 .dsk`, `.trd`, `.sna`/`.z80`, `.mdr`) | ✅ (`.img`, `.dsk`) | ⚠️ (`.atr`, `.car`, `.rom`; brak `.xfd`, `.cas`) | Braki w `platformSpecificTodo` |

---

## 3. Kontrakty wymagane i opcjonalne (`WpfApp4.Abstractions`)

Każdy moduł emulatora rejestruje swój ViewModel pod wymaganym kontraktem bazowym oraz opcjonalnymi kontraktami rozszerzającymi. Pozwala to współdzielić pasek narzędzi, skróty klawiszowe (`F5`/`F9`), persystencję ustawień oraz sterowanie przez serwer MCP bez powielania kodu.

### 3.1. Kontrakt obowiązkowy (już zaimplementowany)
```csharp
public interface IEmulatorRuntimeController
{
    string MachineId { get; }
    bool IsPoweredOn { get; }
    bool IsRunning { get; }

    EmulatorRuntimeStatus GetStatus();

    bool PowerOn();
    bool PowerOff();
    bool Start();
    bool Stop();
    bool Reset();

    bool InsertDisk(string filePath, int driveIndex = 0);
    bool EjectDisk(int driveIndex = 0);
    bool LoadTape(string filePath);
    bool TapeControl(string action);
    bool SendText(string text);
}
```

### 3.2. Kontrakty docelowe do wdrożenia we wszystkich maszynach

#### A. Przechwytywanie obrazu i dźwięku (`IEmulatorCaptureController` — wymagany od Fazy 1)
```csharp
public interface IEmulatorCaptureController
{
    bool IsRecordingWav { get; }
    bool SaveScreenshotToFile(string filePath);
    bool StartWavRecording(string filePath);
    string? StopWavRecording();
}
```
*Implementacja oparta o wspólny `WavStreamRecorder` oraz `PngFrameExporter` w `WpfApp4.Abstractions` (przeniesiony z modułu C64).*

#### B. Zapis i odczyt stanu (`IEmulatorStateController` — wymagany od Fazy 2)
```csharp
public interface IEmulatorStateController
{
    string StateFileExtension { get; } // np. ".c64state", ".cpcstate", ".msxstate", ".zxstate"
    bool QuickSave();                  // F5
    bool QuickLoad();                  // F9
    bool SaveStateToFile(string filePath);
    bool LoadStateFromFile(string filePath);
}
```

#### C. Debugger CPU/RAM (`IEmulatorDebuggerController` — wymagany od Fazy 3)
```csharp
public readonly record struct CpuRegisterSnapshot(string Name, uint Value, int BitWidth);

public interface IEmulatorDebuggerController
{
    string CpuArchitecture { get; }
    uint MaximumDebugAddress => ushort.MaxValue;
    bool IsDebuggerOpen { get; set; }

    IReadOnlyList<CpuRegisterSnapshot> ReadRegisters();
    byte[] ReadMemory(uint address, int length);
    string DisassembleAt(uint address, int instructionCount);
    void StepInstruction();
    bool ToggleBreakpoint(uint address);
    void ClearBreakpoints();
    IReadOnlyList<uint> GetBreakpoints();
}
```

#### D. Opcje wyświetlania (`IEmulatorDisplayOptions` — wymagany od Fazy 1)
```csharp
public enum MonitorPhosphorMode { Color, Green, Amber, Monochrome }

public interface IEmulatorDisplayOptions
{
    bool ShowScanlines { get; set; }
    MonitorPhosphorMode PhosphorMode { get; set; }
}
```

#### E. Persystencja profilu maszyny (`IEmulatorProfileSelector` — wymagany od Fazy 1)
```csharp
public interface IEmulatorProfileSelector
{
    string SelectedProfileId { get; }
    IReadOnlyList<string> AvailableProfileIds { get; }
    bool SelectProfile(string profileId);
}
```
*Umożliwia zapis ostatnio wybranego modelu/ROM-u per `MachineId` w `UserSettings.MachineProfiles` (`Dictionary<string, string>`) oraz przełączanie profilu przez MCP (`emulator_control`).*

---

## 4. Plan etapowy dodania brakujących elementów

### Faza 1 — Wspólne narzędzia AV, persystencja profili i wyrównanie UX (niski koszt, wysoki efekt)
1. **Przeniesienie `WavStreamRecorder` i `PngFrameExporter`** z `WpfApp4.Modules.Emulator` do współdzielonej biblioteki (`WpfApp4.Abstractions` lub `WpfApp4.Emu.Runtime`).
2. **Wdrożenie `IEmulatorCaptureController`** (przyciski `PNG` i `● WAV / ■ Stop WAV`) w:
   - `AmstradViewModel` + `AmstradView.xaml`
   - `MsxViewModel` + `MsxView.xaml`
   - `ZxSpectrumViewModel` + `ZxSpectrumView.xaml`
3. **Persystencja wybranego profilu/ROM-u (`IEmulatorProfileSelector`)** w `UserSettings` (słownik `MachineProfiles`):
   - C64 (wybrany ROM set + PAL/NTSC + SID 6581/8580),
   - Amstrad CPC (CPC 464 / CPC 6128),
   - MSX1 (C-BIOS / VG-8020 / CF-3300 / VG-8010),
   - ZX Spectrum (48K / 128K / +2 / +3).
4. **Ujednolicenie `IEmulatorDisplayOptions`**: obsługa `MonitorPhosphorMode` (Color / Green / Amber) dla C64, MSX1 i ZX Spectrum (CPC już ma tryb zielony GT65).
5. **Rozszerzenie MCP (`emulator_control`)**: dodanie akcji `screenshot`, `wav_start`, `wav_stop`, `select_profile`.

### Faza 2 — Save States (F5/F9) i rozszerzone nośniki per maszyna
1. **Wdrożenie `IEmulatorStateController`** (F5/F9 + zapis/odczyt pliku):
   - **ZX Spectrum**: serializacja CPU Z80 + `ZxMemory` (RAM + rejestry `$7FFD`/`$1FFD`) + `ZxUla` + `Ay38910` + obsługa standardowych snapshotów **`.sna`** (48K/128K) i **`.z80`**.
   - **MSX1**: serializacja CPU Z80 + `MsxMemory` (64 KB RAM + sloty/podsloty) + `Tms9918a` (16 KB VRAM + R0–R7) + `Ay38910` (`.msxstate`).
   - **Amstrad CPC**: serializacja CPU Z80 + RAM 64/128 KB + Gate Array + CRTC 6845 + PPI + `Ay38910` (`.cpcstate`).
2. **Brakujące formaty nośników**:
   - **ZX Spectrum**: parser **`.tzx`** (rozszerzenie `ZxTapeDeck`) oraz podpięcie istniejącego kontrolera **µPD765 FDC** (`WpfApp4.Emu.Media.Amstrad`) pod model **ZX Spectrum +3** (`.dsk` 3").
   - **MSX1**: opcjonalna obsługa obrazów kaset **`.cas`**.
3. **Rozszerzenie MCP**: akcje `quicksave`, `quickload`, `save_state`, `load_state`.

### Faza 3 — Wspólny Debugger Z80 dla CPC, MSX1 i ZX Spectrum
1. **Disassembler Z80 (`DisassemblerZ80`)** w `WpfApp4.Emu.Cpu.Z80` (pełne prefixy `CB`, `DD`, `ED`, `FD`, `DDCB`, `FDCB`).
2. **Wspólny monitor CPU** — zrobione jako `CpuMonitorViewModel` + `CpuMonitorPanel` (`WpfApp4.Abstractions`), sterowany definicją `CpuMonitorDefinition` z `Z80Monitor.Instance` / `Mos6502Monitor.Instance` (rejestry, flagi, adres), a nie osobnym view modelem per CPU:
   - rejestry główne (`AF`, `BC`, `DE`, `HL`, `AF'`, `BC'`, `DE'`, `HL'`, `IX`, `IY`, `SP`, `PC`, `I`, `R`, `IFF1/2`, `IM`),
   - podgląd pamięci (hex + ASCII),
   - lista breakpointów + `Step` (pojedyncza instrukcja) + `Break/Continue`.
3. **Podpięcie `IEmulatorDebuggerController`** w `AmstradViewModel`, `MsxViewModel` i `ZxSpectrumViewModel` (analogicznie do panelu `Debug 6502` w C64).

### Faza 4 — Nowe maszyny gotowe do importu z `wpf-app`
1. **Rodzina MOS 6502 (najniższy koszt — gotowy `Cpu6502`):**
   - Commodore **VIC-20**
   - Commodore **Plus/4 (C16)**
   - **Apple I**
2. **Rodzina Z80 (najniższy koszt — gotowy `CpuZ80`):**
   - **Kaypro II / 10** (CP/M)
   - **TRS-80 Model I**
3. **Nowa rodzina x86 (większy etap):**
   - **IBM PC / XT (8086/8088, MDA/CGA/EGA/VGA)**

---

## 5. Checklista akceptacyjna każdej maszyny (Definition of Done)

Każdy emulator w `WpfApp4` uznaje się za kompletny, gdy spełnia poniższą checklistę (zmapowaną 1:1 w [machine-capabilities-checklist.json](machine-capabilities-checklist.json)):

- [ ] **Rdzeń:** niezależny od WPF (`net10.0`), zero alokacji w gorącej pętli klatki, testy jednostkowe bootowania.
- [ ] **Kontrakt bazowy (`IEmulatorRuntimeController`):** `PowerOn`, `PowerOff`, `Start`, `Stop`, `Reset`, `GetStatus`, `SendText`.
- [ ] **UI:** przycisk ON/OFF (`*PowerButton`), Start/Pauza, Reset, selektor modelu/ROM, prędkość 100%/Unlimited, CRT scanlines, proporcje 4:3, komunikat wyłączonej maszyny, brak logiki w code-behind, pełne i18n (`pl-PL` + `en-US`), `{DynamicResource ...}`.
- [ ] **Wejście/Audio:** pełna klawiatura (`*KeyboardBehavior`), gamepad → joystick, WinMM audio z respektowaniem głośności/wyciszenia z `UserSettings`.
- [ ] **Przechwytywanie (`IEmulatorCaptureController`):** zrzut PNG + nagrywanie WAV.
- [ ] **Stany (`IEmulatorStateController`):** QuickSave/QuickLoad (`F5`/`F9`) + zapis/odczyt pliku stanu.
- [ ] **Debugger (`IEmulatorDebuggerController`):** podgląd rejestrów, disassembler, podgląd pamięci, krok instrukcji, breakpointy.
- [ ] **Persystencja (`IEmulatorProfileSelector`):** zapamiętywanie wybranego modelu/ROM-u w `UserSettings`.
- [ ] **Weryfikacja:** `0` ostrzeżeń, `0` błędów, testy xUnit przechodzą, weryfikacja wizualna przez wbudowany serwer MCP.

## 6. Otwarte ustalenia RS-232 i dysku (celowo bez zmian)

Te punkty zostały świadomie pominięte przy poprawkach RS-232 (gałąź `fix/rs232-minors`): zmiana mogłaby popsuć działające przebiegi CCGMS (`CcgmsTests`), a w repozytorium nie ma dowodu sprzętowego, który by ją rozstrzygał. Przed zmianą potrzebny jest pomiar z prawdziwego sprzętu (przechwycenie linii) albo z maszyny referencyjnej, z opisem warunków pomiaru, a potem test, który ten pomiar odtwarza.

### Czasowanie procesora i układów (wymaga przechwycenia sygnałów)

- **CPU: próbkowanie IRQ i NMI.** Rdzeń odpytuje linie na końcu przedostatniego cyklu instrukcji (jak 6502/6510; `StateMachineCpuCore`, historia próbek `_irqH1/_irqH2`, `_nmiH1/_nmiH2`), co potwierdza `InterruptPollingTests` (instrukcje 2–7 cykli, IRQ i NMI). Przedtem rdzeń odpytywał w ostatnim cyklu i przyjmował przerwanie o instrukcję za wcześnie. Nie ma pomiaru z 6510 na logic analyzerze: reguła pochodzi z NESdev i MOS Hardware Manual §3.4, a przesunięcie zbocza NMI względem odpytywania sprawdzają tylko programy Lorenza. Dwie poprawki z etapu 2 planu: rozgałęzienie wzięte na tej samej stronie odpytuje linie z końca cyklu 1, a wektor BRK/IRQ przejmuje NMI zatrzaśnięte do końca cyklu 4 (NMI z cyklu 5 nie ginie, tylko czeka na pierwszą instrukcję procedury; usunięta reguła „utrata w 5. cyklu" z HWRM, bo zapis z prawdziwego C64 jej przeczy). Wszystkie 17 programów Lorenza przechodzi; plan: [plan próbkowania przerwań](plans/2026-12-10-cpu6510-interrupt-timing.md).
- **CIA: potok timera sprawdzony programami Lorenza, bez pomiaru na układzie.** `Cia6526.cs` ma potok w stylu VICE/libsidplayfp: start liczy po 2 taktach od zapisu, force-load ładuje po 2 taktach, kaskada A→B kosztuje 1 takt, po zatrzymaniu przechodzą jeszcze 2 odliczenia, zero po underflow nie jest widoczne (od razu przeładowanie). Dwie wersje układu: `Revision` = stary 6526 (domyślnie; linia IRQ i bit 7 ICR spóźnione o 1 takt względem flagi) albo 6526A (Amiga 8520). Wyjścia PB6/PB7 mają osobny przerzutnik toggle i impuls. Bit 7 ICR i linia /IRQ to osobny przerzutnik: po wystąpieniu odmaskowanej flagi trzyma się do odczytu ICR, także po skasowaniu maski (Lorenz `imr`). Wynik: wszystkie 17 programów CIA z pakietu Wolfganga Lorenza (domena publiczna, z VICE-testprogs) przechodzi na prawdziwym KERNAL-u: cia1ta, cia1tb, cia1tab, cia1tb123, cia2ta, cia2tb, cia2tb123, cia1pb6, cia1pb7, cntdef, cnto2, icr01, oneshot, loadth, imr, irq, nmi. Uruchomienie: `CIA_REF_DIR=<Lorenz-2.15/src>` i ROM-y w `roms/c64` (`C64CiaReferenceSuiteTests`, bez zmiennej testy kończą się od razu). cia2ta i cia2tb przeszły po poprawce próbkowania przerwań w CPU, nmi i irq po poprawkach rozgałęzienia i wektora BRK, imr po zatrzasku przerwania w CIA. Wersję CIA wybiera się w panelu C64 (`EmulatorCiaComboBox`) i przez MCP (`set_cia_revision`); oba CIA mają tę samą wersję, stan zapisu ją pamięta, a stary plik oznacza 6526. Nie uruchamiano wariantów "new CIA" (`*new.prg`) pakietu Lorenza ani testów `CIA/` z VICE-testprogs. Z katalogu `interrupts/` przechodzi 10 programów (`irqnmi-old`, `irqdummy`, `branchquirk-old`, `branchquirk-nmiold`, `ackcia`, `ackcia2`, `ackcia3` na 6526 oraz `irqnmi-new`, `branchquirk-new`, `branchquirk-nminew` na 6526A; `VICE_TESTPROGS_DIR`, `C64ReferenceProgramTests`); `ackcia*` wykryły, że odczyt `$D019` kasował zatrzask przerwania VIC-II. Niezamodelowane: opóźnienie zbocza CNT względem taktu (zbocze liczy się od razu), potwierdzenie zachowania 8520 (używa potoku 6526A, bez pomiaru). Brak przechwycenia ze sprzętu; testy `Cia6526PipelineTests` przypinają ten model.
- **CIA: czas wyjścia SDR przy UP9600.** Wyjście SDR (`Cia6526.SerialOutputLevel`) ma około 2 cykle zapasu przy nadawaniu; przesunięcie o te cykle zmieniłoby bity na przewodzie. Potrzebny przebieg TXD z UP9600 przy zegarze 985 248 Hz, z pomiarem zapasu czasowego.
- **6551: zewnętrzny zegar odbiornika.** `Mos6551` bierze zegar tylko z wewnętrznego generatora (bez wybranej prędkości znak czeka); zewnętrzny zegar RX nie jest zamodelowany. Potrzebny pomiar z układu i program, który z niego korzysta.
- **BREAK i 1,5 bitu stopu.** Nie ma generowania BREAK ani ramki 1,5 bitu stopu (`SerialLineSettings.StopBits` to liczba całkowita, `SerialFrameCodec`). Potrzebne nagranie BREAK z prawdziwego kabla i pomiar długości bitu stopu w danych układu.
- **Próbkowanie przy dokładnym stosunku prędkości 2:1.** Zaokrąglenie czasu bitu przy stosunku 2:1 może przesunąć próbkę na granicę bitu. Nie ustalone bez pomiaru ramek przy dwóch prędkościach z tym stosunkiem na sprzęcie.

### Stan dysku 1541 (HLE, `C64DiskDrive` i `D64Image`)

- **Zapis po błędzie w pamięci.** `Save` jest atomowy (plik tymczasowy, potem zamiana), ale gdy zapis się nie uda po zmianie w pamięci (CLOSE, SCRATCH, RENAME, COPY, FORMAT), zmiana zostaje w obrazie jako brudna i trafia na dysk przy następnym wysunięciu. FORMAT (`N`) podmienia obraz przed `Save`. Potrzebny mechanizm migawki i wycofania.
- **Rozszerzone BAM dla 40 ścieżek.** Oryginalny DOS 1541 ma w BAM tylko ścieżki 1–35, więc `D64Image` przydziela i liczy tylko je; ścieżki 36–40 da się czytać. SpeedDOS, DolphinDOS i inne trzymają BAM dodatkowych ścieżek w różnych miejscach. Obsługa wymaga rozpoznania formatu na prawdziwych obrazach.
- **Komenda `P` (REL) poza rekordem.** Pozycja bajtu większa niż długość rekordu rzuca `ArgumentOutOfRangeException` w wątku emulacji (`C64DiskDrive.PositionRelativeChannel`). Prawdziwy 1541 zgłasza błąd na kanale 15; kod do potwierdzenia na sprzęcie lub w dokumentacji DOS.
- **Side sectors w REL.** Odczyt REL idzie przez side sectors (`D64Image`, odczyt rekordu), ale zapis w `WriteFile`, `RenameFile` i COPY nie zapisuje side sectors. Potrzebny prawdziwy plik REL z 1541 jako wzorzec.
- **Kody błędów.** `DIRECTORY FULL` przy CLOSE zgłasza 25 WRITE ERROR (komunikat nie zawiera „DISK FULL”), a `DISK FULL` w SCRATCH, COPY i RENAME trafia do ogólnej ścieżki i zgłasza 63. Prawdziwy 1541 podaje 72 w obu przypadkach. Potrzebny zrzut kodów z 1541 dla tych przypadków.
- **OPEN bez typu pliku** używa domyślnych typów 1541: odczyt dowolnego typu pliku (sa 0, LOAD: tylko PRG), zapis tworzy SEQ (sa 1, SAVE: PRG). Nie porównano tego z zrzutem z prawdziwego 1541.

### Port szeregowy i panel (kod działa, nie ma dowodu lub celowo pominięte)

- **6551: echo.** Echo wychodzi na TXD i trafia też do endpointu bajtów. To wynika z opisu układu w karcie katalogowej, nie z przechwycenia sprzętowego.
- **6551: `EnhancedBaud` po wczytaniu stanu.** Zapisany stan „brak” nie kasuje prędkości ustawionej przez kartridż (Turbo232 nie jest zapisywany w stanie). Decyzja świadoma; zmiana wymaga zapisu kartridża w stanie.
- **Odczyt `CartridgeNmi` bez blokady w pętli cyklu.** Odczyt jest zwykły (`C64CycleBus.CartridgeNmi`), więc zamrożenie lub wstawienie kartridża z wątku UI jest widoczne przy następnej próbce. Nie zmierzono wpływu na szybkość.
- **Powód odmowy zapisu stanu tylko dla C64.** `IEmulatorStateRefusal` implementuje wyłącznie `EmulatorViewModel` C64; pozostałe maszyny zwracają `reason: null`.
- **Fokus po wyborze z listy.** Fokus wraca do ekranu emulatora tylko po wyborze z otwartej listy; zmiana strzałkami na zamkniętym ComboBox zostawia fokus na liście.
- **Lista identyfikatorów interfejsów.** `SerialInterfaceIds.C64` jest jednym źródłem dla MCP, ale lista w ViewModel C64 jest nadal ręczna; zgodność pilnują testy, nie kompilator (host nie referencuje modułu C64).

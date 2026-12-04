# MCGA w IBM PS/2 Model 25 i 30 (T15 etap 1b)

Karta: `McgaAdapter` (`src/Emulation/WpfApp4.Emu.Machines.Pc/McgaAdapter.cs`), w sprzęcie `PcHardware.McgaAdapter` (domyślnie wyłączone; wyklucza EGA, VGA, MDA i Hercules). Mapper: komponent `mcga` płyt `ibm-ps2-25` i `ibm-ps2-30` (rdzeń XT, 8 MHz). Dla płyty AT luka `mcga` zostaje.

Źródło każdego rejestru: IBM PS/2 Model 25 Technical Reference (czerwiec 1987), rozdz. 1 „Video Subsystem” (**TR**, numery stron 1-xx z podręcznika). PDF po `pdftotext` ma „3Dx” zeskanowane jako „30x” (w tekście „hex 308” to 3D8h, „304” to 3D4h). Dokument NIE jest w repozytorium (bitsavers, `PS2_Model_25_Technical_Reference_Jun87.pdf`).

**Tryby rozpoznaje się jak na płycie, nie wymyślonym kodowaniem** (bity 6-7 portu 3D8h z wpf-app nie istnieją):

| Tryb | Rejestry (TR) |
|---|---|
| 13h, 320x200x256, `A0000h` liniowo, 64000 B | indeks 10h bit 0 **i** 3DDh bit 2 (TR 1-49, 1-56; rys. 1-49/1-50: 10h = 19h, 3DDh = 04h) |
| 11h, 640x480x2, `A0000h` liniowo, 38400 B | indeks 10h bit 1 (TR 1-49; 10h = 1Ah, 3D8h = 18h) |
| 6, 640x200x2, `B8000h` | 3D8h bit 4 (TR 1-54) |
| 4/5, 320x200x4, `B8000h` | 3D8h bit 1 (TR 1-54), kolory wg rys. 1-44 przez 3D9h bit 5 (zestaw) i bit 4 (jaśniejsze) |
| 0-3, tekst 8x16, `B8000h` | pozostałe; 3D8h bit 0 = 80 kolumn, bit 5 = miganie (TR 1-54) |

Rejestry:

- **3D4h/3D5h**: rejestr indeksu (bity 0-5) i 22 rejestry danych (TR 1-44, 1-45). Indeks 10h zapis (rys. 1-37) i odczyt (rys. 1-38) to różne rejestry: odczyt zwraca sygnały liczone z trybu (80x25, 640 PEL, zegar, alfa, podwójne skanowanie, tryb 11h, tryb 13h). Bit 7 indeksu 10h (Inhibit Write) blokuje zapis rejestrów poziomych i pionowych 00h-07h (TR 1-48). Indeks 01h = 27h po resecie (TR 1-45), 0Ch/0Dh = adres startu ekranu w komórkach. Indeks 11h (przerwanie): bit 7 przełącza odczyt indeksu 12h na Display Sense (TR 1-50, 1-51; 10b = ekran kolorowy). Indeks 12h bit 7 (ładowanie generatora znaków) odczytuje się jako 0.
- **3D8h** CGA Mode Control, **3D9h** CGA Border Control (bity 7,6 zarezerwowane; TR 1-54, 1-55), **3DAh** status (bit 0 = -Display Enable, bit 3 = Vertical Sync; TR 1-56), **3DDh** Extended Mode Control (tylko bit 2 jest sterujący; bit 7 = 0: DAC odczytywalny).
- **3C6h-3C9h** (TR 1-56...1-61): maska PEL (FFh po resecie, zapisywalna i odczytywalna, **nie stosowana**: „mask operations are not supported on the Type 8525”), 3C7h odczyt = ostatni cykl (00 zapis, 11 odczyt; rys. 1-47), 3C8h adres, 3C9h trzy zapisy/odczyty R-G-B po 6 bitów, auto-inkrementacja (burst). Po resecie 0-15 wg rys. 1-51, reszta zera (BIOS ładuje resztę).
- Pamięć 64 KiB: okno `A0000h`-`AFFFFh` i okno `B8000h`-`BFFFFh` (rys. 1-27 do 1-29, 1-52). Okno `B8000h` to druga połowa tej samej pamięci (offset 8000h); pierwsza połowa to obszar ładowania czcionek `A0000h`-`A7FFFh`.
- Brak portów VGA 3C0h-3C5h, 3CAh-3CFh (MCGA nie ma sekwensera ani kontrolera grafiki/atrybutów).

## Czego TR nie mówi, a adapter tego nie robi

- Źródło IRQ2 (indeks 11h): rejestr jest zapamiętany, bit 6 statusu = 0, przerwania nie ma.
- Ładowanie czcionki z pamięci (indeks 12h bit 7, 13h, 14h): rejestry się zapamiętują, tekst rysuje wbudowany font hosta 8x16.
- Tekst 40 kolumn: każda komórka dwa razy w siatce 80x25 (jak CGA w rendererze).
- Wartości zasilania rejestrów, poza podanymi w TR (rys. 1-49, 1-50, 1-51), to stan, który zostawia BIOS w trybie 3 (3D8h = 29h, 3D9h = 30h).
- Czas ramki: TR nie podaje liczby linii; status używa 449 linii/70 Hz (tryby 400-liniowe) i 525 linii/60 Hz (tryb 11h).
- Tryby 4/5: bit B&W (3D8h bit 2) nie ma efektu (TR opisuje go tylko dla trybów 6 i 11h).
- Sumowanie kolorów dla monitora monochromatycznego (TR 1-38) i bity Display Sense: adapter zawsze zgłasza ekran kolorowy.
- Brak option ROM-u MCGA: bez niego działają tryby przez rejestry (GLaBIOS, INT 10h nie zna 11h/13h/palety). Opcjonalny plik `roms/ibm-mcga/mcgabios-8086.bin` (55 AA, 512 B-40 KiB) idzie pod `C0000h`; wtedy SW1 zgłasza „EGA-like” (0Dh). Źródło `tools/mcgabios` z wpf-app używa kodowania 3D8h bity 6-7, więc przed zbudowaniem trzeba je przepisać na rejestry z tabeli powyżej.

## Sesja i testy

- Renderer (`PcFrameRenderer`): tekst MCGA bierze kolory z DAC (nibble atrybutu to adres palety), grafika przez `IPcDacDisplay` (rastry natywne: 320x200, 640x200, 640x480).
- Zapis stanu odmawiany (`PcBus.SaveStateSupported` jest false przy MCGA), jak przy EGA.
- Testy: `McgaAdapterTests` (rejestry i tryby z cytatami, klatki, szyna), `McgaBootTests` (GLaBIOS do „Disk Boot Fail” przez MCGA; pomijany bez lokalnego ROM-u), mapper `PcHardwareMapperTests`, sesja `PcPs2SessionTests`.

## Live check with tools/mcgatest (2026-12-04)

Built with `wsl -e sh tools/mcgatest/build.sh <dir>`, inserted in drive A of the `ibm-ps2-30` preset, booted by GLaBIOS. Screens seen through the in-app MCP: text 80x25 (16 foreground colours), CGA 4, MCGA 11h (checkerboard and frame), MCGA 13h (256-colour DAC gradient grid, cell 255 white). The machine picture is a fixed 640x400 buffer, so mode 11h (640x480) is scaled vertically; the geometry of the original 480 lines is not shown 1:1. CGA 6 was captured but not inspected.

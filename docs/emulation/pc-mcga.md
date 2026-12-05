# MCGA w IBM PS/2 Model 25 i 30 (T15 etap 1b)

Karta: `McgaAdapter` (`src/Emulation/WpfApp4.Emu.Machines.Pc/McgaAdapter.cs`), w sprzęcie `PcHardware.McgaAdapter` (domyślnie wyłączone; wyklucza EGA, VGA, MDA i Hercules). Mapper: komponent `mcga` płyt `ibm-ps2-25` i `ibm-ps2-30` (rdzeń XT, 8 MHz). Dla płyty AT luka `mcga` zostaje.

Źródło każdego rejestru: IBM PS/2 Model 25 Technical Reference (czerwiec 1987), rozdz. 1 „Video Subsystem” (**TR**, numery stron 1-xx z podręcznika, rysunki „Figure 1-xx”). PDF po `pdftotext` ma „3Dx” zeskanowane jako „30x” (w tekście „hex 308” to 3D8h, „304” to 3D4h) i zniekształca tabele, więc tabele i rysunki (1-37, 1-41, 1-49, 1-50, 1-51) odczytano z obrazów stron. Dokument NIE jest w repozytorium (bitsavers, `PS2_Model_25_Technical_Reference_Jun87.pdf`).

**Tryby rozpoznaje się jak na płycie, nie wymyślonym kodowaniem** (bity 6-7 portu 3D8h z wpf-app nie istnieją):

| Tryb | Rejestry (TR) |
|---|---|
| 13h, 320x200x256, `A0000h` liniowo, 64000 B | indeks 10h bit 0 **i** 3DDh bit 2 (TR 1-50, 1-56; rys. 1-49/1-50: 10h = 19h, 3D8h = 08h, 3DDh = 04h) |
| 11h, 640x480x2, `A0000h` liniowo, 38400 B | indeks 10h bit 1 (TR 1-50; 10h = 1Ah, 3D8h = 18h) |
| 6, 640x200x2, `B8000h` | 3D8h bit 4 (TR 1-54) |
| 4/5, 320x200x4, `B8000h` | 3D8h bit 1 (TR 1-54), kolory wg rys. 1-44 przez 3D9h bit 5 (zestaw) i bit 4 (jaśniejsze) |
| 0-3, tekst 8x16, `B8000h` | pozostałe; 3D8h bit 0 = 80 kolumn, bit 5 = miganie (TR 1-54) |

Rejestry:

- **3D4h/3D5h**: rejestr indeksu (bity 0-5) i 22 rejestry danych (TR 1-45, 1-46). Indeks 10h zapis (rys. 1-37) i odczyt (rys. 1-38) to różne rejestry: odczyt zwraca sygnały liczone z trybu (80x25, 640 PEL, zegar, alfa, podwójne skanowanie, tryb 11h, tryb 13h). Bit 7 indeksu 10h (Inhibit Write) blokuje zapis rejestrów poziomych i pionowych 00h-07h (TR 1-49). Bit 6 indeksu 10h „musi być 0”, jego negacja jest dziewiątym bitem porównań pionowych (TR 1-50). Indeks 01h = 27h po resecie (TR 1-46), 0Ch/0Dh = adres startu ekranu w komórkach. Indeks 11h: bit 7 przełącza odczyt indeksu 12h na Display Sense (TR 1-51, rys. 1-41 na 1-52: 00 zarezerwowane, 01 monochromatyczny, 10 kolorowy, 11 brak ekranu), bit 6 = status IRQ2, bit 5 = -Enable IRQ2, bit 4 = -Clear IRQ2 Latch. Indeks 12h bit 7 (ładowanie generatora znaków) odczytuje się jako 0.
- **3D8h** CGA Mode Control, **3D9h** CGA Border Control (bity 7,6 zarezerwowane; TR 1-54, 1-55), **3DAh** status (bit 0 = -Display Enable, bit 3 = Vertical Sync; TR 1-56), **3DDh** Extended Mode Control (tylko bit 2 jest sterujący; bit 7 = 0: DAC odczytywalny).
- **3C6h-3C9h** (TR 1-57...1-61): maska PEL (FFh po resecie, zapisywalna i odczytywalna, **nie stosowana**: „mask operations are not supported on the Type 8525”, 1-60), 3C7h odczyt = ostatni cykl (00 zapis, 11 odczyt; rys. 1-47), 3C8h adres, 3C9h trzy zapisy/odczyty R-G-B po 6 bitów, auto-inkrementacja (burst). Po resecie 0-15 wg rys. 1-51, reszta zera (BIOS ładuje resztę).
- Pamięć 64 KiB: okno `A0000h`-`AFFFFh` i okno `B8000h`-`BFFFFh` (rys. 1-27 do 1-29, 1-52). Okno `B8000h` to druga połowa tej samej pamięci (offset 8000h); pierwsza połowa to obszar ładowania czcionek `A0000h`-`A7FFFh` (rys. 1-52: bloki czcionek 0-3 pod A0000h, A2000h, A4000h, A6000h). Pamięć jest wspólna: bufor trybu 11h (38400 B) i 13h (64000 B) nachodzi na okno tekstowe.
- Brak portów VGA 3C0h-3C5h, 3CAh-3CFh (MCGA nie ma sekwensera ani kontrolera grafiki/atrybutów).

## Tabele inicjalizacji BIOS-u (rys. 1-49 i 1-50, strony 1-62 i 1-63)

`McgaAdapter.ModeTables` zawiera sześć kolumn rysunków: tryby 0,1 | 2,3 | 4,5 | 6 | 11 | 13. `LoadModeTable(mode)` wpisuje wartości (indeksy oznaczone XX zostają bez zmian), 3D8h, 3D9h, 3DDh i maskę PEL. **Reset ładuje kolumnę trybów 2,3.** TR podaje jako wartość po włączeniu tylko indeks 01h = 27h i maskę FFh; reszta to stan, który zostawia BIOS (patrz „nadal otwarte”).

| Indeks | 0,1 | 2,3 | 4,5 | 6 | 11 | 13 |
|---|---|---|---|---|---|---|
| 00 poziomy total | 30 | 30 | 30 | 30 | 30 | 30 |
| 01 poziome wyświetlane | 27 | 27 | 27 | 27 | 27 | 27 |
| 02 start sync poziomego | 2A | 2A | 2A | 2A | 2A | 2A |
| 03 szerokość sync | 26 | 26 | 26 | 26 | 26 | 26 |
| 04 pionowy total | B0 | B0 | B0 | B0 | FF | B0 |
| 05 korekta pionowa | 0D | 0D | 0D | 0D | 0A | 0D |
| 06 pionowe wyświetlane | 8F | 8F | 8F | 8F | DF | 8F |
| 07 start sync pionowego | 9B | 9B | 9B | 9B | E9 | 9B |
| 09 linie znaku | 07 | 07 | 01 | 01 | 00 | 00 |
| 10 sterowanie trybem | 18 | 18 | 18 | 18 | 1A | 19 |
| 11 przerwanie | 30 | 30 | 30 | 30 | 30 | 30 |
| 12 polaryzacja sync | 46 | 46 | 46 | 46 | 04 | 46 |
| 3D8h | 28 | 29 | 0A | 18 | 18 | 08 |
| 3D9h | 30 | 30 | 30 | 3F | 3F | 30 |
| 3DDh | 00 | 00 | 00 | 00 | 00 | 04 |

(Pełne kolumny, w tym 0A/0B/0E/0F/13/14, są w kodzie i w teście `LoadModeTable_*`.)

## Czas i geometria (rejestry 00h-07h)

TR opisuje rejestry (1-46, 1-47) i podaje wartości (rys. 1-49), ale nie podaje wzorów na liczbę linii ani częstotliwości. Adapter przyjmuje poniższe odczytanie (`McgaTiming`, `McgaAdapter.Timing`):

| Wielkość | Wzór | Dla tabel |
|---|---|---|
| wyświetlane linie | (9. bit \| indeks 06h) + 1 | 8Fh → 400, DFh → 480 |
| linie ramki | (9. bit \| indeks 04h) + indeks 05h + 4 | 449 (tabele 400-liniowe), 525 (tryb 11h) |
| start sync pionowego | (9. bit \| indeks 07h) + 1 | 412, 490 |
| szerokość sync pionowego | górny nibble indeksu 03h linii (0 = 16) | 2 linie |
| kropek na linię | (indeks 00h + 2) x 16 przy 25,175 MHz | 800 → 31,47 kHz |
| wyświetlane kropki linii | (indeks 01h + 1) x 16 | 640 |

9. bit = 100h, gdy bit 6 indeksu 10h = 0 (TR 1-50). Wyniki zgadzają się z tekstem TR: monitor 31,5 kHz (1-38), „525 for 60 Hz” (1-47), 400 linii przy dodatniej, a 480 linii przy ujemnej polaryzacji sync pionowego (1-38; indeks 12h bit 1, tabele: 46h → 400, 04h → 480). Częstotliwość pionowa wychodzi 70,08 Hz (400 linii) i 59,94 Hz (480 linii).

Co jest rozstrzygnięte, a co **dobrane**: stała „+2” w sumie poziomej i „+4” w sumie pionowej to jedyne liczby całkowite, dla których tabele TR dają 31,5 kHz i 525 linii; TR nie podaje ich wprost, więc są wnioskowane z dwóch niezależnych punktów (449/525 mają tę samą stałą), nie przeczytane.

Zachowanie adaptera:

- **Status 3DAh** (bit 0 -Display Enable = 1 poza wyświetlanymi znakami linii, poniżej wyświetlanych linii albo przy 3D8h bit 3 = 0; bit 3 = impuls sync pionowego) liczy położenie wiązki z zegara 4,77 MHz i `Timing`. Faza wiązki względem CPU zaczyna się od zera przy starcie (TR jej nie podaje).
- **Rozmiar obrazu** (`IPcPictureGeometry`, `PictureWidth` = 640, `PictureHeight` = wyświetlane linie: 400 albo 480) wynika z rejestrów, nie z samego trybu.
- **Wyjątek (odstępstwo od sprzętu):** jeśli rejestry dają czas, do którego monitor 31,5 kHz by się nie zsynchronizował (częstotliwość linii poza 30-33 kHz, liczba linii inna niż wynika z polaryzacji sync 12h bit 1 i bit 2 „Enable Sync Outputs”, sync poza ramką), adapter zostaje przy standardowym czasie bieżącego trybu (kolumna 11 albo 2,3). Powód: zastępczy BIOS (GLaBIOS) wpisuje wartości 6845 karty CGA (np. 71h = 13,7 kHz), a prawdziwe MCGA pokazałoby wtedy brak obrazu. `TimingFromRegisters` mówi, które z dwóch obowiązuje.
- **Przerwanie IRQ2** (TR 1-51, 1-71): zatrzask ustawia się na początku powrotu pionowego (koniec wyświetlanych linii), chyba że indeks 11h bit 4 = 0 (zatrzask trzymany w zerze); przerwanie wychodzi na IRQ2 przy bit 5 = 0; bit 6 odczytu = zatrzask ustawiony i przerwanie włączone; zatrzask zostaje, dopóki program go nie skasuje (zapis bit 4 = 0), więc drugiego przerwania bez kasowania nie ma. Kolejność włączania z TR 1-71: skasuj bit 4, skasuj bit 5, ustaw bit 4.

## Obraz w sesji (400 / 480 linii)

Obraz maszyny ma stałą szerokość 640 i wysokość według `PictureHeight`: tryb 11h to **640x480 linii 1:1**, tryby 13h, 4, 5, 6 i tekst to **640x400** (tryby 320x200 podwojone w poziomie i w pionie, jak podwójnie skanowane tryby z rys. 1-22). Karty CGA/MDA/Hercules/EGA zostają przy 640x400; VGA ma ten sam mechanizm (`docs/emulation/pc-vga.md`: 12h 640x480, 10h 640x350). Zmiana rozmiaru idzie istniejącym mechanizmem widoku (`TryCopyPublishedFrame` odtwarza bitmapę, zrzut ekranu i `renderer_capture` zgłaszają rozmiar bieżącego obrazu).

## Pytania otwarte z TR: stan

Rozstrzygnięte (źródło w nawiasie):

1. **Źródło IRQ2 i indeks 11h**: pionowy powrót, początek przerwania = koniec wyświetlanych linii, kolejność włączania i bity 4-6 (TR 1-51, 1-71). Zaimplementowane.
2. **Czas ramki**: tabele 1-49 i 1-50 wraz z rys. 1-38 dają 449 linii/70 Hz i 525 linii/60 Hz, linie wyświetlane 400/480, sync pionowy 412 i 490, szerokość 2 linie. Zaimplementowane (stałe +2/+4 są wnioskiem, patrz wyżej).
3. **Wartości rejestrów po resecie i w trybach**: kolumny rys. 1-49 i 1-50 są w `ModeTables`; reset ładuje tryby 2,3 (poza 01h = 27h i maską FFh TR nie podaje wartości „po włączeniu”).
4. **Tekst 40 kolumn**: tryby 0,1 to 320x400 z komórką 8x16 (rys. 1-22, 1-39); renderer rysuje każdą komórkę dwa razy w siatce 80x25 w obrazie 640 szerokim. To zabieg prezentacji, nie brak sprzętu.
5. **Bit B&W (3D8h bit 2) w trybach 4/5**: nie ma efektu. TR opisuje go tylko dla trybów 6 i 11 (1-54), a tabela rys. 1-50 podaje 0Ah dla trybów 4,5 (bit 2 = 0). Pokryte testem.
6. **Display Sense**: rys. 1-41: 00 zarezerwowane, 01 monochromatyczny, 10 kolorowy, 11 brak ekranu. Adapter zgłasza 10.
7. **Układ pamięci 64 KiB**: rys. 1-52 (bloki czcionek A0000h-A7FFFh, tekst od B8000h) zgodny z implementacją.

Nadal otwarte (z TR nie da się ustalić):

1. **Ładowanie czcionki** (indeks 12h bity 7-4, 13h, 14h): TR podaje wskaźnik bloku (10h/20h/30h → A2000h/A4000h/A6000h, str. 1-53, rys. 1-52 na str. 1-64) i ograniczenia (do 240 znaków na powrót pionowy w 80 kolumnach i 120 w 40, str. 1-72), ale nie układ znaków w bloku: zdanie „znak podwojony to offset w tabeli” zgadza się z 16 liniami po 2 bajty na znak z krokiem 512 B, lecz tego nie opisuje. Rejestry są pamiętane, 12h bit 7 czyta się jako 0, tekst rysuje wbudowany font hosta 8x16 (bez fontu 8x8 trybów graficznych i bez 512 znaków).
2. **Wartości zasilania** rejestrów poza 01h i maską PEL: TR podaje tylko to, co BIOS ładuje w trybie.
3. **Zegar kropki z indeksu 10h bit 4 = 0**: TR mówi „musi być 1”, nie opisuje zera; adapter zawsze liczy 25,175 MHz.
4. **Podział stałych +2/+4**: patrz wyżej (nie ma ich w TR).
5. **Monitor monochromatyczny** (sumowanie kolorów do zielonego, TR 1-38): konfiguracja nie ma wyboru typu ekranu MCGA; renderer zna tylko flagę monochromatyczną całej konfiguracji.
6. **Faza wiązki względem CPU** po resecie i dokładne granice poziomego wygaszania (granica to koniec 40. znaku; sync poziomy start/szerokość z indeksów 02h/03h nie wpływa na status).
7. **Palety 256-kolorowej w trybie 13h**: TR rys. 1-51 podaje tylko adresy 0-15, option ROM ładuje te 16 i zostawia resztę DAC bez zmian (zera po resecie). Domyślna paleta 256 kolorów prawdziwego BIOS-u MCGA nie jest w TR.

## Option ROM MCGA (`tools/mcgabios`)

Autorski kod napisany od nowa (nie ma w nim niczego z poprzedniej iteracji poza zarysem struktury; kodowanie trybów bitami 6-7 portu 3D8h nie istnieje). Źródło `mcgabios.S`, budowa `wsl -e sh tools/mcgabios/build.sh [katalog]` z PowerShella (Git Bash przepisuje ścieżki), domyślnie do `roms/ibm-mcga/mcgabios-8086.bin` (git ignoruje `roms/`; binarki nie commituje się). **GNU as zamiast as86**: bin86 nie ma w WSL i nie będzie; GNU as z `.arch i8086` i `.code16` odrzuca instrukcje spoza 8086, więc ROM jest 8086-owy tak jak `mcgatest`. Wynik: 2048 B, `55 AA 04`, suma wszystkich bajtów 0 mod 256 (ostatni bajt liczy `build.sh`; test `OptionRom_HasTheHeaderAndChecksum_OfAnOptionRom`). Sesja szuka pliku pod `C0000h` (`PcEmulatorSession.McgaOptionRomFile`).

| Wywołanie INT 10h | Zachowanie |
|---|---|
| AH=00h, AL=11h lub 13h (bit 7 = bez czyszczenia) | rejestry kolumny 11 albo 13 z rys. 1-49 i 1-50 (indeksy 00h-07h, 09h, 10h, 11h, 12h, 3D8h, 3D9h, 3DDh) wpisane portami, paleta 0-15 z rys. 1-51, BDA (tryb, kolumny, długość bufora, wiersze, 3D8h, 3D9h, strona, kursory), czyszczenie 64 KiB pamięci |
| AH=00h, AL=0-6 | przed BIOS-em: 3DDh = 0, indeks 10h = 18h, pionowe rejestry tabeli 400 linii (inaczej po 11h/13h zostałby tryb graficzny); potem poprzedni INT 10h; po nim paleta 0-15 i, w trybie 6, 3D8h = 18h (kolumna 6 rys. 1-49; CGA BIOS pisze 1Eh, bit 2 = B&W, foreground byłby szary, zob. TR 1-54) |
| AH=0Fh, AH=0Ch, AH=0Dh | w trybie 11h i 13h: tryb/kolumny/strona; zapis i odczyt piksela (bez XOR, poza ekranem ignorowane); w innych trybach dalej do BIOS-u |
| wszystko inne | poprzedni INT 10h (`jmp far` z `0040:00F0`, obszar ICA w BDA, bo ROM nie ma pamięci zapisywalnej) |

Init (skan ROM-ów GLaBIOS, far call `C000:0003`): ROM zachowuje flagi wywołującego (POST ma przerwania wyłączone, bez STI), ustawia bity 5-4 słowa wyposażenia `0040:0010` na 10b (SW1 z ROM-em mówi „EGA-like” = 00b, a GLaBIOS po skanie ROM-ów kończy beepem 33h, gdy bity są 00b: pusty ekran) i ustawia tryb 3 przez własne INT 10h. Test z prawdziwym GLaBIOS: `RealGlaBios_*` (baner i „Disk Boot Fail” z ROM-em i bez, oraz dyskietka ustawiająca tryb 13h/11h przez INT 10h).

Nie ma: AH=01h-0Bh i 0Eh w trybach graficznych (kursor, przewijanie, znaki), stron, XOR pikseli, AH=10h (DAC) i AH=1Ah, generatora znaków (AH=11h). Testy (`PcMcgaPictureTests.OptionRom_*`): program 8086 w sesji `ibm-ps2-30` ustawia tryb przez INT 10h, rysuje piksele przez AH=0Ch, a test sprawdza obraz 640x400 / 640x480, kolory, odczyt AH=0Dh, AH=0Fh i przekazanie AX=0003h oraz nieznanego AH do poprzedniego INT 10h; bez pliku ROM-u testy nic nie robią (ROM budowany ręcznie). Na żywo w aplikacji NIE sprawdzone: ekrany 6 i 7 `mcgatest` używają tego ROM-u.

## CGA 6 w `mcgatest` był szary (wyjaśnione)

GLaBIOS (kod CGA) wpisuje do 3D8h dla trybu 6 wartość `1Eh`; na MCGA bit 2 to B&W (TR 1-54, rys. 1-42: „palette addresses hex 00 and 07 are the two colors used in modes 6 and 11”), więc pierwszy plan to adres 07h (szary 2Ah), nie kolor z 3D9h (3Fh → adres 0Fh, biały). Adapter jest zgodny z TR, błąd był w testerze: ekran 3 ustawia teraz 3D8h = 18h (kolumna 6 rys. 1-49) po INT 10h. Test `Mode6_AsACgaBiosSetsIt_IsGrey_AndWithTheTableValue18h_UsesTheBorderColour` pilnuje obu zachowań.

## Sesja i testy

- Renderer (`PcFrameRenderer`): tekst MCGA bierze kolory z DAC (nibble atrybutu to adres palety), grafika przez `IPcDacDisplay` (rastry natywne: 320x200, 640x200, 640x480), skala całkowita do obrazu zgłoszonego przez `IPcPictureGeometry`.
- Zapis stanu odmawiany (`PcBus.SaveStateSupported` jest false przy MCGA), jak przy EGA.
- Testy: `McgaAdapterTests` (rejestry, tabele, czas, status 3DAh, IRQ2, Inhibit Write, B&W w trybie 6; z cytatami), `PcMcgaPictureTests` (sesja: 11h 480 linii ze znacznikami w pikselach, 13h i tryb 6 po 400 linii, odpowiedź na rozmiar bufora, przerwanie IRQ2 przez CPU: program 8086 ustawia INT 0Ah i PIC, ok. 70 przerwań na sekundę, po zapisie bitu 5 indeksu 11h żadnego, oraz option ROM), `McgaBootTests` (GLaBIOS do „Disk Boot Fail” przez MCGA; pomijany bez lokalnego ROM-u), mapper `PcHardwareMapperTests`, sesja `PcPs2SessionTests`, pomiar `PcBusTests.Advance_WithMcga_*`.

## Live check with tools/mcgatest

Built with `wsl -e sh tools/mcgatest/build.sh <dir>`, inserted in drive A of the `ibm-ps2-30` preset, booted by GLaBIOS. Screens: text 80x25 (16 foreground colours), CGA 4, CGA 6 (white, 3D8h = 18h), MCGA 11h (checkerboard, frame, geometry markers), MCGA 13h (256-colour DAC gradient grid, cell 255 white), and 6 and 7: modes 11h and 13h through INT 10h of the option ROM (frame, bars, 16 swatches).

- 2026-12-04, before the timing change: text, CGA 4, 11h and 13h seen through the in-app MCP; the machine picture was a fixed 640x400 buffer, so 11h was scaled vertically and the 480 lines were not shown 1:1. CGA 6 was captured but not inspected.
- After the timing change (not yet seen live): the 11h screen programs the TR column "11" (vertical registers, negative sync) and draws markers on lines 0, 239, 479 and columns 0, 319, 639; the picture should be 640x480 with all six markers at the edges and the centre. 13h programs the 400-line column and should be 640x400 (each PEL 2x2).

Live check 2 (2026-12-04, with the local option ROM): mcgatest screen 3 (CGA 6) is white after the 3D8h = 18h fix, screen 6 (INT 10h AX=0011h through the option ROM) is 640x480 with the geometry markers, screen 7 (INT 10h AX=0013h) shows the 16 palette colours at 640x400.


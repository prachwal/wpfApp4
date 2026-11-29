# Commodore PET (2001, 4032, 8032, 8096)

Port z `wpf-app` (`WpfApp.Emu.Machines/Pet`).

## SuperPET SP9000

Płytka nad 8032: drugi procesor MC6809 (`WpfApp4.Emu.Cpu.M6809`), 64 KB RAM w 16 bankach pod `$9000`, ROM-y
Waterloo widoczne tylko dla 6809, ACIA 6551 (`$EFF0`), klucz 6702 (`$EFE0`) oraz rejestry `$EFF8` (procesor, ochrona
zapisu), `$EFFC` (bank) i `$EFFE` (RAM/ROM). Położenie przełącznika na obudowie to parametr `start6809`; potem procesor
przełącza też program przez `$EFF8`.

| Plik w `roms/superpet/` | Rozmiar | CRC32 |
| :--- | ---: | :--- |
| `superpet-waterloo-6809.rom` (A000-E7FF i F000-FFFF) | 24576 | 781D65E4 |
| `characters.901640-01.bin` (drugie 2 KB: ASCII i APL) | 4096 | EE8229C4 |

Strona 6502 używa ROM-ów `pet-8032-*`. Firmware i dyskietki Waterloo mają prawa autorskie i **nie mają opublikowanej
licencji**. Właściciel zezwala wyłącznie na lokalne testy; plików nie wolno dodać do gita ani do artefaktów.
Testy językowe szukają dyskietek w `E:\emulators\personal-004\roms\pet\test-disks\superpet` i bez nich są pomijane.

- W trybie 6809 komórki ekranu to kody ASCII (APL w drugim zestawie), a bit 7 to inwersja, którą Waterloo rysuje
  kursor. Źródło wyłączało inwersję i kody od `$80` brało z zestawu APL.
- MC6809: poprawione względem źródła `LSR`, `ASR` i `ROR`, które zmieniały flagę V (wg instrukcji MC6809 nie ruszają jej;
  wektory MAME w testach tych kodów nie obejmują).
- Reset programowy ACIA zostawia rejestr sterujący (karta R6551); źródło zerowało wszystko.
- Zapis stanu obejmuje oba procesory, banki RAM, rejestry płytki, klucz 6702 i ACIA (w źródle go nie było).
- Klawiatura w Waterloo: wielka litera to Shift. W microAPL (6809 i CA2 w stanie wysokim) obowiązuje układ APL,
  a `AplCharacterSet` zamienia symbole Unicode i ich zwykłe odpowiedniki (`-` `*` `|` `~`) na klawisze i z powrotem
  dla `screenText`. Tabelę odczytano z glifów generatora 901640-01 i z reakcji klawiszy w microAPL. Symboli
  składanych z dwóch znaków (nadpisywanie) nie ma.
- Debugger w trybie 6809 deasembluje (`Disassembler6809`, długości sprawdzone na wektorach MAME).
- Zapis na D64: Waterloo otwiera pliki jak `@0:x,SEQ,W`. W microBASIC `save` zapisuje źródło, a wczytuje je `old`
  (`load` oczekuje pliku PRG).
- RS-232 (ACIA 6551, tylko SuperPET) ma wirtualny kabel z ustawieniami linii (`serial_configure`): `emulator_control` `serial_attach` i panel „Port RS-232”. Sprawdzony z BASIC 4
  w położeniu 6502; użycia portu przez programy Waterloo nie badano.
- Ograniczenia: klucz 6702 odtwarza model z VICE (brak publicznej karty katalogowej).
- Testy źródłowe: przeniesione `SuperPetMachineTests`, `Cpu6809Tests` i `M6809VectorTests` (wektory `neetandev/m6809`,
  MIT-0). Zamiast `LocalWaterloo_ShouldRunMicroBasicAndMicroPascal` (ścieżki z `.tmp-test-out`, pułapki w ROM-ie)
  są `SuperPetRealRomTests`; `Cpu6809AluDemo` należy do T13.

## ROM-y

Tylko lokalnie w ignorowanym przez git `roms/pet/`; nie są częścią repozytorium (prawa należą do ich właścicieli).

| Plik | Rozmiar | CRC32 |
| :--- | ---: | :--- |
| `pet-2001-8-basic.bin` | 8192 | AFF78300 |
| `pet-2001-8-editor.bin` | 2048 | 9E1C5CEA |
| `pet-2001-8-kernal.bin` | 4096 | F0186492 |
| `pet-2001-32-basic.bin` | 8192 | CF35E68B |
| `pet-2001-32-editor.bin` | 2048 | E459AB32 |
| `pet-2001-32-kernal.bin` | 4096 | F02238E2 |
| `pet-4032-basic.bin` | 12288 | 2A940F0A |
| `pet-4032-editor.bin` | 2048 | 3370E359 |
| `pet-4032-kernal.bin` | 4096 | CC5298A1 |
| `pet-8032-basic.bin`, `pet-8096-basic.bin` | 12288 | 2A940F0A |
| `pet-8032-editor.bin`, `pet-8096-editor.bin` | 2048 | 845A44E6 |
| `pet-8032-kernal.bin`, `pet-8096-kernal.bin` | 4096 | CC5298A1 |
| `pet-characters-1.bin` (2001) | 2048 | 54F32F45 |
| `pet-characters-2.bin` (4000/8000) | 2048 | D8408674 |

## Sprzęt i różnice względem źródła

- Obraz to zawsze klatka 640×450: linie podwojone, w modelach 40-kolumnowych także piksele w poziomie, tekst
  wyśrodkowany w pionie. Wysokość wiersza bierze się z R9 CRTC (4032: 8 linii, 8032/8096: 9).
- CA2 układu VIA wybiera zestaw znaków (`POKE 59468,14` małe i wielkie litery, `12` wielkie i grafika). Źródło
  rysowało tylko pierwszy zestaw, więc 8032 startował wielkimi literami.
- Jedno przerwanie na ramkę (CB1 PIA1); 2001 działa w 60 Hz, pozostałe w 50 Hz z EDIT ROM-ami 50 Hz.
  KERNAL w obu przypadkach liczy `TI` 60 razy na sekundę.
- Dźwięk to VIA CB2. Rejestr przesuwny taktowany przez T2 liczy `2 × (N+2)` cykli na bit (karta katalogowa 6522).
- Klawiatura graficzna (2001, 4032) i biznesowa (8032, 8096); pozycje klawiszy pochodzą z tabeli EDIT ROM-u.
  PET nie ma klawiszy funkcyjnych, CTRL ani C=, portu joysticka ani złącza kartridży.
- Stacja 8 na IEEE-488 działa na poziomie protokołu i CBM DOS (nie emuluje procesora stacji): D64 (odczyt i zapis),
  D80 (tylko odczyt), PRG jako dyskietka z jednym plikiem (tylko odczyt). Każdy kanał ma własny plik;
  działają `LOAD`/`SAVE` oraz odczyt, zapis i dopisywanie plików SEQ i USR (`OPEN ...,"X,S,W"`). Zapisywany plik trafia
  na obraz przy `CLOSE`; reset albo wysunięcie dyskietki go porzuca.
  Nazwa trafia na obraz bajt w bajt (PETSCII, dłuższa niż 16 znaków jest przycinana); odrzucane są `*`, `?`, `:`, `=` i $A0. Pliki REL i komendy bezpośrednie bloków nie działają.
  Komendy kanału 15: `I`, `S`, `R`, `V`.
- BASIC 1 (2001-8) nie zapisuje na dyskietkę: po nazwie pliku nie zwalnia ATN i dane idą jako komendy. To zgadza się
  ze znanym błędem IEEE-488 w BASIC 1.0 (stacje wymagały BASIC 2); nie porównywano z prawdziwym sprzętem.
- Poprawione względem źródła przy zapisie: dane `SAVE` nie dopisują się już do nazwy pliku (nazwa lądowała przed
  adresem ładowania), a test dyskowy czyści ekran przed `RUN`, więc może się nie udać.
- Migawka nie obejmuje trwającej transmisji IEEE-488 ani nośników.

## Testy źródłowe

Przeniesione: `PetMachineTests`, `PetCassetteAndUserPortTests`, `PetIeeeBusTests`, `PetD80ImageTests`, `PetCbmDosTests`
(napisane od nowa na wspólny `D64Image`). Testy dyskowe, które w źródle wymagały obrazu z folderu pobranych autora,
tworzą teraz pusty D64.

Nieprzeniesione: `SuperPetMachineTests` (T08); `ChipDemos/Pet*DemoTests` (T13); `CrtcTests` i `Crtc6545VideoTests`
(dotyczą układu CRTC, który w wpfApp4 jest już nowszą wersją używaną przez CPC); `EmulatorPetTests` i `PetDisplayTests`
(UI wpf-app, zastąpione testami modułu); `PetsciiAsciiAdapterTests` (adapter terminala wpf-app).

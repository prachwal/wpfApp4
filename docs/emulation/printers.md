# Emulowane drukarki — Commodore, Epson i Sinclair ZX Printer

Status: **`WpfApp4.Emu.Devices.Printers` przeniesiona z c64print; drukarki IEC Commodore i PET IEEE-488, Centronics Kaypro, CP/M, TRS-80, Amstrad CPC, MSX, Atari SIO i opcjonalna rastrowa ZX Printer są dostępne**. ZX Printer przechodzi testy na oryginalnym ROM-ie 48K; wolny bieg jest przybliżony, a wydruk nie został porównany z urządzeniem fizycznym ani referencyjnym emulatorem.

## Commodore PET i SuperPET

Opcjonalne `printer-mps801` i `printer-mps803` są podłączane jako urządzenie 4 magistrali IEEE-488; BASIC może wysyłać tekst przez `OPEN4,4:PRINT#4,"TEKST":CLOSE4`. Testy z lokalnymi ROM-ami potwierdzają zwykły tekst na PET 4032/8032 oraz SuperPET 6502. Są to profile renderowania przybliżające rodzinę drukarek PET 4022/4023/8023, nie ich dokładne emulacje. Adapter zbiera tekst ze standardowego kanału wtórnego 0; dodatkowe tryby i grafika tych drukarek nie są emulowane. Szczegóły: [plan PET](plans/printers/07-pet.md).

## Atari 800/XL

Opcjonalna drukarka `printer-fx80` korzysta z urządzenia SIO `$40`, polecenia zapisu `W` (`$57`) i statusu `S` (`$53`) przez pułapkę systemową SIOV. Handler OS `P:` wysyła rekordy ATASCII, kończy wiersz `$9B` i dopełnia go spacjami; drukarka raportuje status czterobajtowy `[0, tryb, 6, 0]`. `$4E` oznacza tryb normalny, `$53` boczny; emulacja przyjmuje parametr z AUX2 (handler OS) oraz AUX1 dla bezpośrednich klientów SIO. Wydruk przechodzi przez filtr ATASCII, który zamienia `$9B` na CR/LF.

Gdy drukarka lokalna jest podłączona, przejmuje `$40` przed FujiNet; po jej odłączeniu ramki ponownie trafiają do FujiNet. Zwykła D1: zachowuje dotychczasową obsługę. Testy ROM-u i próba w działającej aplikacji potwierdziły `LPRINT "HI"` i eksport PNG. Obsługiwany jest tekst; ploter 1020, grafika, tryby podwójnej szerokości i własne procedury SIO bez SIOV pozostają poza zakresem. Szczegóły: [plan Atari 800](plans/printers/06-atari800.md), [notatki techniczne Atari](https://bitsavers.trailing-edge.com/pdf/atari/400_800/CO16555_Atari_Home_Computer_Technical_Reference_Notes_1982.pdf#page=181).

## Amstrad CPC

CPC 464/6128 udostępnia opcjonalny port Centronics jako rozszerzenia `printer-fx80` i `printer-fx100`. Firmware `MC PRINT CHAR` (`&BD2B`) przesyła siedem bitów danych przez port z A12=0 i wyzwala znak przejściem bitu 7 z 0 na 1 (sprzęt odwraca `/STROBE`). `MC BUSY PRINTER` (`&BD2E`) odczytuje bit 6 PPI portu B: 1 oznacza zajętość, 0 gotowość. Test lokalnego ROM-u potwierdza, że `PRINT #8,"HI"` emituje `HI` i CR/LF. Zestaw znaków powyżej ASCII nie jest mapowany przez tablicę firmware'u; D7 jest pomijany. Szczegóły protokołu i źródła: [plan CPC](plans/printers/03-amstrad-cpc.md).

## MSX1

MSX1 udostępnia opcjonalne rozszerzenia Centronics `printer-fx80` i `printer-fx100`. Port `91h` przyjmuje pełny bajt danych. Port `90h` bit 1 ma stan 1, gdy drukarka jest zajęta, a bit 0 steruje aktywnym niskim `/STROBE`; firmware zapisuje dane, potem 0, potem `FFh`. `LPRINT "HI"` w lokalnym BIOS-ie VG-8020 BASIC wysyła `HI` i CR/LF. Domyślny profil C-BIOS tylko uruchamia kartridże, więc nie zawiera środowiska BASIC do testu polecenia. Sekwencje graficzne MSX i zgodność innych BIOS-ów są poza zweryfikowanym zakresem. Szczegóły i źródła: [plan MSX](plans/printers/04-msx.md).

## Skąd pochodzi kod

Parsery pochodzą z repozytorium `prachwal/c64print` (licencja MIT, ten sam autor; commit `3907c8e`, 2026-12-01). Przeniesione zostały:

| Z c64print | Tutaj |
|---|---|
| `Mps801` (w `Interpreter.cs`), `Mps803Parser`, `Nl10Parser`, `Fx80Parser` (FX-80 i FX-100), `Plotter1520` | `src/Emulation/WpfApp4.Emu.Devices.Printers` |
| `PrinterSession` (wydruk w kawałkach) | bez zmian |
| testy parserów i sesji | `tests/Emulation/WpfApp4.Emu.Devices.Printers.Tests` oraz przykładowe strumienie bajtów w `Examples/` |

Zmiana: **SkiaSharp zastąpiony własnym rastrem** `PageBitmap` (paleta 8-bitowa: papier, tusz i pisaki plotera) z zapisem PNG. Parsery potrzebowały tylko wypełniania prostokątów, grubych linii przerywanych i pliku PNG, więc aplikacja nie zyskała nowej zależności ani natywnych bibliotek. Plotter nie jest już antyaliasowany, więc jego PNG różni się od oryginału na krawędziach linii.

Nie przeniesiono: wiersza poleceń, eksportu PDF i SVG, formatów wejściowych VICE (`vice-centronics`, `vice-rs232`, `events-json` plotera działa przez `Plotter1520.RenderJson` i `RenderEvents`), serwera modemu (aplikacja ma własny `ModemPeripheral`) i profili pamięci masowej VICE (REU, EasyFlash, IDE64).

## Co jest renderowane

Wydruk powstaje po zakończeniu zadania: `PrinterSession` zbiera bajty, a `Complete()` zwraca strony jako PNG oraz listę diagnostyk (z przesunięciem bajtu). To nie jest podgląd na żywo.

| Profil | Zakres | Uwagi |
|---|---|---|
| MPS-801 | adres wtórny 0 i 7, tryb tekstowy i biznesowy, grafika bitowa `CHR$(8)` z powtórzeniami `CHR$(26)`, pozycjonowanie `CHR$(16)` i `ESC CHR$(16)`, odwrócenie, cudzysłów | kroje znaków to własne przybliżenia 5×7, nie ROM drukarki |
| MPS-803 | podzbiór z instrukcji: 80 kolumn tekstu (6 lub 8 LPI), 480 kolumn grafiki, tryby lokalne | instrukcja jest niespójna co do odstępu w grafice (9 LPI w tekście, 7/72 cala w dodatku A); przyjęto dodatek A |
| Star NL-10 z kartridżem Commodore | podzbiór wyprowadzony z VICE: grafika 7-pinowa, `ESC K/L/Y/Z`, tryby CBM i ASCII | **niezweryfikowany**: instrukcji kartridża nie ma; nie wnioskuj z niego o ogólnej zgodności ESC/P |
| Epson FX-80 i FX-100 | znaki sterujące, rozmiary i style znaków, tabulatory, margines, długość formularza, grafika `ESC K/L/Y/Z/*/^`, własne znaki w RAM, zestawy krajowe | brak ROM-u znaków: `ESC :` kopiuje przybliżenie |
| Commodore 1520 | adresy wtórne 0–7: tekst, ruch i rysowanie, cztery pisaki, rotacja, kreskowanie, reset | czcionka z kresek to przybliżenie; papier obcięty do 96 mm |

Nieznana sekwencja `ESC` o nieznanej długości kończy parsowanie z błędem, bo nie da się bezpiecznie odzyskać synchronizacji. Tryb `Strict` przerywa już na pierwszym błędzie.

## Drukarka na magistrali IEC (C64, VIC-20, Plus/4)

## Wspólna architektura przechwytywania i panelu

`PrintCapture` jest wspólnym, ograniczonym do 4 MiB buforem bajtów. `IecPrinter` i `KayproParallelPrinter` używają tego samego bufora, a IEC zachowuje osobny strumień zdarzeń per adres wtórny dla plotera 1520. `PrinterHost` łączy bufor, profil i filtr wejściowy z delegatami podłączania urządzenia, nie znając magistrali konkretnej maszyny. Sesja nadal odpowiada za fizyczne podłączenie i jego odtwarzanie po przebudowie.

Filtr jest cechą komputera, nie profilu drukarki: `IdentityFilter` zachowuje bajty, `LineEndingFilter` normalizuje CR do CR/LF z obsługą granicy porcji, a `AtasciiFilter` tłumaczy znaki sterujące ATASCII. `RawPrintout` i eksport `.prn` zachowują oryginalne bajty przed filtrem; filtr działa tylko przy renderowaniu.

`PrinterPanelViewModel` i kontrolka `PrinterCard` zapewniają wspólne sterowanie wyborem, statusem, zapisem i czyszczeniem. `RasterMachineView` może wyświetlić ten panel przy monitorze na maszynach korzystających ze wspólnego widoku rastrowego. Wspólna funkcja modeli widoku buduje rozszerzenia `printer-*`; nazwy profili pochodzą z `PrinterProfiles`, a opis MCP pobiera identyfikatory IEC z tej samej listy profili.

`IecPrinter` jest urządzeniem `ICbmIecDevice` obok stacji 1541 (urządzenie 8). Jest podłączona w C64, VIC-20 i wszystkich modelach Plus/4, C16 i C116. VIC-20 i Plus/4 używają wspólnej sesji `CbmEmulatorSession` (jeden kod: `CbmEmulatorSession.Printer.cs`), C64 ma własną sesję. Słucha tylko: zapamiętuje bajty każdego kanału (nazwa wysłana przez `OPEN` nie jest wydrukiem), a `Render()` składa z nich strony. Zadanie jest renderowane od nowa przy każdym zapisie, więc parsery zostają bez zmian, a w czasie drukowania nic nie kosztuje.

| Profil | Numer urządzenia | Papier |
|---|---|---|
| `mps801`, `mps803`, `nl10`, `fx80` | 4 | A4 |
| `fx100` | 4 | szeroki fan-fold (381 mm) |
| `1520` (ploter) | 6 | A4, pas 96 mm |

Użycie w BASIC-u: `OPEN4,4` (adres wtórny 7 = tryb biznesowy: `OPEN4,4,7`), `PRINT#4,"TEKST"`, `CLOSE4`. Ploter: `OPEN6,6,1`, `PRINT#6,"D40,-40"`.

- **Interfejs:** panel „Drukarka (IEC)” w widoku C64, VIC-20 i Plus/4: wybór drukarki, licznik bajtów, „Zapisz wydruk…” (strony PNG `nazwa-0001.png`…) i „Nowa kartka”.
- **MCP:** rozszerzenia `printer-mps801`, `printer-mps803`, `printer-nl10`, `printer-fx80`, `printer-fx100`, `printer-1520` w `set_expansion` (po jednym naraz, bez resetu maszyny); stan w polu `printer`; akcje `printer_save` (`filePath` to nazwa bazowa) i `printer_clear`. Drukarka jest zapamiętywana razem z kafelkiem maszyny (`IEmulatorCopyExpansions`) i podłączana ponownie po przebudowie maszyny.
- **Limit zadania:** 4 MiB; reszta jest odrzucana, a status ma `overflowed`.

Ograniczenia:

- Tryb **Exact 1541** prowadzi magistralę linia po linii i nie ma urządzeń bajtowych, więc drukarka jest w nim niedostępna (rozszerzenie ma `available: false`, a `Reconfigure` do tego trybu z drukarką jest odrzucane).
- **PET** nie ma drukarki: jego napęd jest na magistrali IEEE-488, nie na IEC. Rozszerzenia `printer-*` nie ma w jego liście.
- VIC-20 i Plus/4 nie mają trybu Exact 1541, więc ograniczenie z poprzedniego punktu dotyczy tylko C64.
- VIC-20 i Plus/4 sprawdzono testami na prawdziwych KERNAL-ach (`OPEN4,4:PRINT#4,"HI":CLOSE4` daje 3 bajty; testy zależą od lokalnych ROM-ów) oraz w działającej aplikacji (strony PNG z MPS-801 na VIC-20 i z FX-80 na Plus/4).
- Zapis stanu maszyny nie obejmuje drukarki ani wydruku.
- Drukarka nie odpowiada na kanał stanu (nie ma `TryRead`): programy, które czytają jej status, nie dostaną odpowiedzi.
- Epson FX-80/FX-100 podłączony do IEC działa tu jak drukarka z interfejsem Commodore, który przekazuje bajty bez zmian; to uproszczenie, a nie model interfejsu.

## Drukarka w Kaypro

## Drukarka w CP/M-lite

Opcjonalne rozszerzenia `printer-fx80` i `printer-fx100` podłączają drukarkę Centronics do BDOS. Funkcja BDOS 5 wysyła bajt z rejestru E na urządzenie listujące `LST:`; funkcja 4 (Punch Output) pozostaje niepodłączona. `Ctrl+P` przełącza echo standardowego wejścia/wyjścia konsoli na drukarkę, więc wyjście BDOS 2 i 9 oraz znaki odbite przez BDOS 1 i 10 trafiają także na `LST:`. Bez wybranej drukarki bajty są odrzucane, a zachowanie dotychczasowych programów nie zmienia się. Bezpośrednie I/O BDOS 6 omija echo.

Drukarkę obsługuje wspólny `PrinterHost`; funkcja listująca BDOS przekazuje mu bajty z programu. Podłączenie i wydruk są poza pamięcią maszyny, dlatego reset, zmiana profilu procesora i wczytanie stanu nie odłączają drukarki ani nie cofają papieru. Stan CP/M v2 zapisuje przełącznik `Ctrl+P`; starszy stan v1 wczytuje się z echem wyłączonym. Panel wyboru, status, podgląd i zapis stron PNG używają wspólnej kontrolki przy terminalu.

Ograniczenia: implementacja CP/M-lite nie ma BIOS-u ani przekierowania IOBYTE dla LST:. Programy wywołujące własny BIOS, a nie BDOS 5, nie trafią do drukarki. Testy używają małych programów `.COM`, bo w `roms/cpm/` nie ma systemu CP/M ani narzędzia `PIP`.

Protokół BDOS 5 (funkcja, rejestr C, znak w E) opisuje [Digital Research, CP/M 2 User's Guide, §8](https://bitsavers.trailing-edge.com/pdf/xerox/820/9R80240_820_Information_Processor_CPM_2.2_Manual_Aug81.pdf#page=69); [CP/M 2.2 System Interface, §5](https://www.gaby.de/cpm/manuals/archive/cpm22htm/ch5.htm) opisuje echo drukarki dla podstawowych funkcji konsoli oraz pominięcie go przez BDOS 6.

## Drukarka w TRS-80 Model I

W Level II BASIC 1.3, `LPRINT` i `LLIST` wysyłają znaki do pamięciowego rejestru `$37E8`; drukarka należy do Expansion Interface, który emuluje parallel port. FX-80 i FX-100 są dostępne jako rozszerzenia `printer-fx80` i `printer-fx100`, gdy EI jest podłączony. `PrinterHost` zachowuje profil i zadanie podczas przebudowy maszyny. Wyłączenie EI usuwa port i ukrywa status drukarki; po ponownym podłączeniu zachowane zadanie i profil wracają. Surowe dane zawierają CR z ROM-u, a `LineEndingFilter` dodaje LF przy renderowaniu.

Zdeasemblowane rutyny z lokalnego ROM-u Level II 1.3 (`roms/trs80-model-1/trs80-level2.rom`): wejście wyjścia drukarki `$058D`; zapis bajtu `$37E8` pod `$05BB`; CR oraz kontrola długości linii `$05BE-$05D0`; odczyt stanu `$05D1`, `AND $F0` pod `$05D4`, gotowość `$30` pod `$05D6`; ROM czeka przez pętlę `$05A6`/`$05B5` aż status będzie gotowy. Dla `LPRINT "HI"` test na prawdziwym ROM-ie potwierdza surowe bajty `48 49 0D` (bez LF). `$05AB` wysyła LF jedynie w osobnej ścieżce sterującej `$0C`.

- **Interfejs:** wspólna karta drukarki pokazuje status i strony; `printer_save` eksportuje PNG, `printer_clear` czyści zadanie, surowe dane można pobrać z `RawPrintout`.
- **Ograniczenia:** brak podglądu/drukowania grafiki blokowej TRS-80 (bajty 128–191); sprawdzony został `LPRINT` na ROM-ie 1.3, a nie każdy program i odmiana EI.

Źródła: [Computer History Museum, TRS-80 assembly language, rozdział o LPADDR `$37E8` i LPSTAT](https://archive.computerhistory.org/resources/access/text/2019/12/102794072-05-01-acc.pdf#page=130); [TRS-80 Expansion Interface — parallel printer port](https://www.trs-80.org/radio-shack-expansion-interface.html); [Level II BASIC reference — LPRINT](https://www.trs-80.com/sub-reference-level-2-basic.htm).

Kaypro II i 4 mają port równoległy Centronics: bajt trafia na port 08h, strob to impuls bitu 4 portu systemowego 1Ch, a gotowość drukarki odczytuje się z bitu 3 tego portu (tak robią rutyny LIST oryginalnego ROM-u 81-149C: `BIT 3,A` w `$05EC`, `SET 4,A` i `RES 4,A` w `$05FC`–`$0602`). Drukarka jest w sesji zawsze „podłączona”: `KayproParallelPrinter.Capturing` trzyma bajty w pamięci (limit 4 MiB, powyżej status ma `overflowed`), więc program CP/M, który drukuje (na przykład z włączonym `Ctrl+P`), nie czeka na zajętą drukarkę. Wcześniej bez ścieżki pliku drukarka była stale zajęta, a jedyny sposób odbioru bajtów (`SetOutputPath`) nie był nigdzie udostępniony.

- **Interfejs:** w widoku Kaypro licznik bajtów, „Zapisz wydruk…” (strony PNG) i „Nowa kartka”.
- **MCP:** `printer_save` i `printer_clear`, stan w polu `printer` (`deviceNumber` jest `null`: port równoległy nie ma adresu).
- **Plik wyjściowy:** przycisk „Plik drukarki…” w panelu (okno przez `FileDialogs`) albo MCP `printer_file_attach` (`filePath`) i `printer_file_detach`; wynik w polu `printerFile`. Bajty są dopisywane do pliku w trakcie drukowania; istniejący plik zostaje, nigdy nie jest obcinany ani nadpisywany. Plik, którego nie da się otworzyć, zgłasza błąd i nie zmienia ustawienia.
- **Profil:** zawsze Epson FX-80, bo z nim sprzedawano Kaypro; to założenie, nie pomiar. Kody innych drukarek (na przykład IBM lub Diablo) wydrukują się jako zwykły tekst z błędami nieznanych sekwencji `ESC`.
- **Poprawka magistrali:** przed tą zmianą emulator brał za strob bit 3, za gotowość bit 6, a za silnik napędu bit 4. ROM używa bitu 5 jako silnika (niski = włączony), bitu 6 jako dzwonka, bitu 3 jako gotowości drukarki i bitu 4 jako strobu, więc program drukujący (PIP, Ctrl+P) nigdy nie dostawał gotowej drukarki. Odczyt bitu 6 zwraca teraz stan dzwonka, a nie flagę drukarki.
- **Ograniczenia:** zapis stanu maszyny nie obejmuje wydruku; zmiana modelu (profilu) rozpoczyna nową kartkę. Strob liczy się na zboczu narastającym, po ustawieniu danych na porcie 08h.

## Sinclair ZX Printer

ZX Printer jest opcjonalnym rozszerzeniem `zxprinter` na 16K, 48K i Spectrum+. Jest to drukarka rastrowa: ROM sam wysyła punkty przez port `FBh`, a nie tekst do interpretera. Port sprzętowo dekoduje A2=0 i ignoruje pozostałe linie adresowe. D6 wejścia oznacza obecność (0 = podłączona), D0 zatrzaskuje impuls enkodera, D7 sygnał styku papieru; wyjściowe D2 steruje silnikiem, D1 wolnym biegiem, D7 zasilaniem rylca. Każdy zapis kasuje zatrzaśnięte sygnały wejściowe.

- **Czas i raster:** 256 punktów na wiersz; 48K ROM `LPRINT "HI"` daje 8 wierszy glifów zgodnych z fontem w ROM-ie; `COPY` daje 176 pełnych wierszy ekranowych, po czym ROM pozostawia do 255 punktów rozpoczętego wiersza. Pełna prędkość używa około 210 T-stanów na impuls (około 60 µs przy 3,5 MHz). Kontakt papieru modelowany jest jako 32 ms z 48 ms obrotu. Tempo wolnego biegu podwojono jako przybliżenie, bo instrukcja podaje jego stan, ale nie prędkość. Dekodowanie A2=0 obejmuje też aliasy portów; przy kolizji z ULA jej odczyt jest łączony z odczytem drukarki, a zapis trafia do obu urządzeń.
- **Strona:** co 528 punktowych wierszy (66 wierszy tekstu) powstaje strona 256×528 punktów. Ostatnia strona może być krótsza. Podgląd pokazuje szary papier termiczny z ciemnymi punktami.
- **Eksport i MCP:** karta „Wydruk” działa jak w pozostałych maszynach. `printer_save` zapisuje strony PNG; w podglądzie można też zapisać PDF albo surowy raster PBM (`.pbm`). Pole statusu `printer.status.countUnit` ma wartość `dots`; `bytesReceived` zawiera liczbę punktów dla wspólnego kontraktu podglądu.
- **Stan:** reset lub wczytanie stanu zatrzymuje silnik i porzuca niepełny wiersz; zapis stanu nie zawiera drukarki ani wydruku. Ukończone wiersze pozostają na rolce w czasie bieżącej sesji.
- **Ograniczenia:** współpraca z ROM-ami 128K, +2, +2A/+3, Pentagon i Timex nie została potwierdzona, więc rozszerzenie jest dla nich niedostępne. Wolny bieg jest przybliżony; nie porównano wyjścia z fizyczną drukarką ani referencyjnym emulatorem.

## Podgląd wydruku

Gdy do komputera jest podłączona drukarka, obok monitora pojawia się karta **Wydruk** (pasek „Monitor | Wydruk” nad ekranem). W Kaypro jest ona zawsze, bo jego drukarka jest zawsze podłączona; w PET-ie i maszynach bez drukarki nie ma jej wcale. Karta jest w widokach C64, VIC-20, Plus/4 i Kaypro.

- **Strony:** podgląd pokazuje jedną stronę na raz, z przyciskami ◀ ▶ i napisem „Strona n z m”. Strony są rysowane od nowa tylko wtedy, gdy karta jest otwarta i zadanie się zmieniło (liczba bajtów lub drukarka), w tle, więc emulacja nie zwalnia.
- **Powiększenie:** „Cała strona”, „Szerokość strony”, 100% oraz − i + (25%, 50%, 75%, 100%, 125%, 150%, 200%, 300%, 400%); większą stronę przewija się suwakami. 100% to jeden piksel strony na jeden piksel ekranu.
- **Pełny ekran:** przycisk „Pełny ekran” otwiera okno bez ramki na cały ekran z tym samym podglądem; zamyka je Esc, F11 lub „Zamknij (Esc)”. Okno dzieli stan (stronę, powiększenie) z kartą.
- **Eksport:** „Eksportuj…” zapisuje całe zadanie: strony PNG (`nazwa-0001.png`…), jeden PDF (strona o rozmiarze papieru) albo surowe dane urządzenia (`.prn` dla drukarek bajtowych, `.pbm` dla ZX Printera); format wybiera rozszerzenie. PDF osadza skompresowane piksele PNG bez zmian w przestrzeni indeksowanej, więc jest mniej więcej tak duży jak PNG. Sprawdzony w czytniku PDF Windows (`Windows.Data.Pdf`) i testem struktury (tablica `xref`).
- **Automatyzacja:** identyfikatory `MachineMonitorTab`, `MachinePrintoutTab`, `PrintoutPageImage`, `PrintoutPageText`, `PrintoutZoomText`, `PrintoutExportButton`, `PrintoutFullScreenButton`, `PrintoutStatusText`; stan zadania i zapis stron jest też w MCP (`printer`, `printer_save`).

Ograniczenia: podgląd jest migawką całego zadania (nie przewija się razem z drukowaniem), pokazuje papier jako białą kartkę bez perforacji i marginesów fizycznych, a eksport PDF nie ma tekstu do zaznaczania (strona jest obrazem). Tryb pełnoekranowy to okno maksymalizowane bez ramki, nie wyłączny tryb ekranu, więc pasek zadań może zostać widoczny.

## Czego nie wiemy

- Żaden parser nie był porównany z prawdziwą drukarką ani z wydrukiem referencyjnym z VICE. Testy są autorskie i ustalają tylko brak regresji.
- Znaki to przybliżenia; nie ma w repozytorium ROM-ów drukarek ani ich czcionek i nie wolno ich dodawać bez sprawdzenia prawa do rozpowszechniania.
- Surowy zapis nie zachowuje zmian adresu wtórnego IEC. Przy podłączeniu do maszyny adres wtórny jest znany, więc ten problem dotyczy tylko plików.

## Źródła

Szczegóły (sumy kontrolne dokumentów, przypięty commit VICE, rozbieżności w instrukcjach, dane wzorcowe testów) są w [printers-evidence.md](printers-evidence.md).

Instrukcje i dokumentacja, które posłużyły do implementacji (nie kopiujemy ich treści):

1. Commodore MPS-801 Printer User's Manual — <https://project64.c64.org/Hardware/Peripherals/mps801.txt>
2. Epson FX-80 User's Manual — <https://files.support.epson.com/pdf/fx80__/fx80__u1.pdf>
3. Commodore MPS-803 Printer User's Guide — <https://www.zimmers.net/anonftp/pub/cbm/manuals/printers/MPS-803_Printer_Users_Guide.pdf>
4. Commodore 1520 Printer/Plotter User's Manual — <https://www.zimmers.net/anonftp/pub/cbm/manuals/printers/CBM-1520-PrinterPlotter-Manual.pdf>
5. Star NL-10 Users Manual — <https://archive.org/details/smnl10um>
6. Sterowniki drukarek VICE (`drv-mps803.c`, `drv-nl10.c`, `drv-1520.c`) — tylko jako odniesienie do zachowania; VICE jest na licencji GPL-2.0-or-later, **żaden kod, ROM ani czcionka nie zostały skopiowane**.

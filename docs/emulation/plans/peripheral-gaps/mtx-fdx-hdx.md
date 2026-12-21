# MTX — FDX i HDX

## Stan

Dodano kontroler FDCX1 z DMA, mapę portów FDX i kartę obrazu 80-kolumnowego w sesji MTX512 i MCP. Zimny start CP/M potwierdzono dla Type 07 przez monitor oraz dla Type 03 automatycznie. Sprawdzono trwałość zapisu Type 07. Opcjonalny transport SASI obsługuje lokalne obrazy blokowe. Zgodność z oryginalnym CP/M HDX oraz dokładne czasowanie READY pozostają otwarte. [Diagnostyka HDX](mtx-hdx-diagnostics.md) obejmuje analizę BIOS-u i syntetyczne wektory SASI.

## Zakres

FDX i HDX wymagają Communications Board. SDX na 0x10–0x14 jest osobnym rozwiązaniem.

Karta komunikacyjna jest domyślnie podłączona. Jej odłączenie wyłącza oba kanały szeregowe i uniemożliwia podłączenie FDX. MCP i testy magistrali potwierdzają przełączanie karty oraz zależność FDX.

## Ustalenia

Specyfikacja opisuje osobną płytę FDX z WD1791 i kontrolerem DMA oraz do czterech napędów. MEMU w `src/memu/memu.c` oznacza porty 0x40–0x47 jako nieobsługiwany „SJM's FDX FDC”. Wsparcie `-fdxb` w `cpm.c` łata procedury CP/M i nie emuluje kontrolera.

W `FORMAT.COM` z `FDX54SYS.zip` ścieżka typów `2x` i `3x` odczytuje stan z `20h`. Bity 7 i 4 odpowiadają `BSY` i `REQ`, a maska `68h` rozróżnia fazy polecenia `20h`, statusu `28h` i komunikatu `68h`. Zapis `40h` do `22h` wybiera cel, a po `BSY` program zapisuje `00h`. Port `24h` służy do wyboru celu i wymiany bajtów. Formatter wysyła sześciobajtowe polecenia, a bit 1 statusu sygnalizuje błąd. Potwierdzono polecenia `00h`, `04h` i `06h`. Dostępne pliki nie zawierają sterownika odczytu i zapisu HDX dla CP/M. Do ich weryfikacji potrzebny jest ROM lub sterownik HDX albo ślad wymiany z rzeczywistym urządzeniem.

Transport lokalny obsługuje `TEST UNIT READY`, `READ(6)` i `WRITE(6)` według instrukcji Xebec S1410. Przyjęto bloki 256 B i adresowanie liniowe. Geometria oryginalnego HDX pozostaje nieznana. Polecenia formatowania zwracają błąd. W MCP po podłączeniu FDX można użyć `harddisk_insert` i `harddisk_eject`. Zmiany zapisywane są przy odłączeniu obrazu.

Instrukcja techniczna FDX opisuje domyślną bazę `40h`. Porty 40–43 zapisują rejestry FD1791, 44 udostępnia status i sterowanie, 46–47 zapisują adres DMA. Port 45 jest opisany jako zmiana wyboru napędu, bez dalszej specyfikacji. Wbrew komentarzowi MAME wybór napędu jest w bitach 0–2 portu 44. Bity 3–7 sterują gęstością, trybem napędu, DMA, zapisem i stroną. Status zawiera ustawienia napędu, INT, DRQ i READY. Baza jest ustawiana sprzętowo przez zworki.

## Pliki i implementacja

Obszar zmian: MtxBus.cs; Modules.Mtx.

[Katalog MEMU](https://github.com/Memotech-Bill/MEMU/tree/main/run_time/roms) zawiera `boot-type07.rom` i `sdx-type07.rom` po 8192 B. Kod MEMU rozróżnia obsługę SDX i FDXB. Samo podobieństwo rozmiaru nie identyfikuje obrazu jako bootstrapu FDX. Licencja Unlicense w README obejmuje kod MEMU; licencja tych ROM-ów wymaga osobnego potwierdzenia.

Manual serwisowy MTX opisuje magistralę dyskową Communications Board dla FDX/HDX. SDX używa portów 0x10–0x14, a FDX portów 0x40–0x47.

Odczyt rejestrów WD1791 pod 0x40–0x43 obejmuje status, ścieżkę, sektor i dane. Test Z80 odczytuje sektor przez DRQ bez DMA oraz sprawdza osobno rejestry ścieżki i sektora.

Testy odtwarzają również stan odczytu i zapisu przez DRQ po przesłaniu 17 bajtów sektora.

`python scripts/check-mtx-fdx-mcp.py` wykonuje odczyt i zapis przez DRQ w uruchomionej aplikacji oraz sprawdza zapisane bajty. Skrypt tworzy diagnostyczny ROM wyłącznie wtedy, gdy nie istnieje `fdx.rom`.

[FUZIX](https://github.com/EtchedPixels/FUZIX/blob/master/Kernel/platform/platform-mtx/README) wymienia kontroler FDX SASI/DMA jako nieobsługiwany. Jego sterownik IDE/PPIDE dotyczy innych adapterów i nie potwierdza protokołu HDX.

- [x] Potwierdzić porty i fazy poleceń formatera HDX w oryginalnym `FORMAT.COM`.
- [x] Udostępnić osobne mapowanie FDX, bootstrap i lokalny `roms/mtx/fdx.rom` (8 KiB) w sesji. Magistrala rozdziela FDX i SDX, test CPU sprawdza DMA oraz odtworzenie transferu. Instrukcja FDX, s. 3–4, opisuje początkowe okno 0000–7FFF i kopię bootstrapu w F000.
- [x] Odtworzyć transfer FDX podczas odczytu i zapisu przez DRQ oraz podczas DMA.
- [x] Potwierdzić zimny start FDX z niezmienionym ROM-em przez wybór Type 07 w monitorze.
- [x] Potwierdzić automatyczny zimny start Type 03 z napędem DS/ST.
- [x] Potwierdzić zapis CP/M, zapis IMD, ponowne montowanie i zgodność zawartości Type 07.
- [x] Odtworzyć przybliżony powrót RY5 po OUT45 na zboczu INDEX i sprawdzić migawki oraz rozruch CP/M.
- [ ] Potwierdzić dokładne czasowanie READY pomiarem układu E2/E3.

## Odbiór

- [x] Rozruch CP/M FDX bez modyfikacji ROM-u przez monitor Type 07 i automatycznie z Type 03.
- [x] Zapis pliku CP/M i odczyt po zapisaniu obrazu, ponownym montowaniu i rozruchu.
- [x] Sprawdzić odczyt i zapis lokalnego transportu SASI na blokach 256 B.
- [ ] Potwierdzić odczyt, zapis i formatowanie z oryginalnym oprogramowaniem HDX.

Testy lokalne obejmują syntetyczny bootstrap, DMA i odtworzenie transferu. MCP potwierdza podłączenie FDX, cztery napędy oraz wykonanie diagnostycznego ROM-u. Rozruch CP/M z oryginalnym ROM-em potwierdzono w konfiguracji diagnostycznej opisanej poniżej.

Ślad FDX01 i FDX02 wykazał, że po skopiowaniu kodu do RAM-u ROM zapisuje `0` do portu `00h`. Magistrala zwalnia teraz okno FDX również dla tej wartości. Test MCP potwierdził przejście do kodu RAM i poleceń kontrolera.

Pierwsze testy FDX01 i FDX02 zatrzymywały się przy sprawdzaniu READY. Diagnostyczne ustawienie flagi wyboru interfejsu w RAM pozwoliło dojść do odczytu sektorów. Późniejsze testy z niezmienionym ROM-em potwierdziły rozruch opisany powyżej. Obraz Dave07 jest konwersją Type 07, a `FDX54SYS.zip` zawiera pliki CP/M i źródła BIOS-u.

Ślad ujawnił też próbę odczytu sektora poza zakresem obrazu IMD. Kontroler zgłasza teraz `Record Not Found`. Test regresji sprawdza ten przypadek.

## Historia diagnostyki rozruchu

ROM E435 startuje z typem 03. Obraz Type 07 ma 80 cylindrów. Podwójne krokowanie opisuje fizyczny napęd, a ROM dobiera liczbę kroków do typu dysku i konfiguracji napędu.

Tymczasowa kopia E435 z typem 07 i odwróconym skokiem READY uruchomiła CP/M z `Dave07Sys.imd`. Ślad wywołań BDOS potwierdził prompt `A>` oraz wynik `DIR` zawierający pliki systemowe. MCP potwierdził prompt i wynik `DIR` w konsoli 80-kolumnowej. Oba oryginalne ROM-y pozostały bez zmian.

Karta 80-kolumnowa obsługuje porty `30h–33h` i `38h–39h`, pamięć znaków i atrybutów, początek obrazu oraz pozycję kursora. Zestaw znaków jest przybliżony. Miganie, tryb graficzny i pełna zgodność z układem 6845 pozostają do sprawdzenia. Po podłączeniu FDX aplikacja wyświetla konsolę 80-kolumnową.

Przed korektą READY oryginalny E435 z `Dave07Sys.imd` i ustawieniami `EightInch=true, DoubleTrack=false` docierał do BIOS-u CP/M i programu `CONFIG B:07`. Po wysłaniu Enter ciepły start kończył się błędem odczytu. Obraz Type 07 pochodzi z dysku 5,25″ o 80 ścieżkach, więc ustawienie 8″ służyło wyłącznie diagnozie.

Schemat FDC1 prowadzi RY5 do D6 i RY8 do D7. Linie są aktywne nisko. Przy braku gotowego napędu model zwraca `C0h`, przy gotowym 5,25″ zwraca `80h`, a przy gotowym 8″ `40h`. E435 pod `FE8B` rozpoznaje `C0h` jako stan oczekiwania, a pod `FE51` sprawdza D7 dla typu 07.

Test MCP z niezmienionym E435 i `Dave07Sys.imd` potwierdził zimny start przez `BB07`, pełny wynik `DIR`, wykonanie `STAT` i powrót do `A>`. Napęd przez cały test miał ustawienia 5,25″ DS/DT. Automatyczny start z tym obrazem zgłasza `Bad Sector` po `Boot B03`.

Automatyczny start Type 03 z napędem 5,25″ DS/ST potwierdzono na lokalnym obrazie `roms/mtx/fdx-type03-hxc.imd`. E435 wyświetlił `Boot B03`, CP/M wykonał `DIR` i `STAT`, po czym wrócił do `A>`. Obraz powstał z [archiwum HxC](http://www.primrosebank.net/computers/mtx/projects/hxc/SDHxCFE_Memotech_Type03_Boot.zip). Konwerter sprawdza CRC sektorów, wybiera pełne ścieżki HFE i uzupełnia brakujące puste ścieżki bajtem `E5h`. Obraz służy do lokalnego testowania.

`python scripts/convert-mtx-type03-hxc.py <archiwum.zip> <nowy.imd>` odtwarza konwersję zweryfikowanego archiwum. `python scripts/check-mtx-fdx-original-mcp.py --disk roms/mtx/fdx-type03-hxc.imd --single-track` sprawdza automatyczny start.

Opcja `--check-persistence` dla Dave07 z `--monitor-type 07` kopiuje `CPMGEN.SUB` przez PIP, zapisuje obraz, ponownie go montuje i sprawdza zawartość pliku po rozruchu. Oryginał pozostaje bez zmian.

`python scripts/check-mtx-fdx-original-mcp.py --disk <plik.imd lub zip> --monitor-type 07` sprawdza zimny start, `DIR` i powrót z `STAT`. Opcjonalne `--rom` wskazuje lokalny ROM 8 KiB. Skrypt zachowuje i przywraca ROM w katalogu wynikowym. Przy wyborze monitora ponawia próbę, jeśli emulator pominie naciśnięcie Enter podczas startu.

Schemat FDC1 pokazuje osobne sygnały `RY5` i `RY8` oraz wejścia przełączników konfiguracji napędu. `OUT 45h` kasuje gotowość 5,25″ przez E2/E3, bez zmiany wyboru w `44h` i bez kasowania `RY8`. Model przywraca RY5 na następnym nominalnym zboczu INDEX przy obecnym nośniku. Okres 200 ms wynika z nominalnych 300 obr./min w [instrukcji QumeTrak 142](https://www.lo-tech.co.uk/downloads/manuals/qume/QumeTrak-142-floppy-drive.pdf#page=8). Model nie odwzorowuje szerokości impulsów E2, zaniku indeksu ani rozpędzania silnika. Dokładna chwila wymaga pomiaru INDEX, E2 Q i RY5 na płytce. Schemat zawiera ręczną poprawkę wartości C4. [Generator i analizator zboczy](mtx-fdx-ready-timing.md) porównują model z C# i przyjmują ślad sprzętowy.

### Weryfikacja FDX i HDX z #48

- **FDX READY — przybliżony.** Testy obejmują OUT45, zbocze INDEX, wybór napędu, reset i odtworzenie fazy. MCP potwierdził rozruch E435, DIR i STAT dla Type 03 i 07 oraz zapis PIP i odczyt po ponownym montowaniu Type 07. Pomiar Release 5 mln bezczynnych wywołań Advance, bez kompilacji warstwowej, dał 51,55 → 52,58 ms i 0 B. Dokładny przebieg wymaga śladu sprzętowego.
- **Odczyt rysunku FDC1.** Lokalny skan `img000.jpg` z archiwum schematów FDX przedstawia FDC1 Issue 1 z 25.04.1983. Jeden człon E2 (74LS123) podaje wyjście odwrócone na D układu E3 (74LS74). Drugi człon E2 ma `OUT 45` na wejściu kasowania i steruje kasowaniem E3 przez Q. Linia INDEX z J2/31 jest doprowadzona przez F6 (7407) do zegara E3 i wejścia B drugiego członu E2. RY5 wychodzi z odwróconego wyjścia E3. R9 i R12 mają po 100 kΩ, C3 ma 22 µF, a odręczna poprawka przy C4 wygląda na 10 µF. Wartość C4 na płytce i czasy obu członów nadal wymagają pomiaru.
- **HDX — eksperymentalny.** Powyższy opis portów i faz pochodzi z wcześniejszej analizy formatera. Archiwum `FDX54SYS.zip` odnaleziono w lokalnym katalogu pobierania. Dostępny opis producenta potwierdza CP/M 2.2 i wymaganie Communications Board. Do odbioru poleceń, faz REQ/ACK, formatu bloków oraz geometrii potrzebny jest sterownik HDX lub ślad sprzętu z identyfikacją kontrolera. [Instrukcja użytkownika MTX, opis FDX/HDX](https://www.manualslib.com/manual/4257376/Memotech-Limited-Mtx-Series.html?page=208)

W ponownej analizie `FDX54SYS.zip` sprawdzono listę plików oraz `BIOS.ASM`, `CBIOS.ASM` i `CONTACT.DOC`. Nie znaleziono w tych źródłach sterownika HDX ani oznaczenia SASI. `FORMAT.COM` potwierdza część komunikacji formatera. Odczyt i zapis 256-bajtowych bloków pozostają lokalną konwencją transportu, bez potwierdzenia zgodności ze sterownikiem HDX.

Ponowne wyszukiwanie w źródłach MEMU i FUZIX oraz dostępnych archiwach lokalnych nie dostarczyło sterownika HDX ani tablicy parametrów dysku CP/M. Instrukcja użytkownika i reklama potwierdzają konfiguracje sprzętowe. Do ustalenia rozmiaru sektora, liczby ścieżek, mapowania bloków CP/M i komend zapisu potrzebny jest sterownik, jego listing lub ślad magistrali z oryginalnego HDX.

Ponowny odczyt statyczny lokalnego `FORMAT.COM` (1920 B, SHA-256 `bb7dce752691091ba474e6a4abc8b8ba24b23ed9187085b0c06aefb969758c4c`) potwierdził sekwencję wyboru pod `0410h–042Dh`, oczekiwanie na REQ i odczyt statusu oraz komunikatu pod `042Eh–0458h`, a także wysyłanie bajtu polecenia pod `0461h–0475h`. Adresy zakładają ładowanie pliku COM od `0100h`.

Reklama Memotech z grudnia 1983 r. wymienia dla HDX napęd dyskietek Qume i 5,25″ Winchester w wariantach 5, 10 lub 20 MB. To pojemności katalogowe. Geometria sektorów, konfiguracja LUN i model kontrolera pozostają nieustalone. [Reklama Memotech, Practical Computing](https://www.worldradiohistory.com/UK/Practical-Computing/80s/Practical-Computing-1983-12-S-OCR.pdf#page=11)

Ponowna próba MCP z niezmienionym E435 (SHA-1 `4671ee49bb96262b0468f7122a49bf2588170903`) potwierdziła zimny start, `DIR` oraz `STAT` w obu konfiguracjach. Polecenia skryptu `scripts/check-mtx-fdx-original-mcp.py` i wyniki:

- `--disk roms/mtx/fdx-type03-hxc.imd --single-track` uruchomiło `Boot B03` i pokazało 290 KiB wolnych w `STAT`. SHA-1 obrazu `d131cc2cf7503aafc8c80be149198265f8fbbd67`.
- `--disk <Dave07Sys_imd.zip> --monitor-type 07 --check-persistence` uruchomiło CP/M przez `BB07` i pokazało 384 KiB wolnych. `PIP` skopiował plik `CPMGEN.SUB` na roboczym obrazie. `TYPE` zwrócił oczekiwaną treść po zapisie, ponownym montowaniu i rozruchu. SHA-1 obrazu `508740419830d27f7f4cf475adddd0538720e1d3`.

Ustawienia napędu są teraz niezależne od obrazu i pozostają po wymianie dysku. W MCP akcja `emulator_media` / `disk_configure` przyjmuje `driveIndex` oraz `driveConfiguration` z polami `eightInch`, `doubleSided`, `doubleTrack`, `stepRate` (0–3). Status zwraca `driveConfigurations`. Dla powyższego eksperymentu ustaw `true`, `true`, `false`, `0`. Domyślne ustawienia odpowiadają napędowi 5,25″ dwustronnemu o podwójnej gęstości ścieżek.

Katalog MAME identyfikuje `fdx07sys.imd` sumą SHA-1 `508740419830d27f7f4cf475adddd0538720e1d3`. Lokalny `Dave07Sys.imd` ma tę samą sumę. Definicja `memotech-type03` w cpmtools opisuje 40 ścieżek, dwie strony i 16 sektorów po 256 B.

`python scripts/create-mtx-fdx-diagnostic-rom.py` tworzy lokalny `roms/mtx/fdx-diagnostic.rom` z rozpoznanego E435. Skrypt nie nadpisuje istniejących plików. Do ręcznego testu można użyć tej kopii jako `roms/mtx/fdx.rom` w katalogu uruchomieniowym aplikacji, zachowując poprzedni plik. Kopia służy wyłącznie do diagnozy.

FDX udostępnia cztery napędy w panelu. Obrazy ImageDisk (`.imd`) zachowują kolejność sektorów i rozmiar sektora dla każdej ścieżki. Obsługiwane są sektory zwykłe i skompresowane o rozmiarze 128–1024 B z kolejnymi numerami od 1. Brakujące, uszkodzone i oznaczone jako usunięte sektory są odrzucane. Obrazy surowe `.dsk` zachowują dotychczasową geometrię 256 B.

## Źródła

- [Kod emulatora](https://github.com/Memotech-Bill/MEMU)
- [Karta katalogowa SN74LS123](https://www.ti.com/lit/ds/symlink/sn74ls123.pdf) opisuje kasowanie i ponowne wyzwalanie. Wartość C4 na płycie pozostaje niepewna.
- [Obsługa karty 80-kolumnowej w MEMU](https://github.com/Memotech-Bill/MEMU/blob/main/src/memu/mon.c)
- [Instrukcja techniczna FDX, rozdział 2](http://primrosebank.net/computers/mtx/documents/FDX/FDX_Technical.pdf)
- [Dekodowanie portów w MEMU](https://github.com/Memotech-Bill/MEMU/blob/main/src/memu/memu.c)
- [Obsługa CP/M w MEMU](https://github.com/Memotech-Bill/MEMU/blob/main/src/memu/cpm.c)
- [Mapowanie w MAME](https://github.com/mamedev/mame/blob/master/src/mame/memotech/mtx.cpp)
- [Sterownik dysków MTX w FUZIX](https://github.com/EtchedPixels/FUZIX/tree/master/Kernel/platform/platform-mtx)
- [Specyfikacja techniczna MTX, opis płyty WD1791 i DMA](https://static1.squarespace.com/static/668031d72eeda76df26fd015/t/69f8bb6ba44f9a297997a871/1777908588347/MTX%2BMemotech%2BMTX%2Bseries%2B-%2Btechnical%2Bspecification.pdf)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf)
- [Instrukcja Xebec S1410](https://bitsavers.trailing-edge.com/pdf/xebec/Xebec_S1410/104524C_S1410Man_Aug83.pdf) opisuje komendy SASI. Nie potwierdzono, że HDX używał tego modelu kontrolera.


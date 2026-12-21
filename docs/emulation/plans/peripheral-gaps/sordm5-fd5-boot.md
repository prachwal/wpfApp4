# Sord M5 — odbiór rozruchu FD-5

## Stan

Porównano mapę portów i sygnały PPI z MAME. Lokalny ROM FD-5 uruchamia CPU napędu. Oryginalny BASIC-F odczytał plik z wygenerowanego obrazu 160 KiB. Rozruch systemu z dyskietki pozostaje niezweryfikowany.

[Katalog MAME](https://data.spludlow.co.uk/mame/machine/m5) identyfikuje `sordfd5.rom` jako 16384 B, CRC32 `7263BBC5`, SHA-1 `B729500D3D2B2E807D384D44B76EA5AD23996F4A`. [Indeks archiwum](https://www.planetemu.net/en/rom/mame-roms-merged/m5) wymienia ten plik. Licencja na redystrybucję obrazu pozostaje niepotwierdzona. `scripts/rom-readiness.py` sprawdza CRC lokalnego `fd5.rom`.

Opcjonalny test `BasicFReachesTheDiskRequestAfterTheChannelHandshake` używa trzech plików przekazanych do lokalnych testów. Umieść je w katalogu `roms/sordm5/` pomijanym przez Git pod nazwami `bios.rom` (8192 B), `basic-f.bin` (20480 B) i `fd5.rom` (16384 B). Przy braku któregoś pliku test nie wykonuje próby z oryginalnym oprogramowaniem.

Test z diagnostycznym kodem Z80 na płycie FD-5 sprawdza odczyt i zapis sektora dla obrazów 160 i 320 KiB oraz odtworzenie stanu podczas odczytu.

Obrazy 320 KiB przechowują głowice kolejno w obrębie cylindra, zgodnie z [formatem MAME](https://github.com/mamedev/mame/blob/master/src/lib/formats/upd765_dsk.cpp). Test sprawdza odczyt obu głowic i pozycję zapisu na kolejnym cylindrze.

`python scripts/check-sord-fd5-mcp.py` sprawdza przez MCP odtworzenie podczas odczytu (`--phase read`) lub zapisu (`--phase write`) na ostatniej głowicy obrazu `--size-kib 160` albo `--size-kib 320`. Skrypt porównuje cały zapisany obraz z oczekiwanym obrazem i montuje go ponownie. Po odtworzeniu zapis może trafić do kopii konfliktowej wskazanej w stanie napędu.

Test generuje diagnostyczny ROM FD-5 i kartridż hosta. Opcja `--app` wskazuje oddzielną kopię aplikacji. Do przeprowadzenia próby bez fabrycznych ROM-ów można w tej kopii umieścić `roms/sordm5/bios.rom` o długości 8192 B, z pierwszymi trzema bajtami `C3 05 20` (skok do kodu testowego kartridża) i pozostałymi bajtami równymi zero.

Próby MCP przeszły dla obu pojemności i obu faz. Stan zapisano przy bajcie 38 z 256 podczas odczytu i przy bajcie 115 z 256 podczas zapisu. Porównanie całego obrazu potwierdziło skopiowanie sektora 1 do 2 na głowicy 0 (160 KiB) i 1 (320 KiB).

## Zakres

FD-5 ma osobny Z80, µPD765, PPI 8255 i ROM; 160/320 KiB. Porty CPU FD-5 0x00/01 FDC, 0x40 silnik, 0x50 TC.

Schemat pokazuje dekodowanie A4–A7 przez 74LS138. Pozostałe bity niskiego bajtu są ignorowane poza A0 wybierającym rejestr FDC. Test obejmuje adresy lustrzane i nieaktywną połowę przestrzeni portów.

Na schemacie dwa układy 6116 mają wspólne linie A0–A10 i osobne wybory z dekodera A14–A15. RAM zajmuje 8000h–BFFFh i C000h–FFFFh, z odbiciami co 2 KiB. Obszar 4000h–7FFFh pozostaje niewybrany. Odtwarzanie starszych stanów 48 KiB zachowuje dane spod 8000h i C000h. MAME używa uproszczonej mapy 4000h–FFFFh.

## Pliki i implementacja

Obszar zmian: SordFd5.cs; SordFd5DiskImage.cs.

MAME `fd5_data_r/w` wystawia impulsy ACK na PC6 i STB na PC4. `ppi_pc_r` przestawia bity danych komunikacyjnych FD-5. MAME sygnalizuje obejście ROM i niedokończoną emulację FD-5.

- [x] Porównać `SordFd5.HostRead`, `HostWrite`, `ReadStatus` i `In/Out` z mapą bitów MAME; zweryfikować NMI i polaryzację STB/ACK.
- [x] Uruchomić oryginalny firmware FD-5 i sprawdzić potwierdzenie bajtu hosta w `SordFd5RomTests`.
- [x] Potwierdzić wykonanie oryginalnego firmware napędu w aplikacji przez `scripts/check-local-peripheral-roms-mcp.py`.
- [x] Prześledzono reset z lokalnym `fd5.rom`, komendy SPECIFY (`03 00 00`, `03 EF 00`, `03 EF 03`) i dwukierunkową transmisję z BASIC-F. Poprawka PI-5 przywraca brakujący bajt odpowiedzi.
- [x] Schemat FD-5 prowadzi READY ze złącza napędu przez 74LS14 do pinu 35 układu 8272A, a INT przez 74LS04 do Z80. [Dokumentacja 8272A](https://cpctech.cpcwiki.de/docs/i8272/8272sp.htm) opisuje przerwanie po zmianie READY i odczyt przez SENSE INTERRUPT STATUS. Model zgłasza zmianę gotowości po włożeniu nośnika przy pracującym silniku lub po zmianie stanu silnika. Brak nośnika i zatrzymanie silnika oznaczają brak gotowości. Czas rozpędzania mechaniki pozostaje niezmierzony.
- [x] Ślad oryginalnego firmware wykazał wcześniej SPECIFY `03 EF 03`, zapis do `40h` i oczekiwanie pod `1FD4h`. Po poprawce ślad pokazuje SENSE INTERRUPT STATUS, wynik `C0` i RECALIBRATE. Test z lokalnym BASIC-F przeszedł dla obrazów 160 i 320 KiB. MCP z pustym obrazem 160 KiB potwierdził pracę silnika i wykonanie SENSE INTERRUPT STATUS. Reset zeruje zapamiętany stan READY.
- [x] Ślad oryginalnego firmware wykazał, że natychmiastowe przerwanie SEEK mogło zostać obsłużone przed wyzerowaniem flagi zakończenia. Model opóźnia SEEK i RECALIBRATE, udostępnia stan zajętości i zachowuje oczekujące operacje w zapisie stanu. Testy obejmują reset i odtworzenie podczas ruchu.
- [x] Próba ze starszym modelem zwracała `Err 107 in 0` po `OPEN "FX:TEST" FOR OUTPUT AS#1`. IRQ pojawiało się przed INI i procedura przerwania odczytywała dane jako wynik. Po rozdzieleniu fazy wykonania od gotowości bajtu ślad oryginalnego firmware pokazuje 256 INI, TC i wynik `00 00 00 00 00 02 01`. Procedura przerwania nie konsumuje danych sektora.
- [x] MCP potwierdził prompt Ready bez nośnika oraz wpisanie powyższego OPEN po zamontowaniu pustego obrazu 160 KiB. OPEN pozostaje w oczekiwaniu na PI-5. Ślad po odczycie zerowego sektora pokazuje `C3D0=FF`, po czym firmware czeka na flagę drugiego napędu (`C3E7=00`). Po dodatkowych 500 mln cykli host pozostaje w pętli `6E85–6E93`. Pusty obraz nie zawiera zweryfikowanego systemu plików. Rozruch i obsługa plików na sformatowanym nośniku pozostają niezweryfikowane.
- [x] Porównanie z [matrycą MAME](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp) potwierdziło Shift na Y0 bity 2 i 3, Func na Y0 bit 1, `2/"` na Y1 bit 1 oraz `;/+` i `:/*` na Y6 bity 5 i 6. Tab przekazuje Func. Klawisze fizyczne Shift są przekazywane osobno. Testy sprawdzają pozycje matrycy.
- [ ] Rozruch systemu z dyskietki 160 i 320 KiB oraz pełna obsługa katalogu i plików obu formatów.

## Nowy obraz testowy 160 KiB

`python scripts/create-sord-fd5.py nowy.fd5` tworzy nowy obraz z plikiem sekwencyjnym `TEST`. Skrypt odmawia nadpisania istniejącego pliku i odczytuje zapisany plik kontrolnie. Wygenerowany obraz można zamontować przez `emulator_media` z akcją `disk_insert`. W BASIC-F polecenia `OPEN "FX:TEST" FOR INPUT AS#1`, `INPUT#1,A$` i `PRINT A$` odczytują `HELLO`. Zamknij plik przez `CLOSE#1`.

Układ odtworzono z lokalnego ROM FD-5. Procedura 1653h–16D8h zapisuje nagłówek z wartości domyślnych 1705h, kopię nagłówka w sektorze 7, tablicę alokacji w sektorach 8–12 i zeruje katalog w sektorach 13–29. Cały obraz porównano bajtowo z obrazem zapisanym przez BASIC-F. Generator obsługuje wyłącznie ten pojedynczy plik i jednostronną geometrię 160 KiB. Nie wymaga ROM-u do uruchomienia.

W bieżącym buildzie MCP potwierdził prompt Ready, otwarcie pliku, odczyt i wyświetlenie `HELLO` oraz zamknięcie pliku. Przy wpisywaniu przez MCP Shift musi być osobnym fizycznym naciśnięciem klawisza.

Ślad ujawnił, że przy ostatnim sektorze kontroler zgłaszał koniec cylindra przed impulsem TC. Model uznaje TC przed odczytem wyniku końca cylindra za normalne zakończenie. Test bez TC nadal sprawdza wynik końca cylindra. Testy generatora uruchamia `python -m unittest discover -s scripts -p test_create_sord_fd5.py`.

## Czas transferu µPD765

Faza Execution rozpoczyna się po komendzie. RQM i IRQ danych pojawiają się po udostępnieniu bajtu, a dostęp do rejestru danych kasuje IRQ tego bajtu. Kolejny bajt ma własne okno czasowe, którego przekroczenie zgłasza overrun. IRQ wyniku i oczekujące zdarzenia SEEK/READY pozostają niezależne. Stan zapisuje czas i gotowość bajtu. Starsze migawki odtwarzają gotowy bajt.

Model zakłada rozpoznane ID na początku pomiaru i pomija czas obrotowego wyszukania ID, ładowania głowicy i rzeczywisty przebieg strumienia. [Tabela formatu ścieżki](https://bitsavers.trailing-edge.com/pdf/panasonic/floppy/JU-2x7/F1905680A4_JU-257A_Application_Manual_199705.pdf#page=31) podaje po CRC ID dla MFM 22 bajty gap 2, 12 synchronizacji i 4 znacznika, dla FM 11, 6 i 1. Stąd przybliżenie 38/18 czasów bajtu dla odczytu. Model udostępnia bajt na początku pola danych. Żądanie pierwszego bajtu zapisu przybliża początkiem gap 2, po 22/11 czasach bajtu. Dokładny moment żądania zapisu pozostaje niezmierzony. [Dokumentacja interfejsu µPD765](https://datasheets.pl/elementy_czynne/IC/UPD/UPD765-2.pdf#page=11) opisuje kasowanie IRQ przy dostępie do danych.

## Obraz generacyjny

[Lista MAME](https://github.com/mamedev/mame/blob/master/hash/m5_flop.xml) opisuje `fd5_gen.mfm` jako rekonstrukcję z listingu (`baddump`), 500459 B, CRC32 `766FF4BB`, SHA-1 `46CD603ED9F65D979F30ABC61B8772F94A7C095A`. [Autor rekonstrukcji](https://dlabi.cz/mame-help/) wskazuje, że programy katalogowania przepisano z drukowanych listingów. [Strona pobierania](https://dlabi.cz/download/m5_flop-7z/) była dostępna, lecz przeglądarka zablokowała bezpośrednie pobranie archiwum. W lokalnych materiałach nie znaleziono obrazu generacyjnego. Model przyjmuje obrazy sektorowe 160/320 KiB, a MAME opisuje dla FD-5 format MFM 40 × 16 × 256 B. Konwersja wymaga sprawdzenia sektorów i CRC na rzeczywistym pliku. Rozruch z obrazu generacyjnego i obsługa zawartych w nim programów pozostają niezweryfikowane.

## Odbiór

- [x] MCP z oryginalnym BASIC-F utworzył plik `CHANGE`, dopisał drugi rekord, zapisał obraz, odmontował go, zresetował komputer i po ponownym zamontowaniu odczytał `SECOND`. Skrypt `python scripts/check-sord-fd5-files-mcp.py --basic <lokalny-kartridż>` używa wyłącznie nowego obrazu tymczasowego.
- [x] Testy migawki obejmują odczyt i zapis dla 160 i 320 KiB, obie głowice obrazu dwustronnego, ochronę zapisu i nieprawidłowy sektor. `scripts/check-sord-fd5-mcp.py` sprawdza transfer i odtworzenie w MCP dla obu pojemności. Diagnostyka używa syntetycznego programu i porównuje cały zapisany obraz.
- [ ] Rozruch systemu dyskowego i pełny odczyt katalogu na oryginalnym nośniku pozostają niezweryfikowane. Generator tworzy jedynie udokumentowany obraz jednostronny 160 KiB.

## Źródła

- [Kod emulatora](https://github.com/mamedev/mame/blob/master/src/mame/sord/m5.cpp)
- [Przerysowany schemat FD-5](https://dlabi.cz/data/imgs/schemata/PCB-schema-FD-5-A2-Zeravsky.png)
- [Dokumentacja sprzętowa](https://www.rigpix.com/vcomp/sord_m5.htm)


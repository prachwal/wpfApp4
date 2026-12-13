# Sinclair QL

## Zakres

Moduł `sinclairql` składa `Cpu68000` z pamięcią RAM, lokalnym 48 KiB ROM-em, rejestrem czasu rzeczywistego ZX8302, HLE protokołu IPC i rasterowym wyjściem ZX8301. Profile: `ql-js`, `ql-mg`, `ql-js-640k`. ROM-y użytkownika pozostają poza repozytorium: `roms/sinclairql/ql_js.rom` lub `ql_mg.rom`.

Bez lokalnego ROM-u maszyna nadal uruchamia się z pustym ROM-em, ale nie startuje QDOS. Test startu ROM-u jest oznaczony jako pomijany, jeżeli lokalny obraz nie istnieje.

Nazwa pliku nie przesądza o zawartości: w tym drzewie `roms/sinclairql/ql_js.rom` i `ql_mg.rom` to ten sam obraz Minerva 1.98 (`sha256 0E2DE4E37D41A2AA…`, `open-firmware/Minerva-1.98/contents-padded/min198_qem_rom`). Testy ROM-u sprawdzają więc zachowanie QDOS (sekwencję startową IPC, obsługę przerwania ramki, pobranie rekordu klawisza, ekran startowy), a nie adresy wewnętrzne ROM-u JS, których w Minerwie nie ma.

## Start QDOS

Zmierzone na Minerwie 1.98 (harness poza repozytorium, `machine.Run` bez obserwatora i sesja modułu):

1. `$0–$0BFFF` to ROM; wektor zerowy daje `SSP=$4C024C02` (maskowane do `$24C02` przez 20-bitową magistralę) i `PC=$00000410`. Test RAM, zerowanie `$18063`, potem inicjalizacja IPC: `$18002←$00`, `$18003←$01`, `$18021←$1F`, komenda `$D` z parametrem `1`, `$18002←$01`, `$18021←$C8` (maski nadawania i interfejsu).
2. Przez ~12 s czasu emulowanego (1,23 s–12,24 s, ok. 91,8 M cykli) działa baner startowy z `ini_def` (`sb/start.asm`): okno `#0` `448×180` w `(32,16)`, `#1` `230×60` w `(32,196)` i `#2` `142×33` w `(112,201)` z napisami „F1/F2 sets monitor/TV” i logiem Minervy. Ekran jest wtedy 4-kolorowy (`MC_STAT=$00`).
3. `read_key` czeka na F1–F4 przez ~10 s (`move.w #$210,d3`). Sam F1 wybiera monitor: `$18063←$02` (wygaszenie), redraw i `$18063←$00`, po czym okna przechodzą na `mon_def` (`512×50` w `(0,206)`, `256×202` w `(256,0)` i `(0,0)`).
4. Bez klawisza QDOS po tym czasie wybiera tryb TV z flag restartu: `$18063←$08`, okna z `tv_def` — `#1`/`#2` `448×200` w `(32,16)` (papier niebieski na wierzchu) i `#0` `448×40` w `(32,216)` (czarny pasek komend, tam trafia kursor SuperBASIC i echo wpisywanych znaków). Ten stan to poprawny ekran startowy, a nie zawieszenie: kursor miga, a `PRINT 2+2` wypisuje `4`.

Przy prędkości `unlimited` krok 2 mija w milisekundach czasu rzeczywistego, więc zrzut ekranu zrobiony po kilku sekundach pokazuje już niebieskie okno z kursorem. F1/F2 po zakończeniu `read_key` nie zmieniają trybu, bo QDOS czyta je wtedy tylko jako zwykłe klawisze.

## Mapa i wideo

- Magistrala adresuje 20 bitów. ROM zajmuje `$00000-$0BFFF`; RAM zaczyna się od `$20000` i ma 128 albo 640 KiB; I/O ZX8302 jest pod `$18000-$180FF`.
- ZX8301 pobiera 32 KiB ekranu: 256 wierszy po 128 bajtów. Tryb 4-kolorowy czyta G z parzystego bajtu i R z nieparzystego. Tryb 8-kolorowy dekoduje `[G,F]` i `[R,B]`, a cztery piksele powiększa do pary pikseli w wyjściowym buforze 512x256.
- `$18063`: bit 1 wygasza obraz, bit 3 włącza tryb 8-kolorowy, bit 7 wybiera bazę `$28000` zamiast `$20000`. Flash przełącza fazę co 25 klatek i resetuje się do fazy wyłączonej.
- VSYNC ustawia bit 3 w rejestrze przerwań co 150000 cykli i zachowuje resztę cykli.

## IPC i RTC

Procesor zapisuje bity komend IPC do `$18003` od najstarszego bitu (`$0C` oznacza 0, `$0E` oznacza 1). W odpowiedzi zapis zegara zatrzaskuje bit danych w bicie 7 rejestru `$18020`. Odczyty rejestru nie przesuwają odpowiedzi. HLE potwierdza każdy bit bez zwłoki, ustawiając bit zajętości 6 na zero. `$18000-$18003` przy odczycie zwracają 32-bitowy licznik RTC, który zwiększa się co 7500000 cykli.

| Komenda | Parametry | Odpowiedź |
|---|---|---|
| `$1` — status | 0 bitów | 8 bitów. Bit 0 oznacza dane lub przytrzymany klawisz, bit 1 dźwięk, bit 2 zmianę modyfikatorów przy wciśniętym klawiszu, bit 3 przytrzymanie klawisza. |
| `$8` — odczyt kolejki | 0 bitów | 4 bity nagłówka: przytrzymanie w bicie 3 i liczba rekordów w bitach 0–2. Każdy rekord to 4 bity utraty danych/Shift/Ctrl/Alt i 8 bitów kodu pozycji klawisza. |
| `$9` — odczyt matrycy | 4 bity, trzy dolne wybierają wiersz | 8 bitów. Jedynka oznacza wciśnięty klawisz. |
| `$A` / `$B` — dźwięk | 64 / 0 bitów | Brak odpowiedzi. `$A` przekazuje osiem parametrów IPC; `$B` zatrzymuje głośnik. |
| `$C` / `$D` — czułość napędu i baud | po 4 bity | Model przyjmuje parametr. |

Test ROM-u JS potwierdza konfigurację IPC przy uruchomieniu i pobranie rekordu F1 z kolejki przez oryginalną procedurę ROM-u. W protokole 8049 F1 daje `$39`, a klawisz cyfry `9` daje `$10`. Kod F1 zwracany przez `INKEY$` (`$E8`) jest już wynikiem konwersji w ROM-ie. [Disasemblacja 8049, zakresy `$0228–0287` i `$0500–05FA`](https://sinclairql.net/djw/docs/disassem/ipc8049.zip), [źródła Minerva 1.98, `M/inc/ipcmd` i `M/tb/kbenc.asm`](https://sinclairql.net/djw/docs/disassem/m198src.zip).

## Klawiatura i porty CTL

Wejście hosta utrzymuje styki w matrycy KEYROW 8×8 do zdarzenia key-up; kilka klawiszy może pozostać wciśniętych. Mapa
wierszy i bitów odpowiada tabeli w [QL New User Guide, rozdział 5](https://sinclairql.speccy.org/djw/mags/qluserworld/QL%20New%20User%20Guide.pdf#page=70).
Shift, Ctrl i Alt są stykami w wierszu 7. Komenda IPC 9 odczytuje połączone wiersze klawiatury i joysticków.
Przy zmianie styków HLE rozpoznaje pojedynczą pozycję poza modyfikatorami, oblicza kod `((7 - wiersz) << 3) | bit`
i zapisuje do kolejki z modyfikatorami. ROM obsługuje autorepeat na podstawie flagi przytrzymania.

Pole wpisywania oraz MCP `emulator_control send_text` podają znaki jako naciśnięcia z angielskiej matrycy QL.
Emulacja przeplata naciśnięcie ze zwolnieniem co klatkę i czeka na miejsce w buforze IPC. CR, LF i CRLF wpisują
Enter. Wielkość liter zależy od stanu Caps Lock w ROM-ie. Nieobsługiwany tekst nie trafia do kolejki.
Release runtime na lokalnej Minervie, po automatycznym starcie w realtime, wykonał `PRINT 2+2` i wyświetlił `4`.
Bezpośredni odczyt kodu F1 przez `INKEY$` nie został jeszcze potwierdzony.

CTL1 jest mapowany na kursorowe styki matrycy oraz spację jako fire. CTL2 używa F4 (góra), F2 (dół), F1 (lewo),
F3 (prawo) i F5 (fire), zgodnie z [QL User Guide, joystick](https://sinclairql.speccy.org/archivo/docs/sys/QL_UsersGuide.pdf#page=218).
Oba porty są dostępne przez `set_joystick` (porty 1 i 2). Emulacja nie odtwarza elektrycznego ghostingu przy trzech
klawiszach; źródło opisuje diody izolujące modyfikatory.

## Dźwięk IPC

Komenda `$A` przekazuje `pitch1`, `pitch2`, 16-bitowy interwał i czas, krok i wrap w jednym bajcie oraz random i fuzz w drugim. Czas jest liczony w jednostkach 72 µs; zero oznacza dźwięk ciągły. `$B` zatrzymuje generator. `QlSound` generuje kwadratowy PCM 44,1 kHz i podaje go jako mono powielone do kanałów stereo, ustawień WinMM oraz nagrania WAV. Przybliżony dzielnik częstotliwości `9600/(pitch+1)` jest skalibrowany do empirycznego punktu około 189 Hz dla pitch 50. To HLE głośnika sterowanego przez IPC, nie emulacja programu 8049: drugi pitch, rampowanie, wrap, random i fuzz nie są jeszcze syntezowane, a dokładny kształt fali oryginału nie jest odwzorowany.

## Przerwania ZX8302

Odczyt `$18021` zwraca oczekujące żądania w bitach 0–4 (przerwa na taśmie, interfejs, nadawanie, ramka i sygnał zewnętrzny) oraz zapisane ustawienia w bitach 5–7. Zapis jedynki do bitu 0–4 kasuje odpowiadające mu żądanie. Bity 5–7 z tego samego zapisu włączają doprowadzenie odpowiednio bitów 0–2 do linii przerwania. Oczekująca ramka lub sygnał zewnętrzny zawsze może zgłosić przerwanie. Każde włączone źródło zgłasza IPL2. Potwierdzenie przez CPU wybiera autowektor i pozostawia rejestr bez zmian. Test z ROM-em JS rejestruje powtarzające się odczyty bitu ramki i kasujące go zapisy w procedurze obsługi.

## Microdrive i nośniki

Obraz `.mdv` musi mieć długość 174930 bajtów. Moduł wczytuje i zapisuje obrazy przez wspólny `IEmulatorMicrodriveController`, zajmuje sloty `mdv1`/`mdv2` przy `MediaLocks` i używa `MediaFileVersion` przed zapisem zwrotnym. Zapis tymczasowy jest atomowo przenoszony do ścieżki zaakceptowanej przez `PathToWrite`; konflikt z zewnętrzną zmianą zapisuje wersję `.conflict-*`.

Transport QLAY zachowuje surowy obraz 255 sektorów po 686 bajtów. W trybie Microdrive układ przenosi jeden bajt co 300 cykli (40 µs przy 7,5 MHz), wybiera napęd przez taktowany łańcuch szeregowy (`1` dla MDV1, `1,0` dla MDV2), prowadzi osobne rejestry ścieżek `$18022`/`$18023` i sygnalizuje gap po danych sektora. Bity zapisu/kasowania z `$18020` respektują ochronę nośnika; migawka obejmuje wybór i rejestry ścieżek. Nadal nie są dekodowane rekordy QLAY, preambuły i sumy kontrolne, a błędy analogowego sygnału nie są modelowane. Nie należy traktować tego jako pełnej zgodności Microdrive.

## Ograniczenia

- Cpu68000 wykonuje instrukcje MC68000. Zewnętrzna szyna QL/MC68008 ma 8 bitów; model nie rozbija transferów słów/longów na bajty ani nie modeluje contention/arbitrażu ZX8301.
- IPC modeluje protokół Intel 8049. Skan klawiatury używa gotowych styków hosta, bez modelu opóźnienia sprzętowego i odbijania styków. Dźwięk jest uproszczonym generatorem PCM, bez sweep/modulacji pitch i dokładnej fali 8049.
- Renderer używa uproszczonego flash na całej klatce; dokładne przełączanie flash na początku linii i przeplot kolorów wymagają testów ROM/wektorów sprzętowych.
- Debugger obejmuje 20-bitową przestrzeń adresową magistrali QL.
- Brak QNET i rozszerzeń Gold Card.

## Wydajność

Release, best-of-5: renderer ZX8301 przetworzył 100 klatek w 207868 `Stopwatch` ticks (najlepszy przebieg), z 0 B alokacji mierzonej w bieżącym wątku. Powtórzono 2026-12-08; test: `QlVideoPerformanceTests`.

## Sterowanie

Maszyna jest dodawana ze strony głównej jak pozostałe emulatory. Profile wybiera się w panelu maszyny. W module można włożyć i wysunąć `.mdv`; MCP używa standardowego `emulator_media` oraz kontrolera Microdrive. ROM-y i obrazy testowe są opcjonalne i lokalne.

## Źródła sprzętowe

- [Sinclair QL Software Developer's Guide, rejestry, kolory i IPC](https://www.sinclairql.net/downloads/1984-00_Sinclair_QL_Software_Developers_Guide_by_Tony_Tebby_and_David_Karlin-OCRed-SQPP.pdf#page=143)
- [QDOS/SMS Reference Manual, bity MCTRL/IPC oraz PC_INTR](https://www.kilgus.net/smsqe/QDOS%20SMS%20Reference%20Manual.pdf#page=189)
- [QL Technical Guide, komendy i rejestry IPC](https://www.sinclairql.net/djw/docs/manuals/qltm.pdf#page=177)
- [QL Technical Guide, format komend IPC i parametry dźwięku](https://sinclairql.speccy.org/archivo/docs/sys/QL_Technical_Guide.pdf#page=82)
- [QDOS/SMS Reference Manual, osiem parametrów komendy dźwięku](https://dilwyn.theqlforum.com/docs/manuals/QDOS_SMS%20Reference%20Guide%20v4.8.pdf#page=94)
- [QL User Guide, BEEP i jednostki czasu](https://sinclairql.speccy.org/archivo/docs/sys/QL_UsersGuide.pdf#page=131)
- [ESP32QL, empiryczny punkt BEEP 0,50 ≈ 189 Hz](https://gh.poscat.moe/rlucencic/esp32ql)
- [QL Service Manual, autowektor w sekcji 3.5 i ZX8302 w sekcji 6.2](https://www.sinclairql.net/srv/qlsm1.html)
- [QLAY2, wymiana bitów przez rejestry, ramka klawisza i PC_INTR](https://github.com/xXorAa/qlay2/blob/main/qlio.c)
- [QL MiSTer, poziom IPL i obsługa zapisu rejestru przerwań](https://github.com/MiSTer-devel/QL_MiSTer/blob/master/rtl/zx8302.v)
- [QLAY length and image constraints](https://github.com/mist-devel/mist-binaries/blob/master/cores/ql/readme.md)

## Porty szeregowe ZX8302

ZX8302 udostępnia PC_TCTRL pod `$18002` (bity 0–2 wybierają baud, bit 3 kanał, bit 4 tryb), PC_MCTRL/PC_IPCRD
pod `$18020` i PC_TDATA pod `$18022`. Prędkości nadawania to 75, 300, 600, 1200, 2400, 4800, 9600 i 19200 baud;
odbiór 19200 nie jest obsługiwany przez standardowy IPC. Wspólny panel portu szeregowego działa przez
`SerialPortViewModel` i `SerialSocket`. Model ZX8302 nadaje ramkę 11-bitową (start, 8 bitów danych, dwa bity stopu)
i obsługuje bufor wejściowy IPC o pojemności około 20 znaków na kanał.

Tabela IPC nazywa komendy 2/3 jako otwarcie SER1/SER2, 4/5 jako zamknięcie, 6/7 jako odczyt i 13 jako zmianę
baud. Service Manual potwierdza, że 8049 odbiera RS-232, buforuje do około 20 znaków na kanał i przekazuje dane do
ZX8302 przez P27. Protokół odbioru wynika ze sterownika QDOS w ROM-ie (`$F4C`–`$102A`, deasemblacja lokalnego ROM-u i ślad
działającej maszyny), a nie z listingu 8049: odpowiedź na komendę 1 ma bit 4 (SER1) i bit 5 (SER2) przy danych w
kolejce; komenda 6/7 zwraca bajt (bity 7–5 flagi błędów, niemodelowane; bity 4–0 liczba bajtów), po którym te bajty
idą tym samym transferem (ROM czyta po trzy, potem po jednym). Sprawdzone w działającym ROM-ie na SER1
(`OPEN #3,ser1`, pętla zwrotna, `INPUT #3`); SER2 wynika z tej samej procedury i testu jednostkowego, bez uruchomienia. Format MT.IPCOM opisuje
wywołanie QDOS, a nie sam transport wewnętrzny 8049. Źródła: [QL Technical Guide §§10.5, 13.0, 18.12–18.13](https://sinclairql.speccy.org/archivo/docs/sys/QL_Technical_Guide.pdf#page=173), [QL Service Manual §§4.5–4.10](https://sinclairql.net/srv/qlsm1.html), [IPC8049 disassembly index](https://sinclairql.net/djw/docs/disassem/index.html).

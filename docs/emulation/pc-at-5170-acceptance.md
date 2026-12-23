# PC/AT 5170 — odbiór AT00–AT14

## Cel i stan

Przegląd dowodów dla planu AT00–AT14. Odbiór dotyczy działania z lokalnymi
materiałami testowymi. ROM-y i obrazy dysków nie są częścią repozytorium.
AT11 obejmuje lokalny BIOS IBM i opcjonalną budowę Atlas286 z licencją MIT.

## Wyniki

| Etap | Dowód i zakres |
|---|---|
| AT00 | Profil XT z EGA i dokumentacja lokalnego ROM-u opcji. Licencja lokalnego ROM-u pozostaje nieustalona. |
| AT01 | Testy instrukcji i trybu rzeczywistego 80286. Pełny audyt czasów instrukcji pozostaje osobnym zadaniem. |
| AT02–AT03 | PMODE i PMODE2 uruchomione z DOS, wyniki `PM OK` i `PM2 OK` w B8000h. Poprawka wejścia CPL=0 po LMSW w `1263763d`, poprawka transferu pośredniego w `d051c3af`. |
| AT04 | SingleStepTests 80286 z lokalnego korpusu MIT. Pełny przebieg funkcjonalny trybu rzeczywistego opisano w sekcji T23 poniżej. |
| AT05–AT08 | Testy magistrali, A20, PIC/DMA, CMOS/RTC i 8042. Próba DOS `DIR` potwierdza wejście z klawiatury oraz odczyt katalogu. |
| AT09–AT10 | FreeDOS 1,2 MB osiągnął `A:\>` przez MCP, HDD osiągnął `C:\>`. Próba dyskietki w `scripts/check-pc-at-5170-floppy-mcp.py` sprawdza SHA256 i pracuje na kopii. |
| AT11 | Lokalny IBM BIOS 01/10/84 uruchamia DOS. `ATBIOS` potwierdza INT 15h/87h i 88h, `AT89` przejście do PM przez 89h. Źródłowy Atlas286 PB686 z MIT buduje się przy użyciu NASM 3.02 i przechodzi ten sam test na kopii lokalnego HDD. Szczegóły w [opisie Atlas286](pc-at-atlas286.md). |
| AT12 | Profil `pc5170-ega`, rozruch i `VER` przez MCP, obejrzany zrzut EGA 640×400. Testy PcAtSession/PcConfiguration 38/38. |
| AT13 | Programy DOS i XMS sprawdzone na kopii HDD, ChipDemos 617 passed i 2 skipped. Scenariusz Release `pc-at-idle`: pięć przebiegów po 3 mln taktów, 47,1–49,4 ms i 0 B alokacji w wątku. Zmiany w `b379fc86`. |
| AT14 | Audyt powyższych dowodów. Atlas286 PB686 przeszedł test opt-in 1/1 i próbę MCP z DOS oraz INT 15h/87h, 88h i 89h. POST zgłasza nieprawidłowe opcje Atlas i wczytuje domyślne. Pełna zgodność sprzętowa nie została potwierdzona. |

Walidacja rozwiązania `dotnet test WpfApp4.slnx --no-restore -m:1 -nr:false --nologo -v minimal`
zakończyła się wynikiem 244/244 w 10 projektach, bez ostrzeżeń i błędów.
Projekty poza rozwiązaniem sprawdzono osobno. PC uzyskał 475 zaliczonych
i 2 pominięte testy, a CPU 80286 120/120 z lokalnym korpusem SST.

## T23 — zgodność 80286

Pełny przebieg funkcjonalny [SST 80286](https://github.com/SingleStepTests/80286/tree/9cfe9fa10a10738dc41c9c3f7c3402ec052d6642)
trybu rzeczywistego objął 1 472 993 zaliczone przypadki i 0 błędów.
Pominięto 3 przypadki z listy wycofań upstream i 4 lokalnie opisane anomalie
przechwytywania. Jeden plik instrukcji FPU pominięto w tym zestawie CPU.
Maski uwzględniają niezdefiniowane flagi instrukcji mnożenia, dzielenia,
przesunięć i obrotów. Wynik nie obejmuje czasów instrukcji ani pełnego trybu
chronionego. Przebieg wymaga lokalnego korpusu z plikiem `revocation_list.txt`.
W PowerShell ustaw `WPFAPP_SST286` na katalog `v1_real_mode`, a następnie
`EMU_FULL_CONFORMANCE=1` i uruchom testy projektu
`tests/Emulation/WpfApp4.Emu.Cpu.I80286.Tests` w konfiguracji Release.

Testy regresji sprawdzają ograniczenia [LOADALL](https://www.pcjs.org/documents/manuals/intel/80286/loadall/)
dotyczące CPL i bitu PE oraz reset CPU przez 8042 z zachowaniem CMOS 0Fh i RAM.
Próby MCP z lokalnym IBM BIOS i FreeDOS potwierdziły PMODE, PMODE2,
INT 15h/87h, 88h i 89h oraz alokację i transfer XMS przez FDXMS286.
FDXMS286 jest zamiennikiem XMS dla 286. Oryginalny HIMEM.SYS, Windows 3.0
standard/RTM i rzeczywisty extender DOS nie zostały sprawdzone z powodu braku
zweryfikowanych lokalnych materiałów. PMODE/PMODE2 są programami diagnostycznymi.

Weryfikacja dostępnych alternatyw nie dostarczyła hosta DPMI dla 286.
[DPMIONE 0.91](https://github.com/sudleyplace/DPMIONE) ma licencję GPL-3.0,
lecz wymaga CPU 386+. [f/One286](https://github.com/fone32/extenders/tree/master/fone286)
wymaga hosta z usługami DPMI 16-bit. Repozytorium nie zawiera licencji,
a źródło wskazuje copyright. [HX](https://github.com/Baron-von-Riedesel/HX/blob/master/Src/HDPMI/INIT.ASM)
wymaga CPU 386+ również dla hosta HDPMI16. FreeDOS [HIMEMX](https://help.fdos.org/en/hhstndrd/base/himemx.htm)
wymaga 386+, więc w próbie użyto lokalnego [FDXMS286](https://help.fdos.org/en/hhstndrd/base/fdxms286.htm).
Brak zgodnej, zweryfikowanej licencyjnie pary extendera i hosta pozostawia
ten warunek T23 otwarty.

## T24 — czas 80286 i odświeżanie AT

Płyta udostępnia 6 i 8 MHz zgodnie z [IBM 5170 Technical Reference](https://www.minuszerodegrees.net/manuals/IBM/IBM_5170_Technical_Reference_MAR86.pdf#page=22). Domyślna konfiguracja pozostaje przy 6 MHz. W trybie dokładnego taktowania RAM systemowy dodaje jeden stan oczekiwania do transferu magistrali. Kolejka 286 ma sześć bajtów i uwzględnia oczekiwanie przed zakończeniem pobrania. Czas podstawowy instrukcji pochodzi z tabel rdzenia i [dokumentacji Intela](https://bitsavers.trailing-edge.com/components/intel/80286/210498-005_80286_and_80287_Programmers_Reference_Manual_1987.pdf). Model faz BIU pozostaje przybliżony i nie stanowi pomiaru sprzętowego każdego rozkazu.

Instrukcje ze słowem pod nieparzystym adresem otrzymują dodatkowe dwa takty według [Intel 80286 PRM](https://bitsavers.trailing-edge.com/components/intel/80286/210498-005_80286_and_80287_Programmers_Reference_Manual_1987.pdf#page=214). Poprzednia kara czterech taktów nie odpowiadała tabeli Intela. Testy MOV w obu kierunkach wykryły różnicę. Dwa transfery mogą dodatkowo podlegać oczekiwaniu RAM.

Kontrola lokalna z tym samym BIOS-em, EGA, dyskietką, 2 MiB i zegarem 6 MHz dała po poprawce 1821,1 Dhrystones/s i 6,177 MHz Landmark w trybie szybkim. 86Box 7.0 dał 1671,8 i 6,083. Wynik Dhrystone różni się o 8,93% i pozostaje poza tolerancją 5%. W trybie exact przed poprawką i po niej uzyskano 479,4 i 5,422. Model BIU nadal używa przybliżonych faz transferu. IBM opisuje trzy takty transferu 16-bitowego z jednym stanem oczekiwania, a Intel dwa bez oczekiwania. Kod 86Box 7.0 ma dla 286/6 bazowy odczyt i zapis po dwa takty; jego obsługa PIT kanału 1 przełącza bit 4 portu 61h. Różne modele odświeżania i kolejek nie pozwalają przypisać całej różnicy jednemu źródłu. Brakuje porównania śladu instrukcji z pomiarem sprzętowym.

Kanał 1 PIT wyzwala odświeżanie AT, które zmienia bit 4 portu 61h. W dokładnym trybie żądanie zajmuje magistralę przez osiem taktów, a oczekujące żądania są scalane. DMA0 nie uczestniczy w tym procesie. Opis sprzętu znajduje się w [IBM Technical Reference](https://www.minuszerodegrees.net/manuals/IBM/IBM_5170_Technical_Reference_MAR86.pdf#page=39). Tryb szybki zachowuje przybliżony czas CPU bez tych postojów i stanów oczekiwania RAM.

Próba MCP z dokładnym taktowaniem uruchomiła FreeDOS i wykonała `A20TEST` oraz `XMSTEST` (`XMS OK`). Lokalny Dhrystone 2.1 Open Watcom `-2 -ms -os -fpc` dał 478,6 przebiegów/s przy 6 MHz i 653,8 przy 8 MHz, po 364 tikach BIOS-u. Próba 8 MHz użyła odizolowanej konfiguracji weryfikatora. Kontrola 8 MHz bez oczekiwania RAM i postojów odświeżania dała 930,3/s, a tryb szybki przy 6 MHz dał 1821,1/s. [Opublikowane wyniki 2.1](https://fossies.org/linux/privat/old/dhrystone-2.1.tar.gz/byperf) dla AT 8 MHz i Microsoft C 5.0 są znacznie wyższe, 1706–1784 zależnie od modelu pamięci i wariantu. Kompilatory i modele pamięci różnią się, a model dokładny wymaga kalibracji, więc wynik nie potwierdza zgodności wydajności. [TOPBENCH](https://gist.github.com/kubilus1/b8d58bb3f86e174238191197fdad99f0) publikuje wyniki 6 i 8 MHz, ale lokalnego programu do tego pomiaru brak.

### Korekta czasu adresowania

W [tabelach Intela 80286](https://bitsavers.trailing-edge.com/components/intel/80286/210498-005_80286_and_80287_Programmers_Reference_Manual_1987.pdf#page=214)
czas instrukcji obejmuje adresowanie. Dodatkowy takt dotyczy adresu
base + index + displacement. Usunięto osobne przesuwanie śladu o czasy
adresowania odziedziczone z modelu 8086. Czasy transferów i kolejki pozostają
przybliżone.

Na tym samym lokalnym obrazie DOS, BIOS-ie i EGA, przy 6 MHz i 2 MiB,
Dhrystone w trybie exact wzrósł z 479,4 do 505,4 przebiegów/s, a Landmark
z 5,422 do 5,423 MHz. Tryb fast dał 1821,1 i 6,177 MHz przed i po zmianie.
Porównanie z 86Box (1671,8 i 6,083) nadal nie spełnia tolerancji Dhrystone.
Ślad 5 mln taktów obejmował liczbę instrukcji, cykle CPU i postoje magistrali.
Ówczesny model transferu 4 + wait oraz obsługa REP wymagały dalszej weryfikacji.
Testy CPU 286 i PC w Release oraz rozruch FreeDOS 1.4 przez MCP przeszły.

Korekta REP MOVS zachowuje zdekodowaną instrukcję między wycinkami CPU.
Przerwanie wznawia dekodowanie od początku instrukcji, a błąd ochrony
wraca do początku instrukcji. Testy obejmują zmianę prefiksu, przerwanie,
odtworzenie migawki i błędy źródła oraz celu. [Intel 80286 PRM](https://bitsavers.trailing-edge.com/components/intel/80286/210498-005_80286_and_80287_Programmers_Reference_Manual_1987.pdf#page=300)
podaje 5 + 4 × CX bez stanów oczekiwania. Usunięto powtarzane opóźnienia
wewnętrzne, zachowując ówczesny model transferu 4 + wait. [Errata Intel](https://www.pcjs.org/documents/manuals/intel/80286/rep_restart/)
opisuje osobno przerwania zewnętrzne i błędy ochrony zależne od stepping.
W tych samych warunkach Dhrystone exact wzrósł z 505,4 do 529,4/s,
Landmark pozostał na 5,423 MHz. Rozbieżność względem 86Box pozostaje
poza tolerancją. Pomiar Release MOV/JMP best-of-five dał 14,5/16,5 ms
bez/z wait i 0 B alokacji, wobec 14,5/15,9 ms w poprzednim etapie.

### Korekta cyklu magistrali

[Intel 80286 Hardware Reference](https://www.dosdays.co.uk/media/intel/210760-002_80286_Hardware_Reference_Manual_1987.pdf#page=68)
opisuje fazy Ts i Tc oraz powtarzanie Tc przy oczekiwaniu. Model wykonuje
transfer słowa lub bajtu w dwóch taktach, z dodatkowym taktem oczekiwania
RAM systemowego. Dane są odczytywane lub zapisywane w Tc. Nieparzyste słowo
wymaga dwóch transferów. [IBM 5170 Technical Reference](https://www.minuszerodegrees.net/manuals/IBM/IBM_5170_Technical_Reference_MAR86.pdf#page=22)
podaje trzy takty dla magistrali 16-bitowej z jednym oczekiwaniem i sześć dla
8-bitowej z czterema oczekiwaniami. Model nie odwzorowuje jeszcze osobno
szerokości urządzeń 8-bitowych. Migawki starszego modelu zachowują już
pobrane bajty bez ponownego odczytu magistrali.

Przy tych samych obrazach, zegarze 6 MHz i 2 MiB RAM wynik exact wzrósł
z 529,4 do 871,5 Dhrystones/s, Landmark z 5,423 do 5,593 MHz. Wynik
86Box 7.0 wynosił 1671,8 i 6,083, więc tolerancja nadal nie jest spełniona.
Pozostają przybliżone przygotowanie pobrań i arbitraż odświeżania, które
model nalicza na granicach instrukcji. Potrzebny jest ślad równoległej pracy
EU, BIU i odświeżania do ustalenia ich udziału w różnicy. Release MOV/JMP
20 tys. kroków, najlepszy z pięciu przebiegów, dał 13,6/16,3 ms bez/z
oczekiwaniem RAM i 0 B alokacji. Testy CPU i PC oraz rozruch FreeDOS 1.4
przez MCP przeszły.

### Warunkowe REP i pomiar TOPBENCH

Histogram 500 tys. taktów Dhrystone wskazał ponowne dekodowanie prefiksu
CMPS/SCAS przy każdym wycinku. CMPS naliczał też 10 dodatkowych taktów
bezczynności przy powtórzeniu. [Intel 80286 PRM](https://bitsavers.trailing-edge.com/components/intel/80286/210498-005_80286_and_80287_Programmers_Reference_Manual_1987.pdf#page=300)
podaje 5 + 9 × N dla CMPS i 5 + 8 × N dla SCAS bez oczekiwań. Kod
86Box 7.0 nalicza odpowiednio 9 i 8 taktów na iterację. Zachowano
zdekodowaną instrukcję podczas kontynuacji i usunięto nadmiarowe opóźnienie.
Testy obejmują bajty, słowa, migawkę i ponowne dekodowanie po przerwaniu.
W próbce kontynuacja CMPS spadła z około 29,5 do 11,05 taktu, a SCAS
z 13 do 9. Dwa przebiegi histogramu obejmują jednak różne iteracje gościa.

Dhrystone exact wzrósł z 871,5 do 947,9/s, Landmark pozostał na 5,593 MHz.
Wynik 86Box 1671,8/s i 6,083 MHz nadal przekracza tolerancję.
TOPBENCH z lokalnego pakietu 0.40c wyświetla wersję 0.40b. Próba MCP
na kopii obrazu AT 6 MHz dała score 19, pamięć 1173 µs, adresowanie 393 µs,
opcodes 357 µs, wideo 227 µs i 3D 358 µs. Powtórzenie dało 1173/392/358/228/358 µs.
Brakuje porównania TOPBENCH
z identyczną konfiguracją referencyjną. Nadal potrzebny jest porównywalny
ślad wykonania 86Box do dalszej analizy BIU i odświeżania.

## T30 — DMA i czasy dysków

Opcja `exacttiming` włącza postoje DMA oraz przybliżony model obrotu i pozycjonowania napędów AT. Tryb szybki zachowuje dotychczasowe czasy. Transfer DMA bajtu lub słowa obciąża CPU o 10 taktów. Żądania odświeżania pozostają niezależne. Stan oczekującego transferu WD1003 i postojów DMA jest zapisywany w migawce.

Nominalny koszt wynika z pięciu taktów DMA przy zegarze równym połowie zegara CPU. [Opis magistrali PC/AT](https://vtda.org/books/Computing/SystemGuides/The%2080x86%20IBM%20PC%20and%20Compatible%20Computers%20-%204th%20Edition.pdf#page=508) omawia częstotliwości i cykl DMA. Model pomija koszt arbitrażu i dodatkowe stany READY.

[IBM AT High Capacity Diskette Drive](https://bitsavers.trailing-edge.com/pdf/ibm/pc/at/1502494_PC_AT_Technical_Reference_Mar84.pdf#page=488) podaje 360 obr./min, 500 kbit/s, 3 ms między sąsiednimi ścieżkami i 18 ms ustalania głowicy. Średnie oczekiwanie na obrót wynosi 83,3 ms, a transfer 512 B trwa 8,192 ms. W teście 15 równomiernych faz bez przestawiania głowicy suma wynosi 91,53 ms. Podane przez IBM 91 ms czasu dostępu jest osobną wielkością i nie służy jako wzorzec tego testu.

[IBM AT 20MB Fixed Disk Drive](https://minuszerodegrees.net/oa/OA%20-%20IBM%20PC%20AT%2020MB%20Fixed%20Disk%20Drive.pdf#page=11) podaje 3573 obr./min, 5 Mbit/s, 8,4 ms średniej latencji oraz 2/40/85 ms dostępu między ścieżkami, średnio i maksymalnie. Model interpoluje czas pozycjonowania i zakłada równomierne rozmieszczenie sektorów. W teście 17 faz bez przestawiania głowicy średnia rotacja i transfer wynoszą 9,22 ms, w tym 0,819 ms transferu. Testy faz potwierdzają zgodność z wartościami nominalnymi w granicy 15%, bez pomiaru fizycznego napędu.

Model obejmuje geometrię dyskietki 1,2 MB. Nie odtwarza rozruchu silnika, ładowania głowicy, szczelin sektorów ani dokładnej kolejności arbitrażu DMA. Przenosi dane sektora zbiorczo po upływie czasu. Inne geometrie dyskietek zachowują poprzedni model. Weryfikacja rzeczywistego czasu całego dostępu z losowym pozycjonowaniem wymaga pomiaru sprzętowego.

Próba MCP na bieżącym buildzie z `exacttiming` uruchomiła FreeDOS z kopii HDD.
[ATDISK](../../tools/dos/pctest/README.md) potwierdził odczyt sektora rozruchowego HDD i włożonej dyskietki 1,2 MB przez INT 13h. Program wykonał reset i ponowienie odczytu po błędzie BIOS-u. Testy PC obejmują również maskowanie DMA, granice czasu i migawkę oczekującego odczytu WD1003.

Pomiar Release na pustej magistrali, najlepszy z pięciu przebiegów, dał dla `AtBus.Advance(6)` × 5 mln 389,5 → 409,3 ms przy 6 MHz, 323,6 → 337,4 ms przy 10 MHz i 392,5 → 416,5 ms przy 10 MHz z COM1. `Machine.Run` dla 3 mln taktów dał odpowiednio 25,2 → 25,0 ms, 23,7 → 24,3 ms i 28,1 → 24,4 ms. Wszystkie pomiary alokacji wyniosły 0 B. Powtórzenia wykazały wyższy czas `Advance`; wyniki zależą od obciążenia hosta.

## T31 — przerwania i zegary

Testy urządzeń obejmują tryby PIT 0–5, bramki, zatrzask odczytu i granice taktów,
maski PIC, IRR/ISR, EOI, kaskadę oraz polecenia i kolejki 8042. ICW1 zeruje
IRR i ISR, a utrzymany sygnał kaskady nie tworzy nowego zbocza. Model PIC
upraszcza przebieg INTA i nie emuluje wszystkich przypadków przerwania pozornego.

Na AT bit 4 portu 61h zmienia się na zboczu OUT1 PIT. Na XT impuls PB7
czyści zatrzask klawiatury, a przełączniki SW1 są odczytywane przez PC0–PC3
z wyborem połówki przez PB3. Odczyt rejestru C RTC kasuje flagi i zwalnia IRQ8.
RESET zachowuje kalendarz i RAM, kasuje bity włączenia przerwań i SQWE.
Ustawienie SET wstrzymuje aktualizację i kasuje UIE.
Reset dzielnika zatrzymuje zegar i przerwania okresowe. Po jego zwolnieniu
pierwsza aktualizacja następuje po pół sekundy.

Podstawy stanowią [Intel 8259A](https://www.scs.stanford.edu/26sp-cs212/pintos/specs/8259A.pdf),
[Intel 8253](https://datasheet.lcsc.com/datasheet/pdf/8183a3872317c3c0684882d5099c342c.pdf?productCode=C3231603),
[Motorola MC146818A](https://www.scs.stanford.edu/23wi-cs212/pintos/specs/mc146818a.pdf) oraz
[IBM PC/XT Technical Reference](https://bitsavers.trailing-edge.com/pdf/ibm/pc/xt/6361459_PC_XT_Technical_Reference_Apr84.pdf).
Model 8042 i RTC nie odtwarza elektrycznych czasów sygnałów ani pełnego
przebiegu oscylatora. [ATIRQ](../../tools/dos/pctest/README.md) sprawdza
interfejsy przez program DOS.

Próba rozruchu syntetycznej dyskietki 360 KB na 5160 z lokalnym BIOS-em
GLaBIOS 5150 zatrzymała się przed wczytaniem sektora. Brak osobnego BIOS-u
5160 ogranicza weryfikację klawiatury XT w działającej maszynie. Zatrzask PB7
i wybór przełączników sprawdzają testy jednostkowe.

Na bieżącym buildzie MCP uruchomiło FreeDOS i `ATIRQ` z wynikiem `PIC OK`,
`REFRESH OK`, `PIT OK`, `RTC OK`, `KBC OK`. Testy urządzeń przeszły 211/211,
mapowania 124/124, a testy maszyn PC 505 z 4 pominiętymi. Pomiar Release
`AtBusPerformanceTests`, najlepszy z pięciu przebiegów, dał dla `Advance(6)`
× 5 mln 405,9 ms przy 6 MHz, 337,6 ms przy 10 MHz i 423,8 ms przy 10 MHz
z COM1. Alokacje wyniosły 0 B. Wyniki zależą od obciążenia hosta.

## T32 — rozruch i ustawienia AT

Na bieżącym buildzie MCP uruchomiło FreeDOS 1.4 z dyskietki 1,2 MB oraz
PC DOS 3.30 z dyskietki 360 KB. `VER` potwierdził PC DOS 3.30. Zapis pliku
na kopii dyskietki, odczyt, odmontowanie, ponowne zamontowanie i reset
zakończyły się poprawnie. Obraz PC DOS ma SHA256
`402EFC0F1A4895215CDFDBF851EC678A539A6A929A9C729C43B433970536B432`.
Obraz FreeDOS 1.4 ma SHA256
`03DF6088BE016E57A6C44275F5BB9AB0244DB71DE1360957FD76BA83243B6A77`.
Próba nie wymagała ręcznej korekty ustawień POST. Nie rejestrowano
elektrycznych kodów portu 80h.

FreeDOS z kopii HDD uruchomił FDXMS286 0.03 i wykrył 983040 B pamięci
rozszerzonej. `ATA20` potwierdził zrównoważone lokalne włączenie i wyłączenie
A20 przez XMS, `XMSTEST` alokację i transfer w obie strony. `A20TEST`
pokazał A20 OFF oraz 0363h KiB największego wolnego bloku. `ATBIOS` wykonał
INT 15h/87h. INT 15h/88h zwrócił 0000h po przejęciu go przez sterownik XMS.
Takie zachowanie opisuje [specyfikacja XMS](https://ps-2.kev009.com/basil.holloway/ALL%20PDF/Microsoft_XMS_3%5B1%5D.0_Specification.pdf).
`ATCMOS` potwierdził sumę kontrolną CMOS i pamięć podstawową z INT 12h.
Testy konfiguracji płyty sprawdzają rejestry pamięci CMOS dla 2, 4 i 8 MiB.
Zapis i ponowny odczyt pliku na kopii HDD również przeszły po ponownym zamontowaniu.
Instrukcja budowania diagnostyk znajduje się w [programach DOS](../../tools/dos/pctest/README.md).
Profil `pc5170-vga` z dołączonym AdLib uruchomił FreeDOS i wykonał `VER`.
Dawny identyfikator `at-games-vga-adlib` nie występuje w bieżącym katalogu profili.
Pomiar Release `pc-at-idle` na obrazie 10 MB o SHA256
`B3D7AE5A9558A209245EB441C65D89A77C128CE7FB19D3F587BAD3AA496B0B8A`
dał 47,682–51,286 ms na 3 mln taktów i 0 B alokacji we wątku.
Pierwszy obraz HDD miał geometrię spoza tabeli BIOS-u i nie spełniał warunku
istniejącego testu wydajności. Pomiar powtórzono na obrazie z tabeli.

Lokalny PC DOS 3.30 nie zastępuje niezależnej próby MS-DOS. Brak osobnego
zweryfikowanego obrazu MS-DOS i oryginalnego HIMEM.SYS pozostawia te próby
otwarte. FDXMS286 jest zamiennikiem XMS dla 286. Odczyt CMOS sprawdza
rejestry widziane przez DOS, pełna interaktywna konfiguracja BIOS Setup
nie była objęta próbą.

## Ograniczenia

- Nieudokumentowane zachowania i pełna zgodność trybu chronionego wymagają
  osobnej weryfikacji poza korpusem SST trybu rzeczywistego.
- Lokalny BIOS 01/10/84 nie obsługuje typu HDD 47. Dla próby 10 MB użyto geometrii
  306/4/17. Obrazy o innej geometrii wymagają zgodnego BIOS-u.
- Wynik czasu zależy od hosta. Pomiar bezczynności rejestruje faktyczne takty,
  czas ścienny i alokacje, a nie dokładność sprzętową każdego taktu.
- Atlas286 PB686 nie jest BIOS-em opracowanym dla IBM 5170. Rozruch i wybrane
  usługi INT 15h nie potwierdzają pełnej zgodności urządzeń i usług BIOS-u.

## Powiązane materiały

- [PC](machines/pc.md)
- [Atlas286](pc-at-atlas286.md)
- [Programy DOS i pomiar bezczynności](../../tools/dos/pctest/README.md)
- [Próba rozruchu dyskietki przez MCP](../../scripts/check-pc-at-5170-floppy-mcp.py)

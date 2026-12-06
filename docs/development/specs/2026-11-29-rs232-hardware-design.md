# RS-232 jak na prawdziwym sprzęcie: wspólna warstwa i C64

Projekt etapów 1 i 2. Dalsze etapy (VIC-20 i Plus/4, ZX Spectrum, Atari) dostaną osobne dokumenty.

## Po co

Oryginalne programy terminalowe mają działać tak, jak na prawdziwym sprzęcie: z tym samym rozszerzeniem, rejestrami
i przewodami, bez sztuczek w emulatorze. Pierwszym programem sprawdzającym jest CCGMS Future 0.2 (licencja BSD
3-Clause), który ma osobne sterowniki dla portu użytkownika, UP9600 i SwiftLink/Turbo232.

## Stan obecny (sprawdzony w kodzie)

- Kabel (`SerialLink`) przenosi same bajty: bez prędkości, formatu ramki i linii sterujących.
- C64: na porcie użytkownika działają tylko TXD (PA2) i RXD (PB0 z FLAG2). Czas bitu `C64CycleRs232Binding` czyta
  z `$0299/$029A`. W sterownikach CCGMS nie ma żadnego zapisu pod te adresy; mają własne tablice czasów.
- Plus/4 (`Plus4Acia6551`): DCD i DSR w statusie są zawsze aktywne, także bez urządzenia. Zapis rejestru statusu robi
  pełny reset, razem z rejestrem sterującym (prędkość, format).
- SuperPET (`SuperPetAcia6551`): DCD i DSR są domyślnie nieaktywne, a `SetModemLines` nigdy nie jest wołane. Programowy
  reset zeruje bity 0–4 rejestru komend.
- Żaden z tych układów nie wstrzymuje nadajnika linią CTS.

## Cele

1. Druga strona kabla ma własne ustawienia linii. Gdy nie pasują do ustawień programu, dane wychodzą przekłamane.
2. Linie DTR, RTS, CTS, DSR, DCD i RI działają w obie strony.
3. Jeden układ 6551 zgodny z kartą katalogową, wspólny dla Plus/4, SuperPET i SwiftLink.
4. C64 ma do wyboru realne rozszerzenia: port użytkownika, UP9600, SwiftLink i Turbo232.
5. CCGMS Future działa z każdym z nich w obie strony, a automatyczny test to potwierdza.

## Poza zakresem

- Poziomy napięć RS-232, zniekształcenia sygnału, długość kabla.
- Samoczynne dopasowanie prędkości przez modem (decyzja D2).
- SwiftLink pod `$D700` (przeróbka płyty C128) i zwora IRQ (używana pod CP/M).
- C128, interfejsy równoległe, karty sieciowe (RR-Net, WiC64).
- Starsza maszyna `C64Machine` (aplikacja używa `C64CycleMachine`) zostaje bez nowych interfejsów.
- Etapy 3–5. VIC-20 i Kaypro do tego czasu działają jak dziś.
- Zapis stanu urządzenia po drugiej stronie kabla w save state.

## Rozważane podejścia

| Podejście | Zaleta | Wada |
|---|---|---|
| 1. Kabel bajtowy z ustawieniami | najmniej pracy | porty obsługiwane programowo nadal wymagają sztuczek |
| 2. Sygnały aż do każdego urządzenia | najwierniejsze | każde urządzenie potrzebuje własnego UART i zegara |
| **3. Wspólny UART po stronie urządzenia (wybrane)** | wierność tam, gdzie widzi ją program; terminal i modem dalej operują na bajtach | pojedyncze ramki z układów scalonych przelicza funkcja, nie ciągły przebieg |

Wybrane przez właściciela projektu 2026-11-29.

## Etap 1: wspólna warstwa

### Ustawienia i linie

- Ustawienia drugiej strony: prędkość (50–230400 bit/s), bity danych 7 lub 8, parzystość (brak, parzysta,
  nieparzysta), bity stopu 1 lub 2, sterowanie przepływem (brak albo RTS/CTS).
- Linie opisujemy logicznie (`true` = aktywna). Polaryzację na pinach i w rejestrach ustala adapter maszyny.
- Od komputera: DTR i RTS. Od urządzenia: CTS, DSR, DCD, RI.
- Urządzenie, które nie zgłasza własnych linii, trzyma CTS, DSR i DCD aktywne, a RI nieaktywne.
- Modem: DCD aktywne tylko podczas połączenia (także z numerem 100). Opadnięcie DTR rozłącza, tak jak zaleca
  nota SwiftLink dla modemów Hayes. RI zostaje nieaktywne, bo modem nie przyjmuje połączeń przychodzących.
- Pętla zwrotna jest wtyczką: TXD→RXD, RTS→CTS, DTR→DSR i DCD. Zwraca bity w ustawieniach nadawcy.
- Przy sterowaniu RTS/CTS urządzenie nie zaczyna nowej ramki, gdy RTS jest nieaktywne.

### Dwie drogi do komputera

- **Piny** (porty obsługiwane programowo): wspólny UART po stronie urządzenia próbkuje TXD i nadaje RXD w cyklach
  zegara maszyny. Czas bitu wynika wyłącznie z jego ustawień. Odczyt `$0299` znika z toru C64.
- **Ramki** (układy z własnym generatorem prędkości, np. 6551): układ oddaje bajt razem ze swoimi ustawieniami.
  Czysta funkcja buduje przebieg ramki według nadawcy i próbkuje go według odbiorcy; zwraca bajt oraz błąd ramki
  i parzystości. Działa w obie strony. Ograniczenie: każdą ramkę liczy osobno, więc przy złej prędkości nie
  odtwarza rozjechania się kolejnych ramek.
- Bajt z błędem trafia dalej taki, jaki został odczytany, jak w prawdziwym UART. Liczniki błędów ramki i parzystości
  widać w panelu i przez MCP.
- Maszyny jeszcze nieprzerobione (VIC-20, Kaypro) zostają przy obecnej drodze bajtowej; ich ustawień nie
  porównujemy z urządzeniem, a panel to zaznacza.

### Układ 6551

Jedna klasa zastępuje obie obecne. Źródło: karta MOS 6551.

- Status: bit 5 = DCD, bit 6 = DSR; 0 oznacza aktywną linię, 1 nieaktywną. Zmiana DCD lub DSR zgłasza przerwanie, gdy DTR jest włączony
  i przerwanie odbiornika nie jest wyłączone (bit 1 rejestru komend = 0). Źródło warunku: karta WDC W65C51N, opis
  bitów 5 i 6 statusu („unless bit 1 of the Command Register (IRD) is set”); skan karty MOS jest w tym miejscu
  nieczytelny. Bez tego warunku BASIC 4, który ustawia komendę `$0B`, zawiesza się po podłączeniu urządzenia.
- CTS nieaktywne wyłącza nadajnik. CTS nie ma bitu w żadnym rejestrze.
- Rejestr komend: bit 0 steruje DTR i włącza odbiornik; bity 2–3 sterują przerwaniem nadajnika, RTS i BREAK.
- Programowy reset (zapis rejestru statusu): kasuje przepełnienie i ustawia bity 4–0 rejestru komend na `00010`.
  Rejestr sterujący zostaje bez zmian.
- Prędkości z bitów 0–3 rejestru sterującego dla kwarcu 1,8432 MHz; kwarc jest parametrem (SwiftLink ma podwójny).
- Parzystość i długość słowa wchodzą do ramki.
- Save state SuperPET zachowuje obecne pola. Zapisy sprzed zmiany muszą się nadal wczytywać.
- Port bez podłączonego urządzenia: SuperPET i Plus/4 zgłaszają DCD i DSR jako nieaktywne.

### Interfejs i MCP

- Panel „Port RS-232”: wybór interfejsu (gdy maszyna ma ich kilka), urządzenia, prędkości, formatu i sterowania
  przepływem; wskaźniki sześciu linii; liczniki błędów.
- `emulator_control`: nowe akcje `serial_configure` (parametry `baud`, `format` np. `8N1`, `flow`) i
  `serial_interface` (`interfaceId`); odpowiedź `serial` dostaje `settings`, `lines`, `errors`, `interfaces`,
  `interface`. Kontrakt w `EmulatorExtensionContracts.cs` lub `SerialContracts.cs`.
- Napisy w obu plikach resx. Zero logiki w code-behind.

## Etap 2: C64

Interfejs to coś, co fizycznie wkłada się do komputera. Dostępny jest naraz jeden:

| `interfaceId` | Sprzęt |
|---|---|
| `none` | nic |
| `userport` | adapter lub modem na porcie użytkownika (domyślny) |
| `up9600` | to samo z okablowaniem UP9600 |
| `swiftlink-de`, `swiftlink-df` | SwiftLink pod `$DE00` albo `$DF00`, NMI |
| `turbo232-de`, `turbo232-df` | Turbo232 pod tymi samymi adresami, NMI |

Zmiana interfejsu resetuje maszynę, jak wymiana sprzętu przy wyłączonym komputerze.

### Port użytkownika

PB0 = RXD (złączone z FLAG2), PB1 = RTS, PB2 = DTR, PB3 = RI, PB4 = DCD, PB6 = CTS, PB7 = DSR, PA2 = TXD.
Poziomy TTL. DSR i CTS są aktywne w stanie wysokim: KERNAL zgłasza błąd, gdy bit 7 (`$EF0C`, `$F453`) albo bit 6
(`$EF0F`) rejestru `$DD01` jest niski. Sterownik CCGMS rozłącza, opuszczając DTR (PB2). DCD i RI KERNAL nie sprawdza
(decyzja D6).

### UP9600

Okablowanie według artykułu M. Steila: do zwykłego portu dochodzą mostki PA2–SP1, PB0–SP2, PB0–FLAG2
i PB7–CNT2. TXD jest wspólnym stanem PA2 i wyjścia SP1 układu CIA1 (niski wygrywa). Odbiór taktuje timer B układu
CIA2 przez PB7→CNT2, a bajt składa rejestr przesuwny CIA2. Zwykłe sterowniki portu użytkownika działają z tym
okablowaniem bez zmian.

**Ryzyko:** od dokładności układu CIA co do cyklu zależy, czy 9600 bit/s zadziała. Wyjścia timerów na PB6/PB7
i wyjście SP są w `C64Cia`, ale nie sprawdziłem, czy impuls PB7 dociera dziś do złącza. Plan zaczyna etap 2 od
sondy z prawdziwym sterownikiem; jeśli CIA wymaga poprawek, ich testy muszą utrzymać zielone obecne testy CIA.

### SwiftLink i Turbo232

Źródła: noty aplikacyjne SwiftLink-232 i „Turbo232 Programming”.

- 6551 w oknie I/O1 (`$DE00`) albo I/O2 (`$DF00`), przerwanie na linii NMI. Maszyna cyklowa przekazuje już NMI
  z kartridża (`C64CycleMachine.Step`).
- Kwarc 3,6864 MHz, więc każda prędkość z tabeli 6551 jest dwa razy większa (maks. 38400).
- DCD i DSR są zamienione na wejściach układu: bit 5 statusu pokazuje DSR modemu, bit 6 jego DCD.
- DCD, DSR i CTS mają podciągnięcie: niepodłączone są aktywne. RI nie istnieje.
- SwiftLink powtarza cztery rejestry w całym oknie. Turbo232 powtarza je co 32 bajty i ma rejestr `+7`: bit 2 (tylko
  do odczytu) = tryb szybki, bity 0–1 = 230400, 115200, 57600 (`11` zarezerwowane). Tryb szybki włącza zero
  w bitach 0–3 rejestru sterującego.
- Zajmuje port rozszerzeń: włożenie SwiftLink wyjmuje kartridż z grą i odwrotnie.

## Testy

- **Funkcja ramek i UART:** zgodne ustawienia przenoszą wszystkie 256 wartości; zła prędkość, długość słowa albo
  parzystość daje przekłamanie i właściwy licznik błędów.
- **6551:** każdy punkt z sekcji o układzie ma osobny test.
- **Okablowanie:** test na każdy pin i mostek, w obie strony; kartridż: adresy, zamiana DCD/DSR, NMI, rejestr `+7`.
- **KERNAL (prawdziwe ROM-y):** `OPEN 2,2,0,CHR$(...)` przy 300 i 2400 bit/s, w obie strony.
- **CCGMS Future 0.2** (`ccgms.prg` spoza repozytorium, domyślnie
  `E:\emulators\rs232-terminals\ccgms-0.2\ccgms.prg`, SHA-256
  `33994e835a0c6f3b7b805b0fe97a921266f2f0576b89ea9622887cc2ae92fde5`; bez pliku testy się pomijają):
  - dla portu użytkownika przy 2400, UP9600 przy 9600 i SwiftLink przy 38400: program startuje, wysyła wpisany tekst,
    pokazuje tekst przysłany z urządzenia, w obie strony bez zgubionych bajtów przy ciągłym strumieniu 1 KB.
    UP9600 i SwiftLink dostają w tym teście sterowanie RTS/CTS po stronie urządzenia, bo ich sterowniki go używają.
    CCGMS ma bufor 256 bajtów i jego autorzy ostrzegają, że przepełnia się, gdy ekran nie nadąża. Jeśli port
    użytkownika przy 2400 bez sterowania przepływem gubi z tego powodu bajty, test zapisuje to jako zachowanie
    programu, po wykazaniu, że emulator dostarczył wszystkie;
  - przy złej prędkości urządzenia tekst jest przekłamany;
  - „rozłącz” (C=+RUN/STOP) opuszcza DTR i modem kończy połączenie;
  - wybranie numeru 100 w modemie kończy się `CONNECT` i echem;
  - pobranie pliku XMODEM przy 2400 przez port użytkownika (przy tej prędkości autorzy testują transfery; w README
    wymieniają znane błędy XMODEM na UP9600 i na SwiftLink z prawdziwym 6551).
- **Regresja:** wszystkie obecne testy i scenariusze MCP dla SuperPET i Plus/4.
- **W aplikacji przez MCP:** scenariusz CCGMS dla każdego interfejsu i zrzut panelu.

Turbo232 w trybie szybkim sprawdzają tylko testy rejestrów, bo CCGMS kończy się na 38400.

## Zasady

- ROM-y i pobrane programy nigdy nie trafiają do gita. W repozytorium nie ma też kodu przepisanego z CCGMS.
- Modem sieciowy zachowuje blokadę adresów lokalnych.
- 0 ostrzeżeń, aktualizacja checklisty, roadmapy, `AGENTS.md` i `new-machine-pattern.md`.
- Etap 1 kończy się działającą całością i można go scalić osobno przed etapem 2.

## Moje decyzje do sprawdzenia

- **D1.** Domyślne ustawienia urządzenia to 2400 8N1 bez sterowania przepływem (domyślna prędkość CCGMS).
- **D2.** Modem nie dopasowuje prędkości sam. Ustawiasz ją jak w terminalu. Wiele modemów z epoki rozpoznawało ją
  po `AT` (to wiedza ogólna, nie sprawdziłem jej w źródle); można to dodać później.
- **D3.** Domyślnym interfejsem C64 jest `userport`, żeby obecne programy działały jak dotąd. Uwaga: kto dziś
  korzysta z portu przy prędkości innej niż 2400, będzie musiał ustawić ją też po stronie urządzenia.
- **D4.** Port bez urządzenia w SuperPET i Plus/4 pokazuje linie jako nieaktywne. Nie mam źródła na stan wiszących
  wejść w tych maszynach.
- **D5.** SwiftLink i kartridż z grą wykluczają się, bo mają jedno złącze.
- **D6.** DCD i RI na porcie użytkownika są aktywne w stanie wysokim, jak DSR i CTS. Nie mam na to źródła.

## Zostawione wykonawcy

Nazwy typów i plików, rozkład na projekty, kolejność zadań w planie, wygląd wskaźników linii.

## Źródła

- CCGMS Future, sterowniki `rs232lib/` — https://github.com/mist64/ccgmsterm (lokalnie
  `E:\emulators\rs232-terminals\ccgmsterm`)
- M. Steil, UP9600 — https://www.pagetable.com/?p=1656
- MOS 6551, karta katalogowa — https://6502.org/documents/datasheets/mos/mos_6551_acia.pdf
- SwiftLink-232 Application Notes — http://www.zimmers.net/anonftp/pub/cbm/manuals/cmd/swiftLink-232-application-notes-revised.pdf
- Turbo232 Programming — https://ar.c64.org/wiki/Turbo232_Programming.txt

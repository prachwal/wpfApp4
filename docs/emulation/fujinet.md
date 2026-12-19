# FujiNet dla Atari 800/XL przez NetSIO — projekt

Status: **poziomy A i B sprawdzone z prawdziwym FujiNet-PC** (A: CONFIG, dysk z karty SD, odczyt HTTP przez `N:`; B: `N:` przez własną procedurę SIO; zob. „Odbiór z prawdziwym FujiNet-PC”).

Legenda pewności: **[N]** dokument i kod `fujinet-emulator-bridge`, **[W]** kod `fujinet-firmware`,
**[D]** decyzja projektowa, **[?]** niepotwierdzone.

## Cel

Emulowane Atari korzysta z programu **FujiNet‑PC** (oprogramowanie FujiNet uruchomione na komputerze) tak, jak
prawdziwe Atari z urządzenia na szynie SIO: dyski z sieci i urządzenia `N:`. Nie przepisujemy FujiNet.

## Źródła

- [fujinet-emulator-bridge](https://github.com/FujiNetWIFI/fujinet-emulator-bridge): `netsio.md`, `netsiohub/*.py`,
  `netsio.atdevice`. **Pliku licencji nie znaleziono** (jeden plik ma własny, liberalny nagłówek), więc kodu nie
  kopiujemy.
- [fujinet-firmware](https://github.com/FujiNetWIFI/fujinet-firmware) (**GPL‑3.0**): `lib/bus/sio/NetSIO.h/.cpp`,
  `fujinet_pc.cmake`, `build-sh.md`.
- `netsio.md` jest miejscami nieaktualny (np. nie opisuje `BUS_IDLE`); przy różnicy rozstrzyga kod.

## Architektura

```text
Atari (nasza emulacja)  ⇄  rola „huba” w aplikacji  ⇄ UDP 9997 ⇄  FujiNet‑PC
```

W oryginale pośredniczy hub w Pythonie, napisany dla Altirry (TCP 9996). **[D]** Rolę huba piszemy w C#: FujiNet
jest zwykłym klientem UDP, więc na poziomie protokołu Python nie jest potrzebny. To **wniosek z kodu**;
`netsio.md` stwierdza, że w chwili pisania żaden emulator Atari nie mówił NetSIO bezpośrednio, a my nie
znaleźliśmy takiego przypadku **[?]**.

## Protokół NetSIO [N][W]

Datagram: 1 bajt typu, potem dane. Port domyślny 9997.

| Typ | Nazwa | Kierunek | Dane |
|---|---|---|---|
| `01` / `02` | bajt / blok danych (do 512 B) | oba | dane |
| `09` | bajt z synchronizacją | emulator → FujiNet | bajt, numer |
| `11` / `18` | COMMAND włączony / wyłączony z synchronizacją | emulator → | — / numer |
| `20` / `21` | silnik magnetofonu | emulator → | — |
| `30`–`41` | PROCEED i INTERRUPT (logika ujemna) | FujiNet → | — |
| `80` | zmiana prędkości | oba | u32 LE |
| `81` | odpowiedź synchronizacji | FujiNet → | numer, typ (0 brak, 1 jest), bajt ACK, u16 LE rozmiar |
| `88` | przerwa na szynie | FujiNet → | u16 LE ms |
| `C0`–`C7` | rozłączenie, połączenie, ping, pong, „żyję?”, odpowiedź, stan i przyznanie kredytu | patrz niżej | |
| `FE` / `FF` | ciepły / zimny reset | emulator → | — |

- Połączenie: ping `C2` → `C3`, potem `C1`; hub przyznaje kredyt `C7` = 3. FujiNet wysyła `C4` po 1 s ciszy,
  a po 5 s bez odpowiedzi łączy się od nowa. Hub usuwa klienta po 30 s.
- Kredyt: blok danych, PROCEED, zmiana prędkości, odpowiedź synchronizacji i przerwa zużywają po 1; przy zerze
  FujiNet wysyła `C6` i czeka.
- Ramka polecenia: `11`, blok 5 B (4 B + suma), `18` z numerem. Ramka danych do zapisu: bloki `02`, suma jako `09`.
  Odpowiedź `81` niesie ACK `'A'` albo NAK `'N'`.
- Limit oczekiwania huba na `81`: 100 ms. Skrócona odpowiedź `81` bez wszystkich pól jest ignorowana.
- Szczegół oryginału: komunikaty rozsyłane przez hub do FujiNet mają dodatkowy bajt na końcu, który FujiNet
  odrzuca przy blokach danych. **Trzeba to odtworzyć**, inaczej bloki będą ucinane [N][W].
- Prędkość różniąca się o ponad 10% powoduje, że FujiNet celowo przekłamuje bajty.

W pułapce SIO pole `DSTATS` interpretuje się zgodnie z konwencją Atari: `$40` oznacza odbiór do komputera, `$80` wysyłanie z komputera. NAK zwraca status 139, a błąd sumy otrzymanej ramki 143. Potwierdzenie kierunków: [Atari Home Computer Technical Reference Notes](https://www.atarimania.com/documents/atari-800-technical-reference-notes.pdf#page=99).

## Czas

ACK lub NAK musi dotrzeć do Atari w oknie **850 µs – 16 ms** czasu Atari. Sieć trwa dłużej, dlatego emulator
**wstrzymuje czas Atari** do odpowiedzi `81`, a potem odlicza opóźnienie już w czasie emulacji.

## Wpięcie w emulator — dwa poziomy

Jeśli w aplikacji jest podłączona lokalna drukarka Atari `printer-fx80`, jej SIO handler przejmuje urządzenie `$40` (P:) przed FujiNet. Po odłączeniu drukarki `$40` wraca do routingu FujiNet. Pozostałe identyfikatory urządzeń, w tym D1: `$31`, zachowują dotychczasowe zasady routingu.

Dziś stacja D1: obsługuje wywołanie systemowe SIO przechwycone pod `$E459` (`AtariSioDiskDrive.HandleSio`); istnieje
też model procesora stacji 810, a POKEY ma linie szeregowe wejścia i wyjścia.

| Poziom | Jak | Zakres |
|---|---|---|
| A (najpierw) | transakcja z pułapki `$E459` idzie przez NetSIO | programy używające systemu: start z dysku, CONFIG, `N:` przez system **[?]** |
| B | bajty przez POKEY, linia COMMAND z PIA, PROCEED/INTERRUPT | programy z własnymi procedurami i przyspieszone SIO |

### Poziom B

- **Wysyłanie:** POKEY zgłasza każdy wysłany bajt SEROUT, a szyna linię COMMAND (PIA CB2 ustawione jako wyjście w stanie niskim). Po zwolnieniu linii idzie ramka `11`, `02` (5 B), `18`; przed nią `80`, jeśli prędkość POKEY się zmieniła.
- **Synchronizacja:** emulacja czeka na `81` (do 100 ms). Przy zapisie `81` niesie `write_size` (dane i suma); po tylu bajtach ostatni idzie jako `09` i emulator znów czeka [N][W]. Pozostałe bajty bez zaplanowanej synchronizacji idą jako `01`.
- **Odbiór:** ACK trafia do SERIN po 850 µs i czasie jednego bajtu, kolejne bajty co `10 / prędkość` według `80` od FujiNet; POKEY zgłasza przerwanie szeregowe jak przy zwykłym odbiorze.
- **PROCEED i INTERRUPT:** logika ujemna na CA1 i CB1 układu PIA; w spoczynku obie linie są w stanie wysokim.
- **Lokalna D1:** gdy jest w niej dyskietka, ramki dla `$31` nie idą do FujiNet. Stacja lokalna działa tylko przez systemowe SIO, więc program z własną procedurą nie dostaje od niej odpowiedzi.
- **Uproszczenia:** bajty trafiają do SERIN w całości, nie bit po bicie (program próbkujący linię danych przez SKSTAT bit 4 nie zadziała); różnica prędkości nie przekłamuje bajtów odbieranych; nie ma ponowień — to zadanie procedury SIO programu. Linii silnika magnetofonu (`20`/`21`) nie wysyłamy.
Pierwszeństwo ma lokalny obraz: gdy w D1: jest dyskietka, jej obsługuje emulator, a przy pustej D1: polecenia idą do FujiNet. Pozostałe urządzenia i numery stacji zawsze idą do FujiNet.

## Zależność od FujiNet‑PC — główne ryzyko

- `fujinet_pc.cmake` ma gałąź dla Windows (m.in. `ws2_32`, cel `dist`), ale instrukcja budowania nie opisuje
  Windows. Gotowy pakiet Windows znaleziono i sprawdzono jak niżej; budowy ze źródeł nie sprawdzono.
- Budowa ze źródeł wymaga CMake, kompilatora C++20 i MbedTLS 3.x.
- Program uruchamia i konfiguruje użytkownik; aplikacja go nie dołącza (GPL‑3.0) i nie instaluje.

**Etap 0:** sprawdzono gotowy FujiNet-PC na Windows z prostym testowym hubem UDP. Budowy ze źródeł i zgodności z pełnym hubem jeszcze nie sprawdzono.

## Wątki i oczekiwanie na sieć

Transakcja SIO poziomu A czeka na odpowiedź w wątku emulacji, pod blokadą sesji, najdłużej przez czas z pola `DTIMLO`; poziom B czeka tylko na synchronizację `81`, najwyżej 100 ms. Odczyty stanu FujiNet nie biorą tej blokady, a takt interfejsu czeka na nią najwyżej 20 ms i wtedy pomija odczyt kontrolera oraz odświeżenie debuggera. Inne operacje wymagające sesji (np. polecenia użytkownika lub MCP) mogą w tym czasie czekać. Zatrzymanie pętli (wyłączenie, reset, odłączenie FujiNet) anuluje oczekiwanie.

W Windows wysyłka do zamkniętego portu UDP powoduje błąd `ConnectionReset` przy następnym odbiorze; hub go pomija i działa dalej. Nowy proces FujiNet‑PC na innym porcie źródłowym zostanie przyjęty dopiero po wygaśnięciu poprzedniego klienta (30 s).
## Bezpieczeństwo

- Hub nasłuchuje **tylko na pętli zwrotnej** **[D]**. Prawdziwe urządzenie FujiNet w trybie „SIO over Network”
  wymagałoby nasłuchu w sieci lokalnej: osobna, jawna zgoda; protokół **nie ma uwierzytelniania**.
- **Ważne:** połączenia z internetem wykonuje FujiNet‑PC, więc **nasza blokada adresów lokalnych go nie
  obejmuje**. Aplikacja musi to napisać przy włączaniu.
- Pierwszy klient wygrywa; kolejne połączenia są odrzucane i logowane.

## Interfejs, MCP, zapamiętywanie

Urządzenie `fujinet` w `set_expansion`; stan w UI i MCP obejmuje port, połączenie, cztery bajty ostatniego polecenia i liczbę zwróconych statusów timeout (138).
Jedno Atari na jeden port. Pole portu jest w interfejsie, ale **nie zapisuje się z kafelkiem i nie da się go ustawić przez MCP**; zgodność z opcją portu FujiNet‑PC jest niesprawdzona **[?]**. Zapis i odczyt stanu przy włączonym FujiNet są odmawiane z podanym powodem.

## Etapy i kryteria odbioru

| Etap | Zakres | Test |
|---|---|---|
| 0 | FujiNet‑PC na Windows | działa i wysyła ping |
| 1 | hub: połączenie, kredyt, utrzymanie | test z udawanym klientem UDP |
| 2 | poziom A | start CONFIG i dysk zamontowany z FujiNet |
| 3 | `N:` | program pobiera dane z serwera testowego |
| 4 | poziom B | program z własną obsługą SIO |

Testy automatyczne używają udawanego FujiNet; test z prawdziwym FujiNet‑PC jest ręczny.

Nakład: **średni** dla poziomu A, **duży** z poziomem B.

## Odbiór z prawdziwym FujiNet-PC (2026-12-01)

Program: `fujinet.exe` z pakietu 2602.2 (poniżej; SHA-256 pakietu sprawdzone), `FujiNet v1.5.2 (ATARI)`. Plik nie ma podpisu cyfrowego. Uruchomienie z katalogu `fujinet-pc`: `fujinet.exe -u http://127.0.0.1:8000 -c fnconfig.ini -s SD`. **Bez `-u` panel WWW nasłuchuje na `0.0.0.0:8000`.** Atari 800XL NTSC w aplikacji, FujiNet na porcie 9997.

- **Restart po zimnym resecie:** po pakiecie `FF` program kończy się kodem **75** i oczekuje ponownego uruchomienia; robi to pętla w dołączonym `run-fujinet.bat`. Bez niej Atari zostaje bez FujiNet. Po restarcie nowy proces został przyjęty przez hub od razu.
- **Ponawianie ramki polecenia:** FujiNet-PC celowo ignoruje pierwsze polecenie stanu przy starcie CONFIG. Procedura SIO systemu XL ponawia ramkę bez odpowiedzi (`CRETRI = 13`, „number of command frame retries” w listingu OS), więc pułapka `$E459` robi to samo. Bez tego Atari po zimnym starcie trafiało do `READY`. Nie są emulowane: ponowienie po NAK, ponowienie całej operacji (`DRETRI = 1`) ani odstępy czasowe między próbami.
- **Etap 2:** CONFIG wstał, pokazał kartę SD; dysk testowy zamontowany w D1: (tylko do odczytu) uruchomił się po OPTION, a jego sektor startowy zapisał `$5A` pod `$0600`.
- **Etap 3:** program startowy przez systemowe SIO (urządzenie `$71`: `O`, `S`, `R`, `C`) odczytał `N:HTTP://127.0.0.1:18080/hello.txt` z lokalnego serwera testowego. Wszystkie operacje zwróciły status 1, a 21 bajtów w pamięci Atari było zgodnych z plikiem; serwer zarejestrował `GET /hello.txt`. Sprawdzony był tylko HTTP GET bez translacji końców linii; program N: był tymczasowy i nie jest częścią repozytorium.
- **Etap 4 (poziom B):** ten sam program `N:`, ale z własną procedurą SIO na rejestrach POKEY i PIA (odpytywanie IRQST przy wyłączonych przerwaniach IRQ), zamiast `SIOV`. Cztery operacje dały status 1, w tym otwarcie z 256-bajtową ramką danych; 21 bajtów zgodnych, bez ponowień ramki i bez przekroczeń czasu. FujiNet-PC zalogował prędkość emulatora 19040. Program był tymczasowy i nie jest częścią repozytorium. Szybkiego SIO (prędkości powyżej 19200) nie sprawdzono.
- **Niesprawdzone:** zapis na dyskach FujiNet, hosty TNFS w internecie, pozostałe protokoły `N:`, drukarka, modem, CP/M i inne profile Atari.

## Porównanie startu FujiNet z Atari800 [D]

Wcześniejszy scenariusz przeglądarkowy [Fujibench](https://fujibench.com/) używał symulowanego urządzenia
FujiNet na SIO. W dniu 2026-12-18 nie można było otworzyć strony, a repozytorium projektu zwracało 404.
To historyczny punkt odniesienia, nie warunek wykonania testu.

Alternatywa: [Atari800 7.3.1](https://github.com/atari800/atari800/releases/tag/ATARI800_7_3_1) w kompilacji
z obsługą NetSIO (`-netsio`, domyślnie UDP 9997). Uruchomić Atari800 i WpfApp4 po kolei, z tą samą wersją
i konfiguracją FujiNet-PC oraz tym samym ROM-em Atari 800XL i trybem NTSC. W obu próbach zacząć z pustymi
napędami, wykonać zimny start i sprawdzić, czy pojawia się ekran CONFIG zamiast `READY` lub błędu rozruchu.
Potem zamontować ten sam testowy ATR tylko do odczytu w D1: i porównać status oraz bajty znanego sektora.

Testu porównawczego jeszcze nie wykonano. Sprawdza on zachowanie widoczne dla programu przy tym samym
FujiNet-PC, a nie czasy sygnałów SIO ani zgodność z fizycznym FujiNet.

## Uzupełnienie przed implementacją

- Etap 0 wymaga wskazania wersji i sposobu uruchomienia FujiNet-PC na Windows oraz zapisu wymiany ping/pong z testowym hubem. Sprawdzić obsługę wyboru portu przed obietnicą wielu kopii.
- Przed poziomem A określić trasowanie według numeru urządzenia i stacji, pierwszeństwo lokalnej D1 oraz zachowanie przy braku odpowiedzi. Stwierdzenie o współistnieniu innych stacji wymaga potwierdzenia w kodzie i scenariuszu integracyjnym.
- Określić, jak wstrzymanie czasu Atari współpracuje z zatrzymaniem, resetem i zamknięciem maszyny; oczekiwanie na sieć musi mieć limit czasu rzeczywistego i możliwość anulowania.
- Kryterium etapu 1: klient testowy przechodzi połączenie, wykorzystanie i odnowienie kredytu, ponowne połączenie oraz przekroczenie czasu. Dla etapów 2 i 3 wskazać wersję CONFIG, obraz dysku, program `N:` i oczekiwane dane z kontrolowanego serwera.
- Aplikacja przyjmuje NetSIO tylko na loopback; ruch internetowy wykonuje osobny proces FujiNet-PC i podlega jego ustawieniom. Odmowę zapisu stanu przy aktywnym urządzeniu oprzeć na istniejącym mechanizmie i komunikować jej powód.

## Uzupełnienie źródeł dla etapu 0

[FujiNet-PC Launcher](https://github.com/a8jan/fujinet-pc-launcher) udostępnia [pakiet 2602.2 dla Windows x64](https://github.com/a8jan/fujinet-pc-launcher/releases/download/release-2602.2/fujinet-pc-bundle_2602.2_windows-x64.zip), SHA-256 `e162b9b2a75ec81d7959f913169ba585049df2d4a3fe4c43dfac5c389b6e30fc`. Zawarty program zgłasza `FujiNet-PC v1.5.2`, build Windows, target ATARI. Uruchomiono go w katalogu tymczasowym z konfiguracją pakietu; testowy hub na `127.0.0.1:9997` odebrał `C2`, odesłał `C3`, a następnie otrzymał `C1` i `80 00 4B 00 00` (19200 bodów). Bez obsługi podtrzymania połączenia nastąpiło ponowne połączenie po około 5 s. Wynik potwierdza start i podstawowy handshake, nie potwierdza jeszcze całego protokołu, CONFIG ani dysku. [Oficjalne wydania firmware](https://github.com/FujiNetWIFI/fujinet-firmware/releases) również obejmują wydania FujiNet-PC.

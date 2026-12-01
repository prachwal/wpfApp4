# FujiNet dla Atari 800/XL przez NetSIO — projekt

Status: **w trakcie implementacji**. Powstały hub NetSIO, obsługa transakcji z pułapki SIO oraz sterowanie w interfejsie Atari. Testy z udawanym klientem obejmują połączenie, kredyty, odczyt, zapis i timeout. Uruchomienie CONFIG, urządzenia `N:` oraz poziom B wymagają jeszcze implementacji lub weryfikacji z prawdziwym FujiNet-PC.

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

Dziś stacja D1: obsługuje wywołanie systemowe SIO przechwycone pod `$E459` (`AtariSioDiskDrive.HandleSio`); istnieje
też model procesora stacji 810, a POKEY ma linie szeregowe wejścia i wyjścia.

| Poziom | Jak | Zakres |
|---|---|---|
| A (najpierw) | transakcja z pułapki `$E459` idzie przez NetSIO | programy używające systemu: start z dysku, CONFIG, `N:` przez system **[?]** |
| B | bajty przez POKEY, linia COMMAND z PIA, PROCEED/INTERRUPT | programy z własnymi procedurami i przyspieszone SIO |

Przed poziomem B trzeba sprawdzić, czy linia COMMAND i przerwania szeregowe POKEY są kompletne **[?]**.
Pierwszeństwo ma lokalny obraz: gdy w D1: jest dyskietka, jej obsługuje emulator, a przy pustej D1: polecenia idą do FujiNet. Pozostałe urządzenia i numery stacji zawsze idą do FujiNet.

## Zależność od FujiNet‑PC — główne ryzyko

- `fujinet_pc.cmake` ma gałąź dla Windows (m.in. `ws2_32`, cel `dist`), ale instrukcja budowania nie opisuje
  Windows. Gotowy pakiet Windows znaleziono i sprawdzono jak niżej; budowy ze źródeł nie sprawdzono.
- Budowa ze źródeł wymaga CMake, kompilatora C++20 i MbedTLS 3.x.
- Program uruchamia i konfiguruje użytkownik; aplikacja go nie dołącza (GPL‑3.0) i nie instaluje.

**Etap 0:** sprawdzono gotowy FujiNet-PC na Windows z prostym testowym hubem UDP. Budowy ze źródeł i zgodności z pełnym hubem jeszcze nie sprawdzono.

## Wątki i oczekiwanie na sieć

Transakcja SIO czeka na odpowiedź w wątku emulacji, pod blokadą sesji, najdłużej przez czas z pola `DTIMLO`. Odczyty stanu FujiNet nie biorą tej blokady, a takt interfejsu czeka na nią najwyżej 20 ms i wtedy pomija odczyt kontrolera oraz odświeżenie debuggera. Inne operacje wymagające sesji (np. polecenia użytkownika lub MCP) mogą w tym czasie czekać. Zatrzymanie pętli (wyłączenie, reset, odłączenie FujiNet) anuluje oczekiwanie.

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

## Uzupełnienie przed implementacją

- Etap 0 wymaga wskazania wersji i sposobu uruchomienia FujiNet-PC na Windows oraz zapisu wymiany ping/pong z testowym hubem. Sprawdzić obsługę wyboru portu przed obietnicą wielu kopii.
- Przed poziomem A określić trasowanie według numeru urządzenia i stacji, pierwszeństwo lokalnej D1 oraz zachowanie przy braku odpowiedzi. Stwierdzenie o współistnieniu innych stacji wymaga potwierdzenia w kodzie i scenariuszu integracyjnym.
- Określić, jak wstrzymanie czasu Atari współpracuje z zatrzymaniem, resetem i zamknięciem maszyny; oczekiwanie na sieć musi mieć limit czasu rzeczywistego i możliwość anulowania.
- Kryterium etapu 1: klient testowy przechodzi połączenie, wykorzystanie i odnowienie kredytu, ponowne połączenie oraz przekroczenie czasu. Dla etapów 2 i 3 wskazać wersję CONFIG, obraz dysku, program `N:` i oczekiwane dane z kontrolowanego serwera.
- Aplikacja przyjmuje NetSIO tylko na loopback; ruch internetowy wykonuje osobny proces FujiNet-PC i podlega jego ustawieniom. Odmowę zapisu stanu przy aktywnym urządzeniu oprzeć na istniejącym mechanizmie i komunikować jej powód.

## Uzupełnienie źródeł dla etapu 0

[FujiNet-PC Launcher](https://github.com/a8jan/fujinet-pc-launcher) udostępnia [pakiet 2602.2 dla Windows x64](https://github.com/a8jan/fujinet-pc-launcher/releases/download/release-2602.2/fujinet-pc-bundle_2602.2_windows-x64.zip), SHA-256 `e162b9b2a75ec81d7959f913169ba585049df2d4a3fe4c43dfac5c389b6e30fc`. Zawarty program zgłasza `FujiNet-PC v1.5.2`, build Windows, target ATARI. Uruchomiono go w katalogu tymczasowym z konfiguracją pakietu; testowy hub na `127.0.0.1:9997` odebrał `C2`, odesłał `C3`, a następnie otrzymał `C1` i `80 00 4B 00 00` (19200 bodów). Bez obsługi podtrzymania połączenia nastąpiło ponowne połączenie po około 5 s. Wynik potwierdza start i podstawowy handshake, nie potwierdza jeszcze całego protokołu, CONFIG ani dysku. [Oficjalne wydania firmware](https://github.com/FujiNetWIFI/fujinet-firmware/releases) również obejmują wydania FujiNet-PC.

# Spectranet (karta Ethernet dla ZX Spectrum) — projekt

Status: **zaimplementowane i sprawdzone z oryginalnym oprogramowaniem karty (R1003)**; zob. „Stan implementacji i odbiór”. Sekcje projektowe poniżej opisują zamierzenia; przy różnicy rozstrzyga ta sekcja.

## Stan implementacji i odbiór (2026-12-01)

Kod: `ZxSpectranet` (CPLD, pamięć, flash), `ZxW5100`; w aplikacji urządzenie `spectranet` w `set_expansion` dla 16K, 48K, Spectrum+ i 128K.

**Obraz flash** (etap 0): `spectranet.rom` z `speccytools/jsspeccy3` rewizji `b33f8ede33bb4b124e4bc6582045a0f72f9cc1e4`, 131072 B, blob Git `6892fe498b99bd69fd435d1a65d0359125d9577d`, SHA-256 `972504948ca4029bf78cf7c13dca0571c53445d34746cec87ffe7e492eab151b`. Użytkownik kładzie go w `roms/zxspectrum/` (wpis w `roms/manifest.json`); nie ma go w repozytorium. Pochodzenie i licencja części obrazu złożonego **nie są ustalone**, więc wyłącznie do testów lokalnych.

| Etap | Wynik |
|---|---|
| 1, 2 | testy pamięci, portów, przełączania i flash (`ZxSpectranetTests`) |
| 3 | oprogramowanie pokazuje „Alioth Spectranet … R1003” i oddaje maszynę do BASIC-a (test na ROM 48K; w aplikacji także na 128K) |
| 4 | program Z80 przez bibliotekę gniazd karty wymienił znane dane z lokalnym serwerem po TCP i UDP (testy na prawdziwym obrazie; bez obrazu pomijane). Odmowę niedozwolonego celu i LISTEN sprawdzają testy W5100 bez oprogramowania |
| 5 | przycisk NMI w aplikacji otwiera menu karty; pułapka programowana działa przy starcie oprogramowania; serwer (LISTEN) **nie jest obsługiwany** |

**Ustalenie z odbioru:** każde NMI włącza pamięć karty w chwili przyjęcia przez procesor (tak też robi Fuse w `z80_nmi`), nie tylko przycisk. Bez tego NMI z pułapki trafiało do procedury ROM-u pod `$0066`, która restartowała maszynę w pętli. Włączenie następuje przy pobraniu spod `$0066` po zgłoszonym NMI.

**Sprawdzone w działającej aplikacji** (128K, przez MCP): start oprogramowania i menu przycisku NMI; domyślnie `%connect #4,"127.0.0.1",18090` kończy się `Socket error` i serwer nie dostaje połączenia; z `SerialDevices__AllowLocalTargets=true` to samo polecenie daje `0 OK`, panel pokazuje `0: established`, serwer odbiera `ping` z `PRINT #4;"ping"`, a `INPUT #4;a$` i `PRINT a$` pokazują jego odpowiedź. `INPUT #` karty kończy linię na **LF** i pomija CR (`modules/streams/io.asm`).

**Błąd znaleziony w tym teście:** zerwanie nawiązanego połączenia (RST) ustawiało `TIMEOUT`, a `F_recv` karty (`rom/w5100_rxtx.asm`) czeka tylko na `RECV` lub `DISCON`, więc BASIC zawieszał się w `INPUT #`. Teraz ustawiane jest `DISCON` (test `W5100_Tcp_AResetByTheServer_RaisesTheDisconnectInterrupt`); po zabiciu serwera BASIC zgłasza `8 End of file`.

**Różnice względem projektu i ograniczenia:**
- Flash (AMD 29F010 wg karty katalogowej): programowanie tylko zeruje bity, reset to `$F0` (Fuse zapisuje cały bajt i resetuje po `$0F`). Operacje kończą się od razu.
- **Zmiany flash są tylko w pamięci** i znikają po zamknięciu aplikacji; plik obrazu nie jest zapisywany, więc `MediaLocks` nie są używane. Dotyczy to też konfiguracji sieci zapisanej przez menu karty.
- Sieć: TCP klient i UDP przez gniazda Windows, bez wątku (odpytywanie co ok. 1 ms czasu Spectrum). Adresy tego komputera i link-local są blokowane jak w modemie (`SerialDevices:AllowLocalTargets` zdejmuje blokadę), broadcast i multicast zawsze. **Zgody na nasłuch nie ma:** LISTEN kończy się błędem, a gniazdo UDP bierze datagramy tylko z adresów, do których samo wysłało (z dowolnego portu) i nie zajmuje portu gościa. DHCP nie działa.
- Brak IPRAW (ping), MACRAW i PPPoE. Rejestry rozmiaru buforów są ignorowane.
- Nie emulujemy zworki wyłączającej pułapki; porty dekodowane na 16 bitach.
- Wykluczenie z Interface 1 (oba przechwytują pobrania instrukcji). Zapis i odczyt stanu, także `.sna`/`.z80`, są przy włożonej karcie odmawiane.
- Na 128K po starcie oprogramowania maszyna była w 48 BASIC; nie porównano tego ze sprzętem.
- Niesprawdzone: TNFS i `%mount`, pozostałe polecenia BASIC karty poza `%connect`, konfiguracja sieci przez menu, menedżer migawek, 16K i Spectrum+, połączenia z internetem.
- Wydajność bez karty (Release, 2000 klatek pętli LDIR, najlepszy z 7 przebiegów, dwie rundy): przed 635 i 651 ms, po 642 i 648 ms — w granicach rozrzutu.

Legenda pewności: **[S]** pliki repozytorium Spectranetu, **[F]** kod emulatora Fuse (wydanie
`speccytools/fuse`, które zawiera też kod Spectranext; z oficjalnym Fuse go nie porównano), **[D]** decyzja
projektowa, **[?]** niepotwierdzone.

Fuse jest na licencji GPL: odtwarzamy zachowanie własnym kodem, nie kopiujemy źródeł.

## Cel

Oryginalne oprogramowanie karty działa w emulowanym Spectrum i łączy się z prawdziwą siecią. Emulujemy sprzęt:
pamięć stronicowaną, porty układu CPLD i układ W5100. Protokoły (TNFS, polecenia BASIC‑a) wykonuje oprogramowanie.

## Źródła

- [spectrumero/spectranet](https://github.com/spectrumero/spectranet): `README.TXT`, `include/spectranet.inc`,
  `rom/*.asm`, `rom/w5100_defs.inc`, `hardware/memmap.svg`.
- Fuse: `peripherals/spectranet.c`, `peripherals/nic/w5100*.c`, `peripherals/flash/am29f010.c`, `z80/z80_ops.c`.
- **Nie czytano:** schematu CPLD (`hardware/XC9572-XL/spectranet.sch`; VHDL/Verilog w repozytorium brak),
  instrukcji Bytedelight (strona miała nieważny certyfikat).

## Pamięć `$0000–$3FFF` [F][S]

| Obszar | Zawartość |
|---|---|
| `$0000–$0FFF` | stale strona flash `$00` |
| `$1000–$1FFF` | strona A, wybierana portem `$003B` |
| `$2000–$2FFF` | strona B, wybierana portem `$013B` |
| `$3000–$3FFF` | stale strona RAM `$C0` |

Strony po 4 KB: flash `$00–$1F` (128 KB, sektory 16 KB), W5100 `$40–$47` (32 KB), RAM `$C0–$DF` (128 KB). Po
twardym resecie strony A i B to `$FF` (nic, tylko odczyt). Strona konfiguracji: Fuse używa `$1F`, komentarz
w `reset.asm` mówi o `$20` — **rozbieżność [?]**, przyjmujemy `$1F`.

## Porty [F]

Fuse dekoduje pełne 16 bitów; maski prawdziwego sprzętu nie ustalono **[?]**.

| Port | Zapis | Odczyt |
|---|---|---|
| `$003B` | numer strony A | — |
| `$013B` | numer strony B | — |
| `$023B` | adres pułapki programowanej: młodszy, potem starszy bajt na zmianę | wersja CPLD (`$03`) |
| `$033B` | bit 0: włącz pamięć karty; `0` wyłącza ją **tylko, gdy włączył ją ten port**; bit 3: pułapka aktywna; bit 7: zapamiętany | bity 0–2: ostatni zapis do ULA; bit 3: pułapka; bit 4: bit 3 portu `$7FFD`; bit 7: zapisany bit 7 **zanegowany** |

Rozbieżność: `progtrap.asm` mówi, że odczyt `$023B` zeruje przełącznik młodszy/starszy bajt; Fuse tego nie robi.
**[D]** Zerujemy, zgodnie z oprogramowaniem, i obejmujemy to testem.

## Przełączanie pamięci [F]

| Zdarzenie | Adres instrukcji | Moment |
|---|---|---|
| włączenie | `$0008` lub `$3FF8–$3FFF` | **przed** pobraniem opkodu |
| wyłączenie | `$007C` | **po** pobraniu opkodu |
| pułapka programowana | ustawiony adres | zgłasza NMI przed pobraniem; przyjęcie po tej instrukcji **[S]** |

- NMI (przycisk) włącza pamięć karty. `RETN` w Fuse tylko zeruje znacznik NMI; skąd Fuse go woła, nie
  sprawdzono **[?]**.
- Po resecie pamięć karty jest włączona, chyba że pułapki są wyłączone. Wyłączenie pułapek blokuje włączanie
  adresami i pułapkę programowaną, ale nie wyłączanie pod `$007C`.
- Sprzętowej zworki w plikach nie znaleziono **[?]**.

## W5100 [F][S]

- Strona `$40+n`, przesunięcie `o` → adres układu `n·$1000 + o` (bez zamiany linii adresowych w Fuse; sprzętu nie
  potwierdzono **[?]**).
- Rejestry wspólne `$000–$02F`, gniazda `$400–$7FF` (4 szt.), bufory nadawcze `$4000`, odbiorcze `$6000`, po 2 KB
  na gniazdo.
- Tryby w Fuse: **TCP** (klient i serwer na jedno połączenie) oraz **UDP**. IPRAW, MACRAW i PPPoE nie są
  zaimplementowane, więc **ping nie zadziała**.
- Polecenia: OPEN, LISTEN, CONNECT, DISCON, CLOSE, SEND, RECV. IR kasuje się zapisem jedynek.
- UDP: przed danymi 8‑bajtowy nagłówek (IP nadawcy, port, długość).
- Dodatek Fuse (TLS na porcie 443) **nie należy do sprzętu** — nie przenosimy go **[D]**.

## Wpięcie w emulator

- `ZxMemory` podmienia dziś tylko ROM 16 KB bez zapisu (`SetShadowRom`). Potrzebna jest nakładka 4 × 4 KB
  z zapisem i obsługą rejestrów W5100. To gorąca ścieżka: bez nakładki koszt ma być taki jak dziś (zmierzyć).
- `IZ80OpcodeFetchObserver` ma wywołania przed i po pobraniu — pasuje. `ZxBus` obsługuje jednego obserwatora,
  a Interface 1 też przejmuje `$0008`. **[D]** W pierwszej wersji Spectranet i Interface 1 wykluczają się.
- NMI: `CpuZ80.RaiseNmi()` istnieje.
- Porty `$xx3B` nie kolidują z naszym Interface 1 ani Kempstonem (sprawdzone na dekodowaniu w `ZxBus`).
- Flash: odczyt i programowanie AMD 29F010, w tym kasowanie sektorów, bo oprogramowanie zapisuje konfigurację.
  Zawartość flash to **nośnik z zapisem**: obowiązują `MediaLocks` i `MediaFileVersion`.

## Oprogramowanie karty — główne ryzyko

- Pliki `.asm`, które czytano, mają nagłówki **MIT**. Licencji całego repozytorium i CPLD nie znaleziono.
- **Gotowego obrazu flash nie znaleziono.** `README.TXT` mówi, że budowa (narzędzia z `Makefile`, m.in. z88dk)
  tworzy instalator; **nie sprawdzono, czy to działa**. Fuse wczytuje plik pomocniczy `spectranet.rom`;
  czy go dystrybuuje — nie sprawdzono **[?]**.
- Obraz dostarcza użytkownik do `roms/zxspectrum/`; nie trafia do repozytorium.

**Etap 0 jest bramką:** bez działającego obrazu nie zaczynamy emulacji.

## Bezpieczeństwo

- Ta sama zasada co modem: domyślnie bez połączeń z tym komputerem i link‑local (adresy po rozwiązaniu nazwy,
  także dla każdego datagramu UDP).
- **LISTEN i odbiór UDP** to otwarcie portu na komputerze: osobna zgoda, domyślnie wyłączona; bez niej gniazdo
  zgłasza błąd.
- Adres IP, maska i brama w rejestrach W5100 są tylko pamiętane; ruch idzie przez gniazda Windows. DHCP wymaga
  rozgłaszania na zastrzeżonych portach, więc **[D]** konfigurujemy kartę statycznie.

## Interfejs, MCP, zapamiętywanie

Urządzenie `spectranet` w `set_expansion` (modele 16K/48K/128K; pozostałe do weryfikacji **[?]**), przycisk NMI,
stan 4 gniazd. Zapis z kafelkiem przez `IEmulatorCopyExpansions`. Zapis stanu przy włączonej karcie: odmowa.

## Etapy i kryteria odbioru

| Etap | Zakres | Test |
|---|---|---|
| 0 | pozyskanie lub zbudowanie obrazu flash | udokumentowane kroki i suma kontrolna |
| 1 | nakładka pamięci, porty, przełączanie | testy adresów z tabeli; test wydajności bez karty |
| 2 | flash | programowanie i kasowanie sektora |
| 3 | start oprogramowania | ROM karty startuje i pokazuje swój komunikat |
| 4 | W5100 TCP i UDP | połączenie z serwerem testowym na prawdziwym oprogramowaniu |
| 5 | serwer, pułapka programowana, NMI | osobne testy |

Nakład: **średni lub duży**; niepewność wynika z obrazu flash.

## Uzupełnienie przed implementacją

- Etap 0 kończy się uruchomieniem konkretnego obrazu w znanym środowisku, z udokumentowanym pochodzeniem, licencją, rozmiarem i SHA-256. Samo znalezienie pliku nie potwierdza jego przydatności. Przy dodaniu lub aktualizacji lokalnego ROM-u obowiązuje manifest repozytorium.
- Przed etapem 1 rozstrzygnąć współistnienie także z Beta Disk: obecny `ZxBus` wybiera jednego obserwatora pobrania instrukcji. Udokumentować kombinacje rozszerzeń i zachowanie przy próbie konfliktowego podłączenia.
- Sprawdzić możliwość użycia `MediaLocks` i `MediaFileVersion` dla zapisywalnego obrazu flash; określić kopię roboczą, moment zapisu, konflikt zmian zewnętrznych oraz zachowanie dwóch kopii maszyny.
- Dla każdego etapu wskazać obraz i sekwencję wejściową. Odbiór etapu 3 wymaga rozpoznawalnego komunikatu startowego, a etapu 4: wymiany znanych danych TCP i UDP z kontrolowanym serwerem oraz sprawdzenia odmowy dla niedozwolonego celu.
- Odmowę zapisu stanu przy aktywnej karcie oprzeć na istniejącym mechanizmie i komunikować jej powód. Zmierzyć wydajność bez karty przed zmianą i po niej, tą samą metodą.

## Uzupełnienie źródeł dla etapu 0

[Wydania projektu Spectranet](https://github.com/spectrumero/spectranet/releases) opisują instalatory TAP/TZX i pakiety ROM, a [strona pobierania projektu](https://spectrum.alioth.net/doc/index.php/Downloads) wskazuje obrazy firmware. Należy sprawdzić zawartość, licencję i możliwość otrzymania działającego obrazu flash 128 KiB oraz zanotować jego SHA-256. Samo znalezienie źródła nie spełnia bramki etapu 0.

## Kandydat obrazu flash w JSSpeccy

W drzewie [speccytools/jsspeccy3](https://github.com/speccytools/jsspeccy3/tree/spectranet) rewizji `b33f8ede33bb4b124e4bc6582045a0f72f9cc1e4` znajduje się `static/roms/spectranet.rom` o długości 131072 bajtów, identyfikator Git blob `6892fe498b99bd69fd435d1a65d0359125d9577d`. Historia pliku zawiera aktualizację opisaną jako „Update spectranet rom to 1003” oraz wcześniejszy wpis „Combined roms”. Projekt udostępnia [emulator przeglądarkowy](https://speccytools.org/emu/), a [osobna instancja](https://jsspeccy.markround.com/) deklaruje start z rozszerzeniem Spectranet.

Zmiana [„Combined roms”](https://github.com/speccytools/jsspeccy3/commit/a6f2d2c5279a50b75878dabbee6b793e6d0d2afa) zastąpiła oddzielne pliki z [poprzedniej rewizji](https://github.com/speccytools/jsspeccy3/tree/b6c87408ba334b550f1de3576687669df0125c60/static/roms/spectranet): `page0.bin`–`page3.bin`, `jumptable.bin`, `basext.module`, `streams.module`, `msgrom.module`, `config.module` i `snapman.module`. Późniejsze zmiany obejmowały poprawkę modułu indeksu i aktualizację opisaną jako R1003; ich pełnego pochodzenia i zgodności z aktualnym blobem jeszcze nie ustalono. Oficjalne wydania repozytorium firmware zawierają obecnie instalatory TAP/TZX, nie obraz flash o rozmiarze 128 KiB.

To wskazówka dotycząca potencjalnie używanego obrazu, nie dowód pochodzenia wszystkich jego składników ani test uruchomienia konkretnego blobu. Obrazu jeszcze nie pobrano; przed dodaniem go do `roms/` należy wyjaśnić składniki obrazu złożonego, ustalić SHA-256, uzupełnić manifest i potwierdzić działanie obrazu w znanym środowisku.

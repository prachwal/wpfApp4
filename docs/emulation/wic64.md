# WiC64 (adapter Wi‑Fi na porcie użytkownika C64) — projekt

Status: **zaimplementowany w cyklowym rdzeniu używanym przez moduł C64**. Oba adaptery CIA2 przekazują impulsy PC2. Sesja cyklowa umożliwia podłączenie WiC64 i wykonuje obsługiwane polecenia R, E i W. Rdzeń starszego typu nie udostępnia urządzenia w swoim konstruktorze maszyny.

Legenda pewności: **[L]** kod i README biblioteki `wic64-library`, **[D]** decyzja projektowa,
**[?]** niepotwierdzone w żadnym przeczytanym źródle.

## Cel

Programy dla WiC64 działają w emulowanym C64 bez zmian. Zamiast układu ESP32 odpowiada aplikacja: odbiera polecenia
portem użytkownika i sama wykonuje HTTP i TCP. Nie emulujemy procesora ESP32 ani jego oprogramowania.

## Źródła

- [wic64-library](https://github.com/WiC64-Team/wic64-library): `README.md`, `wic64.h`, `wic64.asm` oraz `LICENSE.txt` (BSD‑2‑Clause).
- [wic64-firmware](https://github.com/WiC64-Team/wic64-firmware) (BSD‑2‑Clause): sprawdzono obsługę portu i HTTP; nie analizowano wszystkich poleceń.
- W rewizji [firmware `072953c`](https://github.com/WiC64-Team/wic64-firmware/tree/072953c91b1a1601898296541cabbfab80477501/wic64) porównano `userport.cpp` (FLAG2, PC2, zmiana kierunku), `protocols/legacy.cpp` (kolejność bajtów), `commands/http.cpp`, `url.cpp` (końcówka URL i długość PRG), `commands/tcp.cpp` (odpowiedzi W) oraz `commands/status.cpp` i `utilities.cpp` (PETSCII).
- [VICE `1c14612`, `userport_wic64.c`](https://github.com/VICE-Team/svn-mirror/blob/1c14612f1f6258f71da78586c2840d97b6605f77/vice/src/userport/userport_wic64.c) potwierdza kierunek PA2, zbocze FLAG2, odpowiedź W w BE i przekazywanie całej zawartości PRG. Nie przenoszono kodu VICE (GPL-2.0-or-later).

## Sprzęt i uzgadnianie [L]

| Linia | Kto steruje | Rola |
|---|---|---|
| PB0–PB7 (`$DD01`, kierunek `$DD03`) | obie strony | bajt danych |
| PA2 (`$DD00` bit 2, kierunek `$DD02`) | C64 | kierunek: `1` = C64 nadaje, `0` = C64 odbiera |
| PC2 (impuls przy dostępie do `$DD01`) | C64 | potwierdzenie bajtu przy odbiorze |
| FLAG2 (`$DD0D` bit 4) | adapter | uzgodnienie: bajt przyjęty albo gotowy |

- Nadawanie: `$DD03=$FF`, PA2 = 1; dla każdego bajtu zapis `$DD01`, potem czekanie na FLAG2.
- Odbiór: PA2 = 0, `$DD03=$00`; czekanie na FLAG2 (zmiana kierunku), pusty odczyt `$DD01` (impuls PC2), potem dla
  każdego bajtu: FLAG2, odczyt `$DD01`.
- Limit czasu po stronie C64: domyślnie ok. 2 s, minimum ok. 1 s.
- Firmware wymusza stan niski FLAG2 na 5 µs. Emulator przyjmuje pięć cykli CIA i pomija opóźnienia planisty ESP32 oraz przerwy między porcjami danych. Czas operacji HTTP i TCP wynika z połączenia hosta.

## Ramki [L]

| Protokół | Zapytanie | Odpowiedź |
|---|---|---|
| standardowy | `'R'`, polecenie, długość 16 bitów LE | status, długość 16 bitów LE |
| rozszerzony | `'E'`, polecenie, długość 32 bity LE | status, długość 32 bity LE |
| stary | `'W'`, rozmiar z nagłówkiem (LE), polecenie | rozmiar 16 bitów **BE**, bez statusu |

Statusy: `0` OK, `1` błąd wewnętrzny, `2` błąd klienta, `3` połączenie, `4` sieć, `5` serwer. Tekst błędu zwraca
polecenie `$2A`. Protokół rozszerzony obsługują tylko `$01`, `$0F`, `$28`, `$2B`.

## Polecenia

| Etap | Polecenia |
|---|---|
| 1: wykrycie | `$00` wersja (tekst), `$26` wersja (4 B), `$2A` tekst błędu, `$31` „czy to sprzęt”, `$FE` echo |
| 2: HTTP | `$01` GET, `$0F` GET zakodowany, `$28` adres POST, `$2B` dane POST, `$2D`/`$32` limity czasu |
| 3: TCP | `$21` otwórz, `$22` czytaj, `$30` ile bajtów, `$23` pisz, `$2E` zamknij |
| 4: konfiguracja | `$06` IP, `$08`/`$12` serwer domyślny, `$10` SSID, `$11` RSSI, `$14` MAC, `$15`–`$17` czas i strefa, `$2C` czy połączony, `$2F` czy skonfigurowany |
| odrzucane **[D]** | `$27` aktualizacja, `$29` restart, `$02`/`$0C`/`$0D` zmiana Wi‑Fi, UDP i stary „bigloader” |

- **Konwencja emulatorów [L]:** na `$31` odpowiadamy `INTERNAL_ERROR` z tekstem „WiC64 is emulated”, żeby programy
  nie próbowały aktualizacji ani konfiguracji Wi‑Fi.
- Wersję zgłaszamy jako 2.x **[D]** (biblioteka wymaga co najmniej 2.0.0).
- Dane konfiguracyjne są zmyślone i stałe **[D]**: aplikacja **nie ujawnia** programom C64 prawdziwego SSID,
  adresu MAC ani adresu IP komputera.
- Serwer domyślny to `http://x.wic64.net/prg/` [L]; zmienia go `$08`.
- W dla GET z adresem kończącym się literalnie na `.prg` podaje o 2 bajty mniej, jeśli odpowiedź ma co najmniej 3 bajty. Wszystkie bajty, w tym adres ładowania, pozostają dostępne. W przy błędzie HTTP zwraca tekst `!0`; TCP używa m.in. `!E` przy zamkniętym połączeniu i `0` dla udanego otwarcia, zapisu i zamknięcia.
- Skanowanie sieci, ustawianie preferencji serwera przez HTTP 201 i aktualizacje są poza zakresem. Błędne lub przerwane ramki R/E dają status klienta; nowy kierunek nadawania i upłynięcie czasu pozwalają zacząć następne żądanie.
- Dla `$0F` przyjęto wielkie cyfry szesnastkowe zgodnie z kontraktem biblioteki (firmware `url.cpp` używa małych). Polecenie `$16` przyjmuje dwie cyfry ASCII, od najmniej znaczącej, zgodnie z README biblioteki.

## Wpięcie w emulator

- `IC64UserPort` rozszerza `IUserPort` o zdarzenie impulsu PC2 przy odczycie i zapisie `$DD01`; przekazują je oba adaptery C64.
- WiC64 to nowa wartość interfejsu portu użytkownika; wyklucza RS‑232 na porcie użytkownika i UP9600.
  SwiftLink (port rozszerzeń) może działać równolegle.
- Urządzenie działa w wątku emulacji jako automat stanów; żądania HTTP i TCP idą asynchronicznie. FLAG2 pojawia się
  dopiero, gdy odpowiedź jest gotowa, więc czas sieci widać w C64 jak na sprzęcie.
- Implementacja znajduje się w projekcie maszyny C64; transport HTTP i TCP korzysta w testach z lokalnych serwerów, bez zależności od serwerów zewnętrznych.

## Bezpieczeństwo

- Wspólna z modemem zasada: domyślnie **brak** połączeń z tym komputerem i adresami link‑local; sprawdzane są
  adresy **po rozwiązaniu nazwy**, także po każdym przekierowaniu HTTP. Wspólna `HostNetworkPolicy` służy modemowi i WiC64.
- Tylko `http` i `https`. Limit rozmiaru odpowiedzi (65 535 bajtów w protokole `'R'` i `'W'`, 16 MiB w `'E'`) i limit czasu. Połączenia TCP i odpowiedzi HTTP są anulowane przy odłączeniu, resecie i zamknięciu sesji.
- Bez ciasteczek, bez poświadczeń Windows, bez zmiennych proxy z danymi logowania.
- Urządzenie jest domyślnie odłączone.

## Interfejs, MCP, zapamiętywanie

- Wybór na karcie portu użytkownika C64; stan: ostatnie polecenie, adres, status.
- MCP: urządzenie `wic64` w `set_expansion`; odpowiedź `emulator_control` zawiera jego ostatnie polecenie, adres i status.
- Zapis z kafelkiem przez `IEmulatorCopyExpansions`.
- Odczyt i zapis stanu: przy podłączonym WiC64 odmowa, jak przy SwiftLink **[D]**.

## Sprawdzenie oryginalnego kodu 6502

Przykład `examples/00-detect-device-and-firmware/main.asm` z `wic64-library` (commit `dd15d8458d200e54c8a9093bbf4eca0b6976f7c8`, BSD-2-Clause) zbudowano przy użyciu ACME 0.97.1 z [wydania visrealm/acme v1.1](https://github.com/visrealm/acme/releases/tag/v1.1), SHA-256 asemblera `1d8e39904e688e0a2d8bbb7427c404b4545e1a678d416b666d7dea880bb50630`. Wywołanie z katalogu przykładu: `acme -I ../.. -I .. -f cbm -l main.sym -o main.prg main.asm`. Ten wariant ACME zapisał rekordy Intel HEX po adresie startowym; zrekonstruowany PRG miał SHA-256 `2f1bb432bf19e61d58dec01c768e53b966e91de19818f9eeed9ba1792d98485d`.

W teście załadowano program do RAM pod adresem z nagłówka PRG, ustawiono PC na `$0810` i wykonywano instrukcje cyklowego C64 z podłączonym WiC64. Kod osiągnął `$0C59`, czyli gałąź potwierdzającą firmware 2.x; gałęzie błędu były pod `$0C63` i `$0C6D`. Test wykonano jednorazowo, bez dystrybucji wygenerowanego pliku. Nie potwierdza to zgodności pozostałych programów ani działania połączeń zewnętrznych.

## Odtworzenie kontrolowanego GET z oryginalnymi programami R i W

1. Sklonuj [wic64-library](https://github.com/WiC64-Team/wic64-library/tree/dd15d8458d200e54c8a9093bbf4eca0b6976f7c8) poza drzewem projektu i wybierz rewizję `dd15d8458d200e54c8a9093bbf4eca0b6976f7c8` (BSD-2-Clause). W katalogu biblioteki uruchom `acme -I . -I examples -f cbm -l http.sym -o http.prg examples/02-http-get/main.asm` asemblerem ACME wskazanym powyżej.
2. Pobierz [program użytkowy SKTP v0.24](https://github.com/hpingel/sktp-client/releases/tag/v0.24) do katalogu testowego poza repozytorium. Rewizja źródła to `36e71cc2c40e1a7356cfb90a9f31a799e4239b80`, licencja GPL-3.0-or-later, SHA-256 wydanego `sktp-v0.24.prg` to `13166f6dcf3c1b1c53c60b774589f97edf76f1d423bc7b5be0f44e24954aec70`.
3. Z katalogu głównego projektu wykonaj `dotnet run --file scripts/verify-wic64.cs -- <ścieżka-do-http.prg> <ścieżka-do-sktp-v0.24.prg>` (.NET SDK 10 lub nowszy). Skrypt obsługuje zwykły PRG i format CBM z rekordami Intel HEX zapisany przez wydanie ACME visrealm. Obie próby korzystają z syntetycznego KERNAL-a w pamięci. Skrypt zmienia wyłącznie literał adresu w RAM na loopback z dynamicznym portem i dopełnia ścieżkę literami `a` do pierwotnej długości. Testowy transport dopuszcza to połączenie. Pliki PRG i zewnętrzne źródła pozostają poza repozytorium.

| Program | Przebieg na cyklowym C64 | Wynik uzyskany i wymagany |
|---|---|---|
| `02-http-get`, R | Start `$0810`; serwer odbiera GET; program przechodzi do gałęzi sukcesu `$0C6D` | Pod `$0CF2` pięć bajtów `00 61 FE FF 00`, w tym zera i bajty spoza ASCII |
| SKTP v0.24, W | Start przy oryginalnym wywołaniu uzyskania sesji `$08A6`; GET do `/sktp.php?session=new&type=64&username=wic64test&f=wic&v=0.24` po dopełnieniu; program dochodzi do `$08B6` | Pod `$0ED4` wszystkie 26 znaków ASCII `ABCDEFGHIJKLMNOPQRSTUVWXYZ` |

Próba SKTP obejmuje pobranie identyfikatora sesji i jego zapis przez procedury oryginalnego klienta. Menu, rysowanie ekranu i dalsze etapy protokołu SKTP wykraczają poza ten pomiar. Skrypt sprawdza pierwszą linię każdego żądania i porównuje zawartość RAM bajt po bajcie.

Testy niezależne od dodatkowych plików uruchamia `dotnet test tests/Emulation/WpfApp4.Emu.Machines.C64.Tests --filter "FullyQualifiedName~WiC64|FullyQualifiedName~C64UserPortPc"`. Obejmują m.in. handshake CIA2, maksymalną ramkę echa R, długość BE W, granicę odpowiedzi E 16 MiB, cztery komendy E, binarne POST, timeout na serwerze lokalnym, zamknięcie TCP, blokadę loopback po DNS i anulowanie żądania po resecie lub odłączeniu.

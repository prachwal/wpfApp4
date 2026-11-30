# ZX Net (sieć ZX Interface 1)

Status: **zrobione**. Prawdziwy ROM Interface 1 (`if1-1.rom` i `if1-2.rom`) przesyła program BASIC między dwiema
maszynami (`ZxNetTests.TheInterface1Rom_SendsAProgramToAnotherSpectrum`, program dłuższy niż jeden blok 255 B)
oraz w działającej aplikacji. Testy z prawdziwym ROM-em obejmują też 48K ↔ 48K, 48K ↔ 128K w obie strony oraz trzy
maszyny: wysyłkę do jednej stacji i rozgłaszanie (stacja 0). Pozostałych modeli (16K, Spectrum+) nie testowano.

Legenda: **[R]** procedury sieciowe ROM-u Interface 1, **[W]** opisy sprzętu w sieci, **[D]** decyzja projektowa,
**[?]** niepotwierdzone.

## Źródła

- Deasemblacja ROM-u: [Spectrum Shadow ROM Disassembly](https://k1.spdns.de/Vintage/Sinclair/82/Peripherals/Interface%201%20and%20Microdrives%20(Sinclair)/ROMs/Spectrum%20Shadow%20ROM%20Disassembly.txt).
  Nie podaje wydania; adresy i bajty procedur sieciowych zgadzają się z lokalnym **`if1-1.rom`**. `if1-2.rom` ma te
  same dostępy do portów pod innymi adresami. Listing ma błędy przepisywania; rozstrzygały bajty ROM-u. Kodu nie
  kopiujemy.
- Bit WAIT i wybór sieć/RS-232: opisy portów Interface 1 (m.in. dokumentacja klonu ZXMMC+) **[W]**. Schematu
  z instrukcji serwisowej nie czytano **[?]**.

## Linia

| Dostęp | Znaczenie | Podstawa |
|---|---|---|
| zapis `$F7`, bit 0 | `0` aktywuje linię, `1` ją puszcza | **[R]** inicjalizacja ROM-u i koniec nadawania piszą `1` |
| odczyt `$F7`, bit 0 | `1`, gdy **ktokolwiek** aktywuje linię (suma stacji) | **[R]** test zajętości (`CHK-REST`) i kolizji (`SEND-SC`) |
| zapis `$EF`, bit 0 (COMMS DATA) | `0`: `$F7` idzie do sieci, `1`: do RS-232 | **[W]**, zgodne z wartością `$EE`, którą ROM trzyma na co dzień |
| zapis `$EF`, bit 5 (WAIT) | `0` przy aktywnej linii wstrzymuje procesor do jej zwolnienia | **[W]** + **[D]** |

**[D]** WAIT działa **raz, w chwili zapisu**. ROM (`INPAK`) pisze `$CE` i nigdy nie przywraca bitu, a potem czyta
`$F7` przy aktywnej linii; gdyby wstrzymanie trwało, nie mógłby odczytać żadnego bitu. W tym modelu zapis `$CE`
wypada w aktywnym sygnale przed bitem startu, więc procesor rusza równo z jego początkiem.

Rejestr wyjściowy po resecie: linia puszczona. Bez kabla stacja słyszy tylko siebie, więc linia jest w spoczynku
(wcześniej odczyt `$F7` zwracał `$FF`, czyli dla ROM-u „linia zajęta”).

## Protokół (wykonuje go ROM, emulator go nie zna) [R]

- Bit trwa 40 taktów. Bajt: bit startu (linia puszczona), 8 bitów danych od najmłodszego, bit stopu (aktywna).
- Pakiet: „scout” z numerem stacji i rozstrzyganiem kolizji, nagłówek 8 B (cel, nadawca, numer bloku, długość,
  typ, sumy), potem do 255 B danych. Odbiorca potwierdza nagłówek i dane bajtem `01`.
- Cel `0` to rozgłaszanie bez potwierdzeń. Stacji może być 64.

## Wspólny czas

Komórka bitu ma 40 taktów, a każda maszyna aplikacji ma własny wątek. Dlatego maszyny z kablem liczą się razem:

- `ZxNetCable.Run` zawsze wykonuje **jedną instrukcję maszyny, która jest z tyłu**. Czas sieci to sekundy, więc
  48K (3,50 MHz) i 128K (3,5469 MHz) mogą być w jednej sieci.
- Stacja pamięta ostatnie zmiany swojego wyjścia z czasem, więc odczyt dostaje stan linii z chwili czytającego.
- WAIT: `Machine.Idle` przesuwa czas i urządzenia bez wykonywania instrukcji.
- W aplikacji klatkę dla wszystkich liczy ta maszyna, która pierwsza o nią poprosi; pozostałe odbierają gotową.
  Maszyna, której pętla nie prosi o klatkę od 250 ms (pauza, wyłączona), wypada z linii.

## Debugger

Sieć zatrzymuje się razem z debugowaną maszyną, bo inaczej ROM po drugiej stronie uznałby, że nadawca zniknął.

- Pułapka kończy wycinek czasu **wszystkim** w tej samej chwili; po niej albo po kroku w jednej maszynie pozostałe
  nie dostają klatek (karta pokazuje „Sieć wstrzymana”).
- Krok instrukcji przesuwa pozostałe do tego samego momentu, więc transmisję można śledzić przez środek bajtu.
- Wznowienie zatrzymanej maszyny rusza całą sieć. Zwalniają ją też reset, wyłączenie, odłączenie kabla i usunięcie
  maszyny.
- Sama pauza (bez pułapki i bez kroku) nie wstrzymuje sieci: spauzowana maszyna wypada z linii.

## Obsługa

1. W co najmniej dwóch kopiach ZX Spectrum (16K, 48K, Spectrum+ lub 128K) podłącz **Interface 1**.
2. Zaznacz w nich **Kabel sieci ZX Net**. Podłączenie kabla nie resetuje maszyny. Wszystkie podłączone tworzą
   jedną sieć.
3. Maszyny muszą działać (nie na pauzie).
4. BASIC: `FORMAT "n";1` ustawia numer stacji. Odbiorca: `LOAD *"n";1`. Nadawca: `SAVE *"n";2`.

MCP: `emulator_control` `set_expansion` z `expansionId: "zxnet"`; stan w `expansions`.

## Ograniczenia

- Kabel jest zapisywany razem z kafelkiem na stronie Start (każda kopia osobno), a Interface 1 we wspólnych
  ustawieniach ZX. Po restarcie kabel wraca, gdy maszyna zostanie otwarta albo uruchomiona z menu kafelka.
- „Krok ramki” w debuggerze działa jak zwykła klatka i zwalnia wstrzymaną sieć.
- Maszyny w trybie bez limitu prędkości nadal liczą się razem.
- Sieć działa w obrębie jednego procesu aplikacji. Nie ma połączeń między komputerami ani z prawdziwym sprzętem
  (ocena niżej).
- RS-232 Interface 1 nadal nie jest emulowany.

## Połączenia poza aplikację — ocena, nie zaimplementowane

Szacunki **[?]**, bez pomiarów. Linia nie ma opóźnienia, a bit trwa 40 taktów (ok. 11 µs), więc każda strona musi
znać stan drugiej co kilka mikrosekund czasu emulacji.

| Połączenie | Ocena |
|---|---|
| dwie instancje na jednym komputerze | prawdopodobnie możliwe przez pamięć współdzieloną z aktywnym czekaniem; wymaga wyłączenia blokady jednej instancji i obsługi pauzy oraz zamknięcia drugiego procesu; nie daje więcej niż dwie maszyny w jednej instancji |
| dwa komputery w sieci | na poziomie bitów niepraktyczne: tysiące wymian na klatkę przy opóźnieniu sieci rzędu setek µs; realny byłby mostek na poziomie pakietów, w którym aplikacja sama rozumie protokół i udaje drugą stronę — to osobny projekt, sprzeczny z zasadą, że protokół wykonuje ROM |
| prawdziwy ZX Spectrum | wymaga układu elektrycznego i sterownika z mikrosekundowym czasowaniem (np. mikrokontrolera); sam Windows tego nie zapewni |

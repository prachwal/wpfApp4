# Apple Lisa (`applelisa`)

## Stan

plan. Aktualizacja: 2026-12-09. Reguły: [README.md](README.md). Opis: [apple-lisa.md](../../apple-lisa.md).

Projekt: `src/Emulation/WpfApp4.Emu.Machines.AppleLisa`. **Brak ROM-u** `roms/applelisa/boot_h.rom`. Źródła: Apple Lisa
Hardware Manual i sterowniki MAME `apple/lisa.cpp`, `lisammu.cpp` (linki w opisie maszyny). Z MAME bierz fakty, nie kod.

Adresy fizyczne już zdekodowane w `AppleLisaBus`: pamięć stacji `$00C000` (1 KiB na nieparzystych), SCC `$00D241`,
VIA równoległy `$00D901` (co 8), VIA klawiatury `$00DD81` (co 2).

**Wszystkie zadania zaczynają się od tabeli [ZE ŹRÓDŁA].** Bez zatwierdzonej tabeli Luna nie pisze kodu: protokoły
Lisy nie są w tym planie podane, bo nie zostały sprawdzone.

## L1. COPS: klawiatura, mysz, zegar, wyłącznik

Mikrokontroler COPS421 po drugiej stronie VIA klawiatury (HLE, bez emulacji jego kodu).

- [x] Wstępna tabela zachowań z dokumentacji: reset/identyfikator, bajt zdarzenia klawisza, polecenie i pakiet myszy, format odpowiedzi zegara; szczegóły w [opisie Apple Lisa](../../apple-lisa.md#cops-input-protocol-source-findings).
- [ ] Tabela przebiegów pinów VIA i kolejności odpowiedzi potwierdzona przed HLE. Manual i listing boot ROM-u potwierdzają software-visible kontrakt: reset przez ORB0 na 12 ms, CRDY na PB6, komendy portem A/no-handshake, gotowość danych przez CA1/IFR bit 1 i odczyt ORA; osobno keyboard SYNC ~20 μs, ACK i dwa półbajty. Nadal trzeba potwierdzić elektryczne przejścia klawiatury aż do VIA oraz pokryć je testami rejestrów. Szczegóły i źródła: [opis COPS](../../apple-lisa.md#cops-input-protocol-source-findings).
- [ ] Test rejestru DDRB/ORB: poziom resetu PB0 oraz odpowiedź startowa COPS po resecie.
- [x] Test mapowania VIA i kontraktu danych: latch portu A przez CA1, IFR bit 1, odczyt ORA oraz CPU autovector level 2 ($68), bez ROM-u.
- [ ] Testy pakietu myszy, zegara COPS i kolejek klawiatury.
- [ ] Moduł: klawiatura, `send_text`, `IHostMouseSink`.
- [ ] **Odbiór (wymaga ROM-u):** test startowy przechodzi do menu wyboru dysku.

## L2. Obraz i głośnik

- [x] Część tabeli źródłowej i testy: `$E018` resetuje maskę IRQ pionowego, `$E01A` ją ustawia; zmiana maski nie potwierdza oczekującego IRQ.
- [x] Status `$F800` bit 2: aktywny przez 458 cykli CPU (~89,9 μs) po początku VBL; bit gaśnie po tym czasie, niezależnie od potwierdzenia IRQ. Stan i czas pulse'u przechodzą przez snapshot; starsze snapshoty bez pola timera nadal się ładują.
- [ ] Tabela: faza linii rastra i sync, kontrast oraz głośnik (rejestr przesuwny VIA i regulacja głośności).
- [x] Testy maski/statusu VBL, niezależnego potwierdzenia IRQ, czasu pulse'u i migawki (Apple Lisa core Release: 16/16).
- [ ] Testy tonu; `IAudioStreamSource`.

Podręcznik z 1983 r. podaje 90 μs; emulacja kwantyzuje ten czas do 458 cykli CPU. Początek pulse'u wypada przy granicy ramki, bo faza linii rastra nie jest jeszcze modelowana. Pozostałe bity `$F800` nadal wymagają osobnej tabeli i implementacji.

## L3. Stacja dyskietek

Kontroler z własnym procesorem; z 68000 rozmawia przez 1 KiB wspólnej pamięci (HLE).

- [ ] Tabela: bajty poleceń, statusu i bufora, bit „gotowe”, przerwanie.
- [ ] Format `.dc42` bierz z `MacDiskImage` (M6 w [04-macintosh.md](04-macintosh.md)); przenieś go do projektu mediów,
  nie kopiuj.
- [ ] Testy: odczyt i zapis sektora ze znacznikami; brak dyskietki; ochrona pliku.

## L4. ProFile

Dysk równoległy na drugim VIA, bloki po 532 bajty (512 danych + 20 znaczników).

- [ ] Tabela handshake'u i poleceń; testy odczytu, zapisu i błędnego bloku; ochrona pliku.
- [ ] **Odbiór (wymaga ROM-u i obrazu):** start Lisa OS albo komunikat ROM-u o tym samym kroku, który opisze raport.

## L5. SCC (wymaga S3)

- [x] Mapa SCC potwierdzona w Apple Lisa Hardware Manual: B control `$00D241`, A control `$00D243`, B data `$00D245`, A data `$00D247`; połączenie z magistralą, IRQ level 6 autovector, reset i snapshot pokryte testami bez ROM-u.
- [ ] Podłączenie obu kanałów do wspólnego panelu szeregowego jak w A2. Bieżące wsparcie układu ogranicza się do asynchronicznego trybu podstawowego; brak taktowania transmisji.

Poza zakresem: dysk Widget w Lisie 2/10, Macintosh XL.

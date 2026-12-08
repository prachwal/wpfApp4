# Sinclair QL

## Zakres

Moduł `sinclairql` składa `Cpu68000` z pamięcią RAM, lokalnym 48 KiB ROM-em, rejestrem czasu rzeczywistego ZX8302, HLE protokołu IPC i rasterowym wyjściem ZX8301. Profile: `ql-js`, `ql-mg`, `ql-js-640k`. ROM-y użytkownika pozostają poza repozytorium: `roms/sinclairql/ql_js.rom` lub `ql_mg.rom`.

Bez lokalnego ROM-u maszyna nadal uruchamia się z pustym ROM-em, ale nie startuje QDOS. Test startu ROM-u jest oznaczony jako pomijany, jeżeli lokalny obraz nie istnieje.

## Mapa i wideo

- Magistrala adresuje 20 bitów. ROM zajmuje `$00000-$0BFFF`; RAM zaczyna się od `$20000` i ma 128 albo 640 KiB; I/O ZX8302 jest pod `$18000-$180FF`.
- ZX8301 pobiera 32 KiB ekranu: 256 wierszy po 128 bajtów. Tryb 4-kolorowy czyta G z parzystego bajtu i R z nieparzystego. Tryb 8-kolorowy dekoduje `[G,F]` i `[R,B]`, a cztery piksele powiększa do pary pikseli w wyjściowym buforze 512x256.
- `$18063`: bit 1 wygasza obraz, bit 3 włącza tryb 8-kolorowy, bit 7 wybiera bazę `$28000` zamiast `$20000`. Flash przełącza fazę co 25 klatek i resetuje się do fazy wyłączonej.
- VSYNC generuje pending bit 3 co 150000 cykli; zachowuje resztę cykli. Acknowledge IPL2 czyści wyłącznie VSYNC.

## IPC i RTC

Komendy HLE obsługują `STAT_CMD` (1), `RDKB_CMD` (8), `KBDR_CMD` (9) i `INSO_CMD` (10). Odpowiedź jest przesyłana bit po bicie: odczyt `$18020` wystawia IPC acknowledge w bicie 6 i kolejny bit odpowiedzi w bicie 7. `$18000-$18003` odczytują 32-bitowy licznik sekund; `$18003` zapisuje komendę IPC. RTC zwiększa się co dokładnie 7500000 cykli.

`$18021` przechowuje pending sources 0–4 i maski 5–7. Maski `0x20`, `0x40` i `0x80` odpowiadają gap, interface i transmit. Frame zgłasza IPL2; pozostałe niezamaskowane źródła IPL1. Acknowledge IPL1 nie usuwa VSYNC.

## Microdrive i nośniki

Obraz `.mdv` musi mieć długość 174930 bajtów. Moduł wczytuje i zapisuje obrazy przez wspólny `IEmulatorMicrodriveController`, zajmuje sloty `mdv1`/`mdv2` przy `MediaLocks` i używa `MediaFileVersion` przed zapisem zwrotnym. Zapis tymczasowy jest atomowo przenoszony do ścieżki zaakceptowanej przez `PathToWrite`; konflikt z zewnętrzną zmianą zapisuje wersję `.conflict-*`.

Transport jest deterministycznym surowym bajtowym strumieniem: po wybraniu trybu Microdrive układ przenosi jeden bajt co 300 cykli (40 µs przy 7,5 MHz), ustawia RX-ready/interface pending i gap przy zawinięciu strumienia. Rejestry danych to `$18022` i `$18023`; `$18020` udostępnia ready/gap i bity IPC. To ograniczone MVP: nie dekoduje jeszcze granic rekordów QLAY, preambuł, CRC ani analogowych błędów sygnału, a oba rejestry danych współdzielą jeden strumień. Nie należy traktować tego jako pełnej zgodności Microdrive.

## Ograniczenia

- Cpu68000 wykonuje instrukcje MC68000. Zewnętrzna szyna QL/MC68008 ma 8 bitów; model nie rozbija transferów słów/longów na bajty ani nie modeluje contention/arbitrażu ZX8301.
- IPC jest HLE, nie emulatorem instrukcji Intel 8049. Klawiatura i beep nie mają pełnej matrycy HID ani toru próbek audio/WinMM.
- Renderer używa uproszczonego flash na całej klatce; dokładne przełączanie flash na początku linii i przeplot kolorów wymagają testów ROM/wektorów sprzętowych.
- Wspólny debugger UI przyjmuje `ushort`, więc pozwala podglądać tylko dolne 64 KiB, chociaż CPU i pamięć QL używają adresowania 20-bitowego.
- Brak QNET i rozszerzeń Gold Card.

## Wydajność

Release, best-of-5: renderer ZX8301 przetworzył 100 klatek w 207868 `Stopwatch` ticks (najlepszy przebieg), z 0 B alokacji mierzonej w bieżącym wątku. Powtórzono 2026-12-08; test: `QlVideoPerformanceTests`.

## Sterowanie

Maszyna jest dodawana ze strony głównej jak pozostałe emulatory. Profile wybiera się w panelu maszyny. W module można włożyć i wysunąć `.mdv`; MCP używa standardowego `emulator_media` oraz kontrolera Microdrive. ROM-y i obrazy testowe są opcjonalne i lokalne.

## Źródła sprzętowe

- [Sinclair QL Software Developer's Guide, rejestry, kolory i IPC](https://www.sinclairql.net/downloads/1984-00_Sinclair_QL_Software_Developers_Guide_by_Tony_Tebby_and_David_Karlin-OCRed-SQPP.pdf#page=143)
- [QDOS/SMS Reference Manual, bity MCTRL/IPC oraz PC_INTR](https://www.kilgus.net/smsqe/QDOS%20SMS%20Reference%20Manual.pdf#page=189)
- [QLAY length and image constraints](https://github.com/mist-devel/mist-binaries/blob/master/cores/ql/readme.md)
